namespace Realm.Shared.Generation.Workflows;

public enum ReferenceAssetKind
{
	Prop,
	Character,
	Building,
	Weapon,
	Projectile
}

public static class ReferenceAssetRules
{
	public const int MeshResolution = 1024;

	public static int GetTargetFaceCount(ReferenceAssetKind assetKind)
	{
		int vertexCount = assetKind switch
		{
			ReferenceAssetKind.Character => 30000,
			ReferenceAssetKind.Building => 20000,
			ReferenceAssetKind.Projectile => 300,
			ReferenceAssetKind.Weapon => 600,
			_ => 5000
		};
		return vertexCount * 2;
	}
}

public record PromptOption(string Value, string Fragment);

public record PromptOptionGroup(string Key, string DisplayNameKey, IReadOnlyList<PromptOption> Options);

public static class ReferencePromptBuilder
{
	//NOTE: Need to be supported by both LLM model (gemma) and image generation model (Flux 2)
	public static readonly string[] SupportedLanguages = new[]
	{
		"English",
		"Japanese",
		"Chinese",
		"German",
		"French",
		"Spanish",
		"Russian"
	};

	public const string TaggingInstruction = "List 8 to 15 short, lowercase search tags for this game asset image. Include the object type, materials, colors and style. Return only the tags separated by commas. Do not write a sentence.";

	public const string TextTaggingInstruction = "List 8 to 15 short, lowercase search tags for this game asset. Use the asset name and asset type to infer the object, materials, colors, style and function. Return only the tags separated by commas. Do not write a sentence.";

	public static string BuildTextTaggingRequest(string assetName, string assetType)
	{
		return $"{TextTaggingInstruction}\n\nAsset name: {assetName}\nAsset type: {assetType}";
	}

	public const string PhotorealReferencePrompt = "Photorealistic live-action photo of the same subject as the reference image, exact same pose, silhouette, proportions, framing, colors, markings, outfit design and accessories. Realistic surface detail and physically based materials: visible skin pores and natural hair strands, woven cloth fibers, worn leather grain, aged steel with realistic metallic reflections, glossy gemstones, detailed wood grain and stone. Soft neutral studio lighting with natural specular highlights and shadows, full subject centered on a plain white background, sharp focus, 85mm photo, high detail, unreal engine 5 metaHuman render quality.";

	public const string PhotorealReferenceNegativePrompt = "cartoon, illustration, anime, comic, drawing, painting, cel shading, flat colors, line art, outline, stylized, deformed, different pose, different outfit, extra limbs, multiple characters, multiple objects, text, watermark, logo, blurry, low quality";

	public const string CharacterReferenceRepairPrompt = """
		Edit this character reference image to fix the pose for image-to-3D reconstruction. Keep the same character identity, face, hair, body shape, outfit, colors, materials, markings and art style. Stand upright, face directly forward toward the camera, and extend both arms straight out to the sides horizontally and parallel to the ground. Show open hands with empty palms, and remove any object the character holds. Make the whole body visible from head to feet, centered in the frame.

		Use a plain pure white background, even flat lighting with no cast shadows, no ground plane, no extra objects and no text.
		""";

	private const string EnhanceInstruction = "You rewrite subject descriptions for a game asset image generator. Rewrite the description below into one vivid, detailed description of the subject only. Keep any requirement already present in the description. Do not add background, scenery, borders, framing, lighting, pose, camera, rendering instructions or additional objects that were not in the description. Return only the rewritten description with no extra words.";

	private const string QualitySuffix = "Plain pure white background, no ground plane, no cast shadow, no border, no text, no watermark, no additional objects, soft even studio lighting, crisp focus, game asset reference image.";
	private const string ModelRenderPrefix = "Front-facing orthographic render of a 3d RTS model game asset with centered composition filling frame against transparent background with even ambient diffuse lighting rendering albedo without shadows or highlights, using vibrant bold limited palette high-contrast colors, exaggerated proportions, clean lines, stylized, simplified textures, matte surface.";
	public const string DefaultTeamColorHex = "#FF00FF";

	private const string SciFiStylePrefix = "Sci-Fi style:";
	private const string MedievalFantasyStylePrefix = "Medieval_Fantasy style:";
	private const string AnimeStylePrefix = "Anime style:";
	private const string GothicStylePrefix = "Gothic style:";

	public static IReadOnlyList<PromptOptionGroup> Groups { get; } =
	[
		new PromptOptionGroup("style", "Style", [
			new PromptOption("None", string.Empty),
			new PromptOption("Sci-Fi", SciFiStylePrefix + " futuristic science fiction design with advanced technology and sleek metallic surfaces."),
			new PromptOption("Medieval_Fantasy", MedievalFantasyStylePrefix + " classic medieval high fantasy design with hand-crafted materials and heraldic details."),
			new PromptOption("Anime", AnimeStylePrefix + " cel-shaded anime illustration with clean linework, expressive shapes and vibrant colors."),
			new PromptOption("Gothic", GothicStylePrefix + " dark gothic design with ornate pointed stonework and dramatic mood.")
		]),
		new PromptOptionGroup("gender", "Gender", [
			new PromptOption("Male", "Male character."),
			new PromptOption("Female", "Female character.")
		])
	];

