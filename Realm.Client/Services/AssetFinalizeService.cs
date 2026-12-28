using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Animation;
using Realm.Shared.Audio;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.Metadata;
using Realm.Shared.ModelOptimization;
using Realm.Shared.Textures;

namespace Realm.Client.Services;

public class AssetFinalizationOutcome
{
	public string SessionId { get; set; } = string.Empty;
	public string FinalizeVersionId { get; set; } = string.Empty;
	public string TexturedVersionId { get; set; } = string.Empty;
	public string WorkspacePath { get; set; } = string.Empty;
	public string DestinationPath { get; set; } = string.Empty;
	public string AssetName { get; set; } = string.Empty;
	public ReferenceAssetKind AssetKind { get; set; }
	public bool AutoRigged { get; set; }
	public bool PlayerColorMasked { get; set; }
	public string ChromaKey { get; set; } = string.Empty;
	public string[] Tags { get; set; } = Array.Empty<string>();
	public string Blake3Hash { get; set; } = string.Empty;
}

public class GenericAssetFinalizationOutcome
{
	public string SessionId { get; set; } = string.Empty;
	public string WorkflowKind { get; set; } = string.Empty;
	public string VersionId { get; set; } = string.Empty;
	public string WorkspacePath { get; set; } = string.Empty;
	public string DestinationPath { get; set; } = string.Empty;
	public string AssetName { get; set; } = string.Empty;
	public string Variant { get; set; } = string.Empty;
	public string ManifestCategory { get; set; } = string.Empty;
	public string WorkspaceSubFolder { get; set; } = string.Empty;
}

public static class AssetFinalizeService
{
	private const string DefaultMaskColor = "#FF00FF";

