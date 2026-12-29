using System.Text.Json.Nodes;
using Assimp;
using Realm.Shared.Metadata;

namespace Realm.Shared.ModelOptimization;

public static class ModelConverter
{
	public static readonly string[] SupportedModelExtensions =
	[
		".glb", ".gltf", ".rmesh", ".fbx", ".obj"
	];

	public static bool IsModelFile(string filePath)
	{
		if (string.IsNullOrWhiteSpace(filePath)) return false;
		string ext = Path.GetExtension(filePath).ToLowerInvariant();
		return Array.Exists(SupportedModelExtensions, e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
	}

	public static OptimizationOptions GetAutomaticOptimizationOptions(string? assetType, bool forceReDecimate)
	{
		int maxRes = 1024;
		if (string.Equals(assetType, "Item", StringComparison.OrdinalIgnoreCase))
		{
			maxRes = 512;
		}

		return new OptimizationOptions
		{
			SimplificationRatio = 0.5f,
			MaxTextureResolution = maxRes,
			ForceReDecimate = forceReDecimate
		};
	}


	private static JsonObject ParseExistingMetadata(string? existingMetaJson)
	{
		if (string.IsNullOrWhiteSpace(existingMetaJson)) return new JsonObject();
		try
		{
			return JsonNode.Parse(existingMetaJson)?.AsObject() ?? new JsonObject();
		}
		catch
		{
			return new JsonObject();
		}
	}

	private static string? DetermineEffectiveAssetType(string? assetType, JsonObject metaObj)
	{
		if (!string.IsNullOrEmpty(assetType))
		{
			if (RealmMetadataHelper.IsValidAssetTypeForExtension(".rmesh", assetType, out string canonicalInput, out _))
			{
				return canonicalInput;
			}

			return assetType;
		}

		string? existingType = metaObj[AssetMetadataKeys.AssetType]?.ToString();
		if (!string.IsNullOrEmpty(existingType))
		{
			if (RealmMetadataHelper.IsValidAssetTypeForExtension(".rmesh", existingType, out string canonicalMeta, out _))
			{
				return canonicalMeta;
			}

			return existingType;
		}

		return null;
	}

	private static OptimizationResult ProcessGlbOptimization(byte[] rawGlbBytes, string? effectiveAssetType, bool force, OptimizationOptions? options)
	{
		bool shouldForce = force || (options.HasValue && options.Value.ForceReDecimate);
		bool isAlreadyOptimized = GlbManifestUtils.HasOptimizationFlag(rawGlbBytes);

		var opt = options ?? GetAutomaticOptimizationOptions(effectiveAssetType, shouldForce);
		opt.ForceReDecimate = shouldForce;
		var optimizer = new GlbOptimizer();

		if (!shouldForce && isAlreadyOptimized && GlbLodGenerator.HasGeneratedLodTiers(rawGlbBytes))
		{
			return new OptimizationResult
			{
				Success = true,
				OutputGlbBytes = rawGlbBytes,
				DecimationSkipped = true
			};
		}

		if (!shouldForce && isAlreadyOptimized)
		{
			var tierResult = optimizer.Optimize(rawGlbBytes, opt);
			if (!tierResult.Success || tierResult.OutputGlbBytes == null)
			{
				tierResult.ErrorMessage ??= "Optimization failed.";
			}

			return tierResult;
		}

		byte[] unoptimized = GlbManifestUtils.StripOptimizationMetadata(rawGlbBytes).UnoptimizedBytes;
		var optResult = optimizer.Optimize(unoptimized, opt);
		if (!optResult.Success || optResult.OutputGlbBytes == null)
		{
			optResult.ErrorMessage ??= "Optimization failed.";
		}

		return optResult;
	}

	private static string DetermineChromaKey(string? chromaKey, JsonObject metaObj, byte[] finalGlbBytes)
	{
		if (string.Equals(chromaKey, "auto", StringComparison.OrdinalIgnoreCase))
		{
			return GlbChromaKeyDetector.AutoDetectChromaKey(finalGlbBytes) ?? "#FF00FF";
		}

		if (string.IsNullOrEmpty(chromaKey))
		{
			string? existingKey = metaObj["chroma_key"]?.ToString() ?? metaObj["chromaKey"]?.ToString();
			if (string.Equals(existingKey, "auto", StringComparison.OrdinalIgnoreCase))
			{
				return GlbChromaKeyDetector.AutoDetectChromaKey(finalGlbBytes) ?? "#FF00FF";
			}

			return existingKey ?? string.Empty;
		}

		return chromaKey;
	}

	private static byte[] ReadInputBytes(string fullInput)
	{
		string ext = Path.GetExtension(fullInput).ToLowerInvariant();
		if (ext is not ".obj" and not ".fbx" and not ".dae")
		{
			return File.ReadAllBytes(fullInput);
		}

		using var importer = new AssimpContext();
		var scene = importer.ImportFile(fullInput, PostProcessSteps.Triangulate | PostProcessSteps.GenerateNormals | PostProcessSteps.MakeLeftHanded | PostProcessSteps.FlipUVs);
		string tempGlb = Path.Combine(Path.GetTempPath(), $"realm_import_{Guid.NewGuid():N}.glb");
		try
		{
			importer.ExportFile(scene, tempGlb, "glb2");
			return File.ReadAllBytes(tempGlb);
		}
		finally
		{
			if (File.Exists(tempGlb))
				try
				{
					File.Delete(tempGlb);
				}
				catch
				{
				}
		}
	}

	public static ModelConversionResult ConvertToRmesh(
		string inputPath,
		string? outputPath = null,
		string? assetType = null,
		bool force = false,
		OptimizationOptions? options = null,
		string? author = null,
		string? chromaKey = null,
		string? existingMetadataJson = null,
		byte[]? sourceProfileImageWebp = null,
		bool stripSourceProfileImage = false)
	{
		string fullInput = Path.GetFullPath(inputPath);
		var result = new ModelConversionResult { InputPath = fullInput };

		if (!File.Exists(fullInput))
		{
			result.Success = false;
			result.ErrorMessage = $"Input model file not found: {inputPath}";
			return result;
		}

		string targetRmesh = !string.IsNullOrEmpty(outputPath)
			? Path.GetFullPath(outputPath)
			: Path.ChangeExtension(fullInput, ".rmesh");
		result.OutputPath = targetRmesh;

		try
		{
			byte[] inputBytes = ReadInputBytes(fullInput);

			result.OriginalSize = inputBytes.Length;

			string fileName = Path.GetFileName(fullInput);
			var convRes = ConvertToRmesh(inputBytes, fullInput, assetType, force, options, author, chromaKey, existingMetadataJson, sourceProfileImageWebp, stripSourceProfileImage);
			if (!convRes.Success || convRes.OutputBytes == null)
			{
				result.Success = false;
				result.ErrorMessage = convRes.ErrorMessage;
				return result;
			}

			string? targetDir = Path.GetDirectoryName(targetRmesh);
			if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);

			File.WriteAllBytes(targetRmesh, convRes.OutputBytes);

			result.Success = true;
			result.OutputBytes = convRes.OutputBytes;
			result.OptimizedSize = convRes.OptimizedSize;
			result.SupportsTeamColor = convRes.SupportsTeamColor;
			result.AssetType = convRes.AssetType;
			result.Author = convRes.Author;
			result.PreferredFileName = convRes.PreferredFileName;
			result.OptimizedGlbBytes = convRes.OptimizedGlbBytes;
			result.LodTriangleCounts = convRes.LodTriangleCounts;
			result.UvIslandCountBefore = convRes.UvIslandCountBefore;
			result.UvIslandCountAfter = convRes.UvIslandCountAfter;
			result.UvChartMergeTolerance = convRes.UvChartMergeTolerance;
			return result;
		}
		catch (Exception ex)
		{
			result.Success = false;
			result.ErrorMessage = ex.Message;
			return result;
		}
	}

