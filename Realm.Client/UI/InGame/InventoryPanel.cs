using Realm.Client.Services;
using Realm.Client.Utils;
using System;
using Godot;
using Realm.Client.Core;
using Realm.Ecs;
using Realm.Shared.Abilities;
using Realm.Shared.Metadata;

namespace Realm.Client.UI.InGame;

public class InventoryPanel
{
	private const int InventorySlotCount = 6;
	private const float ReferenceConsoleHeight = 320f;
	private const float SlotIconPixels = 76f;

	private struct SlotControls
	{
		public Control SlotRoot;
		public Panel BlackTile;
		public Label LockLabel;
		public Button ItemButton;
		public Label CountLabel;
		public string? LastItemId;
		public int LastCount;
		public int LastTotal;
		public bool LastIsCarriedConsumable;
	}

	private struct ItemSlotData
	{
		public string ItemId;
		public int Count;
		public int Total;

		public bool IsCarriedConsumable;
	}

	private readonly GridContainer _inventoryGrid = null!;
	private readonly SlotControls[] _slots = new SlotControls[InventorySlotCount];
	private float _slotIconSize = SlotIconPixels;
	private float _slotOuterSize = SlotIconPixels;

	private struct SlotStyles
	{
		public StyleBoxFlat BlackTile;
		public StyleBoxFlat LockedTile;
		public StyleBoxFlat Normal;
		public StyleBoxFlat Hover;
		public StyleBoxFlat Pressed;
		public StyleBoxEmpty Focus;
	}

	private static SlotStyles? s_styles;
	private SlotStyles _styles;

	private Entity _lastFocusedEntity = Entity.Null;
	private int _lastFocusIdx = -1;
	private int _currentFocusIdx = 0;
	private bool _lastVisible = false;
	private int _lastItemCount = -1;
	private int _lastUsableSlots = -1;
	private readonly ItemSlotData[] _lastItemSlots = new ItemSlotData[InventorySlotCount];
	private readonly ItemSlotData[] _scratchItems = new ItemSlotData[InventorySlotCount];

	public InventoryPanel(GridContainer inventoryGrid)
	{
		_inventoryGrid = inventoryGrid;
		if (_inventoryGrid == null) return;

		_styles = EnsureStyles();
		_slotIconSize = ResolveSlotIconSize(_inventoryGrid);
		_slotOuterSize = _slotIconSize;
		InitializeSlots(_styles);
	}

	private static float ResolveSlotIconSize(Control control)
	{
		float viewportWidth = control.GetViewportRect().Size.X;
		if (viewportWidth <= 0f) viewportWidth = 1920f;
		float consoleHeight = viewportWidth * (BottomConsoleLayout.BaseConsoleHeight / 1920f);
		return MathF.Max(1f, consoleHeight * (SlotIconPixels / ReferenceConsoleHeight));
	}

	public void RefreshViewportScale()
	{
		if (_inventoryGrid == null) return;

		float iconSize = ResolveSlotIconSize(_inventoryGrid);
		float outerSize = iconSize;
		if (Mathf.IsEqualApprox(iconSize, _slotIconSize) && Mathf.IsEqualApprox(outerSize, _slotOuterSize)) return;

		_slotIconSize = iconSize;
		_slotOuterSize = outerSize;
		int iconMaxWidth = Mathf.RoundToInt(iconSize);
		for (int i = 0; i < _slots.Length; i++)
		{
			if (_slots[i].SlotRoot == null) continue;

			_slots[i].SlotRoot.CustomMinimumSize = new Vector2(outerSize, outerSize);
			_slots[i].ItemButton.CustomMinimumSize = new Vector2(outerSize, outerSize);
			_slots[i].ItemButton.AddThemeConstantOverride("icon_max_width", iconMaxWidth);
		}
	}

