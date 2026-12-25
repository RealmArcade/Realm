using System;
using Godot;
using Realm.Client.Core;

namespace Realm.Client.VFX;

[GlobalClass]
public partial class GroundArea3D : Node3D
{
	private const float GroundLift = 0.12f;
	private const float FillAlpha = 0.42f;
	private const float FadeOutSeconds = 0.25f;

	private ImmediateMesh _immediateMesh = null!;
	private StandardMaterial3D _material = null!;
	private Color _fillColor = Colors.Red;
	private float _duration = 1f;
	private float _elapsedSeconds;

	public static GroundArea3D Create(
		GameHost host,
		System.Numerics.Vector2 boundsMin,
		System.Numerics.Vector2 boundsMax,
		float innerRadius,
		float outerRadius,
		Color color,
		float duration)
	{
		var area = new GroundArea3D
		{
			Name = "GroundArea3D",
			_fillColor = color,
			_duration = duration
		};

		host.AddChild(area);
		area.Initialize(host, boundsMin, boundsMax, innerRadius, outerRadius);
		return area;
	}

	private void Initialize(
		GameHost host,
		System.Numerics.Vector2 boundsMin,
		System.Numerics.Vector2 boundsMax,
		float innerRadius,
		float outerRadius)
	{
		_elapsedSeconds = 0f;
		_immediateMesh = new ImmediateMesh();
		var meshInstance = new MeshInstance3D
		{
			Name = "GroundAreaMesh",
			Mesh = _immediateMesh,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			GIMode = GeometryInstance3D.GIModeEnum.Disabled
		};

		_material = new StandardMaterial3D
		{
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(_fillColor.R, _fillColor.G, _fillColor.B, FillAlpha)
		};

		meshInstance.MaterialOverride = _material;
		AddChild(meshInstance);

		BuildMesh(host, boundsMin, boundsMax, innerRadius, outerRadius);
		SetProcess(true);
	}

	private void BuildMesh(
		GameHost host,
		System.Numerics.Vector2 boundsMin,
		System.Numerics.Vector2 boundsMax,
		float innerRadius,
		float outerRadius)
	{
		float safeInner = MathF.Max(0f, MathF.Min(innerRadius, outerRadius - 0.05f));
		if (outerRadius <= safeInner + 0.001f) return;

		var center = new System.Numerics.Vector2((boundsMin.X + boundsMax.X) * 0.5f, (boundsMin.Y + boundsMax.Y) * 0.5f);
		int segments = Math.Clamp((int)MathF.Ceiling(outerRadius * 1.2f), 24, 96);
		int rings = Math.Clamp((int)MathF.Ceiling((outerRadius - safeInner) / 2f), 2, 32);

		_immediateMesh.ClearSurfaces();
		_immediateMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, _material);

		for (int ring = 0; ring < rings; ring++)
		{
			float radius0 = Mathf.Lerp(safeInner, outerRadius, (float)ring / rings);
			float radius1 = Mathf.Lerp(safeInner, outerRadius, (float)(ring + 1) / rings);

			for (int segment = 0; segment < segments; segment++)
			{
				float angle0 = MathF.Tau * segment / segments;
				float angle1 = MathF.Tau * (segment + 1) / segments;

				if (!TryGroundPoint(host, center, boundsMin, boundsMax, radius0, angle0, out Vector3 inner0)) continue;
				if (!TryGroundPoint(host, center, boundsMin, boundsMax, radius0, angle1, out Vector3 inner1)) continue;
				if (!TryGroundPoint(host, center, boundsMin, boundsMax, radius1, angle0, out Vector3 outer0)) continue;
				if (!TryGroundPoint(host, center, boundsMin, boundsMax, radius1, angle1, out Vector3 outer1)) continue;

				AddVertex(inner0);
				AddVertex(outer0);
				AddVertex(inner1);

				AddVertex(inner1);
				AddVertex(outer0);
				AddVertex(outer1);
			}
		}

		_immediateMesh.SurfaceEnd();
	}

	private static bool TryGroundPoint(
		GameHost host,
		System.Numerics.Vector2 center,
		System.Numerics.Vector2 boundsMin,
		System.Numerics.Vector2 boundsMax,
		float radius,
		float angle,
		out Vector3 groundPoint)
	{
		float worldX = center.X + MathF.Cos(angle) * radius;
		float worldZ = center.Y + MathF.Sin(angle) * radius;
		groundPoint = default;
		if (worldX < boundsMin.X || worldX > boundsMax.X || worldZ < boundsMin.Y || worldZ > boundsMax.Y) return false;

		float terrainY = host.GetTerrainHeightAt(new Vector3(worldX, 0f, worldZ));
		groundPoint = new Vector3(worldX, terrainY + GroundLift, worldZ);
		return true;
	}

	private void AddVertex(Vector3 worldPoint)
	{
		_immediateMesh.SurfaceAddVertex(ToLocal(worldPoint));
	}

	/// <summary>Stops drawing the fill now, without waiting for its duration to end.</summary>
	public void Dismiss()
	{
		GetParent()?.RemoveChild(this);
		QueueFree();
	}

	public override void _Process(double delta)
	{
		_elapsedSeconds += (float)delta;
		if (_duration <= 0f || _elapsedSeconds >= _duration)
		{
			QueueFree();
			return;
		}

		float remaining = _duration - _elapsedSeconds;
		float alpha = remaining < FadeOutSeconds ? FillAlpha * (remaining / FadeOutSeconds) : FillAlpha;
		_material.AlbedoColor = new Color(_fillColor.R, _fillColor.G, _fillColor.B, alpha);
	}
}