	private static (byte[] GlbBytes, string? MetaJson) ParseInputBytes(ReadOnlySpan<byte> inputBytes, string? existingMetadataJson)
	{
		if (!RmeshFile.IsRmeshBytes(inputBytes))
		{
			return (inputBytes.ToArray(), existingMetadataJson);
		}

		var (parsedMeta, parsedGlb, _) = RmeshFile.Parse(inputBytes);
		return (parsedGlb, existingMetadataJson ?? parsedMeta);
	}

	private static ModelConversionResult BuildFinalRmeshResult(
		ModelConversionResult result,
		JsonObject metaObj,
		byte[] finalGlbBytes,
		bool supportsTeamColor,
		string effectiveAssetType,
		byte[]? sourceProfileImageWebp)
	{
		byte[] rmeshBytes = RmeshFile.Build(metaObj.ToJsonString(), finalGlbBytes, compressed: true, sourceProfileImageWebp: sourceProfileImageWebp);
		result.Success = true;
		result.OutputBytes = rmeshBytes;
		result.OptimizedSize = rmeshBytes.Length;
		result.SupportsTeamColor = supportsTeamColor;
		result.AssetType = effectiveAssetType;
		result.Author = metaObj["author"]?.ToString();
		result.PreferredFileName = metaObj[AssetMetadataKeys.PreferredFileName]?.ToString();
		return result;
	}

