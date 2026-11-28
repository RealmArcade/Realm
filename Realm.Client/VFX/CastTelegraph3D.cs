using System;
using Godot;
using Realm.Client.Services;

namespace Realm.Client.VFX;

/// <summary>
///     Draws the area a cast is about to land on. A band starts at the caster and sweeps to the aim point so the player
///     reads the direction it is coming from; a circle sits on the aim point. The mesh is built once and only its scale
///     and colour are animated, so showing an area costs no per-frame geometry work.
/// </summary>
[GlobalClass]
public partial class CastTelegraph3D : Node3D
{
	private const float StartAlpha = 0.34f;
	private const float FadeOutSeconds = 0.25f;
	private const float SweepSeconds = 0.12f;

	private MeshInstance3D _meshInstance = null!;
	private StandardMaterial3D _material = null!;

	private int _shape;
	private Vector3 _origin;
	private Vector3 _target;
	private float _width = 1f;
	private float _durationSeconds = 0.6f;
	private Color _color = new(1f, 0.35f, 0.2f);

	/// <summary>
	///     Creates a telegraph and puts it under the given node.
	/// </summary>
	/// <param name="parent">The node the area is drawn under.</param>
	/// <param name="shape">Zero for a band from the caster, one for a circle on the aim point.</param>
	/// <param name="origin">Where the cast comes from, in world space.</param>
	/// <param name="target">The point aimed at, in world space.</param>
	/// <param name="width">The band's width in metres, or the circle's radius.</param>
	/// <param name="durationSeconds">How long the area is shown, in seconds.</param>
	/// <param name="color">The colour the area is drawn in.</param>
	/// <returns>The node that was created.</returns>
	public static CastTelegraph3D Create(Node parent, int shape, Vector3 origin, Vector3 target, float width, float durationSeconds, Color color)
	{
		var telegraph = new CastTelegraph3D
		{
			Name = "CastTelegraph3D",
			_shape = shape,
			_origin = origin,
			_target = target,
			_width = MathF.Max(0.2f, width),
			_durationSeconds = MathF.Max(0.1f, durationSeconds),
			_color = color
		};

		parent.AddChild(telegraph);
		return telegraph;
	}

	public override void _Ready()
	{
		_material = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			BlendMode = BaseMaterial3D.BlendModeEnum.Add,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(_color.R, _color.G, _color.B, StartAlpha),
			EmissionEnabled = true,
			Emission = _color,
			EmissionEnergyMultiplier = 0.4f,
			DisableReceiveShadows = true
		};

		if (_shape == 1) BuildCircle();
		else BuildLine();

		Tween fade = CreateTween();
		fade.TweenInterval(MathF.Max(0.05f, _durationSeconds - FadeOutSeconds));
		fade.TweenProperty(_material, "albedo_color:a", 0f, FadeOutSeconds);
		fade.TweenCallback(Callable.From(QueueFree));
	}

	private void BuildCircle()
	{
		float radius = MathF.Max(0.4f, _width);
		float ground = SampleGround(_target);

		GlobalPosition = new Vector3(_target.X, ground + 0.06f, _target.Z);

		_meshInstance = new MeshInstance3D
		{
			Name = "CastTelegraph3D_Disc",
			Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = 0.02f },
			MaterialOverride = _material,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};

		AddChild(_meshInstance);
	}

	private void BuildLine()
	{
		float deltaX = _target.X - _origin.X;
		float deltaZ = _target.Z - _origin.Z;
		float length = MathF.Max(0.2f, MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ));
		float ground = SampleGround(_origin);

		GlobalPosition = new Vector3(_origin.X, ground + 0.06f, _origin.Z);
		Rotation = new Vector3(0f, Mathf.Atan2(deltaX, deltaZ), 0f);

		_meshInstance = new MeshInstance3D
		{
			Name = "CastTelegraph3D_Band",
			Mesh = new PlaneMesh { Size = new Vector2(_width, length) },
			MaterialOverride = _material,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled,
			Position = new Vector3(0f, 0f, length * 0.5f)
		};

		AddChild(_meshInstance);

		// The band grows from the caster outwards, so the eye reads where the cast starts before it reads where it ends.
		Scale = new Vector3(1f, 1f, 0.08f);
		Tween sweep = CreateTween();
		sweep.TweenProperty(this, "scale:z", 1f, SweepSeconds);
	}

	private static float SampleGround(Vector3 point)
	{
		if (GameContext.Terrain == null) return point.Y;

		GameContext.Terrain.GetHeightAndNormal(point.X, point.Z, out float height, out Vector3 _);
		return height;
	}
}
