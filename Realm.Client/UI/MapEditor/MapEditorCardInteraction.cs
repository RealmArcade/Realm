using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;

namespace Realm.Client.UI.MapEditor;

public sealed record CardInteractionHooks(
	Node Owner,
	Action<string> Feedback);

public sealed class MapEditorCardInteraction
{
	private const float DragThresholdSquared = 16.0f;

	private readonly CardInteractionHooks _hooks;
	private readonly Dictionary<Control, CardDragData> _cards = new();

	public MapEditorCardInteraction(CardInteractionHooks hooks)
	{
		_hooks = hooks;
	}

	public IReadOnlyCollection<Control> Cards => _cards.Keys;

	public void Register(Control cardNode, Button headerBtn, Control? contentControl = null, string? titleText = null)
	{
		if (cardNode == null || headerBtn == null) return;

		var data = new CardDragData
		{
			CardNode = cardNode,
			HeaderButton = headerBtn,
			ContentControl = contentControl,
			TitleText = titleText
		};
		_cards[cardNode] = data;

		headerBtn.GuiInput += (@event) => HandleGuiInput(@event, cardNode, headerBtn, contentControl, titleText, data);
	}

	public void ResetAll()
	{
		foreach (var card in new List<Control>(_cards.Keys))
		{
			ResetCard(card);
		}

		SortColumn("LeftSlidePanel/LeftScroll/LeftVBox");
		SortColumn("RightSlidePanel/RightScroll/AccordionContainer");

		_hooks.Feedback(TranslationServer.Translate("All panel positions reset to default layout."));
	}

	public void Expand(Button headerBtn, Control contentControl, string titleText)
	{
		if (headerBtn == null || contentControl == null) return;
		if (contentControl.Visible) return;
		Toggle(headerBtn, contentControl, titleText);
	}

	public void Toggle(Button headerBtn, Control? contentControl, string? titleText)
	{
		if (headerBtn == null || contentControl == null) return;
		contentControl.Visible = !contentControl.Visible;
		if (!string.IsNullOrEmpty(titleText))
		{
			LocalizedText.SetUppercase(headerBtn, titleText, contentControl.Visible ? $"  {UnicodeIcons.CARET_DOWN}" : $"  {UnicodeIcons.CARET_RIGHT}");
		}

		SortCardContainers(headerBtn);
		SortColumns();

		GameContext.UserInterface?.PlayClickSound();
	}

	public void ResetCard(Control? cardNode)
	{
		if (cardNode == null) return;

		if (_cards.TryGetValue(cardNode, out var data))
		{
			data.IsDragging = false;
			data.HasMovedSincePress = false;
		}

		cardNode.TopLevel = false;
		cardNode.Position = Vector2.Zero;

		(cardNode.GetParent() as Container)?.QueueSort();

		SortColumn("LeftSlidePanel/LeftScroll/LeftVBox");
		SortColumn("RightSlidePanel/RightScroll/AccordionContainer");
	}

	private void HandleGuiInput(InputEvent @event, Control cardNode, Button headerBtn, Control? contentControl, string? titleText, CardDragData data)
	{
		if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
		{
			HandleMouseButton(mb, cardNode, headerBtn, contentControl, titleText, data);
		}
		else if (@event is InputEventMouseMotion mm && data.IsDragging)
		{
			HandleMouseMotion(mm, cardNode, data);
		}
	}

	private void HandleMouseButton(InputEventMouseButton mb, Control cardNode, Button headerBtn, Control? contentControl, string? titleText, CardDragData data)
	{
		if (mb.Pressed)
		{
			if (mb.DoubleClick)
			{
				data.IsDragging = false;
				data.HasMovedSincePress = false;
				ResetCard(cardNode);
				_hooks.Feedback(TranslationServer.Translate("Card position reset to panel layout."));
				return;
			}

			data.IsDragging = true;
			data.HasMovedSincePress = false;
			data.DragStartMousePos = mb.GlobalPosition;
			data.CardStartPos = cardNode.GlobalPosition;
		}
		else
		{
			if (data.IsDragging)
			{
				bool moved = data.HasMovedSincePress;
				data.IsDragging = false;
				data.HasMovedSincePress = false;

				if (!moved && contentControl != null)
				{
					Toggle(headerBtn, contentControl, titleText);
				}
			}
		}
	}

	private static void HandleMouseMotion(InputEventMouseMotion mm, Control cardNode, CardDragData data)
	{
		Vector2 delta = mm.GlobalPosition - data.DragStartMousePos;
		if (!data.HasMovedSincePress && delta.LengthSquared() > DragThresholdSquared)
		{
			data.HasMovedSincePress = true;
			if (!cardNode.TopLevel)
			{
				cardNode.TopLevel = true;
			}
		}

		if (data.HasMovedSincePress)
		{
			if (!cardNode.TopLevel)
			{
				cardNode.TopLevel = true;
			}

			cardNode.GlobalPosition = data.CardStartPos + delta;
		}
	}

	private static void SortCardContainers(Button headerBtn)
	{
		var cardParent = headerBtn.GetParent() as Control;
		if (cardParent == null) return;

		cardParent.ForceUpdateTransform();
		(cardParent as Container)?.QueueSort();

		var sidebarContainer = cardParent.GetParent() as Container;
		if (sidebarContainer != null)
		{
			sidebarContainer.ForceUpdateTransform();
			sidebarContainer.QueueSort();
		}
	}

	private void SortColumns()
	{
		SortColumn("LeftSlidePanel/LeftScroll/LeftVBox");
		SortColumn("RightSlidePanel/RightScroll/AccordionContainer");
	}

	private void SortColumn(string path)
	{
		var column = _hooks.Owner.GetNodeOrNull<VBoxContainer>(path);
		column?.ForceUpdateTransform();
		column?.QueueSort();
	}
}