	private static void UpdateMetadataObject(
		JsonObject metaObj,
		string? inputFileName,
		string effectiveAssetType,
		string? author,
		string? chromaKey,
		byte[] finalGlbBytes,
		bool supportsTeamColor,
		byte[]? sourceProfileImageWebp)
	{
		UpdateCreatedUtc(metaObj);

		metaObj["format"] = "rmesh";
		metaObj[AssetMetadataKeys.AssetType] = effectiveAssetType;
		metaObj["team_color"] = supportsTeamColor;
		metaObj["is_compressed"] = true;

		UpdatePreferredFileName(metaObj, inputFileName);
		UpdateAuthor(metaObj, author);
		UpdateChromaKey(metaObj, chromaKey, finalGlbBytes);
		UpdateSourceProfileImage(metaObj, sourceProfileImageWebp);
	}

	private static void UpdateSourceProfileImage(JsonObject metaObj, byte[]? sourceProfileImageWebp)
	{
		if (sourceProfileImageWebp == null || sourceProfileImageWebp.Length == 0)
		{
			metaObj.Remove("source_profile_image");
			return;
		}

		metaObj["source_profile_image"] = new JsonObject
		{
			["format"] = "webp",
			["quality"] = RmeshFile.SourceProfileImageQuality,
			["length"] = sourceProfileImageWebp.Length,
			["embedded"] = true
		};
	}

	private static void UpdateCreatedUtc(JsonObject metaObj)
	{
		if (metaObj.ContainsKey(AssetMetadataKeys.CreatedUtc) && metaObj[AssetMetadataKeys.CreatedUtc] != null)
		{
			return;
		}

		metaObj[AssetMetadataKeys.CreatedUtc] = DateTime.UtcNow.ToString("O");
	}

	private static void UpdatePreferredFileName(JsonObject metaObj, string? inputFileName)
	{
		if (string.IsNullOrEmpty(inputFileName))
		{
			return;
		}

		string currentPreferred = metaObj[AssetMetadataKeys.PreferredFileName]?.ToString() ?? string.Empty;
		if (!string.IsNullOrEmpty(currentPreferred) && inputFileName.EndsWith(".rmesh", StringComparison.OrdinalIgnoreCase))
		{
			return;
		}

		metaObj[AssetMetadataKeys.PreferredFileName] = Path.GetFileName(inputFileName);
	}

	private static void UpdateAuthor(JsonObject metaObj, string? author)
	{
		if (string.IsNullOrEmpty(author))
		{
			return;
		}

		if (metaObj.ContainsKey("author") && !string.IsNullOrWhiteSpace(metaObj["author"]?.ToString()))
		{
			return;
		}

		metaObj["author"] = author;
	}

	private static void UpdateChromaKey(JsonObject metaObj, string? chromaKey, byte[] finalGlbBytes)
	{
		string finalChromaKey = DetermineChromaKey(chromaKey, metaObj, finalGlbBytes);
		if (string.IsNullOrEmpty(finalChromaKey))
		{
			return;
		}

		metaObj["chroma_key"] = finalChromaKey;
	}

