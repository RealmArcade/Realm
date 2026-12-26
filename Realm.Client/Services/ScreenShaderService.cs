using System;
using System.IO;
using Godot;
using Realm.Client.Core;
using Realm.Shared.Metadata;

namespace Realm.Client.Services;

public class ScreenShaderService : IDisposable
{
	public const string WorldLayerName = "ScreenShaderWorldLayer";
	public const string HudLayerName = "ScreenShaderHudLayer";

	private const int WorldLayerOrder = 0;
	private const int HudLayerOrder = 128;

	private CanvasLayer? _worldLayer;
	private CanvasLayer? _hudLayer;

	public bool HasWorldShader => IsLayerValid(_worldLayer);
	public bool HasHudShader => IsLayerValid(_hudLayer);
	public string AppliedWorldShaderPath { get; private set; } = string.Empty;
	public string AppliedHudShaderPath { get; private set; } = string.Empty;

	public void ApplyForMap(GameHost? host, string mapDirectory, MapInfoMetadata? properties)
	{
		Clear();
		if (host == null || !GodotObject.IsInstanceValid(host)) return;
		if (string.IsNullOrWhiteSpace(mapDirectory) || properties == null) return;

		_worldLayer = CreateOverlayLayer(host, mapDirectory, properties.WorldShader, WorldLayerName, WorldLayerOrder, out string worldPath);
		AppliedWorldShaderPath = worldPath;

		_hudLayer = CreateOverlayLayer(host, mapDirectory, properties.HudShader, HudLayerName, HudLayerOrder, out string hudPath);
		AppliedHudShaderPath = hudPath;
	}

	public void Clear()
	{
		FreeLayer(_worldLayer);
		_worldLayer = null;
		FreeLayer(_hudLayer);
		_hudLayer = null;
		AppliedWorldShaderPath = string.Empty;
		AppliedHudShaderPath = string.Empty;
	}

	public void Dispose()
	{
		Clear();
	}

	private static CanvasLayer? CreateOverlayLayer(GameHost host, string mapDirectory, string? relativeShaderPath, string layerName, int layerOrder, out string resolvedShaderPath)
	{
		resolvedShaderPath = string.Empty;
		if (string.IsNullOrWhiteSpace(relativeShaderPath)) return null;

		string fullPath = ResolveShaderFullPath(mapDirectory, relativeShaderPath);
		if (string.IsNullOrEmpty(fullPath))
		{
			GD.PushWarning($"[ScreenShader] '{relativeShaderPath}' was not found in the map folder '{mapDirectory}'. The screen shader '{layerName}' is skipped.");
			return null;
		}

		string shaderCode;
		try
		{
			shaderCode = File.ReadAllText(fullPath);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[ScreenShader] Could not read '{fullPath}': {exception.Message}");
			return null;
		}

		var shader = new Shader { Code = shaderCode };
		var material = new ShaderMaterial { Shader = shader };
		var layer = new CanvasLayer { Name = layerName, Layer = layerOrder };
		var canvas = new ColorRect
		{
			Name = layerName + "Canvas",
			Color = Colors.White,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Material = material
		};
		canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		layer.AddChild(canvas);
		host.AddChild(layer);
		resolvedShaderPath = fullPath;
		return layer;
	}

	private static string ResolveShaderFullPath(string mapDirectory, string relativeShaderPath)
	{
		string normalized = relativeShaderPath.Replace('\\', '/').Trim();
		if (normalized.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
		{
			string globalized = ProjectSettings.GlobalizePath(normalized);
			if (File.Exists(globalized)) return globalized;
			normalized = normalized.Substring("res://".Length).TrimStart('/');
		}

		string fileName = Path.GetFileName(normalized);
		string[] candidates =
		{
			Path.Combine(mapDirectory, normalized.Replace('/', Path.DirectorySeparatorChar)),
			Path.Combine(mapDirectory, "Assets", "shaders", fileName),
			Path.Combine(mapDirectory, "Assets", fileName)
		};

		foreach (string candidate in candidates)
		{
			if (File.Exists(candidate)) return candidate;
		}

		return string.Empty;
	}

	private static bool IsLayerValid(CanvasLayer? layer)
	{
		return layer != null && GodotObject.IsInstanceValid(layer);
	}

	private static void FreeLayer(CanvasLayer? layer)
	{
		if (!IsLayerValid(layer) || layer == null) return;
		Node? parent = layer.GetParent();
		parent?.RemoveChild(layer);
		layer.QueueFree();
	}
}
