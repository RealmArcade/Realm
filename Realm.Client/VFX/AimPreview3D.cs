using System;
using Godot;
using Realm.Client.Services;

namespace Realm.Client.VFX;

/// <summary>
///     Draws where a spell will reach and where it will land while the player is aiming it. Before this, entering a
///     cast only changed the cursor: a player had no way to tell how far their spell went or how much of the ground it
///     covered until after they had spent it. The range is a thin ring around the caster and the area is a disc under the
///     aim point, both rebuilt only when the aim moves to a different cell.
/// </summary>
[GlobalClass]
public partial class AimPreview3D : Node3D
{
	private const float RingAlpha = 0.30f;
	private const float DiscAlpha = 0.16f;
	private const float MinimumDiscRadius = 0.6f;

	private MeshInstance3D _rangeRing = null!;
	private MeshInstance3D _aimDisc = null!;
	private TorusMesh _ringMesh = null!;
	private CylinderMesh _discMesh = null!;
	private StandardMaterial3D _ringMaterial = null!;
	private StandardMaterial3D _discMaterial = null!;

	private Color _ringColor = new(0.45f, 0.8f, 1f);
	private Color _discColor = new(1f, 0.72f, 0.3f);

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
		_ringMaterial = CreateMaterial(_ringColor, RingAlpha);
		_discMaterial = CreateMaterial(_discColor, DiscAlpha);

		_ringMesh = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 0.58f, Rings = 64, RingSegments = 4 };
		_rangeRing = new MeshInstance3D
		{
			Name = "AimPreview3D_Range",
			Mesh = _ringMesh,
			MaterialOverride = _ringMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};

		_discMesh = new CylinderMesh { TopRadius = MinimumDiscRadius, BottomRadius = MinimumDiscRadius, Height = 0.02f };
		_aimDisc = new MeshInstance3D
		{
			Name = "AimPreview3D_Area",
			Mesh = _discMesh,
			MaterialOverride = _discMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};

		AddChild(_rangeRing);
		AddChild(_aimDisc);
		Visible = false;
	}

	/// <summary>
	///     Shows the reach of the spell around the caster and the area it will cover on the aim point.
	/// </summary>
	/// <param name="caster">Where the spell is cast from, in world space.</param>
	/// <param name="range">How far the spell reaches, in metres. Zero means it is cast on the caster and no ring is shown.</param>
	/// <param name="aimPoint">The ground point under the cursor, in world space.</param>
	/// <param name="areaRadius">The radius the spell covers, in metres.</param>
	public void Show(Vector3 caster, float range, Vector3 aimPoint, float areaRadius)
	{
		if (_rangeRing == null) return;

		Visible = true;

		bool showRange = range > 0.1f;
		_rangeRing.Visible = showRange;
		if (showRange)
		{
			_ringMesh.InnerRadius = MathF.Max(0.1f, range - 0.06f);
			_ringMesh.OuterRadius = range + 0.06f;
			_rangeRing.GlobalPosition = new Vector3(caster.X, SampleGround(caster) + 0.05f, caster.Z);
		}

		_aimDisc.GlobalPosition = new Vector3(aimPoint.X, SampleGround(aimPoint) + 0.07f, aimPoint.Z);
		_aimDisc.Visible = true;

		float radius = MathF.Max(MinimumDiscRadius, areaRadius);
		_discMesh.TopRadius = radius;
		_discMesh.BottomRadius = radius;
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