	public static ModelConversionResult ConvertToRmesh(
		ReadOnlySpan<byte> inputBytes,
		string? inputFileName = null,
		string? assetType = null,
		bool force = false,
		OptimizationOptions? options = null,
		string? author = null,
		string? chromaKey = null,
		string? existingMetadataJson = null,
		byte[]? sourceProfileImageWebp = null,
		bool stripSourceProfileImage = false)
	{
		var result = new ModelConversionResult
		{
			OriginalSize = inputBytes.Length
		};

		if (inputBytes.Length == 0)
		{
			result.Success = false;
			result.ErrorMessage = "Empty input bytes.";
			return result;
		}

		try
		{
			var (rawGlbBytes, metaJson) = ParseInputBytes(inputBytes, existingMetadataJson);

			if (options.HasValue && options.Value.CanonicalSizeTargetMeters > 0f
				&& GlbSizeNormalizer.TryNormalizeToTargetSize(rawGlbBytes, options.Value.CanonicalSizeTargetMeters, out byte[] normalizedGlbBytes))
			{
				rawGlbBytes = normalizedGlbBytes;
			}

			JsonObject metaObj = ParseExistingMetadata(metaJson);
			string? effectiveAssetType = DetermineEffectiveAssetType(assetType, metaObj);

			if (string.IsNullOrWhiteSpace(effectiveAssetType))
			{
				result.Success = false;
				result.ErrorMessage = "Asset type must be specified (Character, Building, Prop, Item) or present in model metadata.";
				return result;
			}

			var optRes = ProcessGlbOptimization(rawGlbBytes, effectiveAssetType, force, options);
			if (!optRes.Success || optRes.OutputGlbBytes == null)
			{
				result.Success = false;
				result.ErrorMessage = optRes.ErrorMessage ?? "Optimization failed.";
				return result;
			}

			byte[] finalGlbBytes = optRes.OutputGlbBytes;
			bool supportsTeamColor = GlbTeamColorProbe.DetectSupportsTeamColor(finalGlbBytes);
			byte[]? effectiveSourceProfileImage = ResolveSourceProfileImage(inputBytes, sourceProfileImageWebp, stripSourceProfileImage);

			UpdateMetadataObject(metaObj, inputFileName, effectiveAssetType, author, chromaKey, finalGlbBytes, supportsTeamColor, effectiveSourceProfileImage);

			var finalResult = BuildFinalRmeshResult(result, metaObj, finalGlbBytes, supportsTeamColor, effectiveAssetType, effectiveSourceProfileImage);
			finalResult.OptimizedGlbBytes = finalGlbBytes;
			finalResult.LodTriangleCounts = optRes.LodTriangleCounts;
			finalResult.UvIslandCountBefore = optRes.UvIslandCountBefore;
			finalResult.UvIslandCountAfter = optRes.UvIslandCountAfter;
			finalResult.UvChartMergeTolerance = optRes.UvChartMergeTolerance;
			return finalResult;
		}
		catch (Exception ex)
		{
			result.Success = false;
			result.ErrorMessage = ex.Message;
			return result;
		}
	}

	private static byte[]? ResolveSourceProfileImage(ReadOnlySpan<byte> inputBytes, byte[]? providedSourceImageWebp, bool stripSourceProfileImage)
	{
		if (stripSourceProfileImage) return null;
		if (providedSourceImageWebp is { Length: > 0 }) return providedSourceImageWebp;

		if (RmeshFile.IsRmeshBytes(inputBytes) && RmeshFile.TryGetSourceProfileImageWebp(inputBytes, out byte[] existingImageWebp))
		{
			return existingImageWebp;
		}

		return null;
	}

