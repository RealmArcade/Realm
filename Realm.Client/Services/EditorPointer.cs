using Godot;

namespace Realm.Client.Services;

public interface IEditorPointerSource
{
	Vector2 GetPosition();
}

public class ViewportEditorPointerSource : IEditorPointerSource
{
	public Vector2 GetPosition()
	{
		Viewport? viewport = GameContext.Host?.GetViewport();
		return viewport != null ? viewport.GetMousePosition() : Vector2.Zero;
	}
}

public static class EditorPointer
{
	private static IEditorPointerSource _source = new ViewportEditorPointerSource();

	public static Vector2 Position => _source.GetPosition();

	public static void SetSource(IEditorPointerSource source)
	{
		_source = source;
	}

	public static void Reset()
	{
		_source = new ViewportEditorPointerSource();
	}
}
