using System;
using Godot;
using Realm.Client.Services;

namespace Realm.Client.VFX;

/// <summary>
///     Draws an effect that stands in the world, such as a rampart raised across the ground. Its mesh is built once, when
///     it appears, and from then on it only fades: no frame re-tessellates it and no frame samples the terrain again, which
///     is the whole reason a standing wall is cheaper than the expanding ring it is drawn beside.
/// </summary>
[GlobalClass]
public partial class WorldVfx3D : Node3D
{
	private const float FadeInSeconds = 0.15f;
	private const float FadeOutSeconds = 0.3f;
	private const float ExpiryPulseSeconds = 0.9f;
	private const float BaseEmissionEnergy = 0.55f;
	private const float MaximumAlpha = 0.94f;

	private MeshInstance3D _meshInstance = null!;
	private StandardMaterial3D _material = null!;

	private Vector3 _size = Vector3.One;
	private float _remainingSeconds;
	private float _elapsedSeconds;
	private bool _leaving;
	private float _lastAlpha = -1f;
	private float _lastEmissionEnergy = -1f;

	/// <summary>The handle the authority knows this effect by, so it can be taken down by name.</summary>
	public int Handle { get; private set; }

	/// <summary>Called once when the effect has finished fading and is about to be freed.</summary>
	public Action<int>? Finished { get; set; }

	/// <summary>
	///     Creates an effect and puts it under the given node. The position is the effect's centre; its bottom is set on
	///     the ground under it so a wall stands on the terrain instead of sinking into a slope.
	/// </summary>
	/// <param name="parent">The node the effect is drawn under.</param>
	/// <param name="handle">The handle the authority knows the effect by.</param>
	/// <param name="position">The centre of the effect, in world space.</param>
	/// <param name="size">The effect's extents in metres, before rotation.</param>
	/// <param name="rotationDegrees">How far the effect is turned around the vertical axis.</param>
	/// <param name="durationSeconds">How long the effect stands, in seconds.</param>
	/// <returns>The node that was created.</returns>
	public static WorldVfx3D Create(Node parent, int handle, Vector3 position, Vector3 size, float rotationDegrees, float durationSeconds)
	{
		var vfx = new WorldVfx3D
		{
			Name = $"WorldVfx3D_{handle}",
			Handle = handle,
			_size = new Vector3(MathF.Max(0.1f, size.X), MathF.Max(0.1f, size.Y), MathF.Max(0.1f, size.Z)),
			_remainingSeconds = MathF.Max(0.1f, durationSeconds)
		};

		vfx.Position = position;
		vfx.RotationDegrees = new Vector3(0f, rotationDegrees, 0f);

		parent.AddChild(vfx);
		return vfx;
	}

	public override void _Ready()
	{
		float backHeight = GlobalPosition.Y;
		float frontHeight = GlobalPosition.Y;
		float pitchDegrees = 0f;

		if (GameContext.Terrain != null)
		{
			// The length runs along local +Z, so both ends are sampled: the centre alone leaves one end floating on a slope.
			float yawRadians = Mathf.DegToRad(RotationDegrees.Y);
			float halfLength = _size.Z * 0.5f;
			float axisX = MathF.Sin(yawRadians);
			float axisZ = MathF.Cos(yawRadians);
			float centreX = GlobalPosition.X;
			float centreZ = GlobalPosition.Z;

			GameContext.Terrain.GetHeightAndNormal(centreX - axisX * halfLength, centreZ - axisZ * halfLength, out backHeight, out Vector3 _);
			GameContext.Terrain.GetHeightAndNormal(centreX + axisX * halfLength, centreZ + axisZ * halfLength, out frontHeight, out Vector3 _);
			pitchDegrees = Mathf.RadToDeg(MathF.Atan2(backHeight - frontHeight, _size.Z));
		}

		GlobalPosition = new Vector3(GlobalPosition.X, (backHeight + frontHeight) * 0.5f, GlobalPosition.Z);
		RotationDegrees = new Vector3(pitchDegrees, RotationDegrees.Y, 0f);

		_material = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(0.32f, 0.16f, 0.11f, 0f),
			EmissionEnabled = true,
			Emission = new Color(1f, 0.45f, 0.12f),
			EmissionEnergyMultiplier = BaseEmissionEnergy,
			DisableReceiveShadows = true
		};

		_meshInstance = new MeshInstance3D
		{
			Name = "WorldVfx3D_Mesh",
			Mesh = new BoxMesh { Size = _size },
			MaterialOverride = _material,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled,
			Position = new Vector3(0f, _size.Y * 0.5f, 0f)
		};

		AddChild(_meshInstance);
	}

	public override void _Process(double delta)
	{
		_elapsedSeconds += (float)delta;
		_remainingSeconds -= (float)delta;

		if (_remainingSeconds <= 0f)
		{
			Leave();
			return;
		}

		UpdateExpiryPulse();

		float alpha = FadeInSeconds <= 0f ? MaximumAlpha : Mathf.Min(MaximumAlpha, MaximumAlpha * (_elapsedSeconds / FadeInSeconds));
		if (_remainingSeconds < FadeOutSeconds) alpha = Mathf.Min(alpha, MaximumAlpha * (_remainingSeconds / FadeOutSeconds));

		if (Mathf.Abs(alpha - _lastAlpha) < 0.01f) return;

		_lastAlpha = alpha;
		_material.AlbedoColor = new Color(_material.AlbedoColor.R, _material.AlbedoColor.G, _material.AlbedoColor.B, alpha);
	}

	/// <summary>
	///     Brightens and blinks the effect over its last second, so the ground it closes is seen to be about to open again
	///     instead of disappearing under a unit mid-turn. Nothing is rebuilt: only the emission multiplier of the material
	///     already on screen moves.
	/// </summary>
	private void UpdateExpiryPulse()
	{
		float emissionEnergy = BaseEmissionEnergy;
		if (_remainingSeconds < ExpiryPulseSeconds)
		{
			float urgency = 1f - Mathf.Clamp(_remainingSeconds / ExpiryPulseSeconds, 0f, 1f);
			float rate = Mathf.Lerp(6f, 18f, urgency);
			emissionEnergy += MathF.Abs(MathF.Sin(_elapsedSeconds * rate)) * Mathf.Lerp(1f, 2.2f, urgency);
		}

		if (Mathf.Abs(emissionEnergy - _lastEmissionEnergy) < 0.03f) return;

		_lastEmissionEnergy = emissionEnergy;
		_material.EmissionEnergyMultiplier = emissionEnergy;
	}

	/// <summary>
	///     Takes the effect down: it fades and frees itself. Asking twice, or asking after it has already gone, does
	///     nothing.
	/// </summary>
	public void Leave()
	{
		if (_leaving) return;
		_leaving = true;
		SetProcess(false);

		if (!IsInsideTree() || _material == null)
		{
			QueueFree();
			return;
		}

		Tween tween = CreateTween();
		tween.TweenProperty(_material, "albedo_color:a", 0f, FadeOutSeconds);
		tween.TweenCallback(Callable.From(() =>
		{
			Finished?.Invoke(Handle);
			QueueFree();
		}));
	}
}
