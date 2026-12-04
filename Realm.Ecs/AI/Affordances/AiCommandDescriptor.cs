using System.Numerics;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// What a command targets: nothing, an entity, or a world position.
/// </summary>
public enum AiTargetKind
{
	None,
	Entity,
	Position
}

/// <summary>
/// The simulation-relevant description of one command a unit can be given, independent of how any screen draws it.
/// The engine's decision providers enumerate from these descriptors and the command card presents them, so the bot's
/// option set cannot drift from what a player can actually press.
/// </summary>
public readonly record struct AiCommandDescriptor(
	CommandIntent Verb,
	string GroupingKey,
	string ActionId,
	string TemplateId,
	AiTargetKind TargetKind,
	float Range,
	float Cost,
	string GroupingId)
{
	public static AiCommandDescriptor ForVerb(CommandIntent verb, string groupingKey, string actionId)
	{
		return new AiCommandDescriptor(verb, groupingKey, actionId, string.Empty, AiTargetKind.None, 0.0f, 0.0f, groupingKey);
	}

	public static AiCommandDescriptor ForAbility(string abilityId, float range = 0.0f, float cost = 0.0f)
	{
		return new AiCommandDescriptor(CommandIntent.Cast, abilityId, abilityId, abilityId, AiTargetKind.Position, range, cost, abilityId);
	}

	public static AiCommandDescriptor ForProduction(string templateId, bool isBuilding)
	{
		CommandIntent verb = isBuilding ? CommandIntent.Build : CommandIntent.Train;
		string actionId = isBuilding ? $"build:{templateId}" : $"train:{templateId}";
		return new AiCommandDescriptor(verb, templateId, actionId, templateId, isBuilding ? AiTargetKind.Position : AiTargetKind.None, 0.0f, 0.0f, templateId);
	}

	public static AiCommandDescriptor ForTarget(CommandIntent verb, string groupingKey, string actionId, AiTargetKind targetKind, float range)
	{
		return new AiCommandDescriptor(verb, groupingKey, actionId, string.Empty, targetKind, range, 0.0f, groupingKey);
	}
}

/// <summary>
/// Executes a command the engine cannot perform from ECS state alone (a cast the map script owns, a building
/// placement the authority owns). Returns false when nothing accepted the command, so the bot does not treat a
/// dropped command as a decision it made.
/// </summary>
public delegate bool AiScriptCommandExecutor(int playerIndex, Entity source, string actionId, string templateId, Vector3 position, CommandIntent intent);