	private static SlotStyles EnsureStyles()
	{
		if (s_styles.HasValue) return s_styles.Value;

		var blackTile = UIStyle.CreateButtonPlate(
			new Color(0.04f, 0.04f, 0.06f, 0.35f),
			new Color(UIStyle.ColorBronze.R, UIStyle.ColorBronze.G, UIStyle.ColorBronze.B, 0.25f),
			3,
			0);

		var lockedTile = UIStyle.CreateButtonPlate(
			new Color(0.015f, 0.015f, 0.02f, 0.7f),
			new Color(UIStyle.ColorBronze.R, UIStyle.ColorBronze.G, UIStyle.ColorBronze.B, 0.08f),
			3,
			0);

		var styles = new SlotStyles
		{
			BlackTile = blackTile,
			LockedTile = lockedTile,
			Normal = CreateSlotButtonStyle(false, false),
			Hover = CreateSlotButtonStyle(true, false),
			Pressed = CreateSlotButtonStyle(false, true),
			Focus = new StyleBoxEmpty()
		};
		s_styles = styles;
		return styles;
	}

	private static StyleBoxFlat CreateSlotButtonStyle(bool isHover, bool isPressed)
	{
		StyleBoxFlat style = UIStyle.CreateHUDButtonStyle(isHover, isPressed);
		style.SetBorderWidthAll(0);
		style.ContentMarginLeft = 0;
		style.ContentMarginRight = 0;
		style.ContentMarginTop = 0;
		style.ContentMarginBottom = 0;
		return style;
	}

	public static Vector2 MeasureGrid(GridContainer grid)
	{
		int columns = Math.Max(1, grid.Columns);
		int rows = (InventorySlotCount + columns - 1) / columns;
		int horizontalSeparation = Math.Max(0, grid.GetThemeConstant("h_separation"));
		int verticalSeparation = Math.Max(0, grid.GetThemeConstant("v_separation"));
		float outerSize = ResolveSlotIconSize(grid);
		return new Vector2(
			columns * outerSize + (columns - 1) * horizontalSeparation,
			rows * outerSize + (rows - 1) * verticalSeparation);
	}

	private void InitializeSlots(SlotStyles styles)
	{
		foreach (Node child in _inventoryGrid.GetChildren())
		{
			child.QueueFree();
		}

		for (int i = 0; i < InventorySlotCount; i++)
		{
			var slotRoot = new Control();
			slotRoot.Name = $"Slot_{i}";
			slotRoot.CustomMinimumSize = new Vector2(_slotOuterSize, _slotOuterSize);
			slotRoot.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			slotRoot.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
			slotRoot.Visible = false;

			var blackTile = new Panel();
			blackTile.Name = "Tile_Panel";
			blackTile.AddThemeStyleboxOverride("panel", styles.BlackTile);
			blackTile.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			blackTile.MouseFilter = Control.MouseFilterEnum.Ignore;
			slotRoot.AddChild(blackTile);

			var btn = new RichTooltipButton();
			btn.Name = "Btn_Button";
			btn.Flat = false;
			btn.ExpandIcon = true;
			btn.CustomMinimumSize = new Vector2(_slotOuterSize, _slotOuterSize);
			btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			btn.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
			btn.FocusMode = Control.FocusModeEnum.None;
			btn.ClipContents = true;
			btn.AddThemeConstantOverride("icon_max_width", Mathf.RoundToInt(_slotIconSize));

			btn.AddThemeStyleboxOverride("normal", styles.Normal);
			btn.AddThemeStyleboxOverride("hover", styles.Hover);
			btn.AddThemeStyleboxOverride("pressed", styles.Pressed);
			btn.AddThemeStyleboxOverride("focus", styles.Focus);
			btn.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			ButtonPressFeedback.Attach(btn);

			var countLabel = new Label();
			countLabel.Name = "CountLabel_Label";
			countLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
			countLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			countLabel.HorizontalAlignment = HorizontalAlignment.Right;
			countLabel.VerticalAlignment = VerticalAlignment.Bottom;
			countLabel.Modulate = new Color(1f, 1f, 1f, 0.7f);
			countLabel.AddThemeFontSizeOverride("font_size", 12);
			countLabel.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.8f));
			countLabel.AddThemeConstantOverride("outline_size", 3);
			btn.AddChild(countLabel);

			slotRoot.AddChild(btn);