	public static string ResolveSubject(ReferenceAssetKind kind, string? subject)
	{
		string defaultSubject = kind switch
		{
			ReferenceAssetKind.Character => "a fantasy warrior",
			ReferenceAssetKind.Building => "a fantasy fortress",
			ReferenceAssetKind.Weapon => "a fantasy weapon",
			ReferenceAssetKind.Projectile => "a fantasy projectile",
			_ => "a fantasy game prop"
		};
		return string.IsNullOrWhiteSpace(subject) ? defaultSubject : subject.Trim();
	}

	public static string BuildBasePrompt(ReferenceAssetKind kind, string subject, bool teamColorMask = true, string teamColorHex = DefaultTeamColorHex)
	{
		string cleanSubject = ResolveSubject(kind, subject);
		return $"{BuildPromptPrefix(kind)} {cleanSubject}{BuildPromptSuffix(kind, teamColorMask, teamColorHex)}";
	}

	public static IReadOnlyList<string> Expand(ReferenceAssetKind kind, string subject, IReadOnlyDictionary<string, IReadOnlyList<string>> selectedOptionValues, bool randomizeOrder = false, bool teamColorMask = true, string teamColorHex = DefaultTeamColorHex)
	{
		return [BuildPrompt(kind, subject, selectedOptionValues, teamColorMask, teamColorHex)];
	}

	public static string BuildPrompt(ReferenceAssetKind kind, string subject, IReadOnlyDictionary<string, IReadOnlyList<string>> selectedOptionValues, bool teamColorMask = true, string teamColorHex = DefaultTeamColorHex)
	{
		string basePrompt = BuildBasePrompt(kind, subject, teamColorMask, teamColorHex);
		return AppendPromptOptions(basePrompt, kind, selectedOptionValues);
	}

	public static string BuildHardCodedPrefixAndSuffix(ReferenceAssetKind kind, IReadOnlyDictionary<string, IReadOnlyList<string>> selectedOptionValues, bool teamColorMask = true, string teamColorHex = DefaultTeamColorHex)
	{
		string basePrompt = $"{BuildPromptPrefix(kind)} {BuildPromptSuffix(kind, teamColorMask, teamColorHex)}";
		return AppendPromptOptions(basePrompt, kind, selectedOptionValues);
	}

	private static string AppendPromptOptions(string basePrompt, ReferenceAssetKind kind, IReadOnlyDictionary<string, IReadOnlyList<string>> selectedOptionValues)
	{
		var fragments = new List<string>();
		if (kind == ReferenceAssetKind.Character)
		{
			PromptOptionGroup genderGroup = Groups.First(group => group.Key == "gender");
			var concreteGenderOptions = genderGroup.Options
				.Where(option => option.Value is "Male" or "Female")
				.ToList();
			var matchingGenders = new List<PromptOption>();
			if (selectedOptionValues.TryGetValue("gender", out IReadOnlyList<string>? selectedGenders) && selectedGenders.Count > 0)
			{
				matchingGenders = concreteGenderOptions
					.Where(option => selectedGenders.Contains(option.Value, StringComparer.OrdinalIgnoreCase))
					.ToList();
			}
			if (matchingGenders.Count == 0)
			{
				matchingGenders.Add(concreteGenderOptions[Random.Shared.Next(concreteGenderOptions.Count)]);
			}
			string genderFragment = matchingGenders[0].Fragment;
			if (genderFragment.Length > 0) fragments.Add(genderFragment);
		}

		foreach (PromptOptionGroup group in Groups)
		{
			if (group.Key == "gender") continue;
			if (!selectedOptionValues.TryGetValue(group.Key, out IReadOnlyList<string>? selectedValues) || selectedValues.Count == 0)
			{
				continue;
			}

			PromptOption? selectedOption = group.Options.FirstOrDefault(option =>
				selectedValues.Contains(option.Value, StringComparer.OrdinalIgnoreCase));
			if (selectedOption != null && selectedOption.Fragment.Length > 0)
			{
				fragments.Add(selectedOption.Fragment);
			}
		}

		var parts = new List<string> { basePrompt };
		parts.AddRange(fragments.Where(fragment => fragment.Length > 0));
		parts.Add(QualitySuffix);
		return string.Join(" ", parts);
	}

