using System;
using Godot;
using Realm.Client.Utils;

namespace Realm.Client.UI.InGame;

public sealed record ConsoleLayoutNodes(
	Control Owner,
	Func<Control?> BottomConsole,
	Func<Control?> ConsoleBackground,
	Func<UnitVitalsBars?> VitalsBars,
	Func<Control?> MinimapFrame,
	Func<Control?> MinimapControls,
	Func<Control?> PortraitFrame,
	Func<Control?> SelectionFrame,
	Func<UnitStatsPanel?> StatsPanel,
	Func<Control?> CommandFrame,
	Func<Control?> ChatPanel,
	Func<Control?> ResourceContainer,
	Func<Control?> ControlGroupsContainer,
	Func<Control?> CustomUIPanel);

public sealed class BottomConsoleLayout
{
	public const float BaseConsoleHeight = 240f;
	private const float BottomGapPixels = 2f;

	private const float ConsoleArtworkHeight = 240f;
	private const float PortraitSlotLeft = 370f;
	private const float PortraitSlotTop = 75f;
	private const float PortraitSlotRight = 515f;
	private const float PortraitSlotBottom = 195f;
	private const float PortraitNameHeight = 20f;

	public void Apply(ConsoleLayoutNodes nodes)
	{
		if (nodes.BottomConsole() is not { } bottomConsole) return;

		float viewportWidth = nodes.Owner.GetViewportRect().Size.X;
		if (viewportWidth <= 0f) viewportWidth = 1920f;
		float proportionalHeight = viewportWidth * (BaseConsoleHeight / 1920f);

		bottomConsole.OffsetBottom = 0;
		bottomConsole.OffsetTop = -Mathf.Round(proportionalHeight);

		if (nodes.ConsoleBackground() is { Material: ShaderMaterial mat })
		{
			mat.SetShaderParameter("u_console_size", new Vector2(viewportWidth, proportionalHeight));
		}

		nodes.VitalsBars()?.ApplyLayout(proportionalHeight);

		float s = proportionalHeight / 433f;
		float wLeft = 935f * s;
		float wRight = 912f * s;
		float bottomGap = BottomGapPixels / UIStyle.GetViewportPixelScale(nodes.Owner);

		Place(nodes.MinimapFrame(), s, 38f, 426f, 61f, 426f);
		Place(nodes.MinimapControls(), s, 438f, 534f, 64f, 424f);

		PlacePortrait(nodes, proportionalHeight);

		if (nodes.SelectionFrame() is { } selectionFrame)
		{
			Pin(selectionFrame);
			selectionFrame.OffsetLeft = Mathf.Round(wLeft + 140f * s);
			selectionFrame.OffsetRight = Mathf.Round(viewportWidth - wRight - 40f * s);
			selectionFrame.OffsetTop = Mathf.Round(165f * s);
			selectionFrame.OffsetBottom = Mathf.Round(415f * s);

			if (nodes.StatsPanel() is { } statsPanel)
			{
				float labelW = Mathf.Max(200f, selectionFrame.OffsetRight - selectionFrame.OffsetLeft - 20f);
				statsPanel.Root.CustomMinimumSize = new Vector2(labelW, 0);
			}
		}

		var inventoryFrame = nodes.Owner.GetNodeOrNull<PanelContainer>("BottomConsole/HBox/InventoryFrame");
		if (inventoryFrame != null)
		{
			Pin(inventoryFrame);
			float inventoryLeft = viewportWidth - (2752f - 1850f) * s;
			float inventoryRight = viewportWidth - (2752f - 2150f) * s;
			float inventoryTop = 170f * s;
			float inventoryBottom = proportionalHeight - bottomGap;
			var inventoryGrid = inventoryFrame.GetNodeOrNull<GridContainer>("InventoryGrid");
			Vector2 inventoryMinimum = inventoryGrid != null ? InventoryPanel.MeasureGrid(inventoryGrid) : Vector2.Zero;
			float inventoryWidth = MathF.Max(inventoryRight - inventoryLeft, inventoryMinimum.X);
			float inventoryHeight = inventoryMinimum.Y > 0f ? inventoryMinimum.Y : MathF.Max(inventoryBottom - inventoryTop, 0f);
			float inventoryCenter = (inventoryLeft + inventoryRight) * 0.5f;
			inventoryFrame.OffsetLeft = Mathf.Round(inventoryCenter - inventoryWidth * 0.5f);
			inventoryFrame.OffsetRight = Mathf.Round(inventoryCenter + inventoryWidth * 0.5f);
			inventoryFrame.OffsetBottom = inventoryBottom;
			inventoryFrame.OffsetTop = inventoryBottom - inventoryHeight;
		}

		if (nodes.CommandFrame() is { } commandFrame)
		{
			Pin(commandFrame);
			float commandLeft = viewportWidth - (2752f - 2250f) * s;
			float commandRight = viewportWidth - (2752f - 2725f) * s;
			float commandTop = 60f * s;
			float commandBottom = proportionalHeight - bottomGap;
			var commandGrid = commandFrame.GetNodeOrNull<GridContainer>("GridContainer");
			Vector2 commandMinimum = commandGrid != null ? CommandPanel.MeasureGrid(commandGrid) : Vector2.Zero;
			float commandWidth = MathF.Max(commandRight - commandLeft, commandMinimum.X);
			float commandHeight = commandMinimum.Y > 0f ? commandMinimum.Y : MathF.Max(commandBottom - commandTop, 0f);
			commandFrame.OffsetRight = Mathf.Round(commandRight);
			commandFrame.OffsetLeft = Mathf.Round(commandRight - commandWidth);
			commandFrame.OffsetBottom = commandBottom;
			commandFrame.OffsetTop = commandBottom - commandHeight;
		}

		if (nodes.ChatPanel() is { } chatPanel)
		{
			const float chatHeight = 240f;
			chatPanel.OffsetBottom = bottomConsole.OffsetTop - 15f;
			chatPanel.OffsetTop = chatPanel.OffsetBottom - chatHeight;
		}
	}

