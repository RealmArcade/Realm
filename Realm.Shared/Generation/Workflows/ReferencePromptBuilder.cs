using System.Text.Json;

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
	public const int OctreeResolution = 512;

	public static int GetTargetFaceCount(ReferenceAssetKind assetKind)
	{
		return assetKind switch
		{
			ReferenceAssetKind.Character => 60000,
			ReferenceAssetKind.Building => 40000,
			ReferenceAssetKind.Weapon => 1200,
			ReferenceAssetKind.Projectile => 600,
			_ => 10000
		};
	}
}

public record PromptOption(string Value, string Fragment);

public record PromptOptionGroup(string Key, string DisplayNameKey, IReadOnlyList<PromptOption> Options);

public record CharacterPoseCheckResult(bool IsValid, IReadOnlyList<string> Issues);

public static class ReferencePromptBuilder
{
	public const string TaggingInstruction = "List 8 to 15 short, lowercase search tags for this game asset image. Include the object type, materials, colors and style. Return only the tags separated by commas. Do not write a sentence.";

	public const string CharacterPoseCheckInstruction = "You check character reference images for 3D reconstruction. A usable image shows one full-body character that: stands upright and faces directly forward toward the camera; holds a T-pose with both arms extended straight out to the sides, horizontal and parallel to the ground; has open hands that are empty and hold no objects; and is fully visible from head to feet. Answer only with valid JSON: {\"ok\": true} when every rule is met, or {\"ok\": false, \"issues\": [\"short reason\"]} when any rule is broken.";

	private const string EnhanceInstruction = "You rewrite prompts for a game asset reference image generator. Rewrite the prompt below into one vivid, detailed prompt. Keep all hard requirements: isolated object, plain pure white background, centered, full object visible, no text, no watermark, no additional objects, and any team-color neon magenta (#FF00FF) accent requirement. Do not add scenery, borders or characters that are not in the prompt. Return only the rewritten prompt with no extra words.";

	private const string QualitySuffix = "Plain pure white background, no ground plane, no cast shadow, no border, no text, no watermark, no additional objects, soft even studio lighting, crisp focus, game asset reference image.";
	private const string ModelRenderPrefix = "Front-facing orthographic render of a 3d RTS model game asset with centered composition filling frame against transparent background with even ambient diffuse lighting rendering albedo without shadows or highlights, using vibrant bold limited palette high-contrast colors, exaggerated proportions, clean lines, stylized, simplified textures, matte surface.";
	private const string TeamColorInstruction = "Pick one specific small minor accent piece of the composition to act as the team-color placeholder and specify that this piece exclusively is to be colored in vibrant neon magenta (#FF00FF).";

	private const string SciFiStylePrefix = "Sci-Fi style:";
	private const string MedievalFantasyStylePrefix = "Medieval_Fantasy style:";
	private const string AnimeStylePrefix = "Anime style:";
	private const string GothicStylePrefix = "Gothic style:";

