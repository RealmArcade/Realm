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
	public Entity SourceEntity;
	public CommandIntent Intent;
	public Entity TargetEntity;
	public Vector3 TargetPosition;
	public string ActionId;
	public string PayloadId;
	public float[] FeatureVector;
	public string GroupingKey;
	public FeatureSchema? Schema;
	public AiCandidateOrigin Origin;
	public string TemplateId;
	public float Cost;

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