	public static ModelConversionResult ExtractSourceProfileImageFromRmesh(string inputRmeshPath, string? outputImagePath = null)
	{
		string fullInput = Path.GetFullPath(inputRmeshPath);
		var result = new ModelConversionResult { InputPath = fullInput };

		if (!File.Exists(fullInput))
		{
			result.Success = false;
			result.ErrorMessage = $"Input RMESH file not found: {inputRmeshPath}";
			return result;
		}

		string targetImage = !string.IsNullOrEmpty(outputImagePath)
			? Path.GetFullPath(outputImagePath)
			: Path.Combine(Path.GetDirectoryName(fullInput) ?? string.Empty, $"{Path.GetFileNameWithoutExtension(fullInput)}.source.webp");
		result.OutputPath = targetImage;

		try
		{
			byte[] rmeshBytes = File.ReadAllBytes(fullInput);
			result.OriginalSize = rmeshBytes.Length;

			if (!RmeshFile.TryGetSourceProfileImageWebp(rmeshBytes, out byte[] imageWebpBytes) || imageWebpBytes.Length == 0)
			{
				result.Success = false;
				result.ErrorMessage = "The RMESH file carries no embedded source reference image.";
				return result;
			}

			string? targetDir = Path.GetDirectoryName(targetImage);
			if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
			{
				Directory.CreateDirectory(targetDir);
			}

			File.WriteAllBytes(targetImage, imageWebpBytes);

			result.Success = true;
			result.OutputBytes = imageWebpBytes;
			result.OptimizedSize = imageWebpBytes.Length;
			return result;
		}
		catch (Exception ex)
		{
			result.Success = false;
			result.ErrorMessage = ex.Message;
			return result;
		}
	}

	public static byte[]? ExtractGlbFromRmesh(ReadOnlySpan<byte> rmeshBytes)
	{
		byte[]? glbBytes = RmeshFile.GetGlbBytes(rmeshBytes);
		if (glbBytes == null) return null;

		return GlbLodGenerator.ReduceToBaseTier(glbBytes);
	}

	public static ModelConversionResult ExtractGlbFromRmesh(string inputRmeshPath, string? outputGlbPath = null)
	{
		string fullInput = Path.GetFullPath(inputRmeshPath);
		var result = new ModelConversionResult { InputPath = fullInput };

		if (!File.Exists(fullInput))
		{
			result.Success = false;
			result.ErrorMessage = $"Input RMESH file not found: {inputRmeshPath}";
			return result;
		}

		string targetGlb = !string.IsNullOrEmpty(outputGlbPath)
			? Path.GetFullPath(outputGlbPath)
			: Path.ChangeExtension(fullInput, ".glb");
		result.OutputPath = targetGlb;

		try
		{
			byte[] rmeshBytes = File.ReadAllBytes(fullInput);
			result.OriginalSize = rmeshBytes.Length;

			byte[]? glbBytes = ExtractGlbFromRmesh(rmeshBytes);
			if (glbBytes == null || glbBytes.Length == 0)
			{
				result.Success = false;
				result.ErrorMessage = "Failed to extract GLB payload from RMESH file.";
				return result;
			}

			string? targetDir = Path.GetDirectoryName(targetGlb);
			if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
			{
				Directory.CreateDirectory(targetDir);
			}

			File.WriteAllBytes(targetGlb, glbBytes);

			result.Success = true;
			result.OutputBytes = glbBytes;
			result.OptimizedSize = glbBytes.Length;
			return result;
		}
		catch (Exception ex)
		{
			result.Success = false;
			result.ErrorMessage = ex.Message;
			return result;
		}
	}


