using System.Text.Json;

namespace Realm.Shared.Generation.Workflows;

public enum AssetWorkflowOutputKind
{
	Reference3D,
	Image,
	Audio,
	Animation
}

public record AssetWorkflowDescriptor(
	string Kind,
	AssetWorkflowOutputKind OutputKind,
	string OutputStage,
	string FinalizeStage,
	string ManifestCategory,
	string WorkspaceSubFolder,
	string OutputExtension,
	string FinalizedExtension,
	int ImageWidth,
	int ImageHeight,
	bool RemoveBackground,
	int AudioDurationSeconds,
	bool SupportsVfxOrientation,
	bool SupportsStyleOptions,
	bool SupportsGenderOptions,
	bool SupportsTeamColorMask,
	bool SupportsFinalizeOptions)
{
	public bool IsImageWorkflow => OutputKind == AssetWorkflowOutputKind.Image;
	public bool IsAudioWorkflow => OutputKind == AssetWorkflowOutputKind.Audio;
	public bool IsAnimationWorkflow => OutputKind == AssetWorkflowOutputKind.Animation;
}

public static class AssetWorkflowKinds
{
	public const string Reference3D = "reference_3d";
	public const string Decals = "decals";
	public const string Tilesheets = "tilesheets";
	public const string Icons = "icons";
	public const string SoundEffects = "sound_effects";
	public const string Music = "music";
	public const string VoiceLines = "voice_lines";
	public const string VoiceSet = "voice_set";
	public const string SpellSpritesheets = "spell_spritesheets";
	public const string Skyboxes = "skyboxes";
	public const string Ribbons = "ribbons";
	public const string Vfx = "vfx";
	public const string Animation = "animation";
}

public static class AssetWorkflowDefinitions
{
	public const string RadialVariant = "Radial";
	public const string VerticalVariant = "Vertical";

	private static readonly AssetWorkflowDescriptor Reference3DDescriptor = new(
		AssetWorkflowKinds.Reference3D,
		AssetWorkflowOutputKind.Reference3D,
		AssetWorkflowService.TexturedMeshStage,
		AssetWorkflowService.FinalizeStage,
		"Prop",
		"models/props",
		".rmesh",
		".rmesh",
		1024,
		1024,
		false,
		0,
		false,
		true,
		true,
		true,
		true);

