namespace Realm.Shared.Generation.Workflows;

public static class AssetWorkflowService
{
	public const string Reference3DWorkflowKind = AssetWorkflowKinds.Reference3D;
	public const string ReferenceImageStage = "reference_image";
	public const string PoseStage = "pose";
	public const string MeshStage = "mesh";
	public const string DelightStage = "delight";
	public const string TexturedMeshStage = "textured_mesh";
	public const string FinalizeStage = "finalize";
	public const string PromptEnhanceStage = "prompt_enhance";

	private const string ReferenceNegativePrompt = "text, watermark, border, frame, multiple objects, blurry, low quality, cast shadow, scenery";

	public static AssetWorkflowSession StartOrResume(string workflowKind = Reference3DWorkflowKind)
	{
		return AssetWorkflowSessionStore.GetOrCreateLatest(workflowKind);
	}

	public static AssetWorkflowSession StartNew(string workflowKind = Reference3DWorkflowKind)
	{
		return AssetWorkflowSessionStore.Create(workflowKind, persist: false);
	}

	public static bool DeleteReferenceImage(string sessionId, string versionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(versionId)) return false;
		var pathsToDelete = new List<string>();
		bool removed = AssetWorkflowSessionStore.Update(sessionId, session =>
		{
			WorkflowVersion? version = session.Versions.FirstOrDefault(candidate =>
				string.Equals(candidate.VersionId, versionId, StringComparison.Ordinal)
				&& string.Equals(candidate.Stage, ReferenceImageStage, StringComparison.Ordinal));
			if (version == null) return false;
			pathsToDelete.Add(version.OutputPath);
			if (version.Metadata.TryGetValue("RawImagePath", out string? rawImagePath))
			{
				pathsToDelete.Add(rawImagePath);
			}
			session.Versions.Remove(version);
			return true;
		});
		if (!removed) return false;
		foreach (string path in pathsToDelete)
		{
			DeleteFileIfExists(path);
		}
		return true;
	}

	private static void DeleteFileIfExists(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
		try
		{
			File.Delete(path);
		}
		catch
		{
		}
	}

	public static void QueueReferenceImageBatch(string sessionId, IReadOnlyList<string> prompts, WorkflowJobPriority priority, int width, int height, string assetKind = "")
	{
		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId)) return;
		var requests = new List<WorkflowJobRequest>();
		foreach (string prompt in prompts)
		{
			if (string.IsNullOrWhiteSpace(prompt)) continue;
			requests.Add(CreateReferenceImageRequest(sessionId, prompt, priority, width, height, assetKind));
		}

		AssetWorkflowQueue.EnqueueBatch(requests, insertAtFront: true);
	}

	public static string QueueWorkflowGeneration(
		string sessionId,
		string workflowKind,
		string subject,
		string? variant,
		WorkflowJobPriority priority,
		Action? onCompleted = null)
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor)
			|| descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			return string.Empty;
		}

		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId)) return string.Empty;
		string normalizedSubject = string.IsNullOrWhiteSpace(subject) ? string.Empty : subject.Trim();
		if (normalizedSubject.Length == 0) return string.Empty;
		string normalizedVariant = AssetWorkflowDefinitions.NormalizeVariant(descriptor, variant);
		string displaySubject = Truncate(normalizedSubject, 48);

		return AssetWorkflowQueue.Enqueue(
			$"{GetWorkflowJobTitle(workflowKind)}: {displaySubject}",
			priority,
			sessionId,
			descriptor.OutputStage,
			log => descriptor.OutputKind == AssetWorkflowOutputKind.Image
				? GenerateImageWorkflowOutput(sessionId, descriptor, normalizedSubject, normalizedVariant, log)
				: workflowKind == AssetWorkflowKinds.VoiceLines
					? GenerateVoiceLineOutputs(sessionId, descriptor, normalizedSubject, log)
					: GenerateAudioWorkflowOutput(sessionId, descriptor, normalizedSubject, log),
			_ => onCompleted?.Invoke(),
			insertAtFront: true);
	}

	public static string QueueReferenceAssetAnalysis(
		string sessionId,
		string workflowKind,
		string? imagePath,
		string referenceFileName,
		Action<string?> onCompleted)
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out _)) return string.Empty;
		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId)) return string.Empty;
		string? usableImagePath = !string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath) ? imagePath : null;
		string promptRequest = AssetWorkflowPromptBuilder.BuildReferenceAnalysisRequest(workflowKind, referenceFileName, usableImagePath != null);
		string analysisResult = string.Empty;

		return AssetWorkflowQueue.Enqueue(
			$"Analyze reference asset (Gemma): {Truncate(referenceFileName, 40)}",
			WorkflowJobPriority.Foreground,
			sessionId,
			"reference_analysis",
			log =>
			{
				AssetWorkflowQueue.WaitWhilePaused();
				AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
				TextModelResult result = GemmaModel.Generate(new TextModelRequest(promptRequest, usableImagePath), log);
				if (!result.Success) return new GenerationResult(false, Error: result.Error);
				string parsedPrompt = AssetWorkflowPromptBuilder.ParseEnhancedPrompt(workflowKind, result.Text, string.Empty);
				if (string.IsNullOrWhiteSpace(parsedPrompt))
				{
					return new GenerationResult(false, Error: "Gemma returned no prompt for the reference asset.");
				}
				analysisResult = parsedPrompt.Trim();
				return new GenerationResult(true, usableImagePath);
			},
			result => onCompleted(result.Success ? analysisResult : null),
			insertAtFront: true);
	}

	private static GenerationResult GenerateImageWorkflowOutput(
		string sessionId,
		AssetWorkflowDescriptor descriptor,
		string subject,
		string variant,
		Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		string enhancementRequest = AssetWorkflowPromptBuilder.BuildEnhancementRequest(descriptor.Kind, subject, variant);
		TextModelResult enhancementResult = GemmaModel.Generate(new TextModelRequest(enhancementRequest), log);
		string enhancedPrompt = enhancementResult.Success
			? AssetWorkflowPromptBuilder.ParseEnhancedPrompt(descriptor.Kind, enhancementResult.Text, subject)
			: subject;
		string finalPrompt = AssetWorkflowPromptBuilder.BuildFinalPrompt(descriptor.Kind, subject, enhancedPrompt, variant);

		string rawPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, $"{descriptor.Kind}_raw", ".png");
		string outputPath = descriptor.RemoveBackground
			? AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, descriptor.OutputStage, ".png")
			: rawPath;
		string versionId = NewVersionId();
		long seed = RandomSeed();

		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		GenerationResult imageResult = Flux2KleinImageModel.Generate(
			new ImageGenerationRequest(
				Prompt: finalPrompt,
				OutputPath: rawPath,
				NegativePrompt: GetWorkflowNegativePrompt(descriptor.Kind),
				Width: descriptor.ImageWidth,
				Height: descriptor.ImageHeight,
				Steps: 4,
				CfgScale: 1.0,
				Seed: seed),
			log);
		if (!imageResult.Success) return imageResult;

		if (descriptor.RemoveBackground)
		{
			AssetWorkflowQueue.WaitWhilePaused();
			AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
			GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(rawPath, outputPath), log);
			if (!cutoutResult.Success) return cutoutResult;
		}

		var metadata = new Dictionary<string, string>
		{
			["WorkflowKind"] = descriptor.Kind,
			["RawImagePath"] = rawPath,
			["Width"] = descriptor.ImageWidth.ToString(),
			["Height"] = descriptor.ImageHeight.ToString(),
			["RemoveBackground"] = descriptor.RemoveBackground.ToString()
		};
		if (!string.IsNullOrEmpty(variant)) metadata["Variant"] = variant;

		var version = new WorkflowVersion
		{
			VersionId = versionId,
			Stage = descriptor.OutputStage,
			OutputPath = outputPath,
			Prompt = finalPrompt,
			Seed = seed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = metadata
		};
		AssetWorkflowSessionStore.Update(sessionId, session =>
		{
			session.Versions.Add(version);
			return true;
		});
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult GenerateAudioWorkflowOutput(
		string sessionId,
		AssetWorkflowDescriptor descriptor,
		string subject,
		Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		string enhancementRequest = AssetWorkflowPromptBuilder.BuildEnhancementRequest(descriptor.Kind, subject, string.Empty);
		TextModelResult enhancementResult = GemmaModel.Generate(new TextModelRequest(enhancementRequest), log);
		string enhancedPrompt = enhancementResult.Success
			? AssetWorkflowPromptBuilder.ParseEnhancedPrompt(descriptor.Kind, enhancementResult.Text, subject)
			: subject;
		string finalPrompt = AssetWorkflowPromptBuilder.BuildFinalPrompt(descriptor.Kind, subject, enhancedPrompt, string.Empty);

		string outputPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, descriptor.OutputStage, ".wav");
		string versionId = NewVersionId();
		long seed = RandomSeed();
		AudioModelKind kind = descriptor.Kind == AssetWorkflowKinds.Music ? AudioModelKind.Music : AudioModelKind.Sfx;

		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		GenerationResult audioResult = StableAudio3Model.Generate(
			new AudioGenerationRequest(
				Kind: kind,
				Prompt: finalPrompt,
				OutputPath: outputPath,
				DurationSeconds: descriptor.AudioDurationSeconds,
				Steps: 8,
				GuidanceScale: 1.0,
				Seed: seed),
			log);
		if (!audioResult.Success) return audioResult;

		var version = new WorkflowVersion
		{
			VersionId = versionId,
			Stage = descriptor.OutputStage,
			OutputPath = outputPath,
			Prompt = finalPrompt,
			Seed = seed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["WorkflowKind"] = descriptor.Kind,
				["AudioKind"] = kind.ToString(),
				["DurationSeconds"] = descriptor.AudioDurationSeconds.ToString()
			}
		};
		AssetWorkflowSessionStore.Update(sessionId, session =>
		{
			session.Versions.Add(version);
			return true;
		});
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult GenerateVoiceLineOutputs(
		string sessionId,
		AssetWorkflowDescriptor descriptor,
		string subject,
		Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		TextModelResult linesResult = GemmaModel.Generate(new TextModelRequest(AssetWorkflowPromptBuilder.BuildVoiceLinesRequest(subject)), log);
		VoiceLinePromptResult? parsed = linesResult.Success
			? AssetWorkflowPromptBuilder.ParseVoiceLinesResponse(linesResult.Text, subject)
			: null;
		string voiceInstruction = parsed?.VoiceDescription ?? $"A fitting voice for {subject}.";
		IReadOnlyList<string> lines = parsed?.Lines ?? [subject];

		string lastOutputPath = string.Empty;
		foreach (string line in lines)
		{
			AssetWorkflowQueue.WaitWhilePaused();
			AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
			string outputPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, descriptor.OutputStage, ".wav");
			long seed = RandomSeed();
			GenerationResult speechResult = Qwen3TtsModel.GenerateSpeech(
				new VoiceGenerationRequest(
					Kind: VoiceModelKind.VoiceDesign,
					Text: line,
					OutputPath: outputPath,
					Instruction: voiceInstruction,
					Seed: seed),
				log);
			if (!speechResult.Success) return speechResult;
			lastOutputPath = outputPath;

			var version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = descriptor.OutputStage,
				OutputPath = outputPath,
				Prompt = line,
				Seed = seed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["WorkflowKind"] = descriptor.Kind,
					["AudioKind"] = "VoiceDesign",
					["LineText"] = line,
					["VoiceInstruction"] = voiceInstruction
				}
			};
			AssetWorkflowSessionStore.Update(sessionId, session =>
			{
				session.Versions.Add(version);
				return true;
			});
		}

		return new GenerationResult(true, lastOutputPath);
	}

	private static string GetWorkflowJobTitle(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Decals => "Generating decal",
			AssetWorkflowKinds.Tilesheets => "Generating tilesheet",
			AssetWorkflowKinds.Icons => "Generating icon",
			AssetWorkflowKinds.SoundEffects => "Generating sound effect",
			AssetWorkflowKinds.Music => "Generating music",
			AssetWorkflowKinds.VoiceLines => "Generating voice lines",
			AssetWorkflowKinds.SpellSpritesheets => "Generating spell spritesheet",
			AssetWorkflowKinds.Skyboxes => "Generating skybox",
			AssetWorkflowKinds.Ribbons => "Generating ribbon",
			AssetWorkflowKinds.Vfx => "Generating VFX texture",
			_ => "Generating asset"
		};
	}

	private static string? GetWorkflowNegativePrompt(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Decals => "text, watermark, border, frame, multiple objects, blurry, low quality, cast shadow",
			AssetWorkflowKinds.Icons => "text, watermark, border, frame, multiple objects, blurry, low quality, cast shadow, scenery",
			AssetWorkflowKinds.SpellSpritesheets => "text, watermark, border, frame, blurry, low quality, scenery",
			AssetWorkflowKinds.Skyboxes => "text, watermark, border, frame, terrain, buildings, trees, ground, blurry, low quality",
			AssetWorkflowKinds.Ribbons => "text, watermark, multiple objects, blurry, low quality, white background",
			AssetWorkflowKinds.Vfx => "text, watermark, multiple objects, blurry, low quality, white background",
			_ => "text, watermark, border, frame, multiple objects, blurry, low quality"
		};
	}

	public static string QueueReferenceImage(string sessionId, string prompt, WorkflowJobPriority priority, int width, int height, string assetKind = "")
	{
		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId)) return string.Empty;
		IReadOnlyList<string> jobIds = AssetWorkflowQueue.EnqueueBatch(
			[CreateReferenceImageRequest(sessionId, prompt, priority, width, height, assetKind)],
			insertAtFront: true);
		return jobIds.Count > 0 ? jobIds[0] : string.Empty;
	}

	private static WorkflowJobRequest CreateReferenceImageRequest(string sessionId, string prompt, WorkflowJobPriority priority, int width, int height, string assetKind)
	{
		string trimmedPrompt = prompt.Trim();
		string versionId = NewVersionId();
		string rawPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, "reference_raw", ".png");
		string cutoutPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, ReferenceImageStage, ".png");
		long seed = RandomSeed();

		return new WorkflowJobRequest
		{
			Title = $"Reference image: {Truncate(trimmedPrompt, 48)}",
			Priority = priority,
			SessionId = sessionId,
			Stage = ReferenceImageStage,
			Work = log =>
			{
				AssetWorkflowQueue.WaitWhilePaused();
				AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
				GenerationResult imageResult = Flux2KleinImageModel.Generate(
					new ImageGenerationRequest(
						Prompt: trimmedPrompt,
						OutputPath: rawPath,
						NegativePrompt: ReferenceNegativePrompt,
						Width: width,
						Height: height,
						Steps: 4,
						CfgScale: 1.0,
						Seed: seed),
					log);
				if (!imageResult.Success) return imageResult;

				AssetWorkflowQueue.WaitWhilePaused();
				AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
				GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(rawPath, cutoutPath), log);
				if (!cutoutResult.Success) return cutoutResult;

				var version = new WorkflowVersion
				{
					VersionId = versionId,
					Stage = ReferenceImageStage,
					OutputPath = cutoutPath,
					Prompt = trimmedPrompt,
					Seed = seed,
					CreatedUtc = DateTime.UtcNow.ToString("O"),
					Metadata = new Dictionary<string, string>
					{
						["RawImagePath"] = rawPath,
						["Width"] = width.ToString(),
						["Height"] = height.ToString(),
						["AssetKind"] = assetKind
					}
				};
				AssetWorkflowSessionStore.Update(sessionId, session =>
				{
					session.Versions.Add(version);
					return true;
				});
				return new GenerationResult(true, cutoutPath);
			},
			OnCompleted = result =>
			{
				if (result.Success && !string.IsNullOrEmpty(result.OutputPath))
				{
					QueueReferenceTagging(sessionId, versionId, result.OutputPath);
				}
			}
		};
	}

	public static bool QueueMeshPipeline(string sessionId, string referenceVersionId, WorkflowJobPriority priority, ReferenceAssetKind? fallbackAssetKind = null, bool skipDelight = false)
	{
		AssetWorkflowSession? session = AssetWorkflowSessionStore.Load(sessionId);
		WorkflowVersion? reference = session?.Versions.FirstOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal));
		if (reference == null || !File.Exists(reference.OutputPath)) return false;
		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId)) return false;

		string referencePath = reference.OutputPath;
		ReferenceAssetKind assetKind = ResolveReferenceAssetKind(reference, fallbackAssetKind);
		int targetFaceCount = ReferenceAssetRules.GetTargetFaceCount(assetKind);

		string effectiveReferencePath = referencePath;
		bool delightUsesReferenceFallback = false;
		bool poseCorrectionFailed = false;

		string delightVersionId = NewVersionId();
		string delightRawPath = string.Empty;
		string delightCutoutPath;
		long delightSeed = RandomSeed();
		if (skipDelight)
		{
			WorkflowVersion? previousDelight = session!.Versions.LastOrDefault(version => version.Stage == DelightStage
				&& File.Exists(version.OutputPath)
				&& (string.Equals(version.ParentVersionId, referenceVersionId, StringComparison.Ordinal)
					|| (version.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceId)
						&& string.Equals(storedReferenceId, referenceVersionId, StringComparison.Ordinal))));
			delightVersionId = previousDelight?.VersionId ?? string.Empty;
			delightCutoutPath = previousDelight?.OutputPath ?? referencePath;
		}
		else
		{
			delightRawPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, "delight_raw", ".png");
			delightCutoutPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, DelightStage, ".png");
		}
		delightUsesReferenceFallback = skipDelight && string.Equals(delightCutoutPath, referencePath, StringComparison.Ordinal);

		string meshVersionId = NewVersionId();
		string meshPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, MeshStage, ".glb");
		long meshSeed = RandomSeed();

		string texturedVersionId = NewVersionId();
		string texturedPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, TexturedMeshStage, ".glb");
		long textureSeed = RandomSeed();

		var requests = new List<WorkflowJobRequest>();
		if (assetKind == ReferenceAssetKind.Character)
		{
			requests.Add(new WorkflowJobRequest
			{
				Title = "Checking character pose (Gemma)",
				Priority = priority,
				SessionId = sessionId,
				Stage = PoseStage,
				Work = log =>
				{
					AssetWorkflowQueue.WaitWhilePaused();
					AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();

					log("Checking character pose and empty hands (Gemma)");
					TextModelResult checkResult = GemmaModel.Generate(new TextModelRequest(ReferencePromptBuilder.BuildCharacterPoseCheckRequest(), referencePath), log);
					CharacterPoseCheckResult? poseCheck = checkResult.Success
						? ReferencePromptBuilder.ParseCharacterPoseCheckResponse(checkResult.Text)
						: null;
					if (poseCheck?.IsValid == true) return new GenerationResult(true, referencePath);

					string reason = poseCheck == null
						? (checkResult.Success ? "the vision check gave no readable answer" : checkResult.Error ?? "the vision check failed")
						: poseCheck.Issues.Count > 0 ? string.Join("; ", poseCheck.Issues) : "pose is not a T-pose with empty hands";
					log($"Character pose check failed ({reason}). Redrawing the reference in a T-pose with Qwen-Image-2.1.");

					AssetWorkflowQueue.WaitWhilePaused();
					AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
					string redrawRawPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, "pose_raw", ".png");
					string redrawCutoutPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, PoseStage, ".png");
					long redrawSeed = RandomSeed();
					GenerationResult redrawResult = QwenImageDelightModel.RedrawPose(new ImagePoseFixRequest(referencePath, redrawRawPath, redrawSeed), log);
					if (!redrawResult.Success)
					{
						poseCorrectionFailed = true;
						return redrawResult;
					}

					AssetWorkflowQueue.WaitWhilePaused();
					AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
					GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(redrawRawPath, redrawCutoutPath), log);
					if (!cutoutResult.Success)
					{
						poseCorrectionFailed = true;
						return cutoutResult;
					}

					var version = new WorkflowVersion
					{
						VersionId = NewVersionId(),
						Stage = PoseStage,
						ParentVersionId = referenceVersionId,
						OutputPath = redrawCutoutPath,
						Prompt = "Redraw character reference in T-pose with empty hands",
						Seed = redrawSeed,
						CreatedUtc = DateTime.UtcNow.ToString("O"),
						Metadata = new Dictionary<string, string>
						{
							["RawImagePath"] = redrawRawPath,
							["ReferenceVersionId"] = referenceVersionId,
							["PoseCheckIssues"] = reason
						}
					};
					AssetWorkflowSessionStore.Update(sessionId, currentSession =>
					{
						currentSession.Versions.Add(version);
						return true;
					});

					effectiveReferencePath = redrawCutoutPath;
					if (delightUsesReferenceFallback) delightCutoutPath = redrawCutoutPath;
					return new GenerationResult(true, redrawCutoutPath);
				}
			});
		}

		if (!skipDelight)
		{
			requests.Add(new WorkflowJobRequest
			{
				Title = "Relighting reference (Qwen-Image-2.1)",
				Priority = priority,
				SessionId = sessionId,
				Stage = DelightStage,
				Work = log =>
				{
					AssetWorkflowQueue.WaitWhilePaused();
					AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
					GenerationResult delightResult = QwenImageDelightModel.Relight(new ImageDelightRequest(effectiveReferencePath, delightRawPath, delightSeed), log);
					if (!delightResult.Success) return delightResult;

					AssetWorkflowQueue.WaitWhilePaused();
					AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
					GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(delightRawPath, delightCutoutPath), log);
					if (!cutoutResult.Success) return cutoutResult;

					var version = new WorkflowVersion
					{
						VersionId = delightVersionId,
						Stage = DelightStage,
						ParentVersionId = referenceVersionId,
						OutputPath = delightCutoutPath,
						Prompt = "Neutral relight reference",
						Seed = delightSeed,
						CreatedUtc = DateTime.UtcNow.ToString("O"),
						Metadata = new Dictionary<string, string>
						{
							["RawImagePath"] = delightRawPath,
							["ReferenceVersionId"] = referenceVersionId
						}
					};
					AssetWorkflowSessionStore.Update(sessionId, currentSession =>
					{
						currentSession.Versions.Add(version);
						return true;
					});
					return new GenerationResult(true, delightCutoutPath);
				}
			});
		}

		requests.Add(new WorkflowJobRequest
				{
					Title = "Generating mesh (Hunyuan3D-2mini Turbo)",
					Priority = priority,
					SessionId = sessionId,
					Stage = MeshStage,
					Work = log =>
					{
						AssetWorkflowQueue.WaitWhilePaused();
						AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
						if (poseCorrectionFailed)
						{
							return new GenerationResult(false, Error: "Skipped mesh generation because the character pose correction failed.");
						}
						GenerationResult meshResult = Hunyuan3DMeshModel.GenerateMesh(
							new MeshGenerationRequest(
								effectiveReferencePath,
								meshPath,
								meshSeed,
								OctreeResolution: ReferenceAssetRules.OctreeResolution,
								TargetFaceCount: targetFaceCount),
							log);
						if (!meshResult.Success) return meshResult;

						var version = new WorkflowVersion
						{
							VersionId = meshVersionId,
							Stage = MeshStage,
							ParentVersionId = referenceVersionId,
							OutputPath = meshPath,
							Seed = meshSeed,
							CreatedUtc = DateTime.UtcNow.ToString("O"),
							Metadata = new Dictionary<string, string>
							{
								["ReferenceVersionId"] = referenceVersionId,
								["AssetKind"] = assetKind.ToString()
							}
						};
						AssetWorkflowSessionStore.Update(sessionId, currentSession =>
						{
							currentSession.Versions.Add(version);
							return true;
						});
						return new GenerationResult(true, meshPath);
					}
		});

		requests.Add(new WorkflowJobRequest
		{
			Title = "Painting texture (UltraTex)",
			Priority = priority,
			SessionId = sessionId,
			Stage = TexturedMeshStage,
			Work = log =>
			{
				AssetWorkflowQueue.WaitWhilePaused();
				AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
				if (poseCorrectionFailed)
				{
					return new GenerationResult(false, Error: "Skipped texture painting because the character pose correction failed.");
				}
				if (!File.Exists(meshPath) || !File.Exists(delightCutoutPath))
				{
					return new GenerationResult(false, Error: "Skipped texture painting because an earlier step failed.");
				}

				GenerationResult textureResult = UltraTexTextureModel.PaintTexture(new MeshTexturingRequest(meshPath, delightCutoutPath, texturedPath, textureSeed), log);
				if (!textureResult.Success) return textureResult;

				var version = new WorkflowVersion
				{
					VersionId = texturedVersionId,
					Stage = TexturedMeshStage,
					ParentVersionId = meshVersionId,
					OutputPath = texturedPath,
					Seed = textureSeed,
					CreatedUtc = DateTime.UtcNow.ToString("O"),
					Metadata = new Dictionary<string, string>
					{
						["ReferenceVersionId"] = referenceVersionId,
						["DelightVersionId"] = delightVersionId,
						["MeshVersionId"] = meshVersionId
					}
				};
				AssetWorkflowSessionStore.Update(sessionId, currentSession =>
				{
					currentSession.Versions.Add(version);
					return true;
				});
				return new GenerationResult(true, texturedPath);
			}
		});

		return AssetWorkflowQueue.EnqueueBatch(requests, insertAtFront: true).Count > 0;
	}

	public static string QueuePromptEnhancement(string sessionId, IReadOnlyList<string> prompts, WorkflowJobPriority priority, Action<IReadOnlyList<string>?> onCompleted, ReferenceAssetKind assetKind = ReferenceAssetKind.Prop)
	{
		if (!AssetWorkflowSessionStore.EnsurePersisted(sessionId)) return string.Empty;
		List<string> cleanedPrompts = prompts.Select(prompt => prompt.Trim()).Where(prompt => prompt.Length > 0).ToList();
		List<string>? enhancedPrompts = null;
		return AssetWorkflowQueue.Enqueue(
			"Adding creativity to prompts (Gemma)",
			priority,
			sessionId,
			PromptEnhanceStage,
			log =>
			{
				var results = new List<string>();
				foreach (string prompt in cleanedPrompts)
				{
					AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
					AssetWorkflowQueue.WaitWhilePaused();
					TextModelResult result = GemmaModel.Generate(new TextModelRequest(ReferencePromptBuilder.BuildEnhancementRequest(prompt)), log);
					string enhancedPrompt = result.Success ? result.Text.Trim() : string.Empty;
					if (enhancedPrompt.Length == 0)
					{
						enhancedPrompt = prompt;
					}
					else
					{
						string? contradictionRequest = ReferencePromptBuilder.BuildContradictionRemovalRequest(assetKind, enhancedPrompt);
						if (contradictionRequest != null)
						{
							AssetWorkflowQueue.WaitWhilePaused();
							TextModelResult refinementResult = GemmaModel.Generate(new TextModelRequest(contradictionRequest), log);
							if (refinementResult.Success)
							{
								string? refinedPrompt = ReferencePromptBuilder.ParseFluxPromptResponse(refinementResult.Text);
								if (!string.IsNullOrWhiteSpace(refinedPrompt))
								{
									enhancedPrompt = refinedPrompt.Trim();
								}
							}
						}
					}

					results.Add(enhancedPrompt);
				}
				enhancedPrompts = results;
				return new GenerationResult(true);
			},
			result => onCompleted(result.Success ? enhancedPrompts : null),
			insertAtFront: true);
	}

	private static void QueueReferenceTagging(string sessionId, string versionId, string imagePath)
	{
		AssetWorkflowQueue.Enqueue(
			"Auto-tag reference image (Gemma)",
			WorkflowJobPriority.Background,
			sessionId,
			ReferenceImageStage,
			log =>
			{
				AssetWorkflowQueue.WaitWhilePaused();
				AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
				TextModelResult taggingResult = GemmaModel.Generate(new TextModelRequest(ReferencePromptBuilder.TaggingInstruction, imagePath), log);
				if (!taggingResult.Success) return new GenerationResult(false, Error: taggingResult.Error);
				string normalizedTags = ReferencePromptBuilder.NormalizeTags(taggingResult.Text);
				if (string.IsNullOrWhiteSpace(normalizedTags)) return new GenerationResult(false, Error: "Gemma returned no tags.");

				AssetWorkflowSessionStore.Update(sessionId, session =>
				{
					WorkflowVersion? version = session.Versions.FirstOrDefault(candidate => string.Equals(candidate.VersionId, versionId, StringComparison.Ordinal));
					if (version == null) return false;
					version.Tags = normalizedTags;
					return true;
				});
				return new GenerationResult(true, imagePath);
			});
	}

	private static ReferenceAssetKind ResolveReferenceAssetKind(WorkflowVersion referenceVersion, ReferenceAssetKind? fallbackAssetKind)
	{
		if (referenceVersion.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& !string.IsNullOrWhiteSpace(storedKind)
			&& Enum.TryParse(storedKind, true, out ReferenceAssetKind parsedKind))
		{
			return parsedKind;
		}

		return fallbackAssetKind ?? ReferenceAssetKind.Prop;
	}

	private static string NewVersionId() => Guid.NewGuid().ToString("N");

	private static long RandomSeed() => Random.Shared.NextInt64(0, uint.MaxValue);

	private static string Truncate(string value, int maximumLength)
	{
		return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
	}
}