	public static bool QueueWorkflowFinalization(
		string sessionId,
		string versionId,
		string workspacePath,
		string assetName,
		WorkflowJobPriority priority,
		Action<string>? onImported,
		out string error)
	{
		error = string.Empty;
		AssetWorkflowSession? session = AssetWorkflowSessionStore.Load(sessionId);
		if (session == null)
		{
			error = $"Generation session '{sessionId}' was not found.";
			return false;
		}
		if (!AssetWorkflowDefinitions.TryGet(session.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			error = $"Unknown workflow kind '{session.WorkflowKind}'.";
			return false;
		}
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			error = "3D workflow finalization must use QueueFinalization.";
			return false;
		}
		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId))
		{
			error = $"Generation session '{sessionId}' was deleted.";
			return false;
		}

		string trimmedVersionId = versionId?.Trim() ?? string.Empty;
		WorkflowVersion? sourceVersion = trimmedVersionId.Length > 0
			? session.Versions.FirstOrDefault(candidate => string.Equals(candidate.VersionId, trimmedVersionId, StringComparison.Ordinal))
			: session.Versions.LastOrDefault(candidate => string.Equals(candidate.Stage, descriptor.OutputStage, StringComparison.Ordinal));
		if (sourceVersion == null || !File.Exists(sourceVersion.OutputPath))
		{
			error = "No generated asset is available to finalize.";
			return false;
		}
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
		{
			error = "No map workspace is open.";
			return false;
		}

		string cleanName = NormalizeAssetName(assetName, sourceVersion.VersionId);
		if (cleanName.Length == 0)
		{
			error = "Asset name is empty after sanitizing.";
			return false;
		}
		string variant = sourceVersion.Metadata.TryGetValue("Variant", out string? storedVariant)
			? AssetWorkflowDefinitions.NormalizeVariant(descriptor, storedVariant)
			: string.Empty;
		string manifestCategory = AssetWorkflowDefinitions.ResolveManifestCategory(descriptor, variant);
		string subFolder = AssetWorkflowDefinitions.ResolveWorkspaceSubFolder(descriptor, variant);
		string workspaceFullPath = Path.GetFullPath(workspacePath);
		string finalizeVersionId = Guid.NewGuid().ToString("N");
		string sessionFinalOutputPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, descriptor.FinalizeStage, descriptor.FinalizedExtension);
		string extension = descriptor.FinalizedExtension;

		GenericAssetFinalizationOutcome? outcome = null;
		AssetWorkflowQueue.EnqueueBatch(
			[
				new WorkflowJobRequest
				{
					Title = string.Format(TranslationServer.Translate("Finalizing asset: {0}"), cleanName),
					Priority = priority,
					SessionId = sessionId,
					Stage = descriptor.FinalizeStage,
					Work = log =>
					{
						outcome = ExecuteGenericFinalization(
							sessionId,
							finalizeVersionId,
							sourceVersion,
							descriptor,
							variant,
							manifestCategory,
							subFolder,
							workspaceFullPath,
							cleanName,
							sessionFinalOutputPath,
							log);
						return new GenerationResult(true, outcome.DestinationPath);
					},
					OnCompleted = result =>
					{
						if (!result.Success || outcome == null) return;
						GenericAssetFinalizationOutcome completedOutcome = outcome;
						Callable.From(() => ApplyGenericFinalizedAsset(completedOutcome, onImported)).CallDeferred();
					}
				}
			],
			insertAtFront: true);
		return true;
	}

	private static GenericAssetFinalizationOutcome ExecuteGenericFinalization(
		string sessionId,
		string finalizeVersionId,
		WorkflowVersion sourceVersion,
		AssetWorkflowDescriptor descriptor,
		string variant,
		string manifestCategory,
		string subFolder,
		string workspacePath,
		string assetName,
		string sessionFinalOutputPath,
		Action<string> log)
	{
		string tempWorkingDirectory = Path.Combine(Path.GetTempPath(), $"realm_asset_finalize_{Guid.NewGuid():N}");
		Directory.CreateDirectory(tempWorkingDirectory);
		try
		{
			AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
			AssetWorkflowQueue.WaitWhilePaused();
			string tempConvertedPath = Path.Combine(tempWorkingDirectory, $"{assetName}{descriptor.FinalizedExtension}");
			log(string.Format(TranslationServer.Translate("Converting {0} for the asset library..."), assetName));
			if (descriptor.OutputKind == AssetWorkflowOutputKind.Image)
			{
				string assetType = descriptor.Kind switch
				{
					AssetWorkflowKinds.Decals => "decal",
					AssetWorkflowKinds.Tilesheets => "terrain",
					AssetWorkflowKinds.Icons => "icon",
					AssetWorkflowKinds.SpellSpritesheets => "spritesheet",
					AssetWorkflowKinds.Skyboxes => "skybox",
					AssetWorkflowKinds.Ribbons => "ribbon",
					AssetWorkflowKinds.Vfx => AssetWorkflowDefinitions.IsVerticalVariant(variant) ? "vfx_vertical" : "vfx_radial",
					_ => "terrain"
				};
				int columns = descriptor.Kind == AssetWorkflowKinds.SpellSpritesheets ? 4 : descriptor.Kind == AssetWorkflowKinds.Decals ? 1 : 0;
				int rows = descriptor.Kind == AssetWorkflowKinds.SpellSpritesheets ? 4 : descriptor.Kind == AssetWorkflowKinds.Decals ? 1 : 0;
				TextureConversionResult conversionResult = TextureConverter.ConvertTextureFile(
					sourceVersion.OutputPath,
					tempConvertedPath,
					assetType,
					columns > 0 ? columns : null,
					rows > 0 ? rows : null,
					descriptor.Kind == AssetWorkflowKinds.SpellSpritesheets ? 20.0f : null);
				if (!conversionResult.Success)
				{
					throw new InvalidOperationException($"Texture conversion failed: {conversionResult.ErrorMessage}");
				}
			}
			else
			{
				AudioConversionResult conversionResult = AudioConverter.ConvertToRaud(
					sourceVersion.OutputPath,
					tempConvertedPath,
					string.Equals(manifestCategory, "Music", StringComparison.Ordinal) ? "Music" : "SoundEffect");
				if (!conversionResult.Success)
				{
					throw new InvalidOperationException($"Audio conversion failed: {conversionResult.ErrorMessage}");
				}
			}

			if (!File.Exists(tempConvertedPath))
			{
				throw new InvalidOperationException("Conversion did not produce an output file.");
			}

			AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
			AssetWorkflowQueue.WaitWhilePaused();
			byte[] convertedBytes = File.ReadAllBytes(tempConvertedPath);
			File.WriteAllBytes(sessionFinalOutputPath, convertedBytes);
			string destinationDirectory = Path.Combine(workspacePath, "Assets", subFolder);
			Directory.CreateDirectory(destinationDirectory);
			string destinationFileName = $"{assetName}{descriptor.FinalizedExtension}";
			string destinationPath = Path.Combine(destinationDirectory, destinationFileName);
			File.WriteAllBytes(destinationPath, convertedBytes);
			string blake3Hash = RealmMetadataHelper.ComputeBlake3(convertedBytes, descriptor.FinalizedExtension);
			MapAssetHelper.UpdateManifestAsset(workspacePath, manifestCategory, destinationFileName, blake3Hash);

			var version = new WorkflowVersion
			{
				VersionId = finalizeVersionId,
				Stage = descriptor.FinalizeStage,
				ParentVersionId = sourceVersion.VersionId,
				OutputPath = destinationPath,
				Prompt = sourceVersion.Prompt,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["WorkflowKind"] = descriptor.Kind,
					["Variant"] = variant,
					["GeneratedVersionId"] = sourceVersion.VersionId,
					["SourcePath"] = sourceVersion.OutputPath,
					["SessionAssetPath"] = sessionFinalOutputPath,
					["WorkspacePath"] = workspacePath,
					["AssetName"] = assetName,
					["ManifestCategory"] = manifestCategory,
					["SubFolder"] = subFolder,
					["Blake3Hash"] = blake3Hash
				}
			};
			AssetWorkflowSessionStore.Update(sessionId, session =>
			{
				session.Versions.Add(version);
				return true;
			});
			log(string.Format(TranslationServer.Translate("Finalized asset saved to {0}"), destinationPath));
			return new GenericAssetFinalizationOutcome
			{
				SessionId = sessionId,
				WorkflowKind = descriptor.Kind,
				VersionId = finalizeVersionId,
				WorkspacePath = workspacePath,
				DestinationPath = destinationPath,
				AssetName = assetName,
				Variant = variant,
				ManifestCategory = manifestCategory,
				WorkspaceSubFolder = subFolder
			};
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Generic finalization error: {ex.Message}");
			throw;
		}
		finally
		{
			try
			{
				if (Directory.Exists(tempWorkingDirectory)) Directory.Delete(tempWorkingDirectory, true);
			}
			catch
			{
			}
		}
	}

	private static void ApplyGenericFinalizedAsset(GenericAssetFinalizationOutcome outcome, Action<string>? onImported)
	{
		if (AssetWorkflowSessionStore.IsDeleted(outcome.SessionId)) return;
		try
		{
			string fileName = Path.GetFileName(outcome.DestinationPath);
			string templateBaseName = Path.GetFileNameWithoutExtension(fileName);
			GameContext.MetadataService.UpdateMetadata(outcome.WorkspacePath, metadata =>
			{
				UpdateGenericMetadata(outcome, metadata, templateBaseName, fileName);
			});
			GameContext.MetadataService.CleanMetadata(outcome.WorkspacePath);

			string activeWorkspacePath = MapWorkspaceService.GetActiveWorkspacePath();
			bool isActiveWorkspace = string.Equals(Path.GetFullPath(activeWorkspacePath), Path.GetFullPath(outcome.WorkspacePath), StringComparison.OrdinalIgnoreCase);
			if (isActiveWorkspace)
			{
				GameContext.AssetIndexService?.RescanAllDirectories();
				GameContext.MapEditorHud?.ReadMetadataAndRefreshTextures();
			}

			GameContext.MapEditorHud?.ShowFeedback(string.Format(TranslationServer.Translate("Finalized and imported asset '{0}'!"), fileName));
			onImported?.Invoke(fileName);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Failed to import finalized asset metadata: {ex.Message}");
		}
	}

	private static void UpdateGenericMetadata(GenericAssetFinalizationOutcome outcome, MapMetadata metadata, string templateBaseName, string fileName)
	{
		string slug = TemplateIDHelper.GenerateSlug(fileName);
		if (outcome.WorkflowKind == AssetWorkflowKinds.Decals)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("decal", slug);
			metadata.Decals ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Decals.ContainsKey(templateId))
			{
				metadata.Decals[templateId] = new DecalMetadata
				{
					TexturePath = fileName,
					Opacity = 1.0f,
					Brightness = 1.0f,
					Contrast = 1.0f,
					Saturation = 1.0f
				};
			}
			else
			{
				metadata.Decals[templateId].TexturePath = fileName;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Tilesheets)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("terrain", slug);
			metadata.Textures ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Textures.TryGetValue(templateId, out TextureMetadata? texture) || texture == null)
			{
				texture = new TextureMetadata
				{
					TexturePath = fileName,
					SwatchIndex = FindFirstFreeTextureSlot(metadata.Textures),
					ScaleFactor = 1.0f,
					Brightness = 1.0f,
					Contrast = 1.0f,
					Saturation = 1.0f,
					TileMode = "Stochastic",
					DefaultPathingCode = 8 | 32 | 4,
					DecalBombingRules = new(),
					VfxBombingRules = new()
				};
				metadata.Textures[templateId] = texture;
			}
			else
			{
				texture.TexturePath = fileName;
			}
			string fullRtexPath = Path.Combine(outcome.WorkspacePath, "Assets", outcome.WorkspaceSubFolder, fileName);
			float scaleFactor = TextureConverter.CalculateLuminanceScaleFactor(fullRtexPath);
			texture.ScaleFactor = scaleFactor <= 0.0001f ? 1.0f : scaleFactor;
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Icons)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("icon", slug);
			metadata.Icons ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Icons.TryGetValue(templateId, out IconMetadata? icon) || icon == null)
			{
				metadata.Icons[templateId] = new IconMetadata { TexturePath = fileName };
			}
			else
			{
				icon.TexturePath = fileName;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.SpellSpritesheets)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("spritesheet", slug);
			metadata.VfxSpritesheets ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.VfxSpritesheets.TryGetValue(templateId, out VfxMetadata? vfx) || vfx == null)
			{
				metadata.VfxSpritesheets[templateId] = new VfxMetadata
				{
					TexturePath = fileName,
					Columns = 4,
					Rows = 4,
					Fps = 20.0f
				};
			}
			else
			{
				vfx.TexturePath = fileName;
				vfx.Columns = 4;
				vfx.Rows = 4;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Skyboxes)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("skybox", slug);
			metadata.Skyboxes ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Skyboxes.TryGetValue(templateId, out SkyboxMetadata? skybox) || skybox == null)
			{
				metadata.Skyboxes[templateId] = new SkyboxMetadata { TexturePath = fileName };
			}
			else
			{
				skybox.TexturePath = fileName;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Ribbons)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("ribbon", slug);
			metadata.Ribbons ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Ribbons.TryGetValue(templateId, out RibbonMetadata? ribbon) || ribbon == null)
			{
				metadata.Ribbons[templateId] = new RibbonMetadata { TexturePath = fileName };
			}
			else
			{
				ribbon.TexturePath = fileName;
			}
		}
	}

	private static int FindFirstFreeTextureSlot(Dictionary<string, TextureMetadata> textures)
	{
		var occupiedSlots = new bool[TextureSwatchSlots.MaxSlots];
		foreach (TextureMetadata existingTexture in textures.Values)
		{
			if (existingTexture != null && existingTexture.SwatchIndex >= 0 && existingTexture.SwatchIndex < TextureSwatchSlots.MaxSlots)
			{
				occupiedSlots[existingTexture.SwatchIndex] = true;
			}
		}
		int nextFreeSlot = TextureSwatchSlots.FirstFreeSlot(occupiedSlots);
		return nextFreeSlot < 0 ? 0 : nextFreeSlot;
	}

	public static bool QueueFinalization(
		string sessionId,
		string texturedVersionId,
		string workspacePath,
		string assetName,
		ReferenceAssetKind? requestedAssetKind,
		bool autoRig,
		bool applyPlayerColor,
		string maskColor,
		WorkflowJobPriority priority,
		out string error,
		Action<string>? onImported = null)
	{
		error = string.Empty;
		AssetWorkflowSession? session = AssetWorkflowSessionStore.Load(sessionId);
		if (session == null)
		{
			error = $"Generation session '{sessionId}' was not found.";
			return false;
		}
		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId))
		{
			error = $"Generation session '{sessionId}' was deleted.";
			return false;
		}

		WorkflowVersion? texturedVersion = ResolveTexturedVersion(session, texturedVersionId);
		if (texturedVersion == null || !File.Exists(texturedVersion.OutputPath))
		{
			error = "No textured GLB model is available to finalize.";
			return false;
		}

		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
		{
			error = "No map workspace is open.";
			return false;
		}

		ReferenceAssetKind assetKind = ResolveAssetKind(session, texturedVersion, requestedAssetKind);
		string cleanName = NormalizeAssetName(assetName, texturedVersion.VersionId);
		if (cleanName.Length == 0)
		{
			error = "Asset name is empty after sanitizing.";
			return false;
		}

		string finalizeVersionId = Guid.NewGuid().ToString("N");
		string sessionFinalOutputPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, AssetWorkflowService.FinalizeStage, ".rmesh");
		string cleanedMaskColor = string.IsNullOrWhiteSpace(maskColor) ? DefaultMaskColor : maskColor.Trim();
		if (!cleanedMaskColor.StartsWith('#')) cleanedMaskColor = "#" + cleanedMaskColor;
		bool shouldAutoRig = assetKind == ReferenceAssetKind.Character && autoRig;
		bool shouldMaskPlayerColor = (assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building) && applyPlayerColor;
		string workspaceFullPath = Path.GetFullPath(workspacePath);
		string sourceGlbPath = texturedVersion.OutputPath;
		string title = string.Format(TranslationServer.Translate("Finalizing asset: {0}"), cleanName);

		AssetFinalizationOutcome? outcome = null;
		AssetWorkflowQueue.EnqueueBatch(
			[
				new WorkflowJobRequest
				{
					Title = title,
					Priority = priority,
					SessionId = sessionId,
					Stage = AssetWorkflowService.FinalizeStage,
					Work = log =>
					{
						outcome = ExecuteFinalization(
							sessionId,
							finalizeVersionId,
							texturedVersion,
							workspaceFullPath,
							cleanName,
							assetKind,
							shouldAutoRig,
							shouldMaskPlayerColor,
							cleanedMaskColor,
							sessionFinalOutputPath,
							log);
						return new GenerationResult(true, outcome.DestinationPath);
					},
					OnCompleted = result =>
					{
						if (!result.Success || outcome == null) return;
						AssetFinalizationOutcome completedOutcome = outcome;
						Callable.From(() => ApplyFinalizedAsset(completedOutcome, onImported)).CallDeferred();
					}
				}
			],
			insertAtFront: true);

		return true;
	}

	private static WorkflowVersion? ResolveTexturedVersion(AssetWorkflowSession session, string texturedVersionId)
	{
		string trimmedId = texturedVersionId?.Trim() ?? string.Empty;
		if (trimmedId.Length > 0)
		{
			return session.Versions.FirstOrDefault(version => string.Equals(version.VersionId, trimmedId, StringComparison.Ordinal));
		}

		return session.Versions.LastOrDefault(version => version.Stage == AssetWorkflowService.TexturedMeshStage);
	}

	private static ReferenceAssetKind ResolveAssetKind(AssetWorkflowSession session, WorkflowVersion texturedVersion, ReferenceAssetKind? requestedAssetKind)
	{
		string? referenceVersionId = null;
		if (texturedVersion.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceId) && !string.IsNullOrWhiteSpace(storedReferenceId))
		{
			referenceVersionId = storedReferenceId;
		}
		else
		{
			referenceVersionId = texturedVersion.ParentVersionId;
		}

		WorkflowVersion? referenceVersion = referenceVersionId == null
			? null
			: session.Versions.FirstOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal));
		if (referenceVersion != null
			&& TryReadAssetKind(referenceVersion, out ReferenceAssetKind referenceKind))
		{
			return referenceKind;
		}

		if (texturedVersion.Metadata.TryGetValue("MeshVersionId", out string? meshVersionId)
			&& !string.IsNullOrWhiteSpace(meshVersionId))
		{
			WorkflowVersion? meshVersion = session.Versions.FirstOrDefault(version => string.Equals(version.VersionId, meshVersionId, StringComparison.Ordinal));
			if (meshVersion != null && TryReadAssetKind(meshVersion, out ReferenceAssetKind meshKind))
			{
				return meshKind;
			}
		}

		return requestedAssetKind ?? ReferenceAssetKind.Prop;
	}

	private static bool TryReadAssetKind(WorkflowVersion version, out ReferenceAssetKind assetKind)
	{
		assetKind = ReferenceAssetKind.Prop;
		return version.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& !string.IsNullOrWhiteSpace(storedKind)
			&& Enum.TryParse(storedKind, true, out assetKind);
	}

	public static string NormalizeAssetName(string? assetName, string fallback)
	{
		string source = string.IsNullOrWhiteSpace(assetName) ? $"generated_asset_{fallback}" : assetName.Trim();
		string sourceExtension = Path.GetExtension(source);
		if (sourceExtension.Length > 0 && sourceExtension is ".rmesh" or ".glb" or ".rtex" or ".raud" or ".png" or ".wav" or ".ogg")
		{
			source = source[..^sourceExtension.Length];
		}
		char[] invalidCharacters = Path.GetInvalidFileNameChars();
		var cleanedCharacters = new List<char>(source.Length);
		foreach (char character in source)
		{
			if (char.IsWhiteSpace(character) || character == '-')
			{
				cleanedCharacters.Add('_');
				continue;
			}
			if (char.IsLetterOrDigit(character) || character == '_')
			{
				cleanedCharacters.Add(char.ToLowerInvariant(character));
				continue;
			}
			if (invalidCharacters.Contains(character)) continue;
			cleanedCharacters.Add('_');
		}

		string cleaned = new string(cleanedCharacters.ToArray());
		while (cleaned.Contains("__", StringComparison.Ordinal)) cleaned = cleaned.Replace("__", "_", StringComparison.Ordinal);
		return cleaned.Trim('_');
	}

	private static AssetFinalizationOutcome ExecuteFinalization(
		string sessionId,
		string finalizeVersionId,
		WorkflowVersion texturedVersion,
		string workspacePath,
		string assetName,
		ReferenceAssetKind assetKind,
		bool autoRig,
		bool applyPlayerColor,
		string maskColor,
		string sessionFinalOutputPath,
		Action<string> log)
	{
		string tempWorkingDirectory = Path.Combine(Path.GetTempPath(), $"realm_asset_finalize_{Guid.NewGuid():N}");
		Directory.CreateDirectory(tempWorkingDirectory);
		try
		{
			long finalizeStartTimestamp = WorkflowTiming.Start();
			AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
			long prepareCopyStartTimestamp = WorkflowTiming.Start();
			string currentPath = Path.Combine(tempWorkingDirectory, Path.GetFileName(texturedVersion.OutputPath));
			File.Copy(texturedVersion.OutputPath, currentPath, true);
			WorkflowTiming.Record("finalize.prepare_copy", prepareCopyStartTimestamp);
			log(string.Format(TranslationServer.Translate("Preparing {0} for finalization..."), assetName));

			const int maxTextureResolution = 1024;
			if (autoRig)
			{
				AssetWorkflowQueue.WaitWhilePaused();
				log(TranslationServer.Translate("Optimizing the base mesh before auto-rigging..."));
				string baseMeshPath = Path.Combine(tempWorkingDirectory, $"{assetName}_base.glb");
				long baseMeshStartTimestamp = WorkflowTiming.Start();
				OptimizationResult optimizationResult = new GlbOptimizer().PrepareForAutoRiggingFile(currentPath, baseMeshPath, maxTextureResolution);
				WorkflowTiming.Record("finalize.base_mesh_prepare", baseMeshStartTimestamp);
				if (!optimizationResult.Success)
				{
					return FailFinalization($"Base mesh optimization failed: {optimizationResult.ErrorMessage}");
				}
				currentPath = baseMeshPath;

				AssetWorkflowQueue.WaitWhilePaused();
				log(TranslationServer.Translate("Auto-rigging humanoid skeleton..."));
				string riggedPath = Path.Combine(tempWorkingDirectory, $"{assetName}_rigged.glb");
				long rigStartTimestamp = WorkflowTiming.Start();
				GlbAutoRiggerResult rigResult = GlbAutoRigger.RigHumanoid(currentPath, riggedPath, new GlbAutoRiggerOptions
				{
					LogCallback = message => log(message)
				});
				WorkflowTiming.Record("finalize.auto_rig", rigStartTimestamp);
				if (!rigResult.Success)
				{
					return FailFinalization($"Auto-rigging failed: {rigResult.ErrorMessage}");
				}
				currentPath = riggedPath;
			}

			string effectiveChromaKey = string.Empty;
			if (applyPlayerColor)
			{
				AssetWorkflowQueue.WaitWhilePaused();
				log(string.Format(TranslationServer.Translate("Applying player color mask ({0})..."), maskColor));
				string maskedPath = Path.Combine(tempWorkingDirectory, $"{assetName}_masked.glb");
				long maskStartTimestamp = WorkflowTiming.Start();
				GlbPlayerColorResult maskResult = GlbPlayerColorProcessor.ProcessFile(currentPath, maskedPath, new GlbPlayerColorOptions
				{
					ChromaKey = maskColor,
					AutoCorrectChromaKey = true
				});
				WorkflowTiming.Record("finalize.player_color_mask", maskStartTimestamp);
				if (!maskResult.Success)
				{
					return FailFinalization($"Player color mask failed: {maskResult.ErrorMessage}");
				}
				effectiveChromaKey = string.IsNullOrWhiteSpace(maskResult.DetectedChromaKey) ? maskColor : maskResult.DetectedChromaKey;
				currentPath = maskedPath;
			}

			AssetWorkflowQueue.WaitWhilePaused();
			AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
			log(TranslationServer.Translate("Converting the finalized model to .rmesh..."));
			string canonicalAssetType = GetCanonicalAssetType(assetKind);
			string subFolder = GetModelSubFolder(assetKind);
			string destinationDirectory = Path.Combine(workspacePath, "Assets", "models", subFolder);
			Directory.CreateDirectory(destinationDirectory);
			string destinationFileName = $"{assetName}.rmesh";
			string destinationPath = Path.Combine(destinationDirectory, destinationFileName);
			string tempRmeshPath = Path.Combine(tempWorkingDirectory, destinationFileName);

			long encodeReferenceStartTimestamp = WorkflowTiming.Start();
			byte[]? sourceProfileImageWebp = EncodeReferenceImage(ResolveReferenceImagePath(sessionId, texturedVersion));
			WorkflowTiming.Record("finalize.encode_reference_webp", encodeReferenceStartTimestamp);
			long convertStartTimestamp = WorkflowTiming.Start();
			ModelConversionResult conversionResult = ModelConverter.ConvertToRmesh(
				currentPath,
				tempRmeshPath,
				canonicalAssetType,
				force: true,
				options: new OptimizationOptions
				{
					SimplificationRatio = 0.5f,
					MaxTextureResolution = maxTextureResolution,
					ForceReDecimate = true,
					CanonicalSizeTargetMeters = GlbSizeNormalizer.DefaultTargetSizeMeters
				},
				chromaKey: applyPlayerColor ? effectiveChromaKey : null,
				sourceProfileImageWebp: sourceProfileImageWebp);
			WorkflowTiming.Record("finalize.convert_to_rmesh", convertStartTimestamp);
			if (!conversionResult.Success)
			{
				return FailFinalization($"Conversion failed: {conversionResult.ErrorMessage}");
			}

			long writeStartTimestamp = WorkflowTiming.Start();
			byte[] finalRmeshBytes = conversionResult.OutputBytes != null && conversionResult.OutputBytes.Length > 0
				? conversionResult.OutputBytes
				: File.ReadAllBytes(tempRmeshPath);
			File.WriteAllBytes(tempRmeshPath, finalRmeshBytes);
			string[] tags = Array.Empty<string>();
			File.WriteAllBytes(sessionFinalOutputPath, finalRmeshBytes);
			byte[] copiedSessionBytes = File.ReadAllBytes(sessionFinalOutputPath);
			File.WriteAllBytes(destinationPath, copiedSessionBytes);
			string blake3Hash = RealmMetadataHelper.ComputeBlake3(copiedSessionBytes, ".rmesh");
			MapAssetHelper.UpdateManifestAsset(workspacePath, canonicalAssetType, destinationFileName, blake3Hash);
			WorkflowTiming.Record("finalize.write_and_manifest", writeStartTimestamp);

			var version = new WorkflowVersion
			{
				VersionId = finalizeVersionId,
				Stage = AssetWorkflowService.FinalizeStage,
				ParentVersionId = texturedVersion.VersionId,
				OutputPath = destinationPath,
				Prompt = texturedVersion.Prompt,
				Tags = string.Empty,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["TexturedVersionId"] = texturedVersion.VersionId,
					["SourceGlbPath"] = texturedVersion.OutputPath,
					["SessionRmeshPath"] = sessionFinalOutputPath,
					["WorkspacePath"] = workspacePath,
					["AssetName"] = assetName,
					["AssetKind"] = assetKind.ToString(),
					["SubFolder"] = subFolder,
					["AutoRigged"] = autoRig.ToString(),
					["PlayerColorMasked"] = applyPlayerColor.ToString(),
					["ChromaKey"] = applyPlayerColor ? effectiveChromaKey : string.Empty,
					["Blake3Hash"] = blake3Hash,
					["Tags"] = string.Empty
				}
			};
			AssetWorkflowSessionStore.Update(sessionId, session =>
			{
				session.Versions.Add(version);
				return true;
			});

			AssetFinalizationOutcome outcome = new()
			{
				SessionId = sessionId,
				FinalizeVersionId = finalizeVersionId,
				TexturedVersionId = texturedVersion.VersionId,
				WorkspacePath = workspacePath,
				DestinationPath = destinationPath,
				AssetName = assetName,
				AssetKind = assetKind,
				AutoRigged = autoRig,
				PlayerColorMasked = applyPlayerColor,
				ChromaKey = applyPlayerColor ? effectiveChromaKey : string.Empty,
				Tags = tags,
				Blake3Hash = blake3Hash
			};
			WorkflowTiming.Record("stage.finalize", finalizeStartTimestamp, $"asset={assetName} kind={assetKind}");
			log(string.Format(TranslationServer.Translate("Finalized asset saved to {0}"), destinationPath));
			return outcome;
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Finalization error: {ex.Message}");
			return FailFinalization(ex.Message);
		}
		finally
		{
			try
			{
				if (Directory.Exists(tempWorkingDirectory)) Directory.Delete(tempWorkingDirectory, true);
			}
			catch
			{
			}
		}
	}

	private static AssetFinalizationOutcome FailFinalization(string message)
	{
		throw new InvalidOperationException(message);
	}

	private static string ResolveReferenceImagePath(string sessionId, WorkflowVersion texturedVersion)
	{
		AssetWorkflowSession? session = AssetWorkflowSessionStore.Load(sessionId);
		if (session == null) return string.Empty;
		string? referenceVersionId = texturedVersion.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceId)
			? storedReferenceId
			: texturedVersion.ParentVersionId;
		WorkflowVersion? referenceVersion = referenceVersionId == null
			? null
			: session.Versions.FirstOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal));
		return referenceVersion != null && File.Exists(referenceVersion.OutputPath) ? referenceVersion.OutputPath : string.Empty;
	}

	private static byte[]? EncodeReferenceImage(string referenceImagePath)
	{
		if (string.IsNullOrWhiteSpace(referenceImagePath) || !File.Exists(referenceImagePath)) return null;
		try
		{
			return ImageFormatConverter.EncodeWebpBytes(referenceImagePath, RmeshFile.SourceProfileImageQuality);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Failed to encode reference image: {ex.Message}");
			return null;
		}
	}

	private static string GetCanonicalAssetType(ReferenceAssetKind assetKind)
	{
		return assetKind switch
		{
			ReferenceAssetKind.Character => "Character",
			ReferenceAssetKind.Building => "Building",
			ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile => "Item",
			_ => "Prop"
		};
	}

	private static string GetModelSubFolder(ReferenceAssetKind assetKind)
	{
		return assetKind switch
		{
			ReferenceAssetKind.Character => "units",
			ReferenceAssetKind.Building => "buildings",
			ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile => "items",
			_ => "props"
		};
	}

	private static float GetDefaultScale(ReferenceAssetKind assetKind)
	{
		return assetKind switch
		{
			ReferenceAssetKind.Character => 1.0f,
			ReferenceAssetKind.Building => 1.5f,
			ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile => 1.0f,
			_ => 1.25f
		};
	}

	private static void ApplyFinalizedAsset(AssetFinalizationOutcome outcome, Action<string>? onImported)
	{
		if (AssetWorkflowSessionStore.IsDeleted(outcome.SessionId)) return;
		try
		{
			long importStartTimestamp = WorkflowTiming.Start();
			float defaultScale = GetDefaultScale(outcome.AssetKind);
			string fileName = Path.GetFileName(outcome.DestinationPath);
			string templateBaseName = Path.GetFileNameWithoutExtension(fileName);
			var (minY, autoYOffset) = ModelCache.CalculateModelBounds(outcome.DestinationPath, defaultScale);

			GameContext.MetadataService.UpdateMetadata(outcome.WorkspacePath, metadata =>
			{
				UpdateMetadataForKind(metadata, outcome.AssetKind, templateBaseName, fileName, defaultScale, autoYOffset, minY);
			});
			GameContext.MetadataService.CleanMetadata(outcome.WorkspacePath);

			string activeWorkspacePath = MapWorkspaceService.GetActiveWorkspacePath();
			bool isActiveWorkspace = string.Equals(Path.GetFullPath(activeWorkspacePath), Path.GetFullPath(outcome.WorkspacePath), StringComparison.OrdinalIgnoreCase);
			if (isActiveWorkspace)
			{
				GameContext.Host?.SetModelYOffset(fileName, autoYOffset);
				GameContext.Host?.SetModelScale(fileName, defaultScale);
				GameContext.Host?.FlushModelYOffsetSave();
				GameContext.Host?.LoadUnitMetadata(outcome.WorkspacePath);
				GameContext.AssetIndexService?.RescanAllDirectories();
				GameContext.MapEditorHud?.ReadMetadataAndRefreshTextures();
			}

			WorkflowTiming.Record("finalize.import_metadata", importStartTimestamp, $"asset={fileName}", outcome.SessionId);
			GameContext.MapEditorHud?.ShowFeedback(string.Format(TranslationServer.Translate("Finalized and imported asset '{0}'!"), fileName));
			onImported?.Invoke(fileName);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Failed to import finalized asset metadata: {ex.Message}");
		}
	}

	private static void UpdateMetadataForKind(
		MapMetadata metadata,
		ReferenceAssetKind assetKind,
		string templateBaseName,
		string fileName,
		float defaultScale,
		float autoYOffset,
		float minY)
	{
		if (assetKind == ReferenceAssetKind.Character)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("unit", templateBaseName);
			bool updated = metadata.UpdateUnit(templateId, unit =>
			{
				unit.VisualMode = "Mesh";
				if (float.IsFinite(minY) && Math.Abs(minY) > 0.0001f) unit.YOffset = ModelCache.RestingOffsetFor(minY, unit.Scale);
				return unit;
			});
			if (!updated)
			{
				metadata.AddOrUpdateUnit(new UnitMetadata
				{
					TemplateID = templateId,
					Name = templateBaseName,
					Description = string.Empty,
					ModelPath = fileName,
					VisualMode = "Mesh",
					Scale = defaultScale,
					YOffset = autoYOffset,
					PathingType = 9,
					DespillPlayerColor = false,
					NormalizeLuminance = true
				});
			}
			return;
		}

		if (assetKind == ReferenceAssetKind.Building)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("building", templateBaseName);
			bool updated = metadata.UpdateBuilding(templateId, building =>
			{
				building.VisualMode = "Mesh";
				if (float.IsFinite(minY) && Math.Abs(minY) > 0.0001f) building.YOffset = ModelCache.RestingOffsetFor(minY, building.Scale);
				return building;
			});
			if (!updated)
			{
				metadata.AddOrUpdateBuilding(new UnitMetadata
				{
					TemplateID = templateId,
					Name = templateBaseName,
					Description = string.Empty,
					ModelPath = fileName,
					VisualMode = "Mesh",
					Scale = defaultScale,
					YOffset = autoYOffset,
					PathingType = 32,
					DespillPlayerColor = false,
					NormalizeLuminance = true
				});
			}
			return;
		}

		if (assetKind is ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile)
		{
			string itemTemplateId = TemplateIDHelper.NormalizeTemplateID("item", templateBaseName);
			bool itemUpdated = metadata.UpdateItem(itemTemplateId, item =>
			{
				item.ModelPath = fileName;
				return item;
			});
			if (!itemUpdated)
			{
				metadata.AddOrUpdateItem(new ItemMetadata
				{
					TemplateID = itemTemplateId,
					Name = templateBaseName,
					Description = string.Empty,
					ItemClass = "consumable",
					CanDrop = true,
					ModelPath = fileName
				});
			}
			return;
		}

		string propTemplateId = TemplateIDHelper.NormalizeTemplateID("prop", templateBaseName);
		bool propUpdated = metadata.UpdateProp(propTemplateId, prop =>
		{
			prop.VisualMode = "Mesh";
			if (float.IsFinite(minY) && Math.Abs(minY) > 0.0001f) prop.YOffset = ModelCache.RestingOffsetFor(minY, prop.Scale);
			return prop;
		});
		if (!propUpdated)
		{
			metadata.AddOrUpdateProp(new PropMetadata
			{
				TemplateID = propTemplateId,
				Name = templateBaseName,
				Description = string.Empty,
				ModelPath = fileName,
				VisualMode = "Mesh",
				Scale = defaultScale,
				YOffset = autoYOffset,
				PathingType = 255,
				DespillPlayerColor = false,
				NormalizeLuminance = true,
				IgnorePlayerColor = true
			});
		}
	}
}