	public void ApplyHudScale(ConsoleLayoutNodes nodes, float scale)
	{
		if (nodes.ResourceContainer() is { } resourceContainer)
		{
			resourceContainer.PivotOffset = new Vector2(resourceContainer.Size.X / 2f, 0f);
			resourceContainer.Scale = new Vector2(scale, scale);
		}

		if (nodes.BottomConsole() is { } bottomConsole)
		{
			float width = bottomConsole.Size.X > 0 ? bottomConsole.Size.X : nodes.Owner.GetViewportRect().Size.X;
			float height = bottomConsole.Size.Y > 0 ? bottomConsole.Size.Y : BaseConsoleHeight;
			bottomConsole.PivotOffset = new Vector2(width / 2f, height);
			bottomConsole.Scale = new Vector2(scale, scale);
		}

		if (nodes.ChatPanel() is { } chatPanel)
		{
			chatPanel.PivotOffset = new Vector2(0f, chatPanel.Size.Y);
			chatPanel.Scale = new Vector2(scale, scale);
		}

		if (nodes.ControlGroupsContainer() is { } controlGroups)
		{
			controlGroups.PivotOffset = Vector2.Zero;
			controlGroups.Scale = new Vector2(scale, scale);
		}

		if (nodes.CustomUIPanel() is { } customUIPanel)
		{
			customUIPanel.PivotOffset = new Vector2(customUIPanel.Size.X, 0f);
			customUIPanel.Scale = new Vector2(scale, scale);
		}
	}

	private static void PlacePortrait(ConsoleLayoutNodes nodes, float proportionalHeight)
	{
		if (nodes.PortraitFrame() is not { } portraitFrame) return;

		float artworkScale = proportionalHeight / ConsoleArtworkHeight;
		Pin(portraitFrame);
		portraitFrame.OffsetLeft = Mathf.Round(PortraitSlotLeft * artworkScale);
		portraitFrame.OffsetRight = Mathf.Round(PortraitSlotRight * artworkScale);
		portraitFrame.OffsetTop = Mathf.Round(PortraitSlotTop * artworkScale);
		portraitFrame.OffsetBottom = Mathf.Round(PortraitSlotBottom * artworkScale);

		var portraitTexture = portraitFrame.GetNodeOrNull<TextureRect>("VBox/PortraitTexture");
		if (portraitTexture == null) return;

		float slotHeight = (PortraitSlotBottom - PortraitSlotTop - PortraitNameHeight) * artworkScale;
		float slotWidth = (PortraitSlotRight - PortraitSlotLeft) * artworkScale;
		float portraitSize = Mathf.Round(Mathf.Min(slotWidth, slotHeight));
		portraitTexture.CustomMinimumSize = new Vector2(portraitSize, portraitSize);
	}

	private static void Place(Control? control, float scale, float left, float right, float top, float bottom)
	{
		if (control == null) return;

		Pin(control);
		control.OffsetLeft = Mathf.Round(left * scale);
		control.OffsetRight = Mathf.Round(right * scale);
		control.OffsetTop = Mathf.Round(top * scale);
		control.OffsetBottom = Mathf.Round(bottom * scale);
	}

	private static void Pin(Control control)
	{
		control.AnchorLeft = 0;
		control.AnchorRight = 0;
		control.AnchorTop = 0;
		control.AnchorBottom = 0;
	}
}
