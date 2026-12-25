using MemoryPack;

namespace Realm.Shared.Network;

[MemoryPackable]
public partial struct PresentationBatch
{
	public PresentationMessage[] Messages;

	public static bool IsState(PresentationKind kind)
	{
		return kind switch
		{
			PresentationKind.FloatingText => false,
			PresentationKind.MinimapPing => false,
			PresentationKind.TargetIndicator => false,
			PresentationKind.VisualEffect => false,
			PresentationKind.BarrageVolley => false,
			PresentationKind.GroundRing => false,
			PresentationKind.BurstSphere => false,
			PresentationKind.TerrainLine => false,
			PresentationKind.PersistentAura => false,
			PresentationKind.Projectile => false,
			PresentationKind.CombatHit => false,
			PresentationKind.CameraShaken => false,
			PresentationKind.WarningSound => false,
			PresentationKind.ClickSound => false,
			PresentationKind.CastSound => false,
			PresentationKind.GroundDecal => false,
			PresentationKind.GroundArea => false,
			PresentationKind.UnitMeshImpulse => false,
			PresentationKind.ResourceMeshImpulse => false,
			_ => true
		};
	}
}
