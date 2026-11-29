using System;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Metadata;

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
	private const float DefaultEmissionEnergy = 1.4f;
	private const float MaximumAlpha = 0.98f;
	private const float UndatedLifetimeSeconds = 60f;
	private const int WallBlockCount = 6;
	private const float WallBlockStaggerSeconds = 0.25f;
	private const float WallBlockRiseSeconds = 0.2f;
	private const float WallSinkSeconds = 1.5f;

	private MeshInstance3D _meshInstance = null!;
	private StandardMaterial3D _material = null!;

	private Vector3 _size = Vector3.One;
	private float _remainingSeconds;
	private float _elapsedSeconds;
	private bool _leaving;
	private bool _standingUntilLowered;
	private float _lastAlpha = -1f;
	private float _lastEmissionEnergy = -1f;
	private VfxAttachmentConfig? _appearance;
	private float _baseEmissionEnergy = DefaultEmissionEnergy;
	private Vector2 _emissionUvScroll;
	private bool _scrollEmission;

	private bool _isWall;
	private MeshInstance3D[] _wallBlocks = Array.Empty<MeshInstance3D>();
	private float[] _wallBlockHeight = Array.Empty<float>();
	private MeshInstance3D? _wallSkirt;
	private MeshInstance3D[] _wallSeams = Array.Empty<MeshInstance3D>();
	private MeshInstance3D? _wallCoping;
	private StandardMaterial3D? _wallGlowMaterial;
	private float _sinkElapsed;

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
	/// <param name="durationSeconds">
	///     How long the effect stands, in seconds. Zero means it stands until the authority takes it down, which is the
	///     one clock a wall under a map's control has.
	/// </param>
	/// <returns>The node that was created.</returns>
	/// <param name="appearance">The registry entry the map named, when it has one; absent leaves the default look.</param>
	public static WorldVfx3D Create(Node parent, int handle, Vector3 position, Vector3 size, float rotationDegrees, float durationSeconds, VfxAttachmentConfig? appearance = null)
	{
		var vfx = new WorldVfx3D
		{
			Name = $"WorldVfx3D_{handle}",
			Handle = handle,
			_size = new Vector3(MathF.Max(0.1f, size.X), MathF.Max(0.1f, size.Y), MathF.Max(0.1f, size.Z)),
			_remainingSeconds = durationSeconds > 0f ? durationSeconds : UndatedLifetimeSeconds,
			_standingUntilLowered = durationSeconds <= 0f,
			_appearance = appearance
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

		if (_appearance != null && _appearance.PrimitiveType == VfxPrimitiveType.Wall)
		{
			_isWall = true;
			BuildWall();
			return;
		}

		_material = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(0.34f, 0.24f, 0.18f, 0f),
			EmissionEnabled = true,
			Emission = new Color(1f, 0.42f, 0.12f),
			EmissionEnergyMultiplier = DefaultEmissionEnergy,
			DisableReceiveShadows = true
		};

		ApplyRegistryAppearance(_appearance);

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

	private void BuildWall()
	{
		var stoneMaterial = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Disabled,
			CullMode = BaseMaterial3D.CullModeEnum.Back,
			AlbedoColor = ParseColor(_appearance?.BaseColor, new Color(0.17f, 0.14f, 0.13f)),
			Roughness = 0.94f,
			DisableReceiveShadows = true
		};

		_wallGlowMaterial = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(0f, 0f, 0f, 0f),
			EmissionEnabled = true,
			Emission = ParseColor(_appearance?.SecondaryColor, new Color(1f, 0.42f, 0.12f)),
			EmissionEnergyMultiplier = MathF.Max(0.1f, _appearance?.EmissionBoost ?? DefaultEmissionEnergy),
			DisableReceiveShadows = true
		};

		_material = stoneMaterial;
		_baseEmissionEnergy = _wallGlowMaterial.EmissionEnergyMultiplier;
		_lastEmissionEnergy = _baseEmissionEnergy;

		var unitBox = new BoxMesh { Size = Vector3.One };
		float blockLength = _size.Z / WallBlockCount;

		_wallBlocks = new MeshInstance3D[WallBlockCount];
		_wallBlockHeight = new float[WallBlockCount];

		for (int index = 0; index < WallBlockCount; index++)
		{
			float height = _size.Y * (0.82f + 0.03f * ((index * 5) % 6));
			float thickness = _size.X * (0.88f + 0.04f * ((index * 7) % 3));
			_wallBlockHeight[index] = height;

			_wallBlocks[index] = CreateWallPiece(
				$"WorldVfx3D_Block{index}",
				unitBox,
				stoneMaterial,
				new Vector3(thickness, height, blockLength * 0.97f),
				Vector3.Zero);
		}

		_wallSkirt = CreateWallPiece(
			"WorldVfx3D_Skirt",
			unitBox,
			stoneMaterial,
			new Vector3(_size.X * 1.75f, 0.42f, _size.Z * 1.04f),
			new Vector3(0f, 0.1f, 0f));

		_wallSeams = new MeshInstance3D[WallBlockCount + 1];
		for (int index = 0; index <= WallBlockCount; index++)
		{
			float seamZ = -_size.Z * 0.5f + blockLength * index;
			_wallSeams[index] = CreateWallPiece(
				$"WorldVfx3D_Seam{index}",
				unitBox,
				_wallGlowMaterial,
				new Vector3(_size.X * 1.03f, _size.Y * 0.74f, 0.07f),
				new Vector3(0f, _size.Y * 0.42f, seamZ));
		}

		_wallCoping = CreateWallPiece(
			"WorldVfx3D_Coping",
			unitBox,
			_wallGlowMaterial,
			new Vector3(_size.X * 1.1f, 0.09f, _size.Z * 0.985f),
			new Vector3(0f, _size.Y * 0.94f, 0f));

		ApplyWallPose(0f);
	}

	private MeshInstance3D CreateWallPiece(string name, Mesh mesh, Material material, Vector3 scale, Vector3 position)
	{
		var piece = new MeshInstance3D
		{
			Name = name,
			Mesh = mesh,
			MaterialOverride = material,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled,
			Scale = scale,
			Position = position
		};

		AddChild(piece);
		return piece;
	}

	private float WallBlockCentreZ(int index) => -_size.Z * 0.5f + _size.Z / WallBlockCount * (index + 0.5f);

	private void ApplyWallPose(float sinkProgress)
	{
		float stagger = WallBlockStaggerSeconds / WallBlockCount;
		float sinkStep = WallSinkSeconds * 0.7f / WallBlockCount;
		float sinkFade = MathF.Max(0.05f, 0.3f / WallSinkSeconds);

		for (int index = 0; index < _wallBlocks.Length; index++)
		{
			float rise = Mathf.Clamp((_elapsedSeconds - index * stagger) / WallBlockRiseSeconds, 0f, 1f);
			float easedRise = 1f - (1f - rise) * (1f - rise);
			float height = _wallBlockHeight[index];
			float perBlockSink = sinkProgress <= 0f
				? 0f
				: Mathf.Clamp((sinkProgress - index * sinkStep / WallSinkSeconds) / sinkFade, 0f, 1f);

			MeshInstance3D block = _wallBlocks[index];
			block.Position = new Vector3(0f, height * 0.5f * easedRise - height * 1.08f * perBlockSink, WallBlockCentreZ(index));
			block.Visible = rise > 0f && perBlockSink < 1f;
		}

		float glow = Mathf.Clamp((_elapsedSeconds - WallBlockStaggerSeconds - WallBlockRiseSeconds) / 0.35f, 0f, 1f);
		glow = Mathf.Min(glow, 1f - sinkProgress);

		if (_wallGlowMaterial != null) _wallGlowMaterial.AlbedoColor = new Color(0f, 0f, 0f, glow);
		if (_wallSkirt != null) _wallSkirt.Visible = _elapsedSeconds > 0.05f;
		if (_wallCoping != null) _wallCoping.Visible = glow > 0.02f;

		foreach (MeshInstance3D seam in _wallSeams) seam.Visible = glow > 0.02f;
	}

	private void ApplyRegistryAppearance(VfxAttachmentConfig? config)
	{
		if (config == null || string.IsNullOrEmpty(config.BaseTexture)) return;

		Texture2D? emissionTexture = VfxShaderManager.LoadTextureSafe(config.BaseTexture);
		if (emissionTexture == null) return;

		Color albedo = ParseColor(config.BaseColor, new Color(0.34f, 0.24f, 0.18f));
		Color emission = ParseColor(config.SecondaryColor, new Color(1f, 0.42f, 0.12f));

		_material.AlbedoColor = new Color(albedo.R, albedo.G, albedo.B, 0f);
		_material.EmissionTexture = emissionTexture;
		_material.Emission = emission;
		_material.EmissionEnergyMultiplier = MathF.Max(0.1f, config.EmissionBoost);
		_material.Uv1Scale = new Vector3(MathF.Max(0.01f, config.BaseUvScale.X), MathF.Max(0.01f, config.BaseUvScale.Y), 1f);

		_baseEmissionEnergy = _material.EmissionEnergyMultiplier;
		_lastEmissionEnergy = _baseEmissionEnergy;
		_emissionUvScroll = new Vector2(config.BaseUvScroll.X, config.BaseUvScroll.Y);
		_scrollEmission = _emissionUvScroll.LengthSquared() > 0f;
	}

	private static Color ParseColor(string? value, Color fallback) =>
		!string.IsNullOrWhiteSpace(value) && Color.HtmlIsValid(value) ? Color.FromHtml(value) : fallback;

	public override void _Process(double delta)
	{
		float step = (float)delta;
		_elapsedSeconds += step;

		if (_isWall)
		{
			UpdateWall(step);
			return;
		}

		_remainingSeconds -= step;

		if (_remainingSeconds <= 0f)
		{
			Leave();
			return;
		}

		if (_scrollEmission)
		{
			_material.Uv1Offset += new Vector3(_emissionUvScroll.X, _emissionUvScroll.Y, 0f) * step;
		}

		UpdateExpiryPulse();

		float alpha = FadeInSeconds <= 0f ? MaximumAlpha : Mathf.Min(MaximumAlpha, MaximumAlpha * (_elapsedSeconds / FadeInSeconds));
		if (_remainingSeconds < FadeOutSeconds) alpha = Mathf.Min(alpha, MaximumAlpha * (_remainingSeconds / FadeOutSeconds));

		if (Mathf.Abs(alpha - _lastAlpha) < 0.01f) return;

		_lastAlpha = alpha;
		_material.AlbedoColor = new Color(_material.AlbedoColor.R, _material.AlbedoColor.G, _material.AlbedoColor.B, alpha);
	}

	private void UpdateWall(float step)
	{
		if (_leaving)
		{
			_sinkElapsed += step;
			float progress = Mathf.Clamp(_sinkElapsed / WallSinkSeconds, 0f, 1f);
			ApplyWallPose(progress);

			if (_wallGlowMaterial != null)
				_wallGlowMaterial.EmissionEnergyMultiplier = _baseEmissionEnergy * (1f + 1.8f * progress);

			if (progress >= 1f) Finish();
			return;
		}

		if (!_standingUntilLowered)
		{
			_remainingSeconds -= step;
			if (_remainingSeconds <= 0f)
			{
				Leave();
				return;
			}
		}

		ApplyWallPose(0f);
	}

	/// <summary>
	///     Brightens and blinks the effect over its last second, so the ground it closes is seen to be about to open again
	///     instead of disappearing under a unit mid-turn. Nothing is rebuilt: only the emission multiplier of the material
	///     already on screen moves.
	/// </summary>
	private void UpdateExpiryPulse()
	{
		float emissionEnergy = _baseEmissionEnergy;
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
	///     Takes the effect down: a wall sinks block by block, and any other effect fades. Asking twice, or asking after
	///     it has already gone, does nothing.
	/// </summary>
	public void Leave()
	{
		if (_leaving) return;
		_leaving = true;

		if (!IsInsideTree() || _material == null)
		{
			QueueFree();
			return;
		}

		if (_isWall)
		{
			_sinkElapsed = 0f;
			return;
		}

		SetProcess(false);

		Tween tween = CreateTween();
		tween.TweenProperty(_material, "albedo_color:a", 0f, FadeOutSeconds);
		tween.TweenCallback(Callable.From(Finish));
	}

	private void Finish()
	{
		SetProcess(false);
		Finished?.Invoke(Handle);
		QueueFree();
	}
}
