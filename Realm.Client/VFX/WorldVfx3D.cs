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
	private const float WallRiseSeconds = 0.2f;
	private const float WallSinkSeconds = 0.35f;
	private const float LightShaftMeshHeight = 3f;
	private const float FunnelConeMeshHeight = 0.5f;
	private const float CrossQuadMeshWidth = 0.4f;
	private const float CrossQuadMeshHeight = 2f;
	private const float AuraCapsuleMeshDiameter = 1f;
	private const float AuraCapsuleMeshHeight = 2f;
	private const float AuraCapsuleMeshCentreHeight = 1f;
	private const float AuraSphereMeshDiameter = 1.6f;
	private const float AuraSphereMeshHeight = 1.6f;
	private const float AuraSphereMeshCentreHeight = 1f;
	private const float GroundPlaneLift = 0.03f;
	private const int WallSegments = 8;
	private const int WallPlateColumns = 7;
	private const int WallPlateCracks = 3;
	private const float WallFootingShare = 0.17f;
	private const float WallPlateRowSplit = 0.6f;
	private const float WallCrestShare = 0.95f;
	private const float WallEmberGlowBoost = 0.45f;
	private const float WallEmberCoreBoost = 0.85f;
	private const float WallEmberFaceInset = 0.97f;
	private const float WallFootingEmberInset = 1.12f;
	private const float WallEmberFaceOffset = 0.004f;
	private const float WallCoreDepthShare = 0.62f;
	private const float WallCoreTopShare = 0.78f;

	private MeshInstance3D _meshInstance = null!;
	private Material _material = null!;

	private Vector3 _size = Vector3.One;
	private float _remainingSeconds;
	private float _elapsedSeconds;
	private bool _leaving;
	private bool _standingUntilLowered;
	private float _lastAlpha = -1f;
	private float _lastEmissionEnergy = -1f;
	private VfxAttachmentConfig? _appearance;
	private float _baseEmissionEnergy = DefaultEmissionEnergy;
	private float _fadeOutRemaining;

	private bool _isWall;
	private Node3D? _wallPivot;
	private MeshInstance3D? _wallBody;
	private MeshInstance3D? _wallEmberGlow;
	private MeshInstance3D? _wallEmberCore;
	private StandardMaterial3D? _wallEmberGlowMaterial;
	private StandardMaterial3D? _wallEmberCoreMaterial;
	private float _sinkElapsed;
	private bool _wallSettled;
	private int _wallVertexCount;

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
		bool followsTerrain = _appearance?.PrimitiveType == VfxPrimitiveType.GroundPlane;
		float backHeight = GlobalPosition.Y;
		float frontHeight = GlobalPosition.Y;
		float pitchDegrees = 0f;

		if (GameContext.Terrain != null)
		{
			float centreX = GlobalPosition.X;
			float centreZ = GlobalPosition.Z;

						if (followsTerrain)
			{
				GameContext.Terrain.GetHeightAndNormal(centreX, centreZ, out backHeight, out Vector3 _);
				frontHeight = backHeight;
			}
			else
			{
				// The length runs along local +Z, so both ends are sampled: the centre alone leaves one end floating on a slope.
				float yawRadians = Mathf.DegToRad(RotationDegrees.Y);
				float halfLength = _size.Z * 0.5f;
				float axisX = MathF.Sin(yawRadians);
				float axisZ = MathF.Cos(yawRadians);

				GameContext.Terrain.GetHeightAndNormal(centreX - axisX * halfLength, centreZ - axisZ * halfLength, out backHeight, out Vector3 _);
				GameContext.Terrain.GetHeightAndNormal(centreX + axisX * halfLength, centreZ + axisZ * halfLength, out frontHeight, out Vector3 _);
				pitchDegrees = Mathf.RadToDeg(MathF.Atan2(backHeight - frontHeight, _size.Z));
			}
		}

		GlobalPosition = new Vector3(GlobalPosition.X, (backHeight + frontHeight) * 0.5f, GlobalPosition.Z);
		RotationDegrees = new Vector3(pitchDegrees, RotationDegrees.Y, 0f);

		if (_appearance != null && _appearance.PrimitiveType == VfxPrimitiveType.Wall)
		{
			_isWall = true;
			BuildWall();
			return;
		}

		if (_appearance != null)
		{
			_material = VfxShaderManager.CreateMaterial(_appearance);
			_baseEmissionEnergy = MathF.Max(0.1f, _appearance.EmissionBoost);
			_lastEmissionEnergy = _baseEmissionEnergy;
		}
		else
		{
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
		}

		BuildShapeMesh(_appearance, out Mesh mesh, out Vector3 meshScale, out float meshLift);

		_meshInstance = new MeshInstance3D
		{
			Name = "WorldVfx3D_Mesh",
			Mesh = mesh,
			MaterialOverride = _material,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled,
			Position = new Vector3(0f, meshLift, 0f),
			Scale = meshScale
		};

		AddChild(_meshInstance);
	}

	/// <summary>
	///     Picks the geometry a placed effect is drawn with. A wall has its own stack of blocks; a shape the map declared is
	///     drawn with the same geometry the ability effects use, sized to the extents the map stated, so a ring lies on the
	///     ground and a shaft stands on it. Anything else keeps the box it has always had.
	/// </summary>
	private void BuildShapeMesh(VfxAttachmentConfig? appearance, out Mesh mesh, out Vector3 meshScale, out float meshLift)
	{
		mesh = new BoxMesh { Size = _size };
		meshScale = Vector3.One;
		meshLift = _size.Y * 0.5f;

		if (appearance == null) return;

					switch (appearance.PrimitiveType)
			{
				case VfxPrimitiveType.GroundPlane:
					mesh = BuildTerrainFollowingGroundMesh(_size);
					meshScale = Vector3.One;
					meshLift = 0f;
					break;

				case VfxPrimitiveType.RibbonRing:
				case VfxPrimitiveType.VortexDisc:
					mesh = ProceduralVfxMeshGenerator.GetMesh(appearance.PrimitiveType);
					meshScale = new Vector3(_size.X * 0.5f, 1f, _size.Z * 0.5f);
					meshLift = GroundPlaneLift;
					break;


			case VfxPrimitiveType.LightShaft:
				mesh = ProceduralVfxMeshGenerator.GetMesh(appearance.PrimitiveType);
				meshScale = new Vector3(_size.X * 0.5f, MathF.Max(0.05f, _size.Y / LightShaftMeshHeight), _size.Z * 0.5f);
				meshLift = 0f;
				break;

			case VfxPrimitiveType.FunnelCone:
				mesh = ProceduralVfxMeshGenerator.GetMesh(appearance.PrimitiveType);
				meshScale = new Vector3(_size.X * 0.5f, MathF.Max(0.05f, _size.Y / FunnelConeMeshHeight), _size.Z * 0.5f);
				float funnelDepth = FunnelConeMeshHeight * meshScale.Y;
				meshLift = funnelDepth;
				break;

			case VfxPrimitiveType.CrossQuad:
				mesh = ProceduralVfxMeshGenerator.GetMesh(appearance.PrimitiveType);
				meshScale = new Vector3(_size.X / CrossQuadMeshWidth, MathF.Max(0.05f, _size.Y / CrossQuadMeshHeight), _size.Z / CrossQuadMeshWidth);
				meshLift = 0f;
				break;

			case VfxPrimitiveType.AuraCapsule:
				mesh = ProceduralVfxMeshGenerator.GetMesh(appearance.PrimitiveType);
				meshScale = new Vector3(_size.X / AuraCapsuleMeshDiameter, MathF.Max(0.05f, _size.Y / AuraCapsuleMeshHeight), _size.Z / AuraCapsuleMeshDiameter);
				meshLift = _size.Y * 0.5f - AuraCapsuleMeshCentreHeight * meshScale.Y;
				break;

			case VfxPrimitiveType.AuraSphere:
				mesh = ProceduralVfxMeshGenerator.GetMesh(appearance.PrimitiveType);
				meshScale = new Vector3(_size.X / AuraSphereMeshDiameter, MathF.Max(0.05f, _size.Y / AuraSphereMeshHeight), _size.Z / AuraSphereMeshDiameter);
				meshLift = _size.Y * 0.5f - AuraSphereMeshCentreHeight * meshScale.Y;
				break;
		}
	}

	private ArrayMesh BuildTerrainFollowingGroundMesh(Vector3 size)
	{
		var tool = new SurfaceTool();
		tool.Begin(Mesh.PrimitiveType.Triangles);

		float halfWidth = size.X * 0.5f;
		float halfLength = size.Z * 0.5f;
		int columns = Mathf.Clamp((int)MathF.Ceiling(size.X * 2f), 8, 64);
		int rows = Mathf.Clamp((int)MathF.Ceiling(size.Z * 2f), 8, 64);

		Basis basis = GlobalTransform.Basis;
		Vector3 origin = GlobalPosition;
		bool hasTerrain = GameContext.Terrain != null;

		for (int row = 0; row <= rows; row++)
		{
			float fractionZ = (float)row / rows;
			float localZ = -halfLength + fractionZ * size.Z;

			for (int column = 0; column <= columns; column++)
			{
				float fractionX = (float)column / columns;
				float localX = -halfWidth + fractionX * size.X;
				Vector3 worldXZ = basis * new Vector3(localX, 0f, localZ) + origin;

				float localHeight = GroundPlaneLift;
				if (hasTerrain)
				{
					GameContext.Terrain!.GetHeightAndNormal(worldXZ.X, worldXZ.Z, out float terrainHeight, out Vector3 _);
					localHeight = terrainHeight - origin.Y + GroundPlaneLift;
				}

				tool.SetNormal(Vector3.Up);
				tool.SetTangent(new Plane(1.0f, 0.0f, 0.0f, 1.0f));
				tool.SetUV(new Vector2(fractionX, fractionZ));
				tool.AddVertex(new Vector3(localX, localHeight, localZ));
			}
		}

		int rowVertexCount = columns + 1;
		for (int row = 0; row < rows; row++)
		{
			int currentRow = row * rowVertexCount;
			int nextRow = (row + 1) * rowVertexCount;

			for (int column = 0; column < columns; column++)
			{
				int topLeft = currentRow + column;
				int topRight = currentRow + column + 1;
				int bottomLeft = nextRow + column;
				int bottomRight = nextRow + column + 1;

				tool.AddIndex(topLeft);
				tool.AddIndex(bottomLeft);
				tool.AddIndex(topRight);

				tool.AddIndex(topRight);
				tool.AddIndex(bottomLeft);
				tool.AddIndex(bottomRight);
			}
		}

		return tool.Commit();
	}

	private void BuildWall()
	{
		Color bodyColor = VfxShaderManager.ParseColorSafe(_appearance?.BaseColor ?? string.Empty, new Color(0.09f, 0.085f, 0.078f));
		Color emberColor = VfxShaderManager.ParseColorSafe(_appearance?.SecondaryColor ?? string.Empty, new Color(1f, 0.42f, 0.12f));
		Color coreColor = VfxShaderManager.ParseColorSafe(_appearance?.CoreColor ?? string.Empty, new Color(1f, 0.86f, 0.62f));
		float emissionBoost = MathF.Max(0.1f, _appearance?.EmissionBoost ?? DefaultEmissionEnergy);

		var bodyMaterial = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Disabled,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = Colors.White,
			VertexColorUseAsAlbedo = true,
			Roughness = 0.96f,
			DisableReceiveShadows = true
		};

		_wallEmberGlowMaterial = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			BlendMode = BaseMaterial3D.BlendModeEnum.Add,
			AlbedoColor = new Color(0f, 0f, 0f, 0f),
			EmissionEnabled = true,
			Emission = emberColor,
			EmissionEnergyMultiplier = emissionBoost * WallEmberGlowBoost,
			DisableReceiveShadows = true
		};

		_wallEmberCoreMaterial = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			BlendMode = BaseMaterial3D.BlendModeEnum.Add,
			AlbedoColor = new Color(0f, 0f, 0f, 0f),
			EmissionEnabled = true,
			Emission = coreColor,
			EmissionEnergyMultiplier = emissionBoost * WallEmberCoreBoost,
			DisableReceiveShadows = true
		};

		_material = bodyMaterial;
		_baseEmissionEnergy = _wallEmberGlowMaterial.EmissionEnergyMultiplier;
		_lastEmissionEnergy = _baseEmissionEnergy;

		_wallPivot = new Node3D { Name = "WorldVfx3D_WallPivot" };
		AddChild(_wallPivot);

		// Only the body casts: it is the silhouette, and the ember slabs and the core sit on or inside it. A three metre
		// wall that casts no shadow at all reads as pasted onto the ground next to units that do.
		_wallBody = new MeshInstance3D
		{
			Name = "WorldVfx3D_WallBody",
			Mesh = BuildWallBodyMesh(_size, bodyColor),
			MaterialOverride = bodyMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};
		_wallPivot.AddChild(_wallBody);

		// The plate stack is deliberately broken along its crest, so without a plain core behind it the notches read as
		// loose blades with the ground showing through. The core is dark rock like the plates, thinner than the plates
		// and short of the crest, so the silhouette stays broken while the wall still reads as one solid rampart.
		_wallPivot.AddChild(new MeshInstance3D
		{
			Name = "WorldVfx3D_WallCore",
			Mesh = BuildWallCoreMesh(_size, bodyColor),
			MaterialOverride = bodyMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		});

		BuildWallEmberMeshes(_size, out ArrayMesh emberGlowMesh, out ArrayMesh emberCoreMesh);

		_wallEmberGlow = new MeshInstance3D
		{
			Name = "WorldVfx3D_WallEmberGlow",
			Mesh = emberGlowMesh,
			MaterialOverride = _wallEmberGlowMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};
		_wallPivot.AddChild(_wallEmberGlow);

		_wallEmberCore = new MeshInstance3D
		{
			Name = "WorldVfx3D_WallEmberCore",
			Mesh = emberCoreMesh,
			MaterialOverride = _wallEmberCoreMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};
		_wallPivot.AddChild(_wallEmberCore);

		ApplyWallPose(0f);
	}

	private ArrayMesh BuildWallBodyMesh(Vector3 size, Color bodyColor)
	{
		var tool = new SurfaceTool();
		tool.Begin(Mesh.PrimitiveType.Triangles);
		_wallVertexCount = 0;

		float halfThickness = size.X * 0.5f;
		float halfLength = size.Z * 0.5f;
		float height = size.Y;
		float footingTop = height * WallFootingShare;
		float[] edges = WallPlateEdges(halfLength);

		for (int index = 0; index < WallSegments; index++)
		{
			float start = -halfLength + size.Z * index / WallSegments;
			float end = -halfLength + size.Z * (index + 1) / WallSegments;
			float footingDepth = halfThickness * (1.04f + 0.06f * Jagged(index * 5 + 1));
			float footingLow = footingTop * (0.72f + 0.2f * Jagged(index * 3 + 2));
			float footingHigh = footingTop * (0.94f + 0.16f * Jagged(index * 7 + 4));
			AddWallBlock(tool, footingDepth, 0f, footingLow, footingHigh, start, end, TintWallRock(bodyColor, Jagged(index * 29 + 11)));
		}

		for (int index = 0; index < WallPlateColumns; index++)
		{
			float start = edges[index];
			float end = edges[index + 1];
			float seam = (end - start) * 0.075f;
			float lowerDepth = halfThickness * (0.82f + 0.14f * Jagged(index * 11 + 5));
			float lowerLow = footingTop * (0.94f + 0.08f * Jagged(index * 13 + 7));
			float lowerHigh = height * WallPlateRowSplit * (0.90f + 0.12f * Jagged(index * 17 + 9));
			if (Jagged(index * 61 + 7) > 0.7f) (lowerLow, lowerHigh) = (lowerHigh, lowerLow);
			AddWallBlock(tool, lowerDepth, footingTop * 0.94f, lowerLow, lowerHigh, start + seam, end - seam, TintWallRock(bodyColor, Jagged(index * 37 + 13)));

			float upperDepth = halfThickness * (0.86f + 0.14f * Jagged(index * 19 + 2));
			float upperLow = height * WallPlateRowSplit * (0.95f + 0.04f * Jagged(index * 23 + 6));
			float upperHigh = upperLow + height * (0.2f + 0.08f * Jagged(index * 29 + 3));
			if (Jagged(index * 31 + 4) > 0.62f) upperHigh += height * 0.12f;
			if (Jagged(index * 67 + 3) > 0.74f) upperHigh = upperLow + height * 0.06f;
			AddWallBlock(tool, upperDepth, height * WallPlateRowSplit * 0.96f, upperLow, upperHigh, start + seam, end - seam, TintWallRock(bodyColor, Jagged(index * 43 + 17)));
		}

		return tool.Commit();
	}

	private ArrayMesh BuildWallCoreMesh(Vector3 size, Color bodyColor)
	{
		var tool = new SurfaceTool();
		tool.Begin(Mesh.PrimitiveType.Triangles);
		_wallVertexCount = 0;

		float halfThickness = size.X * 0.5f;
		float halfLength = size.Z * 0.5f;
		float height = size.Y;
		float[] edges = WallPlateEdges(halfLength);
		float coreDepth = halfThickness * WallCoreDepthShare;

		for (int index = 0; index < WallPlateColumns; index++)
		{
			float start = edges[index];
			float end = edges[index + 1];
			float topLow = height * WallCoreTopShare * (0.92f + 0.07f * Jagged(index * 71 + 5));
			float topHigh = topLow + height * (0.02f + 0.06f * Jagged(index * 73 + 9));
			Color shade = TintWallRock(bodyColor, 0.2f + 0.3f * Jagged(index * 79 + 3));
			var core = new Color(shade.R * 0.62f, shade.G * 0.62f, shade.B * 0.62f);
			AddWallBlock(tool, coreDepth, 0f, topLow, topHigh, start, end, core);
		}

		return tool.Commit();
	}

	private static Color TintWallRock(Color bodyColor, float variation)	{
		float scale = 0.74f + 0.52f * variation;
		return new Color(
			Mathf.Clamp(bodyColor.R * scale, 0f, 1f),
			Mathf.Clamp(bodyColor.G * scale, 0f, 1f),
			Mathf.Clamp(bodyColor.B * scale, 0f, 1f));
	}

	private void BuildWallEmberMeshes(Vector3 size, out ArrayMesh glowMesh, out ArrayMesh coreMesh)
	{
		var glow = new SurfaceTool();
		glow.Begin(Mesh.PrimitiveType.Triangles);
		var core = new SurfaceTool();
		core.Begin(Mesh.PrimitiveType.Triangles);

		float halfThickness = size.X * 0.5f;
		float halfLength = size.Z * 0.5f;
		float height = size.Y;
		float footingTop = height * WallFootingShare;
		float faceX = halfThickness * WallEmberFaceInset;
		float footingX = halfThickness * WallFootingEmberInset;

		for (int face = 0; face < 2; face++)
		{
			float side = face == 0 ? 1f : -1f;
			int crackCount = 2 + (int)(Jagged(face * 91 + 13) * (WallPlateCracks - 0.01f));

			for (int crack = 0; crack < crackCount; crack++)
			{
				int seed = face * 131 + crack * 17 + 3;
				float cursorZ = -halfLength * 0.86f + size.Z * 0.86f * Jagged(seed);
				float cursorY = footingTop * 1.15f + (height * WallCrestShare * 0.8f - footingTop * 1.15f) * Jagged(seed + 1);
				float width = size.Z * (0.005f + 0.006f * Jagged(seed + 2));
				int steps = 3 + (int)(Jagged(seed + 3) * 2.99f);

				for (int step = 0; step < steps; step++)
				{
					float direction = Jagged(seed + step * 11 + 6) > 0.32f ? 1f : -1f;
					float nextZ = cursorZ + size.Z * (0.03f + 0.08f * Jagged(seed + step * 7 + 5)) * direction;
					float nextY = cursorY + height * (0.05f + 0.14f * Jagged(seed + step * 13 + 7)) * (step % 2 == 0 ? 1f : -0.65f);
					nextZ = Mathf.Clamp(nextZ, -halfLength * 0.94f, halfLength * 0.94f);
					nextY = Mathf.Clamp(nextY, footingTop * 1.08f, height * WallCrestShare * 0.86f);

					float startWidth = width * (0.55f + 0.9f * Jagged(seed + step * 19 + 8));
					float endWidth = startWidth * (0.3f + 0.35f * Jagged(seed + step * 23 + 9));

					AddWallEmberSegment(glow, side * faceX, cursorZ, cursorY, nextZ, nextY, startWidth, endWidth);
					AddWallEmberSegment(core, side * (faceX + WallEmberFaceOffset), cursorZ, cursorY, nextZ, nextY, startWidth * 0.34f, endWidth * 0.34f);

					cursorZ = nextZ;
					cursorY = nextY;
				}
			}

			int poolCount = 2 + (int)(Jagged(face * 57 + 29) * 1.99f);
			for (int pool = 0; pool < poolCount; pool++)
			{
				int seed = face * 71 + pool * 23 + 41;
				float poolZ = -halfLength * 0.9f + size.Z * 0.9f * Jagged(seed);
				float poolY = footingTop * (0.06f + 0.42f * Jagged(seed + 1));
				float poolWidth = size.Z * (0.008f + 0.014f * Jagged(seed + 2));
				float poolHeight = height * (0.018f + 0.032f * Jagged(seed + 3));

				AddWallEmberPool(glow, side * footingX, poolZ, poolY, poolWidth, poolHeight, Jagged(seed + 4));
				AddWallEmberPool(core, side * (footingX + WallEmberFaceOffset), poolZ + poolWidth * 0.15f, poolY + poolHeight * 0.2f, poolWidth * 0.45f, poolHeight * 0.55f, Jagged(seed + 4));
			}
		}

		glowMesh = glow.Commit();
		coreMesh = core.Commit();
	}

	private void AddWallEmberSegment(SurfaceTool tool, float x, float zStart, float yStart, float zEnd, float yEnd, float startWidth, float endWidth)
	{
		float dz = zEnd - zStart;
		float dy = yEnd - yStart;
		float length = MathF.Sqrt(dz * dz + dy * dy);
		if (length < 0.001f) return;

		float perpendicularZ = -dy / length;
		float perpendicularY = dz / length;
		float startHalf = startWidth * 0.5f;
		float endHalf = endWidth * 0.5f;

		tool.SetNormal(new Vector3(MathF.Sign(x), 0f, 0f));
		AddWallEmberVertex(tool, new Vector3(x, yStart - perpendicularY * startHalf, zStart - perpendicularZ * startHalf));
		AddWallEmberVertex(tool, new Vector3(x, yStart + perpendicularY * startHalf, zStart + perpendicularZ * startHalf));
		AddWallEmberVertex(tool, new Vector3(x, yEnd + perpendicularY * endHalf, zEnd + perpendicularZ * endHalf));
		AddWallEmberVertex(tool, new Vector3(x, yStart - perpendicularY * startHalf, zStart - perpendicularZ * startHalf));
		AddWallEmberVertex(tool, new Vector3(x, yEnd + perpendicularY * endHalf, zEnd + perpendicularZ * endHalf));
		AddWallEmberVertex(tool, new Vector3(x, yEnd - perpendicularY * endHalf, zEnd - perpendicularZ * endHalf));
	}

	private void AddWallEmberPool(SurfaceTool tool, float x, float z, float yStart, float width, float height, float lean)
	{
		float half = width * 0.5f;
		float topHalf = half * (0.25f + 0.55f * lean);
		float topZ = z + (lean - 0.5f) * width;

		tool.SetNormal(new Vector3(MathF.Sign(x), 0f, 0f));
		AddWallEmberVertex(tool, new Vector3(x, yStart, z - half));
		AddWallEmberVertex(tool, new Vector3(x, yStart, z + half));
		AddWallEmberVertex(tool, new Vector3(x, yStart + height, topZ + topHalf));
		AddWallEmberVertex(tool, new Vector3(x, yStart, z - half));
		AddWallEmberVertex(tool, new Vector3(x, yStart + height, topZ + topHalf));
		AddWallEmberVertex(tool, new Vector3(x, yStart + height, topZ - topHalf));
	}

	private void AddWallEmberVertex(SurfaceTool tool, Vector3 position) => tool.AddVertex(position);

	private static float[] WallPlateEdges(float halfLength)
	{
		float[] edges = new float[WallPlateColumns + 1];
		float[] weights = new float[WallPlateColumns];
		float total = 0f;

		for (int index = 0; index < WallPlateColumns; index++)
		{
			weights[index] = 1f + 0.75f * Jagged(index * 7 + 3);
			total += weights[index];
		}

		float cursor = -halfLength;
		edges[0] = cursor;
		for (int index = 0; index < WallPlateColumns; index++)
		{
			cursor += 2f * halfLength * weights[index] / total;
			edges[index + 1] = cursor;
		}

		return edges;
	}

	private void AddWallBlock(SurfaceTool tool, float halfDepth, float yBottom, float topLow, float topHigh, float zStart, float zEnd, Color color)
	{
		tool.SetNormal(Vector3.Right);
		AddWallQuad(tool, new Vector3(halfDepth, yBottom, zStart), new Vector3(halfDepth, yBottom, zEnd), new Vector3(halfDepth, topHigh, zEnd), new Vector3(halfDepth, topLow, zStart), color);

		tool.SetNormal(Vector3.Left);
		AddWallQuad(tool, new Vector3(-halfDepth, yBottom, zEnd), new Vector3(-halfDepth, yBottom, zStart), new Vector3(-halfDepth, topLow, zStart), new Vector3(-halfDepth, topHigh, zEnd), color);

		tool.SetNormal(Vector3.Up);
		AddWallQuad(tool, new Vector3(-halfDepth, topLow, zStart), new Vector3(halfDepth, topLow, zStart), new Vector3(halfDepth, topHigh, zEnd), new Vector3(-halfDepth, topHigh, zEnd), color);

		tool.SetNormal(Vector3.Down);
		AddWallQuad(tool, new Vector3(-halfDepth, yBottom, zEnd), new Vector3(halfDepth, yBottom, zEnd), new Vector3(halfDepth, yBottom, zStart), new Vector3(-halfDepth, yBottom, zStart), color);

		tool.SetNormal(Vector3.Forward);
		AddWallQuad(tool, new Vector3(-halfDepth, yBottom, zStart), new Vector3(halfDepth, yBottom, zStart), new Vector3(halfDepth, topLow, zStart), new Vector3(-halfDepth, topLow, zStart), color);

		tool.SetNormal(Vector3.Back);
		AddWallQuad(tool, new Vector3(halfDepth, yBottom, zEnd), new Vector3(-halfDepth, yBottom, zEnd), new Vector3(-halfDepth, topHigh, zEnd), new Vector3(halfDepth, topHigh, zEnd), color);
	}

	private void AddWallQuad(SurfaceTool tool, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
	{
		tool.SetColor(color);
		tool.SetUV(new Vector2(0f, 0f));
		AddWallVertex(tool, a);
		tool.SetUV(new Vector2(1f, 0f));
		AddWallVertex(tool, b);
		tool.SetUV(new Vector2(1f, 1f));
		AddWallVertex(tool, c);
		tool.SetUV(new Vector2(0f, 1f));
		AddWallVertex(tool, d);
	}

	private void AddWallVertex(SurfaceTool tool, Vector3 position)
	{
		tool.AddVertex(position);

		int start = _wallVertexCount;
		_wallVertexCount += 1;
		if (_wallVertexCount % 4 != 0) return;

		tool.AddIndex(start - 3);
		tool.AddIndex(start - 2);
		tool.AddIndex(start - 1);
		tool.AddIndex(start - 3);
		tool.AddIndex(start - 1);
		tool.AddIndex(start);
	}

	private static float Jagged(int seed)
	{
		float value = MathF.Sin(seed * 12.9898f) * 43758.5453f;
		return value - MathF.Floor(value);
	}

	private void ApplyWallPose(float sinkProgress)
	{
		if (_wallPivot == null) return;

		float rise = Mathf.Clamp(_elapsedSeconds / WallRiseSeconds, 0f, 1f);
		float eased = 1f - (1f - rise) * (1f - rise);
		float sink = sinkProgress <= 0f ? 0f : sinkProgress * sinkProgress;

		_wallPivot.Position = new Vector3(0f, -_size.Y * (1f - eased) - _size.Y * 1.15f * sink, 0f);
		_wallSettled = rise >= 1f && sink <= 0f;

		float glowAlpha = Mathf.Clamp(rise * 1.4f, 0f, 1f) * (1f - sink);
		if (_wallEmberGlowMaterial != null)
			_wallEmberGlowMaterial.AlbedoColor = new Color(0f, 0f, 0f, glowAlpha);
		if (_wallEmberCoreMaterial != null)
			_wallEmberCoreMaterial.AlbedoColor = new Color(0f, 0f, 0f, glowAlpha);
	}

	private void ApplyAppearanceAlpha(float alpha)
	{
		float clampedAlpha = Mathf.Clamp(alpha, 0f, 1f);

		switch (_material)
		{
			case ShaderMaterial shaderMaterial:
			{
				Color baseColor = shaderMaterial.GetShaderParameter("base_color").AsColor();
				shaderMaterial.SetShaderParameter("base_color", new Color(baseColor.R, baseColor.G, baseColor.B, clampedAlpha));
				break;
			}
			case StandardMaterial3D standardMaterial:
				standardMaterial.AlbedoColor = new Color(standardMaterial.AlbedoColor.R, standardMaterial.AlbedoColor.G, standardMaterial.AlbedoColor.B, clampedAlpha);
				break;
		}
	}

	private void ApplyAppearanceEmission(float energy)
	{
		switch (_material)
		{
			case ShaderMaterial shaderMaterial:
				shaderMaterial.SetShaderParameter("emission_boost", MathF.Max(0f, energy));
				break;
			case StandardMaterial3D standardMaterial:
				standardMaterial.EmissionEnergyMultiplier = energy;
				break;
		}
	}

	public override void _Process(double delta)
	{
		float step = (float)delta;
		_elapsedSeconds += step;

		if (_isWall)
		{
			UpdateWall(step);
			return;
		}

		if (_leaving)
		{
			_fadeOutRemaining -= step;
			float leavingAlpha = Mathf.Clamp(_fadeOutRemaining / FadeOutSeconds, 0f, 1f) * MaximumAlpha;

			ApplyAppearanceAlpha(leavingAlpha);
			ApplyAppearanceEmission(_baseEmissionEnergy * leavingAlpha);

			if (_fadeOutRemaining <= 0f) Finish();
			return;
		}

		_remainingSeconds -= step;

		if (_remainingSeconds <= 0f)
		{
			Leave();
			return;
		}

		float emissionEnergy = ComputeEmissionEnergy();

		float alpha = FadeInSeconds <= 0f ? MaximumAlpha : Mathf.Min(MaximumAlpha, MaximumAlpha * (_elapsedSeconds / FadeInSeconds));
		if (_remainingSeconds < FadeOutSeconds) alpha = Mathf.Min(alpha, MaximumAlpha * (_remainingSeconds / FadeOutSeconds));

		// The glow is scaled by the same fade, so an effect that is fading out does not keep the brightest part of itself
		// lit until the frame it disappears.
		ApplyAppearanceEmission(emissionEnergy * alpha);

		if (Mathf.Abs(alpha - _lastAlpha) < 0.01f && Mathf.Abs(emissionEnergy - _lastEmissionEnergy) < 0.03f) return;

		_lastAlpha = alpha;
		_lastEmissionEnergy = emissionEnergy;
		ApplyAppearanceAlpha(alpha);
	}

	private void UpdateWall(float step)
	{
		if (_leaving)
		{
			_sinkElapsed += step;
			ApplyWallPose(Mathf.Clamp(_sinkElapsed / WallSinkSeconds, 0f, 1f));

			if (_sinkElapsed >= WallSinkSeconds) Finish();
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

		if (!_wallSettled) ApplyWallPose(0f);
	}

	/// <summary>
	///     Brightens and blinks the effect over its last second, so the ground it closes is seen to be about to open again
	///     instead of disappearing under a unit mid-turn. Nothing is rebuilt: only the emission multiplier of the material
	///     already on screen moves.
	/// </summary>
	private float ComputeEmissionEnergy()
	{
		float emissionEnergy = _baseEmissionEnergy;
		if (_remainingSeconds < ExpiryPulseSeconds)
		{
			float urgency = 1f - Mathf.Clamp(_remainingSeconds / ExpiryPulseSeconds, 0f, 1f);
			float rate = Mathf.Lerp(6f, 18f, urgency);
			emissionEnergy += MathF.Abs(MathF.Sin(_elapsedSeconds * rate)) * Mathf.Lerp(1f, 2.2f, urgency);
		}

		return emissionEnergy;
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

		_fadeOutRemaining = FadeOutSeconds;
	}

	private void Finish()
	{
		SetProcess(false);
		Finished?.Invoke(Handle);
		QueueFree();
	}
}
