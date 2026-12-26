using System;
using Godot;

namespace Realm.Client.Testing;

[GlobalClass]
public partial class TerrainTutorialOverlay : Control
{
	public Vector2 PointerPosition { get; set; }

	public float ClickPulse { get; set; }

	public string LabelText { get; set; } = string.Empty;

	public float LabelRemaining { get; set; }

	public override void _Draw()
	{
		DrawPointer();
		DrawShortcutLabel();
	}

	private void DrawPointer()
	{
		Color outer = new(1f, 1f, 1f, 0.95f);
		Color inner = new(0.08f, 0.08f, 0.08f, 0.95f);
		DrawCircle(PointerPosition, 10f, outer);
		DrawCircle(PointerPosition, 7f, inner);
		DrawLine(PointerPosition + new Vector2(-16f, 0f), PointerPosition + new Vector2(-4f, 0f), outer, 2f);
		DrawLine(PointerPosition + new Vector2(4f, 0f), PointerPosition + new Vector2(16f, 0f), outer, 2f);
		DrawLine(PointerPosition + new Vector2(0f, -16f), PointerPosition + new Vector2(0f, -4f), outer, 2f);
		DrawLine(PointerPosition + new Vector2(0f, 4f), PointerPosition + new Vector2(0f, 16f), outer, 2f);
		if (ClickPulse > 0.01f)
		{
			float pulseRadius = 14f + (1f - ClickPulse) * 26f;
			DrawArc(PointerPosition, pulseRadius, 0f, Mathf.Tau, 32, new Color(0.95f, 0.85f, 0.35f, ClickPulse), 3f);
		}
	}

	private void DrawShortcutLabel()
	{
		if (LabelRemaining <= 0.01f || string.IsNullOrWhiteSpace(LabelText))
		{
			return;
		}

		Font font = ThemeDB.FallbackFont;
		const int fontSize = 24;
		Vector2 textSize = font.GetStringSize(LabelText, HorizontalAlignment.Left, -1f, fontSize);
		float alpha = Mathf.Clamp(LabelRemaining / 0.75f, 0f, 1f);
		Vector2 viewportSize = Size;
		Vector2 boxSize = textSize + new Vector2(36f, 24f);
		Vector2 rectPosition = new(MathF.Round((viewportSize.X - boxSize.X) * 0.5f), 66f);
		var rect = new Rect2(rectPosition, boxSize);
		DrawRect(rect, new Color(0.05f, 0.05f, 0.07f, 0.78f * alpha));
		DrawRect(rect, new Color(0.95f, 0.85f, 0.35f, 0.9f * alpha), false, 2f);
		float textTop = rect.Position.Y + (rect.Size.Y - textSize.Y) * 0.5f;
		float baselineY = textTop + font.GetAscent(fontSize);
		DrawString(font, new Vector2(rect.Position.X, baselineY), LabelText, HorizontalAlignment.Center, rect.Size.X, fontSize, new Color(1f, 1f, 1f, alpha));
	}
}