			var lockLabel = new Label();
			lockLabel.Name = "LockedLabel_Label";
			lockLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
			lockLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
			lockLabel.HorizontalAlignment = HorizontalAlignment.Center;
			lockLabel.VerticalAlignment = VerticalAlignment.Center;
			lockLabel.Text = UnicodeIcons.LOCK;
			lockLabel.Modulate = new Color(1f, 1f, 1f, 0.55f);
			if (UIStyle.FontAwesome != null) lockLabel.AddThemeFontOverride("font", UIStyle.FontAwesome);
			lockLabel.AddThemeFontSizeOverride("font_size", 16);
			lockLabel.Visible = false;
			slotRoot.AddChild(lockLabel);
			slotRoot.AddChild(new IconBevelOverlay());

			_inventoryGrid.AddChild(slotRoot);

			int slotIndex = i;
			btn.Pressed += () => OnSlotPressed(slotIndex);
			btn.GuiInput += @event => OnSlotGuiInput(slotIndex, @event);

			_slots[i] = new SlotControls
			{
				SlotRoot = slotRoot,
				BlackTile = blackTile,
				LockLabel = lockLabel,
				ItemButton = btn,
				CountLabel = countLabel,
				LastItemId = null,
				LastCount = -1,
				LastTotal = -1,
				LastIsCarriedConsumable = false
			};
		}
	}

	private void OnSlotPressed(int slotIndex)
	{
		string? itemId = _slots[slotIndex].LastItemId;
		if (string.IsNullOrEmpty(itemId)) return;

		if (GameContext.Host is not { } host) return;

		if (host.ActiveSpellTargeting is { Length: > 0 } armed
			&& host.GetAbilityDefinition(armed)?.TargetType == TargetType.Item)
		{
			if (!_slots[slotIndex].LastIsCarriedConsumable)
			{
				host.CastSpellOnInventorySlot(armed, slotIndex);
			}
			return;
		}

		if (_slots[slotIndex].LastIsCarriedConsumable) return;

		var selected = host.SelectedUnits;
		int focusIdx = _currentFocusIdx;
		if (selected.Count > focusIdx && GameContext.PerspectiveFilter.CanControl(selected[focusIdx].Player))
		{
			host.UseItem(selected[focusIdx], itemId);
		}
	}

	private void OnSlotGuiInput(int slotIndex, InputEvent @event)
	{
		if (@event is not InputEventMouseButton mouseButton) return;
		if (mouseButton.ButtonIndex != MouseButton.Right || !mouseButton.Pressed) return;
		if (GameContext.Host is not { } host) return;

		if (host.ActiveSpellTargeting is { Length: > 0 } armed
			&& host.GetAbilityDefinition(armed)?.TargetType == TargetType.Item)
		{
			host.ClearTargetingModes();
			Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
			_slots[slotIndex].ItemButton.AcceptEvent();
			return;
		}

		if (_slots[slotIndex].LastIsCarriedConsumable) return;

		string? itemId = _slots[slotIndex].LastItemId;
		if (string.IsNullOrEmpty(itemId)) return;

		var selected = host.SelectedUnits;
		int focusIdx = _currentFocusIdx;
		if (selected.Count <= focusIdx) return;
		if (!GameContext.PerspectiveFilter.CanControl(selected[focusIdx].Player)) return;

		host.EnterItemDropTargeting(itemId, _slots[slotIndex].LastCount);
		_slots[slotIndex].ItemButton.AcceptEvent();
	}

	public void Update(InGameHUDViewModel viewModel)
	{
		if (_inventoryGrid == null) return;

		if (viewModel.SelectedUnits.Count == 0)
		{
			HideAllSlots();
			return;
		}

		int focusIdx = viewModel.CycleSelectionIndex;
		if (focusIdx < 0 || focusIdx >= viewModel.SelectedUnits.Count) focusIdx = 0;
		var focusedUnit = viewModel.SelectedUnits[focusIdx];

		int carriedConsumableCount = focusedUnit.CarriedConsumables?.Count ?? 0;
		bool showsNothing = (focusedUnit.InventoryItems == null || focusedUnit.InventoryItems.Count == 0) && carriedConsumableCount == 0;
		if (focusedUnit.IsBuilding && !focusedUnit.HasInventory && showsNothing)
		{
			HideAllSlots();
			return;
		}

		_currentFocusIdx = focusIdx;
		int usableSlots = UsableSlotsOf(focusedUnit);

		int currentItemCount = 0;
		if (focusedUnit.InventoryItems != null)
		{
			for (int slotIndex = 0; slotIndex < focusedUnit.InventoryItems.Count; slotIndex++)
			{
				if (currentItemCount >= InventorySlotCount) break;

				CarriedItemInfo carried = focusedUnit.InventoryItems[slotIndex];
				if (carried.Count <= 0) continue;

				_scratchItems[currentItemCount] = new ItemSlotData
				{
					ItemId = carried.ItemId,
					Count = carried.Count,
					Total = TotalCarriedOf(focusedUnit, carried.ItemId)
				};
				currentItemCount++;
			}
		}

		if (focusedUnit.CarriedConsumables != null)
		{
			foreach (CarriedConsumableInfo carried in focusedUnit.CarriedConsumables)
			{
				if (currentItemCount >= InventorySlotCount) break;
				if (string.IsNullOrEmpty(carried.DefinitionId)) continue;

				_scratchItems[currentItemCount] = new ItemSlotData { ItemId = carried.DefinitionId, Count = 1, IsCarriedConsumable = true };
				currentItemCount++;
			}
		}

		bool dirty = !_lastVisible || focusedUnit.Entity != _lastFocusedEntity || focusIdx != _lastFocusIdx
			|| currentItemCount != _lastItemCount || usableSlots != _lastUsableSlots;
		if (!dirty)
		{
			for (int i = 0; i < currentItemCount; i++)
			{
				if (_scratchItems[i].ItemId != _lastItemSlots[i].ItemId
				    || _scratchItems[i].Count != _lastItemSlots[i].Count
				    || _scratchItems[i].Total != _lastItemSlots[i].Total
				    || _scratchItems[i].IsCarriedConsumable != _lastItemSlots[i].IsCarriedConsumable)
				{
					dirty = true;
					break;
				}
			}
		}

		if (!dirty) return;

		_lastVisible = true;
		_lastFocusedEntity = focusedUnit.Entity;
		_lastFocusIdx = focusIdx;
		_lastItemCount = currentItemCount;
		_lastUsableSlots = usableSlots;

		for (int i = 0; i < InventorySlotCount; i++)
		{
			_slots[i].SlotRoot.Visible = true;
			bool locked = i >= usableSlots;

			if (i < currentItemCount && !locked)
			{
				var itemData = _scratchItems[i];
				_lastItemSlots[i] = itemData;

				if (_slots[i].LastItemId != itemData.ItemId || _slots[i].LastCount != itemData.Count || _slots[i].LastTotal != itemData.Total || _slots[i].LastIsCarriedConsumable != itemData.IsCarriedConsumable)
				{
					UpdateItemSlot(i, itemData);
				}

				_slots[i].BlackTile.Visible = false;
				_slots[i].ItemButton.Visible = true;
				_slots[i].LockLabel.Visible = false;
			}
			else
			{
				_lastItemSlots[i] = default;
				_slots[i].LastItemId = null;
				_slots[i].LastCount = -1;
				_slots[i].LastTotal = -1;
				_slots[i].LastIsCarriedConsumable = false;

				_slots[i].BlackTile.Visible = true;
				_slots[i].BlackTile.AddThemeStyleboxOverride("panel", locked ? _styles.LockedTile : _styles.BlackTile);
				_slots[i].ItemButton.Visible = false;
				_slots[i].LockLabel.Visible = locked;
			}
		}
	}

	private static int UsableSlotsOf(SelectedUnitInfo focusedUnit)
	{
		if (!focusedUnit.HasInventory) return InventorySlotCount;

		return Math.Clamp(focusedUnit.UsableInventorySlots, 0, InventorySlotCount);
	}

	private static int TotalCarriedOf(SelectedUnitInfo focusedUnit, string itemId)
	{
		int total = 0;
		if (focusedUnit.InventoryItems == null) return total;

		for (int slotIndex = 0; slotIndex < focusedUnit.InventoryItems.Count; slotIndex++)
		{
			CarriedItemInfo carried = focusedUnit.InventoryItems[slotIndex];
			if (!string.Equals(carried.ItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;

			total += carried.Count;
		}

		return total;
	}

	private void UpdateItemSlot(int index, ItemSlotData itemData)
	{
		ref var slot = ref _slots[index];
		slot.LastItemId = itemData.ItemId;
		slot.LastCount = itemData.Count;
		slot.LastTotal = itemData.Total;
		slot.LastIsCarriedConsumable = itemData.IsCarriedConsumable;

		if (itemData.IsCarriedConsumable)
		{
			RenderCarriedConsumable(ref slot, itemData.ItemId);
			return;
		}

		string name = itemData.ItemId.ToUpper();
		string desc = "Item";
		string iconPath = "res://Assets/UI/alliance_flag.webp";

		if (GameHost.ItemRegistry.TryGetValue(itemData.ItemId, out var itemMeta))
		{
			if (!string.IsNullOrEmpty(itemMeta.Name)) name = MapText.TranslateName(itemMeta.Name);
			if (!string.IsNullOrEmpty(itemMeta.Description)) desc = MapText.Translate(itemMeta.Description);
			if (!string.IsNullOrEmpty(itemMeta.IconPath)) iconPath = itemMeta.IconPath;
		}

		string statBlock = TooltipStatBlock.ForItem(itemMeta, itemData.Total);
		string rawTooltip = string.Format(TranslationServer.Translate("{0}\n{1}"), name, desc);
		if (statBlock.Length > 0) rawTooltip += "\n" + statBlock;

		slot.ItemButton.Icon = !string.IsNullOrEmpty(iconPath) ? RtexIconLoader.Load(iconPath) : null;
		slot.ItemButton.TooltipText = TooltipTemplate.Resolve(
			rawTooltip,
			TooltipContext.ForUnit(_lastFocusedEntity));
		slot.CountLabel.Text = itemData.Count > 1 ? itemData.Count.ToString() : string.Empty;
	}

	private void RenderCarriedConsumable(ref SlotControls slot, string definitionId)
	{
		string name = definitionId.ToUpper();
		string iconPath = "res://Assets/UI/alliance_flag.webp";
		string tooltip = string.Empty;

		var registry = GameContext.RegistryService;
		ItemMetadata? consumable = registry?.GetConsumable(definitionId);
		if (consumable != null)
		{
			AbilityDefinition? card = registry?.GetAbilityDefinition(consumable.CardId);
			if (card != null)
			{
				if (!string.IsNullOrEmpty(card.DisplayName)) name = MapText.TranslateName(card.DisplayName);
				if (!string.IsNullOrEmpty(card.IconPath)) iconPath = card.IconPath;
				tooltip = MapText.TranslateTemplate(card.TooltipTemplate);
			}
		}

		if (tooltip.Length == 0) tooltip = $"{name}\n{TranslationServer.Translate("CARRIED")}";

		slot.ItemButton.Icon = RtexIconLoader.Load(iconPath);
		slot.ItemButton.TooltipText = TooltipTemplate.Resolve(tooltip, TooltipContext.ForAbility(_lastFocusedEntity, consumable?.CardId));
		slot.CountLabel.Text = string.Empty;
	}

	private void HideAllSlots()
	{
		if (!_lastVisible) return;

		_lastVisible = false;
		_lastFocusedEntity = Entity.Null;
		_lastFocusIdx = -1;
		_lastItemCount = -1;
		_lastUsableSlots = -1;

		for (int i = 0; i < InventorySlotCount; i++)
		{
			_slots[i].SlotRoot.Visible = false;
			_slots[i].LastItemId = null;
			_slots[i].LastCount = -1;
			_slots[i].LastTotal = -1;
			_slots[i].LastIsCarriedConsumable = false;
			_lastItemSlots[i] = default;
		}
	}

	public static void ClearCache()
	{
		s_styles = null;
	}
}
