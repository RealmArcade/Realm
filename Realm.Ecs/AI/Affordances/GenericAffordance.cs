using System.Numerics;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// Where a candidate action came from: the genre provider a profile selected, the engine's own enumeration of the
/// command space, or a decision a map registered.
/// </summary>
public enum AiCandidateOrigin
{
	Genre,
	EngineDefaults,
	MapExtra
}

/// <summary>
/// Represents a generic candidate action discovered by the AI action scanner, addressed by its action id when it
/// executes and by its payload id when a decision policy pins it. Its feature vector is positional on the wire but is
/// read through the named schema it carries, which is what makes a weight file interpretable.
/// </summary>
public struct GenericAffordance
{
	/// <summary>Entity that would carry out the action, such as the unit that would attack.</summary>
	public Entity SourceEntity;
	/// <summary>The kind of action this candidate is, which decides how the executor runs it.</summary>
	public CommandIntent Intent;
	/// <summary>Entity the action is aimed at, or the default entity when it has no entity target.</summary>
	public Entity TargetEntity;
	/// <summary>World position the action is aimed at when it targets a place rather than an entity.</summary>
	public Vector3 TargetPosition;
	/// <summary>Identifier the action executor switches on to run this candidate.</summary>
	public string ActionId;
	/// <summary>Identifier of what the action applies, so a decision policy can pin a candidate it chose before.</summary>
	public string PayloadId;
	/// <summary>The scored features of this candidate, in the order the genre provider named them.</summary>
	public float[] FeatureVector;
	public string GroupingKey;
	public FeatureSchema? Schema;
	public AiCandidateOrigin Origin;
	public string TemplateId;
	public float Cost;

	/// <summary>Creates a candidate whose payload id is the same as its action id.</summary>
	/// <param name="sourceEntity">The entity that can take the action.</param>
	/// <param name="intent">The kind of action the candidate offers.</param>
	/// <param name="targetEntity">The entity the action applies to, or the null entity for one that needs no target.</param>
	/// <param name="targetPosition">The world position the action aims at.</param>
	/// <param name="actionId">Identifier the action executor switches on to run this candidate.</param>
	/// <param name="featureVector">The scored features of this candidate.</param>
	public GenericAffordance(Entity sourceEntity, CommandIntent intent, Entity targetEntity, Vector3 targetPosition, string actionId, float[] featureVector)
	{
		SourceEntity = sourceEntity;
		Intent = intent;
		TargetEntity = targetEntity;
		TargetPosition = targetPosition;
		ActionId = actionId;
		PayloadId = actionId;
		FeatureVector = featureVector;
		GroupingKey = actionId;
		Schema = null;
		Origin = AiCandidateOrigin.Genre;
		TemplateId = string.Empty;
		Cost = 0.0f;
	}

	/// <summary>Creates a candidate whose payload id is separate from its action id, as a drafted choice needs.</summary>
	/// <param name="sourceEntity">The entity that can take the action.</param>
	/// <param name="intent">The kind of action the candidate offers.</param>
	/// <param name="targetEntity">The entity the action applies to, or the null entity for one that needs no target.</param>
	/// <param name="targetPosition">The world position the action aims at.</param>
	/// <param name="actionId">Identifier the action executor switches on to run this candidate.</param>
	/// <param name="payloadId">Identifier of the payload the action applies.</param>
	/// <param name="featureVector">The scored features of this candidate.</param>
	public GenericAffordance(Entity sourceEntity, CommandIntent intent, Entity targetEntity, Vector3 targetPosition, string actionId, string payloadId, float[] featureVector)
	{
		SourceEntity = sourceEntity;
		Intent = intent;
		TargetEntity = targetEntity;
		TargetPosition = targetPosition;
		ActionId = actionId;
		PayloadId = payloadId;
		FeatureVector = featureVector;
		GroupingKey = actionId;
		Schema = null;
		Origin = AiCandidateOrigin.Genre;
		TemplateId = string.Empty;
		Cost = 0.0f;
	}

	public float Feature(string name)
	{
		if (Schema == null || FeatureVector == null || !Schema.TryIndexOf(name, out int index)) return 0.0f;
		if (index < 0 || index >= FeatureVector.Length) return 0.0f;
		return FeatureVector[index];
	}

	public bool HasFeature(string name)
	{
		return Schema != null && Schema.Contains(name);
	}

	public GenericAffordance WithSchema(FeatureSchema schema)
	{
		Schema = schema;
		return this;
	}

	public GenericAffordance WithGroupingKey(string groupingKey)
	{
		GroupingKey = groupingKey;
		return this;
	}

	public GenericAffordance WithOrigin(AiCandidateOrigin origin)
	{
		Origin = origin;
		return this;
	}

	public GenericAffordance WithTemplate(string templateId, float cost)
	{
		TemplateId = templateId ?? string.Empty;
		Cost = cost;
		return this;
	}
}
