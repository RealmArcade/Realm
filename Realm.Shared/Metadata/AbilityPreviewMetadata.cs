using Realm.Shared.Serialization;

namespace Realm.Shared.Metadata;

/// <summary>
///     What a map states about the reach and footprint the client draws while an ability is aimed. It is presentation
///     only: the authority never reads it, so it neither accepts nor refuses a cast, and a map that says nothing here
///     keeps the preview it had.
/// </summary>
public class AbilityPreviewMetadata
{
	[SchemaDescription("How far from the caster the client draws this ability's reach, in metres. Zero draws no reach ring.")]
	[SchemaUnit("m")]
	public float Range { get; set; }

	[SchemaDescription("The length of a rectangular footprint, in metres. Zero draws the circular area the ability's effect radius already states.")]
	[SchemaUnit("m")]
	public float Length { get; set; }

	[SchemaDescription("The width of a rectangular footprint, in metres, before it is turned.")]
	[SchemaUnit("m")]
	public float Width { get; set; }

	[SchemaDescription("How far the footprint's own length is turned from the aim direction, in degrees. Ninety lies the length across the aim, which is how a wall stands.")]
	[SchemaUnit("°")]
	public float YawDegrees { get; set; }

	[SchemaDescription("The furthest the footprint's centre may sit from the caster, in metres. Zero keeps it under the cursor.")]
	[SchemaUnit("m")]
	public float MaxDistance { get; set; }

	[SchemaDescription("The closest the footprint's centre may sit to the caster, in metres. A cursor nearer than this draws no footprint, because the ability refuses to put anything there. Zero leaves no near limit.")]
	[SchemaUnit("m")]
	public float MinDistance { get; set; }
}