	public static IReadOnlyList<PromptOptionGroup> Groups { get; } =
	[
		new PromptOptionGroup("style", "Style", [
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

	public static string BuildBasePrompt(ReferenceAssetKind kind, string subject, bool teamColorMask = true)
	{
		string defaultSubject = kind switch
		{
			ReferenceAssetKind.Character => "a fantasy warrior",
			ReferenceAssetKind.Building => "a fantasy fortress",
			ReferenceAssetKind.Weapon => "a fantasy weapon",
			ReferenceAssetKind.Projectile => "a fantasy projectile",
			_ => "a fantasy game prop"
		};
		string cleanSubject = string.IsNullOrWhiteSpace(subject) ? defaultSubject : subject.Trim();
		string teamColorAccent = teamColorMask && kind is ReferenceAssetKind.Character or ReferenceAssetKind.Building
			? " " + TeamColorInstruction
			: string.Empty;

		if (kind == ReferenceAssetKind.Character)
		{
			return $"{ModelRenderPrefix} T-pose with arms extended straight out to the sides horizontally, parallel to the ground, open empty hands, facing directly forward. Create a full-body character for a fantasy RTS game, for 3D reconstruction: {cleanSubject}. The character faces the camera, full body from head to feet visible, centered.{teamColorAccent}";
		}

		if (kind == ReferenceAssetKind.Building)
		{
			return $"{ModelRenderPrefix} Create a complete building for a fantasy RTS game, for 3D reconstruction: {cleanSubject}. The building is isolated, fully visible, centered, seen from a raised front three-quarter angle with clear roof and wall silhouettes.{teamColorAccent}";
		}

		if (kind == ReferenceAssetKind.Weapon)
		{
			return $"{ModelRenderPrefix} Single isolated standalone combat equipment gear, centered, floating upright, with no character or hands holding it. Create a single fantasy RTS game weapon for 3D reconstruction: {cleanSubject}.";
		}

		if (kind == ReferenceAssetKind.Projectile)
		{
			return $"{ModelRenderPrefix} Single isolated projectile or missile, centered, floating upright, with no character or launcher holding it. Create a single fantasy RTS game projectile for 3D reconstruction: {cleanSubject}.";
		}

		return $"{ModelRenderPrefix} Create a single fantasy RTS game prop for 3D reconstruction: {cleanSubject}. The object is centered, fully visible, seen from the front with a slight three-quarter turn.";
	}

	public static IReadOnlyList<string> Expand(ReferenceAssetKind kind, string subject, IReadOnlyDictionary<string, IReadOnlyList<string>> selectedOptionValues, bool randomizeOrder = false, bool teamColorMask = true)
	{
		string basePrompt = BuildBasePrompt(kind, subject, teamColorMask);
		var selectedFragments = new List<IReadOnlyList<string>>();
		if (kind == ReferenceAssetKind.Character)
		{
			PromptOptionGroup genderGroup = Groups.First(group => group.Key == "gender");
			var selectedGenderFragments = new List<string>();
			if (selectedOptionValues.TryGetValue("gender", out IReadOnlyList<string>? selectedGenders) && selectedGenders.Count > 0)
			{
				selectedGenderFragments = genderGroup.Options
					.Where(option => selectedGenders.Contains(option.Value))
					.Select(option => option.Fragment)
					.ToList();
			}
			if (selectedGenderFragments.Count == 0)
			{
				PromptOption randomGender = genderGroup.Options[Random.Shared.Next(genderGroup.Options.Count)];
				selectedGenderFragments.Add(randomGender.Fragment);
			}
			selectedFragments.Add(selectedGenderFragments);
		}

		foreach (PromptOptionGroup group in Groups)
		{
			if (group.Key == "gender") continue;
			if (!selectedOptionValues.TryGetValue(group.Key, out IReadOnlyList<string>? selectedValues) || selectedValues.Count == 0)
			{
				continue;
			}

			List<string> fragments = group.Options
				.Where(option => selectedValues.Contains(option.Value))
				.Select(option => option.Fragment)
				.ToList();
			if (fragments.Count > 0) selectedFragments.Add(fragments);
		}

		var prompts = new List<string>();
		ExpandRecursive(basePrompt, selectedFragments, 0, new List<string>(), prompts);
		if (randomizeOrder && prompts.Count > 1)
		{
			for (int index = prompts.Count - 1; index > 0; index--)
			{
				int swapIndex = Random.Shared.Next(index + 1);
				(prompts[index], prompts[swapIndex]) = (prompts[swapIndex], prompts[index]);
			}
		}
		return prompts;
	}

	public static string BuildEnhancementRequest(string prompt) => $"{EnhanceInstruction}\n\nPrompt: {prompt}";

	public static string BuildCharacterPoseCheckRequest() => CharacterPoseCheckInstruction;

	public static CharacterPoseCheckResult? ParseCharacterPoseCheckResponse(string response)
	{
		if (string.IsNullOrWhiteSpace(response)) return null;
		int start = response.IndexOf('{');
		int end = response.LastIndexOf('}');
		if (start < 0 || end <= start) return null;
		try
		{
			using JsonDocument document = JsonDocument.Parse(response.Substring(start, end - start + 1));
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("ok", out JsonElement okElement)) return null;
			bool isValid = okElement.ValueKind switch
			{
				JsonValueKind.True => true,
				JsonValueKind.False => false,
				JsonValueKind.String => bool.TryParse(okElement.GetString(), out bool parsed) && parsed,
				_ => false
			};
			var issues = new List<string>();
			if (root.TryGetProperty("issues", out JsonElement issuesElement) && issuesElement.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement issue in issuesElement.EnumerateArray())
				{
					string? text = issue.GetString();
					if (!string.IsNullOrWhiteSpace(text)) issues.Add(text.Trim());
				}
			}
			return new CharacterPoseCheckResult(isValid, issues);
		}
		catch
		{
			return null;
		}
	}

	public static string? BuildContradictionRemovalRequest(ReferenceAssetKind kind, string prompt)
	{
		if (string.IsNullOrWhiteSpace(prompt)) return null;
		IReadOnlyList<string> terms = kind switch
		{
			ReferenceAssetKind.Character => ["objects in hands", "pose or stance", "gestures"],
			ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile => ["character", "hands"],
			_ => Array.Empty<string>()
		};
		if (terms.Count == 0) return null;

		string termList = string.Join("\r\n", terms);
		return $"Update this prompt by removing any words or phrases related to these terms:\r\n{termList}\r\n\r\nPrompt: {prompt}\r\nOutput in JSON format with only this field: fluxPrompt";
	}

	public static string? ParseFluxPromptResponse(string response)
	{
		if (string.IsNullOrWhiteSpace(response)) return null;
		int start = response.IndexOf('{');
		int end = response.LastIndexOf('}');
		if (start < 0 || end <= start) return null;
		try
		{
			using JsonDocument document = JsonDocument.Parse(response.Substring(start, end - start + 1));
			if (document.RootElement.TryGetProperty("fluxPrompt", out JsonElement property))
			{
				return property.GetString();
			}
		}
		catch
		{
		}
		return null;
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

	private static void ExpandRecursive(string basePrompt, List<IReadOnlyList<string>> selectedFragments, int groupIndex, List<string> currentFragments, List<string> prompts)
	{
		if (groupIndex >= selectedFragments.Count)
		{
			var parts = new List<string> { basePrompt };
			parts.AddRange(currentFragments);
			parts.Add(QualitySuffix);
			prompts.Add(string.Join(" ", parts));
			return;
		}

		foreach (string fragment in selectedFragments[groupIndex])
		{
			currentFragments.Add(fragment);
			ExpandRecursive(basePrompt, selectedFragments, groupIndex + 1, currentFragments, prompts);
			currentFragments.RemoveAt(currentFragments.Count - 1);
		}
	}
}
