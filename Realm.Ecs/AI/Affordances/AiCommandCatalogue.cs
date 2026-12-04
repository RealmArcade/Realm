using Realm.Ecs.Services;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// The command space a map declares through its template catalogue: which units and buildings a production building
/// offers, which abilities a unit carries, and how those options read as descriptors. It reads the same metadata the
/// simulation reads, never reflection, so a trimmed map script and a trimmed engine agree on the answer.
/// </summary>
public class AiCommandCatalogue
{
	public const int MaximumProductionOptionsPerBuilding = 4;

	private readonly MapRulesCatalog? _mapRules;
	private readonly Dictionary<string, string[]> _productionOptions = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, AiCommandDescriptor> _productionDescriptors = new(StringComparer.OrdinalIgnoreCase);

	public AiCommandCatalogue(MapRulesCatalog? mapRules = null)
	{
		_mapRules = mapRules;
	}

	public MapRulesCatalog? MapRules => _mapRules;

	public IReadOnlyList<string> ProductionOptions(string? definitionId)
	{
		if (string.IsNullOrWhiteSpace(definitionId)) return Array.Empty<string>();
		if (_productionOptions.TryGetValue(definitionId, out string[]? cached)) return cached;

		string[]? declared = _mapRules?.BuildOptionsProvider?.Invoke(definitionId);
		if (declared == null || declared.Length == 0)
		{
			_productionOptions[definitionId] = Array.Empty<string>();
			return Array.Empty<string>();
		}

		int count = Math.Min(declared.Length, MaximumProductionOptionsPerBuilding);
		var options = new string[count];
		Array.Copy(declared, options, count);
		_productionOptions[definitionId] = options;
		return options;
	}

	public AiCommandDescriptor DescribeProductionOption(string templateId)
	{
		if (_productionDescriptors.TryGetValue(templateId, out AiCommandDescriptor cached)) return cached;

		AiCommandDescriptor descriptor = AiCommandDescriptor.ForProduction(templateId, IsBuildingOption(templateId));
		_productionDescriptors[templateId] = descriptor;
		return descriptor;
	}

	public static bool IsBuildingOption(string? templateId)
	{
		if (string.IsNullOrWhiteSpace(templateId)) return false;

		string trimmed = templateId.Trim();
		return trimmed.StartsWith("building", StringComparison.OrdinalIgnoreCase)
			|| trimmed.Contains("/building", StringComparison.OrdinalIgnoreCase);
	}

	public static AiCommandDescriptor DescribeCardCommand(CommandIntent verb, string groupingKey, string actionId, string templateId, float range, float cost)
	{
		AiTargetKind targetKind = verb switch
		{
			CommandIntent.Attack => AiTargetKind.Entity,
			CommandIntent.MoveTo => AiTargetKind.Position,
			CommandIntent.Cast => AiTargetKind.Position,
			CommandIntent.Build => AiTargetKind.Position,
			CommandIntent.Train => AiTargetKind.None,
			_ => AiTargetKind.None
		};

		return new AiCommandDescriptor(verb, groupingKey, actionId, templateId ?? string.Empty, targetKind, range, cost, groupingKey);
	}
}
