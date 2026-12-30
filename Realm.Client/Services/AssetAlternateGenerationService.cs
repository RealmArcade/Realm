using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Realm.Client.Animation;
using Realm.Client.UI.MapEditor;
using Realm.Client.Utils;
using Realm.Shared.Distribution;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.Metadata;
using Realm.Shared.Services;
using Realm.Shared.Textures;

namespace Realm.Client.Services;

public class AlternateGenerationTarget
{
	public string TemplateId { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public string Prompt { get; set; } = string.Empty;
	public string WorkflowKind { get; set; } = string.Empty;
	public string Variant { get; set; } = string.Empty;
	public string ReferenceBlake3 { get; set; } = string.Empty;
	public string ReferenceFileName { get; set; } = string.Empty;
	public string ReferenceCategory { get; set; } = string.Empty;
	public ReferenceAssetKind ReferenceAssetKind { get; set; } = ReferenceAssetKind.Prop;
}

public static partial class AssetAlternateGenerationService
{
	private static readonly HashSet<string> PromptExcludedTerms = new(new[] { "rtex", "rmesh", "raud", "ranim" }, StringComparer.OrdinalIgnoreCase);

	[GeneratedRegex(@"\[/?[a-zA-Z0-9=#]+\]")]
	private static partial Regex BbCodeTagRegex();

	[GeneratedRegex(@"[^a-zA-Z]+")]
	private static partial Regex NonAlphaRegex();

	[GeneratedRegex(@"\s+")]
	private static partial Regex SpacesRegex();

	public static IReadOnlyList<AlternateGenerationTarget> BuildMassGenerationTargets(string workspacePath)
	{
		var targets = new List<AlternateGenerationTarget>();
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath)) return targets;

		MapMetadata metadata = MapFileService.LoadMetadata(workspacePath);
		Dictionary<string, ReferencedMapAsset> manifestAssets = MapAssetReferenceService.CollectManifestAssetsByFileName(workspacePath);
		if (manifestAssets.Count == 0) return targets;

		var seenBlake3 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var propertyTargets = new List<AssetPropertyTarget>();
		foreach (object template in TemplateObjectLocator.EnumerateAllTemplates(metadata))
		{
			string templateId = TemplateObjectLocator.GetTemplateId(template) ?? string.Empty;
			string name = ReadStringProperty(template, "Name");
			string description = ReadStringProperty(template, "Description");
			propertyTargets.Clear();
			EditorAssetOperations.CollectAssetProperties(template, propertyTargets, overwriteExisting: true);
			foreach (AssetPropertyTarget propertyTarget in propertyTargets)
			{
				string value = propertyTarget.CurrentValue?.Trim() ?? string.Empty;
				if (value.Length == 0) continue;
				string fileName = Path.GetFileName(value.Replace('\\', '/'));
				if (string.IsNullOrWhiteSpace(fileName)) continue;
				if (!manifestAssets.TryGetValue(fileName, out ReferencedMapAsset? asset)) continue;
				if (asset.Blake3.Length == 0 || !seenBlake3.Add(asset.Blake3)) continue;
				if (!TryResolveWorkflowForAsset(asset.Category, asset.Extension, propertyTarget.PropertyName, out string workflowKind, out string referenceKindName, out string variant, out ReferenceAssetKind referenceKind)) continue;

				string prompt = BuildPrompt(templateId, name, description, fileName);
				if (prompt.Length == 0) prompt = BuildReferencePromptTerm(fileName, name, description);
				if (prompt.Length == 0) prompt = BuildReferencePromptTerm(fileName, string.Empty, string.Empty);
				if (prompt.Length == 0) continue;

				targets.Add(new AlternateGenerationTarget
				{
					TemplateId = templateId,
					DisplayName = string.IsNullOrWhiteSpace(name) ? fileName : name,
					Prompt = prompt,
					WorkflowKind = workflowKind,
					Variant = variant,
					ReferenceBlake3 = asset.Blake3,
					ReferenceFileName = asset.FileName,
					ReferenceCategory = asset.Category,
					ReferenceAssetKind = referenceKind
				});
			}
		}

