using System;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Abilities;

namespace Realm.Client.VFX;

/// <summary>
///     Draws where a spell will reach and where it will land while the player is aiming it. Before this, entering a
///     cast only changed the cursor: a player had no way to tell how far their spell went or how much of the ground it
///     covered until after they had spent it. The reach is a thin ring around the caster, and the footprint is either the
///     circular area the ability states or the rectangle a map declares for a spell that does not land in a circle, such
///     as a wall raised across the ground. Everything is rebuilt only when the aim moves to a different cell.
/// </summary>
[GlobalClass]
public partial class AimPreview3D : Node3D
{
	private const float RingAlpha = 0.30f;
	private const float DiscAlpha = 0.16f;
	private const float MinimumDiscRadius = 0.6f;
	private const float MinimumFootprintSide = 0.05f;
	private const float FootprintLift = 0.06f;

	private MeshInstance3D _rangeRing = null!;
	private MeshInstance3D _aimDisc = null!;
	private MeshInstance3D _aimFootprint = null!;
	private TorusMesh _ringMesh = null!;
	private CylinderMesh _discMesh = null!;
	private PlaneMesh _footprintMesh = null!;
	private static readonly Color RingColor = new(0.45f, 0.8f, 1f);
	private static readonly Color DiscColor = new(1f, 0.72f, 0.3f);

	/// <summary>Creates the preview and puts it under the given node, out of sight until a cast is aimed.</summary>
	/// <param name="parent">The node the preview is drawn under.</param>
	/// <returns>The node that was created.</returns>
	public static AimPreview3D Create(Node parent)
	{
		var preview = new AimPreview3D { Name = "AimPreview3D" };
		parent.AddChild(preview);
		return preview;
	}

	public override void _Ready()
	{
		StandardMaterial3D ringMaterial = CreateMaterial(RingColor, RingAlpha);
		StandardMaterial3D discMaterial = CreateMaterial(DiscColor, DiscAlpha);

		_ringMesh = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 0.58f, Rings = 64, RingSegments = 4 };
		_rangeRing = new MeshInstance3D
		{
			Name = "AimPreview3D_Range",
			Mesh = _ringMesh,
			MaterialOverride = ringMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};

		_discMesh = new CylinderMesh { TopRadius = MinimumDiscRadius, BottomRadius = MinimumDiscRadius, Height = 0.02f };
		_aimDisc = new MeshInstance3D
		{
			Name = "AimPreview3D_Area",
			Mesh = _discMesh,
			MaterialOverride = discMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};

		_footprintMesh = new PlaneMesh { Size = new Vector2(1f, 1f) };
		_aimFootprint = new MeshInstance3D
		{
			Name = "AimPreview3D_Footprint",
			Mesh = _footprintMesh,
			MaterialOverride = discMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};

		AddChild(_rangeRing);
		AddChild(_aimDisc);
		AddChild(_aimFootprint);
		Visible = false;
	}

	/// <summary>
	///     Shows the reach of the spell around the caster and the ground it will cover where it is aimed.
	/// </summary>
	/// <param name="caster">Where the spell is cast from, in world space.</param>
	/// <param name="aimPoint">The ground point under the cursor, in world space.</param>
	/// <param name="definition">
	///     The ability being aimed. Its preview reach says how far the ring is drawn and its footprint says whether the
	///     ground is shown as a circle or as a turned rectangle; a definition that states no reach draws no ring.
	/// </param>
	public void Show(Vector3 caster, Vector3 aimPoint, AbilityDefinition? definition)
	{
		if (_rangeRing == null) return;

		Visible = true;

		// A map that states a presentation reach gets exactly that; a map that never states one keeps the ring its own cast
		// range drew, which is what every other map in the project has always shown.
		float range = definition == null ? 0f : definition.PreviewRange > 0f ? definition.PreviewRange : definition.TargetRange;
		bool showRange = range > 0.1f;
		_rangeRing.Visible = showRange;
		if (showRange)
		{
			_ringMesh.InnerRadius = MathF.Max(0.1f, range - 0.06f);
			_ringMesh.OuterRadius = range + 0.06f;
			_rangeRing.GlobalPosition = new Vector3(caster.X, SampleGround(caster) + 0.05f, caster.Z);
		}

		float length = definition?.PreviewLength ?? 0f;
		float width = definition?.PreviewWidth ?? 0f;
		bool rectangular = length > MinimumFootprintSide && width > MinimumFootprintSide;

		_aimDisc.Visible = !rectangular;
		_aimFootprint.Visible = rectangular;

		if (rectangular)
		{
			ShowFootprint(caster, aimPoint, length, width, definition!.PreviewYawDegrees, definition.PreviewMaxDistance, definition.PreviewMinDistance);
			return;
		}

		_aimDisc.GlobalPosition = new Vector3(aimPoint.X, SampleGround(aimPoint) + 0.07f, aimPoint.Z);

		float radius = MathF.Max(MinimumDiscRadius, definition?.AreaOfEffectRadius ?? 0f);
		_discMesh.TopRadius = radius;
		_discMesh.BottomRadius = radius;
	}

	/// <summary>
	///     Draws a rectangular footprint where the spell will actually put it: the centre sits along the aim direction,
	///     no further than the map allows, rather than under a cursor that may be past the spell's own limit.
	/// </summary>
	private void ShowFootprint(Vector3 caster, Vector3 aimPoint, float length, float width, float yawDegrees, float maxDistance, float minDistance)
	{
		Vector2 offset = new(aimPoint.X - caster.X, aimPoint.Z - caster.Z);
		float distance = offset.Length();

		// A cursor nearer than the map allows is not a place the ability will put anything, so no footprint is drawn
		// there: the player keeps seeing the reach, and is not promised a raise the authority refuses.
		if (minDistance > 0.05f && distance < minDistance)
		{
			_aimFootprint.Visible = false;
			return;
		}

		Vector2 direction = distance > 0.001f ? offset / distance : new Vector2(0f, 1f);
		float reach = maxDistance > 0.05f ? MathF.Min(distance, maxDistance) : distance;

		Vector3 centre = new(caster.X + direction.X * reach, 0f, caster.Z + direction.Y * reach);
		float aimYawDegrees = MathF.Atan2(direction.X, direction.Y) * (180f / MathF.PI);

		_footprintMesh.Size = new Vector2(width, length);
		_aimFootprint.GlobalPosition = new Vector3(centre.X, SampleGround(centre) + FootprintLift, centre.Z);
		_aimFootprint.RotationDegrees = new Vector3(0f, aimYawDegrees + yawDegrees, 0f);
	}

	/// <summary>Takes the preview out of sight, which is what a player who stopped aiming sees.</summary>
	public void HidePreview() => Visible = false;

	private static StandardMaterial3D CreateMaterial(Color color, float alpha)
	{
		return new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			BlendMode = BaseMaterial3D.BlendModeEnum.Add,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(color.R, color.G, color.B, alpha),
			EmissionEnabled = true,
			Emission = color,
			EmissionEnergyMultiplier = 0.3f,
			DisableReceiveShadows = true
		};
	}

	private static float SampleGround(Vector3 point)
	{
		if (GameContext.Terrain == null) return point.Y;

		GameContext.Terrain.GetHeightAndNormal(point.X, point.Z, out float height, out Vector3 _);
		return height;
	}
}