	private static string BuildPromptPrefix(ReferenceAssetKind kind)
	{
		if (kind == ReferenceAssetKind.Character)
		{
			return $"{ModelRenderPrefix} T-pose with arms extended straight out to the sides horizontally, parallel to the ground, open empty hands, facing directly forward. Create a full-body character for a fantasy RTS game, for 3D reconstruction:";
		}

		if (kind == ReferenceAssetKind.Building)
		{
			return $"{ModelRenderPrefix} Create a complete building for a fantasy RTS game, for 3D reconstruction:";
		}

		if (kind == ReferenceAssetKind.Weapon)
		{
			return $"{ModelRenderPrefix} Single isolated standalone combat equipment gear, centered, floating upright, with no character or hands holding it. Create a single fantasy RTS game weapon for 3D reconstruction:";
		}

		if (kind == ReferenceAssetKind.Projectile)
		{
			return $"{ModelRenderPrefix} Single isolated projectile or missile, centered, floating upright, with no character or launcher holding it. Create a single fantasy RTS game projectile for 3D reconstruction:";
		}

		return $"{ModelRenderPrefix} Create a single fantasy RTS game prop for 3D reconstruction:";
	}

	private static string BuildPromptSuffix(ReferenceAssetKind kind, bool teamColorMask, string teamColorHex)
	{
		string normalizedTeamColorHex = NormalizeHexColor(teamColorHex);
		string teamColorAccent = teamColorMask && kind is ReferenceAssetKind.Character or ReferenceAssetKind.Building
			? " " + BuildTeamColorInstruction(normalizedTeamColorHex)
			: string.Empty;

		if (kind == ReferenceAssetKind.Character)
		{
			return $". The character faces the camera, full body from head to feet visible, centered.{teamColorAccent}";
		}

		if (kind == ReferenceAssetKind.Building)
		{
			return $". The building is isolated, fully visible, centered, seen from a raised front three-quarter angle with clear roof and wall silhouettes.{teamColorAccent}";
		}

		if (kind is ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile)
		{
			return ".";
		}

		return ". The object is centered, fully visible, seen from the front with a slight three-quarter turn.";
	}

	public static string BuildEnhancementRequest(string prompt) => $"{EnhanceInstruction}\n\nPrompt: {prompt}";

	public static string GetSeedLanguage(long seed) => SupportedLanguages[(int)(Math.Abs(seed) % SupportedLanguages.Length)];

	public static string BuildTranslationRequest(string text, string language)
	{
		return $@"Translate the following phrase into {language}. Output ONLY the translated phrase without commentary, explanation, or quotation marks.

Phrase to translate:
{text}";
	}

	public static string NormalizeTranslationResponse(string response, string fallback)
	{
		if (string.IsNullOrWhiteSpace(response)) return fallback;
		string result = response.Trim();
		if (result.StartsWith("```") && result.EndsWith("```"))
		{
			string[] lines = result.Split('\n');
			if (lines.Length >= 3)
			{
				result = string.Join('\n', lines.Skip(1).Take(lines.Length - 2)).Trim();
			}
		}
		if (result.Length >= 2 && result.StartsWith("\"") && result.EndsWith("\"") && !fallback.StartsWith("\""))
		{
			result = result.Substring(1, result.Length - 2).Trim();
		}
		return string.IsNullOrWhiteSpace(result) ? fallback : result;
	}

	private static string NormalizeHexColor(string? colorHex)
	{
		string trimmed = colorHex?.Trim() ?? string.Empty;
		if (trimmed.Length == 0) return DefaultTeamColorHex;
		string withoutHash = trimmed.StartsWith('#') ? trimmed[1..] : trimmed;
		if (withoutHash.Length != 6) return DefaultTeamColorHex;
		foreach (char character in withoutHash)
		{
			if (!Uri.IsHexDigit(character)) return DefaultTeamColorHex;
		}
		return "#" + withoutHash.ToUpperInvariant();
	}

	private static string BuildTeamColorInstruction(string teamColorHex)
	{
		if (string.Equals(teamColorHex, DefaultTeamColorHex, StringComparison.Ordinal))
		{
			return "Pick one specific small minor accent piece of the composition to act as the team-color placeholder and specify that this piece exclusively is to be colored in vibrant neon magenta (#FF00FF).";
		}
		return $"Pick one specific small minor accent piece of the composition to act as the team-color placeholder and specify that this piece exclusively is to be colored in vibrant {teamColorHex}. Do not use #FF00FF anywhere in the image.";
	}

	public static string NormalizeTags(string rawTags)
	{
		if (string.IsNullOrWhiteSpace(rawTags)) return string.Empty;
		string firstLine = rawTags.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? string.Empty;
		string[] parts = firstLine.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		var tags = new List<string>();
		foreach (string part in parts)
		{
			string tag = part.Trim().TrimEnd('.').ToLowerInvariant();
			if (tag.Length == 0 || tags.Contains(tag)) continue;
			tags.Add(tag);
			if (tags.Count >= 20) break;
		}

		return string.Join(", ", tags);
	}
}
