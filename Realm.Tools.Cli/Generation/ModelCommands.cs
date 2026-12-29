using Realm.Shared.Generation;

namespace Realm.Tools.Cli;

public static class TextGenerateCommand
{
	public static int Execute(TextGenerateOptions options)
	{
		var result = GemmaModel.Generate(new TextModelRequest(options.Prompt, options.ImagePath, options.Think));
		if (!result.Success)
		{
			Console.Error.WriteLine($"Error: {result.Error}");
			return 1;
		}

		if (!string.IsNullOrWhiteSpace(options.OutputPath))
		{
			string? directory = Path.GetDirectoryName(Path.GetFullPath(options.OutputPath));
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			File.WriteAllText(options.OutputPath, result.Text);
			Console.WriteLine($"Saved response to {options.OutputPath}");
			return 0;
		}

		Console.WriteLine(result.Text);
		return 0;
	}
}

public static class ImageGenerateCommand
{
	public static int Execute(ImageGenerateOptions options)
	{
		var request = new ImageGenerationRequest(
			options.Prompt,
			options.Output,
			options.NegativePrompt,
			options.InitImagePath,
			options.ReferenceImagePath,
			options.Width,
			options.Height,
			options.Steps,
			options.CfgScale,
			options.Seed,
			options.Strength,
			options.Backend);
		var result = Flux2KleinImageModel.Generate(request);
		if (!result.Success)
		{
			Console.Error.WriteLine($"Error: {result.Error}");
			return 1;
		}

		Console.WriteLine($"Saved image to {result.OutputPath}");
		return 0;
	}
}

public static class AudioGenerateCommand
{
	public static int Execute(AudioGenerateOptions options)
	{
		if (!Enum.TryParse<AudioModelKind>(options.Kind, ignoreCase: true, out var kind))
		{
			Console.Error.WriteLine($"Error: invalid kind '{options.Kind}'. Use 'sfx' or 'music'.");
			return 1;
		}

		var request = new AudioGenerationRequest(
			kind,
			options.Prompt,
			options.Output,
			options.DurationSeconds,
			options.Steps,
			options.GuidanceScale,
			options.Seed,
			options.NegativePrompt,
			options.Backend);
		var result = StableAudio3Model.Generate(request);
		if (!result.Success)
		{
			Console.Error.WriteLine($"Error: {result.Error}");
			return 1;
		}

		Console.WriteLine($"Saved audio to {result.OutputPath}");
		return 0;
	}
}

public static class BackgroundRemoveCommand
{
	public static int Execute(BackgroundRemoveOptions options)
	{
		var result = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(options.Input, options.Output, options.MaskOutput));
		if (!result.Success)
		{
			Console.Error.WriteLine($"Error: {result.Error}");
			return 1;
		}

		Console.WriteLine($"Saved cutout to {result.OutputPath}");
		return 0;
	}
}

public static class MeshGenerateCommand
{
	public static int Execute(MeshGenerateOptions options)
	{
		string rawMeshPath = Path.ChangeExtension(options.Output, ".raw.glb");
		try
		{
			var generateRequest = new MeshGenerationRequest(options.Input, rawMeshPath, options.Seed, options.Steps, options.GuidanceScale, options.OctreeResolution);
			var generateResult = Hunyuan3DMeshModel.GenerateMesh(generateRequest);
			if (!generateResult.Success)
			{
				Console.Error.WriteLine($"Error: {generateResult.Error}");
				return 1;
			}

			var postprocessRequest = new MeshPostprocessRequest(rawMeshPath, options.Output, options.TargetFaceCount);
			var postprocessResult = Hunyuan3DMeshModel.PostprocessMesh(postprocessRequest);
			if (!postprocessResult.Success)
			{
				Console.Error.WriteLine($"Error: {postprocessResult.Error}");
				return 1;
			}

			Console.WriteLine($"Saved mesh to {postprocessResult.OutputPath}");
			return 0;
		}
		finally
		{
			if (File.Exists(rawMeshPath)) File.Delete(rawMeshPath);
		}
	}
}

public static class ImageDelightCommand
{
	public static int Execute(ImageDelightOptions options)
	{
		GenerationResult result = QwenImageDelightModel.Relight(new ImageDelightRequest(options.Input, options.Output, options.Seed, options.Steps));
		if (!result.Success)
		{
			Console.Error.WriteLine($"Error: {result.Error}");
			return 1;
		}

		Console.WriteLine($"Saved delight image to {result.OutputPath}");
		return 0;
	}
}

public static class TextureMeshCommand
{
	public static int Execute(TextureMeshOptions options)
	{
		var request = new MeshTexturingRequest(options.Mesh, options.Input, options.Output, options.Seed, options.Steps, options.Resolution, options.TextureSize, options.RelightImage, options.PbrResolution);
		var result = UltraTexTextureModel.PaintTexture(request);
		if (!result.Success)
		{
			Console.Error.WriteLine($"Error: {result.Error}");
			return 1;
		}

		Console.WriteLine($"Saved textured mesh to {result.OutputPath}");
		return 0;
	}
}

public static class VoiceGenerateCommand
{
	public static int Execute(VoiceGenerateOptions options)
	{
		if (!Enum.TryParse<VoiceModelKind>(options.Kind, ignoreCase: true, out var kind))
		{
			Console.Error.WriteLine($"Error: invalid kind '{options.Kind}'. Use 'voicedesign' or 'base'.");
			return 1;
		}

		var request = new VoiceGenerationRequest(
			kind,
			options.Text,
			options.Output,
			options.Instruction,
			options.VoiceReferencePath,
			options.ReferenceText,
			options.Language,
			options.Seed,
			options.Backend);
		var result = Qwen3TtsModel.GenerateSpeech(request);
		if (!result.Success)
		{
			Console.Error.WriteLine($"Error: {result.Error}");
			return 1;
		}

		Console.WriteLine($"Saved speech to {result.OutputPath}");
		return 0;
	}
}