	private static readonly AssetWorkflowDescriptor DecalsDescriptor = new(
		AssetWorkflowKinds.Decals,
		AssetWorkflowOutputKind.Image,
		"decal_image",
		AssetWorkflowService.FinalizeStage,
		"Decal",
		"decals",
		".rtex",
		".rtex",
		256,
		256,
		true,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor TilesheetsDescriptor = new(
		AssetWorkflowKinds.Tilesheets,
		AssetWorkflowOutputKind.Image,
		AssetWorkflowService.SeamlessStage,
		AssetWorkflowService.FinalizeStage,
		"Terrain",
		"textures",
		".rtex",
		".rtex",
		512,
		512,
		false,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor IconsDescriptor = new(
		AssetWorkflowKinds.Icons,
		AssetWorkflowOutputKind.Image,
		"icon_image",
		AssetWorkflowService.FinalizeStage,
		"Icon",
		"icons",
		".rtex",
		".rtex",
		512,
		512,
		true,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor SoundEffectsDescriptor = new(
		AssetWorkflowKinds.SoundEffects,
		AssetWorkflowOutputKind.Audio,
		"sound_effect_audio",
		AssetWorkflowService.FinalizeStage,
		"SoundEffect",
		"audio/sfx",
		".raud",
		".raud",
		0,
		0,
		false,
		3,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor MusicDescriptor = new(
		AssetWorkflowKinds.Music,
		AssetWorkflowOutputKind.Audio,
		"music_audio",
		AssetWorkflowService.FinalizeStage,
		"Music",
		"audio/music",
		".raud",
		".raud",
		0,
		0,
		false,
		60,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor VoiceLinesDescriptor = new(
		AssetWorkflowKinds.VoiceLines,
		AssetWorkflowOutputKind.Audio,
		"voice_line_audio",
		AssetWorkflowService.FinalizeStage,
		"SoundEffect",
		"audio/sfx",
		".raud",
		".raud",
		0,
		0,
		false,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor VoiceSetDescriptor = new(
		AssetWorkflowKinds.VoiceSet,
		AssetWorkflowOutputKind.Audio,
		"voice_set_audio",
		AssetWorkflowService.FinalizeStage,
		"SoundEffect",
		"audio/sfx",
		".raud",
		".raud",
		0,
		0,
		false,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor SpellSpritesheetsDescriptor = new(
		AssetWorkflowKinds.SpellSpritesheets,
		AssetWorkflowOutputKind.Image,
		"spritesheet_image",
		AssetWorkflowService.FinalizeStage,
		"Spritesheet",
		"vfx_spritesheets",
		".rtex",
		".rtex",
		2048,
		2048,
		false,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor SkyboxesDescriptor = new(
		AssetWorkflowKinds.Skyboxes,
		AssetWorkflowOutputKind.Image,
		"skybox_image",
		AssetWorkflowService.FinalizeStage,
		"Skybox",
		"skyboxes",
		".rtex",
		".rtex",
		2048,
		1024,
		false,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor RibbonsDescriptor = new(
		AssetWorkflowKinds.Ribbons,
		AssetWorkflowOutputKind.Image,
		"ribbon_image",
		AssetWorkflowService.FinalizeStage,
		"Ribbon",
		"ribbons",
		".rtex",
		".rtex",
		512,
		512,
		true,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor VfxDescriptor = new(
		AssetWorkflowKinds.Vfx,
		AssetWorkflowOutputKind.Image,
		"vfx_image",
		AssetWorkflowService.FinalizeStage,
		"vfx_radial",
		"vfx_radial",
		".rtex",
		".rtex",
		512,
		512,
		false,
		0,
		true,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor AnimationDescriptor = new(
		AssetWorkflowKinds.Animation,
		AssetWorkflowOutputKind.Animation,
		AssetWorkflowService.AnimationMotionStage,
		AssetWorkflowService.FinalizeStage,
		"Animation",
		"animations",
		".glb",
		".ranim",
		0,
		0,
		false,
		0,
		false,
		false,
		false,
		false,
		false);

	private static readonly AssetWorkflowDescriptor[] AllDescriptors =
	[
		Reference3DDescriptor,
		AnimationDescriptor,
		DecalsDescriptor,
		TilesheetsDescriptor,
		IconsDescriptor,
		SoundEffectsDescriptor,
		MusicDescriptor,
		VoiceLinesDescriptor,
		VoiceSetDescriptor,
		SpellSpritesheetsDescriptor,
		SkyboxesDescriptor,
		RibbonsDescriptor,
		VfxDescriptor
	];

	private static readonly Dictionary<string, AssetWorkflowDescriptor> DescriptorByKind = AllDescriptors
		.ToDictionary(descriptor => descriptor.Kind, StringComparer.Ordinal);

	public static IReadOnlyList<AssetWorkflowDescriptor> All => AllDescriptors;

	public static bool TryGet(string workflowKind, out AssetWorkflowDescriptor descriptor)
	{
		return DescriptorByKind.TryGetValue(workflowKind ?? string.Empty, out descriptor!);
	}

	public static AssetWorkflowDescriptor Get(string workflowKind)
	{
		if (!DescriptorByKind.TryGetValue(workflowKind ?? string.Empty, out AssetWorkflowDescriptor? descriptor))
		{
			throw new ArgumentException($"Unknown asset workflow kind '{workflowKind}'.", nameof(workflowKind));
		}

		return descriptor;
	}

	public static string ResolveManifestCategory(AssetWorkflowDescriptor descriptor, string variant)
	{
		if (!descriptor.SupportsVfxOrientation) return descriptor.ManifestCategory;
		return IsVerticalVariant(variant) ? "vfx_vertical" : "vfx_radial";
	}

	public static string ResolveWorkspaceSubFolder(AssetWorkflowDescriptor descriptor, string variant)
	{
		if (!descriptor.SupportsVfxOrientation) return descriptor.WorkspaceSubFolder;
		return IsVerticalVariant(variant) ? "vfx_vertical" : "vfx_radial";
	}

	public static bool IsVerticalVariant(string variant)
	{
		return string.Equals(variant, VerticalVariant, StringComparison.OrdinalIgnoreCase);
	}

	public static string NormalizeVariant(AssetWorkflowDescriptor descriptor, string? variant)
	{
		if (!descriptor.SupportsVfxOrientation) return string.Empty;
		return IsVerticalVariant(variant ?? string.Empty) ? VerticalVariant : RadialVariant;
	}
}

public static class AssetWorkflowPromptBuilder
{
	private const string EnhanceInstruction = "You rewrite prompts for a game asset generator. Rewrite the description below into one vivid, detailed prompt. Keep all hard requirements and do not add unrelated subjects. Return only the rewritten prompt with no extra words.";

	public static string BuildEnhancementRequest(string workflowKind, string subject, string variant)
	{
		string description = string.IsNullOrWhiteSpace(subject) ? "fantasy game asset" : subject.Trim();
		switch (workflowKind)
		{
			case AssetWorkflowKinds.Decals:
				return $"Generate a detailed flux prompt for creating a top-down game decal asset. Description: '{description}'. It should be centered against a solid uniform background. Output in JSON format with only this field: fluxPrompt";
			case AssetWorkflowKinds.Tilesheets:
				return $"Generate a flux prompt for creating a top-down, stylized, hand-painted ground texture. Description: '{description}'.\n1. Focus ONLY on the flat broad ground surface, DO NOT include details for individual objects or debris.\n2. DO NOT use words like 'realistic', '8k', 'sharp details', 'intricate', or 'high resolution', 'tileable', or 'seamless'.\n3. The entire frame should have a uniform, organic distribution.\nOutput in JSON format with only this field: fluxPrompt";
			case AssetWorkflowKinds.Icons:
				return $"Generate a simple flux prompt containing one primary subject for creating a 2d game icon for a game asset. Remove any words or phrases related to: background, border, icon, UI, UX, resolution, 2D, typography, font rasterization, name, title. Description: {description}. Output in JSON format with only this field: fluxPrompt";
			case AssetWorkflowKinds.SpellSpritesheets:
				return $"Generate a detailed flux prompt for creating a game animation spritesheet. Description: '{description}'. The spritesheet should be a 4x4 grid of 16 sequential animation frames showing the effect evolving over time, against a solid uniform background. Output in JSON format with only this field: fluxPrompt";
			case AssetWorkflowKinds.Skyboxes:
				return $"Generate a highly detailed image generation prompt for an equirectangular 360-degree panoramic skybox background for a game based on this theme: '{description}'.\nCRITICAL COMPOSITION RULES:\n1. The image must be a wide-open, expansive sky filled with atmospheric lighting, clouds, and theme-appropriate celestial elements.\n2. DO NOT mention any terrain, mountains, trees, structures, ground, or floor elements.\n3. The very bottom edge must be described as a featureless, empty, clean gradient of soft haze or atmospheric mist that fades into a solid color.\nOutput in valid JSON format with only this field: fluxPrompt";
			case AssetWorkflowKinds.Ribbons:
				return $"Generate a flux prompt for creating a 2D particle ribbon trail texture. Description: '{description}'.\n1. The particle effect must be oriented strictly horizontally across the canvas, flowing from left to right along the center horizontal line.\n2. The ribbon effect must occupy the horizontal center of the frame, with the top and bottom borders cleanly fading into pure black or empty transparent background.\n3. The texture should have a continuous, organic, horizontal flowing stream or trail.\n4. DO NOT include any other objects besides the ribbon trail.\n5. Solid pitch black background (#000000), with soft feathered top and bottom edges.\nOutput in JSON format with only this field: fluxPrompt";
			case AssetWorkflowKinds.Vfx:
				if (AssetWorkflowDefinitions.IsVerticalVariant(variant))
				{
					return $"Generate a detailed flux prompt for creating a vertical vfx fin. Effect: {description}.\n1. Strictly vertical orientation, flowing and rising upward along the vertical center line.\n2. Centered in frame. Left, right, and top edges must be pure empty pitch black (#000000).\nOutput in JSON format with only this field: fluxPrompt";
				}
				return $"Generate a detailed flux prompt for creating a top-down radial mask for game VFX. Effect: {description}.\n1. Strictly top-down, circular, radially symmetrical, centered with soft edge falloff so no pixels touch the image border.\n2. Must sit strictly on a solid pitch-black background (#000000).\nOutput in JSON format with only this field: fluxPrompt";
			case AssetWorkflowKinds.SoundEffects:
				return $"Output ONLY the raw prompt. Generate a single short, vivid, AI generation prompt for a high-quality video game sound effect described by: {description}";
			case AssetWorkflowKinds.Music:
				return $"Generate a detailed music generation AI prompt for a video game music track with this description: {description}. Output ONLY the prompt.";
			case AssetWorkflowKinds.VoiceLines:
			case AssetWorkflowKinds.VoiceSet:
				return BuildVoiceLinesRequest(description);
			case AssetWorkflowKinds.Animation:
				return $"Rewrite the requested creature or character motion as one vivid description of a short skeletal animation for a 3D game model. Requested motion: '{description}'. Describe which body parts move, in which direction, with what timing and repetitions, and state that the motion ends in the starting pose. Return only the rewritten motion description with no extra words.";
			default:
				return $"{EnhanceInstruction}\n\nPrompt: {description}";
		}
	}

	public static string BuildFinalPrompt(string workflowKind, string subject, string enhancedPrompt, string variant)
	{
		string description = string.IsNullOrWhiteSpace(subject) ? "fantasy game asset" : subject.Trim();
		string prompt = string.IsNullOrWhiteSpace(enhancedPrompt) ? description : enhancedPrompt.Trim();
		switch (workflowKind)
		{
			case AssetWorkflowKinds.Decals:
				return "top-down flat decal, centered fantasy RTS game icon asset, solid uniform background, high contrast, " + prompt;
			case AssetWorkflowKinds.Tilesheets:
				return "top-down view texture, stylized hand-painted fantasy RTS game texture, uniform texture distribution, clean broad shapes, low detail, smooth gradients, no micro-textures, minimal noise, solid colors, RTS environment asset, " + prompt;
			case AssetWorkflowKinds.Icons:
				return "2d gritty grimdark gothic mythic eldritch medieval fantasy RTS game, centered composition filling frame against transparent white background, clean, vibrant, limited color palette, high contrast bold saturated color, simple, distinct silhouette, hand-painted, stylized, large chunky shapes, exaggerated proportions. " + prompt;
			case AssetWorkflowKinds.SpellSpritesheets:
				return "spritesheet grid of 16 sequential animation frames in 4x4 grid, fantasy RTS spell animation, solid uniform background, " + prompt;
			case AssetWorkflowKinds.Skyboxes:
				return "360 degree equirectangular panorama skybox background, seamless horizontal wrap, perfect spherical projection mapping, no visible poles, high dynamic range, cinematic lighting, ultra-detailed atmosphere, " + prompt;
			case AssetWorkflowKinds.Ribbons:
				return "horizontal particle effect ribbon trail texture, game vfx sprite, horizontal flowing stream, continuous left to right flow, centered horizontally, soft fading top and bottom edges, pitch black background, glowing vfx texture for billboard quad renderer, " + prompt;
			case AssetWorkflowKinds.Vfx:
				return (AssetWorkflowDefinitions.IsVerticalVariant(variant)
					? "vertical game vfx texture, upward rising directional stream, centered vertically, bottom-anchored origin tapering upward, top edge dissolved into empty space, isolated on solid pitch black background #000000, empty left and right borders, high contrast glowing emissive asset for 3d quad mesh, "
					: "top-down radial effect texture, game vfx sprite, centered circular composition, radial symmetry, soft fading outer perimeter, solid pitch black background #000000, high contrast vfx texture for planar disc mesh, ") + prompt;
			case AssetWorkflowKinds.SoundEffects:
				return string.IsNullOrWhiteSpace(enhancedPrompt) ? $"Video Game Sound Effect, {description}" : $"Video Game Sound Effect, {description} - {prompt}";
			case AssetWorkflowKinds.Music:
				return prompt;
			default:
				return prompt;
		}
	}

	public static string ParseEnhancedPrompt(string workflowKind, string response, string fallback)
	{
		if (string.IsNullOrWhiteSpace(response)) return fallback;
		if (workflowKind is not (AssetWorkflowKinds.SoundEffects or AssetWorkflowKinds.Music or AssetWorkflowKinds.VoiceLines or AssetWorkflowKinds.VoiceSet or AssetWorkflowKinds.Animation))
		{
			string? jsonPrompt = ParseFluxPromptResponse(response);
			if (!string.IsNullOrWhiteSpace(jsonPrompt)) return jsonPrompt.Trim();
		}

		string cleaned = response.Trim().Trim('"', '\'', '`');
		int firstLineEnd = cleaned.IndexOfAny(['\r', '\n']);
		if (firstLineEnd > 0) cleaned = cleaned[..firstLineEnd].Trim();
		return cleaned.Length > 0 ? cleaned : fallback;
	}

	public static string BuildReferenceAnalysisRequest(string workflowKind, string fileName, bool hasImage)
	{
		string assetDescription = workflowKind switch
		{
			AssetWorkflowKinds.Reference3D => "a 3D game asset reference image",
			AssetWorkflowKinds.Decals => "a top-down ground decal",
			AssetWorkflowKinds.Tilesheets => "a seamless ground terrain texture",
			AssetWorkflowKinds.Icons => "a game command icon",
			AssetWorkflowKinds.SoundEffects => "a game sound effect",
			AssetWorkflowKinds.Music => "a game music track",
			AssetWorkflowKinds.VoiceLines => "a game character voice line",
			AssetWorkflowKinds.VoiceSet => "a game character voice set",
			AssetWorkflowKinds.SpellSpritesheets => "a spell animation spritesheet",
			AssetWorkflowKinds.Skyboxes => "a panoramic skybox background",
			AssetWorkflowKinds.Ribbons => "a horizontal particle ribbon trail texture",
			AssetWorkflowKinds.Vfx => "a game visual effect texture",
			AssetWorkflowKinds.Animation => "a skeletal animation motion",
			_ => "a game asset"
		};

		if (!hasImage)
		{
			return $"Infer a concise generation prompt for {assetDescription} from this reference file name: '{fileName}'. Describe the likely subject, style, colors and mood in one detailed prompt. Return only the prompt with no extra words.";
		}

		return $"Analyze this reference asset image. It is a reference for {assetDescription}. Describe its subject, shape, materials, colors, composition and visual style in enough detail to recreate a similar asset with an AI generator. Return only one concise generation prompt with no extra words or markdown.";
	}

	public static string BuildVoiceLinesRequest(string description)
	{
		return $@"For a fantasy RTS character described as: {description}.
Design a fitting voice and write 3 short spoken voice lines for this character that fit the description.
Output ONLY a valid JSON object with no markdown or extra text using this exact schema:
{{
  ""voice_description"": ""A short concise voice design instruction for a text-to-speech engine"",
  ""lines"": [""line 1"", ""line 2"", ""line 3""]
}}";
	}

	public static VoiceLinePromptResult? ParseVoiceLinesResponse(string response, string fallbackDescription)
	{
		if (string.IsNullOrWhiteSpace(response)) return null;
		int start = response.IndexOf('{');
		int end = response.LastIndexOf('}');
		if (start < 0 || end <= start) return null;
		try
		{
			using JsonDocument document = JsonDocument.Parse(response.Substring(start, end - start + 1));
			JsonElement root = document.RootElement;
			string voiceDescription = root.TryGetProperty("voice_description", out JsonElement voiceElement)
				? voiceElement.GetString() ?? string.Empty
				: string.Empty;
			if (string.IsNullOrWhiteSpace(voiceDescription)) voiceDescription = $"A fitting voice for {fallbackDescription}.";
			var lines = new List<string>();
			if (root.TryGetProperty("lines", out JsonElement linesElement) && linesElement.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement lineElement in linesElement.EnumerateArray())
				{
					string? line = lineElement.GetString();
					if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.Trim());
				}
			}
			if (lines.Count == 0) lines.Add(fallbackDescription);
			return new VoiceLinePromptResult(voiceDescription, lines);
		}
		catch
		{
			return null;
		}
	}

	private static string? ParseFluxPromptResponse(string response)
	{
		int start = response.IndexOf('{');
		int end = response.LastIndexOf('}');
		if (start < 0 || end <= start) return null;
		try
		{
			using JsonDocument document = JsonDocument.Parse(response.Substring(start, end - start + 1));
			if (document.RootElement.TryGetProperty("fluxPrompt", out JsonElement property)) return property.GetString();
		}
		catch
		{
		}
		return null;
	}
}

public record VoiceLinePromptResult(string VoiceDescription, IReadOnlyList<string> Lines);
