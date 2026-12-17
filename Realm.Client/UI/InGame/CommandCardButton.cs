using System;
using Godot;

namespace Realm.Client.UI.InGame;

[GlobalClass]
public partial class CommandCardButton : Button
{
	public TooltipContext TooltipContext = TooltipContext.ForUnit(Realm.Ecs.Entity.Null);

	public event Action? RightClicked;

	public override GodotObject _MakeCustomTooltip(string forText)
	{
		return RichTooltip.Create(forText, TooltipContext);
	}

	public override void _GuiInput(InputEvent @event)
	{
		if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) return;

		RightClicked?.Invoke();
		AcceptEvent();
	}
}
