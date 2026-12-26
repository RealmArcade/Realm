using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Realm.Client.Utils;
using Realm.Shared.Metadata;

namespace Realm.Client.Services;

public enum ScreenShaderSlot
{
	World,
	Hud
}

public readonly record struct ScreenShaderImportResult(bool Success, string FileName, string RelativePath, string Blake3Hash, string ErrorMessage);

public partial class MapScreenShaderImportService
{
	public const string ShaderDirectoryRelativePath = "Assets/shaders";

	[GeneratedRegex(@"^\s*shader_type\s+canvas_item\s*;", RegexOptions.Multiline)]
	private static partial Regex CanvasItemShaderTypeRegex();

	public ScreenShaderImportResult ImportScreenShader(string workspacePath, string sourceFilePath, ScreenShaderSlot slot)
	{
		return ImportShader(workspacePath, sourceFilePath, slot);
	}

	public ScreenShaderImportResult ImportShader(string workspacePath, string sourceFilePath, ScreenShaderSlot? slot)
	{
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
		{
			return new ScreenShaderImportResult(false, string.Empty, string.Empty, string.Empty, "The map folder is not open.");
		}

		if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
		{
			return new ScreenShaderImportResult(false, string.Empty, string.Empty, string.Empty, "The shader file was not found.");
		}

		string extension = Path.GetExtension(sourceFilePath).ToLowerInvariant();
		if (extension is not (".gdshader" or ".shader"))
		{
			return new ScreenShaderImportResult(false, string.Empty, string.Empty, string.Empty, "Choose a Godot shader file (.gdshader or .shader).");
		}

		string shaderCode = File.ReadAllText(sourceFilePath);
		if (slot.HasValue && !CanvasItemShaderTypeRegex().IsMatch(shaderCode))
		{
			return new ScreenShaderImportResult(false, string.Empty, string.Empty, string.Empty, "A screen shader must contain 'shader_type canvas_item;' so it can draw over the game view.");
		}

		string fileName = BuildShaderFileName(sourceFilePath);
		string targetDirectory = Path.Combine(workspacePath, "Assets", "shaders");
		Directory.CreateDirectory(targetDirectory);
		string targetPath = Path.Combine(targetDirectory, fileName);
		string fullSource = Path.GetFullPath(sourceFilePath);
		string fullTarget = Path.GetFullPath(targetPath);
		if (!string.Equals(fullSource, fullTarget, StringComparison.OrdinalIgnoreCase))
		{
			File.Copy(fullSource, fullTarget, true);
		}

		byte[] bytes = File.ReadAllBytes(fullTarget);
		string hash = RealmMetadataHelper.ComputeBlake3(bytes, ".gdshader");
		string relativePath = $"{ShaderDirectoryRelativePath}/{fileName}";
		MapAssetHelper.UpdateManifestAsset(workspacePath, "Shader", fileName, hash);
		GameContext.MetadataService.UpdateMetadata(workspacePath, metadata => ApplyShaderMetadata(metadata, fileName, relativePath, slot));

		return new ScreenShaderImportResult(true, fileName, relativePath, hash, string.Empty);
	}

	private static void ApplyShaderMetadata(MapMetadata metadata, string fileName, string relativePath, ScreenShaderSlot? slot)
	{
		if (slot.HasValue)
		{
			metadata.MapProperties ??= new MapInfoMetadata();
			if (slot == ScreenShaderSlot.Hud)
			{
				metadata.MapProperties.HudShader = relativePath;
			}
			else
			{
				metadata.MapProperties.WorldShader = relativePath;
			}
		}

		string slug = TemplateIDHelper.GenerateSlug(fileName);
		string templateId = TemplateIDHelper.NormalizeTemplateID("gdshader", slug);
		metadata.GdShaders ??= new Dictionary<string, ShaderMetadata>(StringComparer.OrdinalIgnoreCase);
		if (!metadata.GdShaders.ContainsKey(templateId))
		{
			metadata.GdShaders[templateId] = new ShaderMetadata();
		}
	}

	private static string BuildShaderFileName(string sourceFilePath)
	{
		string baseName = Path.GetFileNameWithoutExtension(sourceFilePath).Trim().ToLowerInvariant();
		var builder = new StringBuilder(baseName.Length);
		foreach (char character in baseName)
		{
			if (char.IsLetterOrDigit(character))
			{
				builder.Append(character);
			}
			else if (character is '_' or '-' or ' ')
			{
				builder.Append('_');
			}
		}

		string cleaned = builder.ToString().Trim('_');
		if (cleaned.Length == 0) cleaned = "screen_shader";
		return cleaned + ".gdshader";
	}
}