	private static ModelConversionResult ProcessGlbToGlb(string fullInput, string target, string? assetType, bool force, OptimizationOptions? options, string? author)
	{
		var result = new ModelConversionResult { InputPath = fullInput, OutputPath = target };
		try
		{
			byte[] inputGlbBytes = File.ReadAllBytes(fullInput);
			result.OriginalSize = inputGlbBytes.Length;

			bool shouldForce = force || (options.HasValue && options.Value.ForceReDecimate);
			bool isAlreadyOptimized = GlbManifestUtils.HasOptimizationFlag(inputGlbBytes);

			byte[] outputGlbBytes;
			if (!shouldForce && isAlreadyOptimized)
			{
				outputGlbBytes = inputGlbBytes;
			}
			else
			{
				byte[] unoptimized = GlbManifestUtils.StripOptimizationMetadata(inputGlbBytes).UnoptimizedBytes;
				var optRes = ProcessGlbOptimization(inputGlbBytes, assetType, force, options);
				outputGlbBytes = optRes.Success && optRes.OutputGlbBytes != null ? optRes.OutputGlbBytes : unoptimized;
				result.LodTriangleCounts = optRes.LodTriangleCounts;
				result.UvIslandCountBefore = optRes.UvIslandCountBefore;
				result.UvIslandCountAfter = optRes.UvIslandCountAfter;
				result.UvChartMergeTolerance = optRes.UvChartMergeTolerance;
			}

			string? targetDir = Path.GetDirectoryName(target);
			if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);

			File.WriteAllBytes(target, outputGlbBytes);
			RealmMetadataHelper.SyncBlake3Metadata(target);

			result.Success = true;
			result.OutputBytes = outputGlbBytes;
			result.OptimizedSize = outputGlbBytes.Length;
			result.SupportsTeamColor = GlbTeamColorProbe.DetectSupportsTeamColor(outputGlbBytes);
			result.AssetType = assetType;
			result.Author = author;
			return result;
		}
		catch (Exception ex)
		{
			result.Success = false;
			result.ErrorMessage = ex.Message;
			return result;
		}
	}

	public static ModelConversionResult ConvertModelFile(
		string inputPath,
		string? outputPath = null,
		string? assetType = null,
		bool force = false,
		OptimizationOptions? options = null,
		string? author = null,
		string? chromaKey = null)
	{
		string fullInput = Path.GetFullPath(inputPath);
		string ext = Path.GetExtension(fullInput).ToLowerInvariant();
		string defaultExt = ext == ".rmesh" ? ".glb" : ".rmesh";

		string target = !string.IsNullOrEmpty(outputPath)
			? Path.GetFullPath(outputPath)
			: Path.ChangeExtension(fullInput, defaultExt);

		if (ext == ".rmesh" && Path.GetExtension(target).Equals(".glb", StringComparison.OrdinalIgnoreCase))
		{
			return ExtractGlbFromRmesh(fullInput, target);
		}

		if (ext == ".glb" && Path.GetExtension(target).Equals(".glb", StringComparison.OrdinalIgnoreCase))
		{
			return ProcessGlbToGlb(fullInput, target, assetType, force, options, author);
		}

		return ConvertToRmesh(fullInput, target, assetType, force, options, author, chromaKey);
	}

	public static int ConvertModelDirectory(
		string inputDir,
		string? outputDir = null,
		string? assetType = null,
		bool recursive = false,
		bool force = false)
	{
		string fullInputDir = Path.GetFullPath(inputDir);
		string? fullOutputDir = !string.IsNullOrEmpty(outputDir) ? Path.GetFullPath(outputDir) : null;

		var searchOpt = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
		string[] files = Directory.GetFiles(fullInputDir, "*.*", searchOpt);
		int successCount = 0;
		int failCount = 0;

		foreach (var file in files)
		{
			if (!IsModelFile(file)) continue;

			string fileExt = Path.GetExtension(file).ToLowerInvariant();
			string defaultExt = fileExt == ".rmesh" ? ".glb" : ".rmesh";

			string target;
			if (string.IsNullOrEmpty(fullOutputDir))
			{
				target = Path.ChangeExtension(file, defaultExt);
			}
			else
			{
				string rel = Path.GetRelativePath(fullInputDir, file);
				target = Path.Combine(fullOutputDir, Path.ChangeExtension(rel, defaultExt));
			}

			var res = ConvertModelFile(file, target, assetType, force);
			if (res.Success)
			{
				Console.WriteLine($"Converted: {file} -> {target}");
				successCount++;
			}
			else
			{
				Console.Error.WriteLine($"Failed to convert {file}: {res.ErrorMessage}");
				failCount++;
			}
		}

		Console.WriteLine($"Finished model conversion. {successCount} succeeded, {failCount} failed.");
		return failCount > 0 ? 1 : 0;
	}
}