		return targets;
	}

	public static bool TryResolveWorkflowForAsset(
		string? category,
		string assetFilePath,
		out string workflowKind,
		out string referenceAssetKindName,
		out string variant)
	{
		return TryResolveWorkflowForAsset(category, Path.GetExtension(assetFilePath ?? string.Empty), string.Empty, out workflowKind, out referenceAssetKindName, out variant, out _);
	}

	private static bool TryResolveWorkflowForAsset(
		string? category,
		string extension,
		string propertyName,
		out string workflowKind,
		out string referenceAssetKindName,
		out string variant,
		out ReferenceAssetKind referenceAssetKind)
	{
		workflowKind = string.Empty;
		referenceAssetKindName = string.Empty;
		variant = string.Empty;
		referenceAssetKind = ReferenceAssetKind.Prop;
		string normalizedCategory = string.IsNullOrWhiteSpace(category) ? string.Empty : MapAssetHelper.NormalizeCategoryKey(category);
		string normalizedExtension = extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant();

		switch (normalizedCategory)
		{
			case "Character":
				workflowKind = AssetWorkflowKinds.Reference3D;
				referenceAssetKind = ReferenceAssetKind.Character;
				referenceAssetKindName = referenceAssetKind.ToString();
				return true;
			case "Building":
				workflowKind = AssetWorkflowKinds.Reference3D;
				referenceAssetKind = ReferenceAssetKind.Building;
				referenceAssetKindName = referenceAssetKind.ToString();
				return true;
			case "Prop":
				workflowKind = AssetWorkflowKinds.Reference3D;
				referenceAssetKind = ReferenceAssetKind.Prop;
				referenceAssetKindName = referenceAssetKind.ToString();
				return true;
			case "Item":
				workflowKind = AssetWorkflowKinds.Reference3D;
				referenceAssetKind = propertyName.Contains("projectile", StringComparison.OrdinalIgnoreCase) ? ReferenceAssetKind.Projectile : ReferenceAssetKind.Prop;
				referenceAssetKindName = referenceAssetKind.ToString();
				return true;
			case "Icon":
				workflowKind = AssetWorkflowKinds.Icons;
				return true;
			case "Decal":
				workflowKind = AssetWorkflowKinds.Decals;
				return true;
			case "Terrain":
				workflowKind = AssetWorkflowKinds.Tilesheets;
				return true;
			case "Skybox":
				workflowKind = AssetWorkflowKinds.Skyboxes;
				return true;
			case "Ribbon":
				workflowKind = AssetWorkflowKinds.Ribbons;
				return true;
			case "Spritesheet":
				workflowKind = AssetWorkflowKinds.SpellSpritesheets;
				return true;
			case "vfx_radial":
				workflowKind = AssetWorkflowKinds.Vfx;
				variant = AssetWorkflowDefinitions.RadialVariant;
				return true;
			case "vfx_vertical":
				workflowKind = AssetWorkflowKinds.Vfx;
				variant = AssetWorkflowDefinitions.VerticalVariant;
				return true;
			case "Music":
				workflowKind = AssetWorkflowKinds.Music;
				return true;
			case "SoundEffect":
				workflowKind = AssetWorkflowKinds.SoundEffects;
				return true;
		}

		switch (normalizedExtension)
		{
			case ".rmesh":
				workflowKind = AssetWorkflowKinds.Reference3D;
				referenceAssetKind = ReferenceAssetKind.Prop;
				referenceAssetKindName = referenceAssetKind.ToString();
				return true;
			case ".ranim":
				workflowKind = AssetWorkflowKinds.Animation;
				return true;
			case ".raud":
				workflowKind = AssetWorkflowKinds.SoundEffects;
				return true;
			case ".rtex":
				workflowKind = AssetWorkflowKinds.Icons;
				return true;
			default:
				return false;
		}
	}

	public static string InferCategoryFromPath(string assetFilePath)
	{
		if (string.IsNullOrWhiteSpace(assetFilePath)) return string.Empty;
		string normalized = assetFilePath.Replace('\\', '/').ToLowerInvariant();
		if (normalized.Contains("/models/units/") || normalized.Contains("/units/")) return "Character";
		if (normalized.Contains("/models/buildings/") || normalized.Contains("/buildings/")) return "Building";
		if (normalized.Contains("/models/props/") || normalized.Contains("/models/resources/") || normalized.Contains("/props/")) return "Prop";
		if (normalized.Contains("/models/items/") || normalized.Contains("/models/weapons/") || normalized.Contains("/models/projectiles/")) return "Item";
		if (normalized.Contains("/icons/")) return "Icon";
		if (normalized.Contains("/decals/")) return "Decal";
		if (normalized.Contains("/textures/") || normalized.Contains("/terrain/")) return "Terrain";
		if (normalized.Contains("/skyboxes/")) return "Skybox";
		if (normalized.Contains("/ribbons/")) return "Ribbon";
		if (normalized.Contains("/vfx_radial/")) return "vfx_radial";
		if (normalized.Contains("/vfx_vertical/")) return "vfx_vertical";
		if (normalized.Contains("/vfx_spritesheets/") || normalized.Contains("/vfx/")) return "Spritesheet";
		if (normalized.Contains("/audio/music/")) return "Music";
		if (normalized.Contains("/audio/sfx/")) return "SoundEffect";
		return string.Empty;
	}

	public static string ComputeBlake3ForFile(string assetFilePath)
	{
		if (string.IsNullOrWhiteSpace(assetFilePath) || !File.Exists(assetFilePath)) return string.Empty;
		byte[] bytes = File.ReadAllBytes(assetFilePath);
		string extension = Path.GetExtension(assetFilePath).ToLowerInvariant();
		return ContentAddressableStorage.NormalizeBlake3Hash(RealmMetadataHelper.ComputeBlake3(bytes, extension));
	}

	public static async Task<string?> AnalyzeReferenceAssetToPromptAsync(string workflowKind, string referenceAssetPath)
	{
		if (string.IsNullOrWhiteSpace(referenceAssetPath) || !File.Exists(referenceAssetPath)) return null;
		string? imagePath = await PrepareReferenceImageForAnalysisAsync(referenceAssetPath);
		var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
		string itemId = AssetWorkflowService.QueueReferenceAssetAnalysis(
			workflowKind,
			imagePath,
			Path.GetFileName(referenceAssetPath),
			prompt => completion.TrySetResult(prompt));
		if (string.IsNullOrEmpty(itemId)) return null;
		return await completion.Task;
	}

	private static async Task<string?> PrepareReferenceImageForAnalysisAsync(string referenceAssetPath)
	{
		string extension = Path.GetExtension(referenceAssetPath).ToLowerInvariant();
		if (extension is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp")
		{
			return referenceAssetPath;
		}

		if (extension is ".glb" or ".rmesh")
		{
			string outputPngPath = Path.Combine(Path.GetTempPath(), $"realm_ref_analysis_{Guid.NewGuid():N}.png");
			return await GlbThumbnailRenderer.RenderGlbToPngAsync(referenceAssetPath, outputPngPath);
		}

		if (extension == ".rtex")
		{
			string outputPngPath = Path.Combine(Path.GetTempPath(), $"realm_ref_analysis_{Guid.NewGuid():N}.png");
			TextureConversionResult conversionResult = TextureConverter.ConvertTextureFile(referenceAssetPath, outputPngPath);
			return conversionResult.Success && File.Exists(outputPngPath) ? outputPngPath : null;
		}

		return null;
	}

	private static string BuildPrompt(string templateId, string name, string description)
	{
		string combined = string.Join(' ', new[] { templateId, name, description }.Where(part => !string.IsNullOrWhiteSpace(part)));
		combined = BbCodeTagRegex().Replace(combined, " ");
		string sanitized = NonAlphaRegex().Replace(combined, " ");
		IEnumerable<string> terms = sanitized
			.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Where(term => !PromptExcludedTerms.Contains(term));
		return SpacesRegex().Replace(string.Join(' ', terms), " ").Trim();
	}

	private static string BuildPrompt(string templateId, string name, string description, string assetFileName)
	{
		string context = BuildPrompt(templateId, name, description);
		string referenceTerm = BuildReferencePromptTerm(assetFileName, name, description);
		if (context.Length == 0) return referenceTerm;
		if (referenceTerm.Length == 0) return context;
		return $"{context} {referenceTerm}";
	}

	private static string BuildReferencePromptTerm(string assetFileName, string name, string description)
	{
		string assetWords = NonAlphaRegex().Replace(Path.GetFileNameWithoutExtension(assetFileName).Replace('_', ' ').Replace('-', ' '), " ").Trim();
		assetWords = SpacesRegex().Replace(assetWords, " ").Trim();
		string context = BuildPrompt(string.Empty, name, description);
		if (string.IsNullOrWhiteSpace(assetWords)) return context;
		if (string.IsNullOrWhiteSpace(context)) return assetWords;
		return $"{assetWords} {context}";
	}

	private static string ReadStringProperty(object target, string propertyName)
	{
		if (target == null) return string.Empty;
		PropertyInfo? property = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
		return property?.GetValue(target) as string ?? string.Empty;
	}
}
