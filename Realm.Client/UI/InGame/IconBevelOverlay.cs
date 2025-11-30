using Godot;

namespace Realm.Client.UI.InGame;

public partial class IconBevelOverlay : Control
{
	private static readonly Color OuterColor = new(0.02f, 0.02f, 0.03f, 0.85f);
	private static readonly Color HighlightColor = new(0.78f, 0.68f, 0.48f, 0.9f);
	private static readonly Color ShadowColor = new(0.04f, 0.04f, 0.06f, 0.9f);

	public IconBevelOverlay()
	{
		Name = "BevelOverlay";
		MouseFilter = MouseFilterEnum.Ignore;
		SetAnchorsPreset(LayoutPreset.FullRect);
		Resized += QueueRedraw;
	}

	public override void _Draw()
	{
		float w = Size.X;
		float h = Size.Y;
		if (w < 4f || h < 4f) return;

		DrawRect(new Rect2(0f, 0f, w, 1f), OuterColor);
		DrawRect(new Rect2(0f, h - 1f, w, 1f), OuterColor);
		DrawRect(new Rect2(0f, 1f, 1f, h - 2f), OuterColor);
		DrawRect(new Rect2(w - 1f, 1f, 1f, h - 2f), OuterColor);

		DrawRect(new Rect2(1f, 1f, w - 2f, 1f), HighlightColor);
		DrawRect(new Rect2(1f, 2f, 1f, h - 3f), HighlightColor);
		DrawRect(new Rect2(1f, h - 2f, w - 2f, 1f), ShadowColor);
		DrawRect(new Rect2(w - 2f, 2f, 1f, h - 3f), ShadowColor);
	}
}
