namespace Realm.Shared.Generation.Workflows;

public enum ReferenceAssetKind
{
	Prop,
	Character
}

public record PromptOption(string Value, string Fragment);

public record PromptOptionGroup(string Key, string DisplayNameKey, IReadOnlyList<PromptOption> Options);

public static class ReferencePromptBuilder
{
	public const string TaggingInstruction = "List 8 to 15 short, lowercase search tags for this game asset image. Include the object type, materials, colors and style. Return only the tags separated by commas. Do not write a sentence.";

	private const string EnhanceInstruction = "You rewrite prompts for a game asset reference image generator. Rewrite the prompt below into one vivid, detailed prompt. Keep all hard requirements: isolated object, plain pure white background, centered, full object visible, no text, no watermark, no additional objects. Do not add scenery, borders or characters that are not in the prompt. Return only the rewritten prompt with no extra words.";

	private const string QualitySuffix = "Plain pure white background, no ground plane, no cast shadow, no border, no text, no watermark, no additional objects, soft even studio lighting, crisp focus, game asset reference image.";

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
		])
	];

	public static string BuildBasePrompt(ReferenceAssetKind kind, string subject)
	{
		string cleanSubject = string.IsNullOrWhiteSpace(subject)
			? (kind == ReferenceAssetKind.Character ? "a fantasy warrior" : "a fantasy game prop")
			: subject.Trim();

		if (kind == ReferenceAssetKind.Character)
		{
			return $"Create a full-body character for a fantasy RTS game, for 3D reconstruction: {cleanSubject}. The character stands in a neutral A-pose with arms slightly away from the body, faces the camera, full body from head to feet visible, centered.";
		}

		return $"Create a single fantasy RTS game prop for 3D reconstruction: {cleanSubject}. The object is centered, fully visible, seen from the front with a slight three-quarter turn.";
	}

	public static IReadOnlyList<string> Expand(ReferenceAssetKind kind, string subject, IReadOnlyDictionary<string, IReadOnlyList<string>> selectedOptionValues, bool randomizeOrder = false)
	{
		string basePrompt = BuildBasePrompt(kind, subject);
		var selectedFragments = new List<IReadOnlyList<string>>();
		foreach (PromptOptionGroup group in Groups)
		{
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
