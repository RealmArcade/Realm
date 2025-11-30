using Godot;
using Realm.Client.Services;
using System;
using System.Collections.Generic;

namespace Realm.Client.UI.InGame;

public static class SelectionClickPolicy
{
	public static bool Apply(int index, Action<Unit3D> centerOn)
	{
		if (GameContext.Host == null) return false;

		List<Unit3D>? selectedUnits = GameContext.Host.SelectedUnits;
		if (selectedUnits == null || index < 0 || index >= selectedUnits.Count) return false;

		Unit3D clickedUnit = selectedUnits[index];
		bool shiftPressed = Input.IsKeyPressed(Key.Shift);
		bool ctrlPressed = Input.IsKeyPressed(Key.Ctrl);

		if (ctrlPressed)
		{
			string targetId = clickedUnit.UnitId;
			var toDeselect = new List<Unit3D>();
			foreach (Unit3D unit in selectedUnits)
			{
				if (unit.UnitId != targetId)
				{
					toDeselect.Add(unit);
				}
			}

			foreach (Unit3D unit in toDeselect)
			{
				GameContext.Host.DeselectUnit(unit);
			}
		}
		else if (shiftPressed)
		{
			GameContext.Host.DeselectUnit(clickedUnit);
		}
		else
		{
			GameContext.Host.SelectOnlyUnit(clickedUnit);
			centerOn(clickedUnit);
		}

		return true;
	}
}
