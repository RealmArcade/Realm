using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Realm.Ecs;
using Godot;
using Godot.Collections;
using Realm.Client.Network;
using Realm.Client.ReplaySystem;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.UI.MapEditor;
using Realm.Client.VFX;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Array = System.Array;
using Realm.Shared.Abilities;

namespace Realm.Client.Core;
public partial class GameHost
{
	private void HandleGameplayInput(InputEvent @event)
	{
		if (@event is InputEventKey settingsKeyEvent && settingsKeyEvent.Pressed && !settingsKeyEvent.Echo && settingsKeyEvent.Keycode == Key.F12)
		{
			GetViewport().SetInputAsHandled();
			GameContext.UserInterface?.OpenSettingsOverlay();
			return;
		}

		if (@event is InputEventKey confirmationEscapeEvent && confirmationEscapeEvent.Pressed && !confirmationEscapeEvent.Echo && confirmationEscapeEvent.Keycode == Key.Escape
			&& TryCancelActiveConfirmationOverlay())
		{
			GetViewport().SetInputAsHandled();
			return;
		}

		if (GameContext.ReplayPlayback.IsPlayingReplay)
		{
			return;
		}

		bool isSpectator = GameContext.PerspectiveFilter.IsSpectating;
		if (isSpectator)
		{
			if (@event is InputEventKey specKeyEvent && specKeyEvent.Pressed && !specKeyEvent.Echo)
			{
				if (specKeyEvent.Keycode != Key.Escape && specKeyEvent.Keycode != Key.Space && specKeyEvent.Keycode != Key.Z && specKeyEvent.Keycode != Key.Tab)
				{
					GetViewport().SetInputAsHandled();
					return;
				}
			}
			else if (@event is InputEventMouseButton specMouseBtn)
			{
				if (specMouseBtn.ButtonIndex == MouseButton.Right)
				{
					GetViewport().SetInputAsHandled();
					return;
				}

				if (specMouseBtn.ButtonIndex == MouseButton.Left)
				{
					if (ActiveSpellTargeting != null || ActiveCommandTargeting != null || ActiveBuildingPlacementType != null)
					{
						ActiveSpellTargeting = null;
						ActiveCommandTargeting = null;
						CancelBuildingPlacement();
						Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
						GetViewport().SetInputAsHandled();
						return;
					}
				}
			}
		}

		if (@event is InputEventKey escapeEvent && escapeEvent.Pressed && escapeEvent.Keycode == Key.Escape)
		{
			if (ActiveSpellTargeting != null || ActiveCommandTargeting != null)
			{
				ActiveSpellTargeting = null;
				ActiveCommandTargeting = null;
				Input.SetCustomMouseCursor(null);
				Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
				if (GameContext.InGameHud != null)
					Hud.ShowFeedbackText(TranslationServer.Translate("Targeting Cancelled"), new Color(0.8f, 0.8f, 0.8f));
				GetViewport().SetInputAsHandled();
				return;
			}

			if (ActiveBuildingPlacementType != null)
			{
				CancelBuildingPlacement();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (ActivePingMode)
			{
				ActivePingMode = false;
				if (GameContext.InGameHud != null)
					Hud.ShowFeedbackText(TranslationServer.Translate("Ping Mode Cancelled"), new Color(0.8f, 0.8f, 0.8f));
				GetViewport().SetInputAsHandled();
				return;
			}

			if (GameContext.InGameHud != null && Hud.IsBuildSubMenuOpen)
			{
				Hud.ExitBuildSubMenu();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (SelectedUnits.Count > 0)
			{
				if (SelectedUnits.Count == 1 && GameContext.PerspectiveFilter.CanControl(SelectedUnits[0].Player))
				{
					var unit = SelectedUnits[0];
					if (World.Has<ProductionQueue>(unit.Entity) && World.Get<ProductionQueue>(unit.Entity).Count > 0)
					{
						CancelLastQueuedUnit(unit.Entity);
						GetViewport().SetInputAsHandled();
						return;
					}
				}

				ClearSelection();
				GameContext.InGameHud?.RefreshUI(SelectedUnits);
				GetViewport().SetInputAsHandled();
				return;
			}
		}

		if (@event is InputEventKey keyReleaseEvent && !keyReleaseEvent.Pressed && keyReleaseEvent.Keycode == Key.Shift)
		{
			if (ActiveBuildingPlacementType != null)
			{
				CancelBuildingPlacement();
				GameContext.InGameHud?.ExitBuildSubMenu();
				GetViewport().SetInputAsHandled();
				return;
			}
		}

		if (@event is InputEventKey mapBoundKeyEvent && !mapBoundKeyEvent.Echo && TryHandleScriptKeyBinding(mapBoundKeyEvent))
		{
			GetViewport().SetInputAsHandled();
			return;
		}

		if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo)
		{
			if (keyEvent.Keycode >= Key.Key0 && keyEvent.Keycode <= Key.Key9)
			{
				int groupIdx = (int)(keyEvent.Keycode - Key.Key0);
				bool ctrlPressed = Input.IsKeyPressed(Key.Ctrl);
				if (ctrlPressed)
				{
					AssignControlGroup(groupIdx);
					GetViewport().SetInputAsHandled();
					return;
				}
				else
				{
					RecallControlGroup(groupIdx);
					GetViewport().SetInputAsHandled();
					return;
				}
			}

			if (keyEvent.Keycode == Key.F1)
			{
				SelectAllIdleUnits();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (keyEvent.Keycode == Key.F2)
			{
				SelectAllMilitaryUnits();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (keyEvent.Keycode == Key.F4)
			{
				if (GameContext.InGameHud != null)
				{
					Hud.ToggleMinimapTerrain();
				}

				GetViewport().SetInputAsHandled();
				return;
			}

			if (keyEvent.Keycode == Key.G && Input.IsKeyPressed(Key.Alt))
			{
				ActivePingMode = !ActivePingMode;
				if (GameContext.InGameHud != null)
				{
					if (ActivePingMode)
						Hud.ShowFeedbackText(TranslationServer.Translate("Ping Mode: Click Minimap or Ground to ping"), new Color(1.0f, 0.1f, 0.2f));
					else
						Hud.ShowFeedbackText(TranslationServer.Translate("Ping Mode Cancelled"), new Color(0.8f, 0.8f, 0.8f));
				}

				GetViewport().SetInputAsHandled();
				return;
			}

			if (keyEvent.Keycode == Key.A && Input.IsKeyPressed(Key.Ctrl))
			{
				SelectAllMilitaryUnits();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (keyEvent.Keycode == Key.Space)
			{
				CenterCameraOnPrimaryBuilding();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (GameContext.InGameHud != null && Hud.HandleCommandCardHotkey(keyEvent.Keycode, keyEvent.GetModifiersMask()))
			{
				GetViewport().SetInputAsHandled();
				return;
			}


			if (keyEvent.Keycode == Key.Tab)
			{
				bool reverse = keyEvent.ShiftPressed || Input.IsKeyPressed(Key.Shift);
				CycleSelectionFocus(reverse);
				GetViewport().SetInputAsHandled();
				return;
			}

			if (keyEvent.Keycode == Key.F3)
			{
				SelectAllBuildings();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (keyEvent.Keycode >= Key.F5 && keyEvent.Keycode <= Key.F8)
			{
				int slot = (int)(keyEvent.Keycode - Key.F5) + 1;
				bool ctrlPressed = Input.IsKeyPressed(Key.Ctrl);
				if (ctrlPressed)
				{
					SaveCameraLocation(slot);
					GetViewport().SetInputAsHandled();
					return;
				}
				else
				{
					RecallCameraLocation(slot);
					GetViewport().SetInputAsHandled();
					return;
				}
			}

			if (keyEvent.Keycode == Key.Quoteleft)
			{
				if (WasmConsoleWindow.IsSinglePlayerOrTestMode())
				{
					GameContext.WasmConsole.ToggleVisibility();
					GetViewport().SetInputAsHandled();
					return;
				}

				CycleThroughBuildings();
				GetViewport().SetInputAsHandled();
				return;
			}
		}

		if (@event is InputEventMouseButton rightBtn && rightBtn.ButtonIndex == MouseButton.Right && rightBtn.Pressed && !IsMouseOverUI())
		{
			if (ActiveSpellTargeting != null || ActiveCommandTargeting != null || ActiveBuildingPlacementType != null)
			{
				ActiveSpellTargeting = null;
				ActiveCommandTargeting = null;
				CancelBuildingPlacement();
				Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
				GetViewport().SetInputAsHandled();
				return;
			}

			if (SelectedUnits.Count == 0) goto SkipRightClick;

			bool anyFriendlySelected = false;
			foreach (var su in SelectedUnits)
			{
				if (GameContext.PerspectiveFilter.CanControl(su.Player))
				{
					anyFriendlySelected = true;
					break;
				}
			}

			if (!anyFriendlySelected) goto SkipRightClick;

			// A producer like the builder avatar sets its rally point wherever it is sent, so the ground item under the
			// pointer is looked for first: an item lying at the feet of the unit being ordered is what the click meant,
			// and setting a rally point instead would leave that item standing there.
			bool produceUnits = SelectedUnits.Count == 1 && GameContext.PerspectiveFilter.CanControl(SelectedUnits[0].Player) && CanProduceUnits(SelectedUnits[0]);
			if (produceUnits)
			{
				var hit = RaycastFromMouse(rightBtn.Position);
				var pointedLoot = hit != null && hit.ContainsKey("collider") ? FindLootItemInParentChain(hit["collider"].As<Node>()) : null;
				bool pointedGroundItem = pointedLoot != null && pointedLoot.Visible;
				if (!pointedGroundItem && hit != null && hit.ContainsKey("position"))
				{
					pointedGroundItem = TryFindLootItemAt(hit["position"].AsVector3(), out LootItem3D? reachedLoot) && reachedLoot != null;
					pointedLoot = reachedLoot;
				}

				if (pointedGroundItem && pointedLoot != null)
				{
					IssuePickupCommand(pointedLoot, Input.IsKeyPressed(Key.Shift));
					GetViewport().SetInputAsHandled();
					return;
				}

				if (hit != null && hit.ContainsKey("position"))
				{
					SetRallyPoint(SelectedUnits[0], hit["position"].AsVector3());
				}

				GetViewport().SetInputAsHandled();
				return;
			}

			{
				var hit = RaycastFromMouse(rightBtn.Position);
				if (hit != null && hit.ContainsKey("position"))
				{
					var hitPos = hit["position"].AsVector3();
					var collider = hit["collider"].As<Node>();
					var clickedUnit = FindUnit3DInParentChain(collider);
					var clickedProp = FindProp3DInParentChain(collider);
					var clickedLoot = FindLootItemInParentChain(collider);
					bool shiftHeld = Input.IsKeyPressed(Key.Shift);
					bool isClickedEnemy = clickedUnit != null && GameContext.PerspectiveFilter.IsHostileToObserved(clickedUnit.Player);

					// A drop lies on the ground in front of whatever stands behind it, so the item the pointer named is
					// taken before the unit or node the ray reached afterwards: a click on a coin at a soldier's feet
					// means the coin, and the pointer does not have to find a sliver of ground neither of them covers.
					if (clickedLoot != null && clickedLoot.Visible)
					{
						IssuePickupCommand(clickedLoot, shiftHeld);
					}
					else if (clickedUnit != null && isClickedEnemy && clickedUnit.Visible)
					{
						IssueAttackCommand(clickedUnit, shiftHeld);
					}
					else if (clickedUnit != null && !isClickedEnemy && HasSelectedRepairerFor(clickedUnit))
					{
						IssueRepairCommand(clickedUnit, shiftHeld);
					}
					else if (clickedUnit != null && !isClickedEnemy && clickedUnit != SelectedUnits.Find(u => GameContext.PerspectiveFilter.CanControl(u.Player)))
					{
						if (clickedUnit.IsBuilding && World.Has<UnderConstruction>(clickedUnit.Entity))
						{
							bool workerSelected = false;
							foreach (var u in SelectedUnits)
							{
								if (u.UnitId == "worker")
								{
									workerSelected = true;
									break;
								}
							}

							if (workerSelected)
							{
								IssueResumeConstructionCommand(clickedUnit, shiftHeld);
							}
							else
							{
								IssueFollowCommand(clickedUnit, shiftHeld);
							}
						}
						else
						{
							IssueFollowCommand(clickedUnit, shiftHeld);
						}
					}
					else if (clickedProp != null && clickedProp.Visible && clickedProp.IsResource)
					{
						IssueGatherCommand(clickedProp, shiftHeld);
					}
					else if (!TryIssueGatherCommandAt(hitPos, shiftHeld) && !TryIssuePickupCommandAt(hitPos, shiftHeld))
					{
						IssueMoveCommand(hitPos, shiftHeld);
					}

					GetViewport().SetInputAsHandled();
					return;
				}
			}
		}

		SkipRightClick:

		if (@event is InputEventMouseButton mouseBtn)
		{
			if (mouseBtn.ButtonIndex == MouseButton.Left)
			{
				if (mouseBtn.Pressed)
				{
					GameLog.LogToConsole($"[GameHost] Unhandled left-click press at position: {mouseBtn.Position}");

					if (mouseBtn.DoubleClick)
					{
						PerformDoubleClickSelection(mouseBtn.Position);
						GetViewport().SetInputAsHandled();
						return;
					}

					if (ActivePingMode)
					{
						var hit = RaycastFromMouse(mouseBtn.Position);
						if (hit != null && hit.ContainsKey("position"))
						{
							AddMinimapPing(hit["position"].AsVector3());
						}

						ActivePingMode = false;
						GetViewport().SetInputAsHandled();
						return;
					}
					else if (ActiveBuildingPlacementType != null)
					{
						var hit = RaycastTerrainFromMouse(mouseBtn.Position) ?? RaycastFromMouse(mouseBtn.Position);
						if (hit != null && hit.ContainsKey("position"))
						{
							var hitPos = hit["position"].AsVector3();
							hitPos.Y = GetTerrainHeightAt(hitPos);
							ExecuteBuildingPlacement(ActiveBuildingPlacementType, hitPos);
						}

						GetViewport().SetInputAsHandled();
						return;
					}
					else if (ActiveSpellTargeting != null)
					{
						var hit = RaycastFromMouse(mouseBtn.Position);
						if (hit != null && hit.ContainsKey("position"))
						{
							// The unit or building under the cursor travels with the order, so a map that acts on the
							// entity the player pointed at never has to search for whichever one is closest to the ground
							// the ray happened to hit behind it.
							int targetEntityId = 0;
							if (hit.ContainsKey("collider"))
							{
								var clicked = FindUnit3DInParentChain(hit["collider"].As<Node>());
								if (clicked != null && clicked.Entity != Entity.Null) targetEntityId = GetServerEntityId(clicked.Entity);
							}

							ExecuteSpellCast(ActiveSpellTargeting, hit["position"].AsVector3(), targetEntityId);
						}

						ActiveSpellTargeting = null;
						Input.SetCustomMouseCursor(null);
						Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
					}
					else if (ActiveCommandTargeting == DropItemTargetingMode)
					{
						var hit = RaycastFromMouse(mouseBtn.Position) ?? RaycastTerrainFromMouse(mouseBtn.Position);
						if (hit != null && hit.ContainsKey("position"))
						{
							var hitPos = hit["position"].AsVector3();
							var collider = hit.ContainsKey("collider") ? hit["collider"].As<Node>() : null;
							Unit3D? recipient = collider == null ? null : FindUnit3DInParentChain(collider);
							if (recipient != null && recipient.Entity == Entity.Null) recipient = null;

							if (recipient == null)
							{
								hitPos.Y = GetTerrainHeightAt(hitPos);
							}
							else
							{
								// The unit behind the pointer is sent while the ground is not: a click on a unit reads as
								// "hand this over", and the authority only has to stand the giver at the recipient.
								var recipientPosition = recipient.GlobalPosition;
								hitPos = new Vector3(recipientPosition.X, GetTerrainHeightAt(new Vector3(recipientPosition.X, hitPos.Y, recipientPosition.Z)), recipientPosition.Z);
							}

							IssueDropItemCommand(hitPos, GameContext.InputService?.ActiveDropItemId ?? string.Empty, GameContext.InputService?.ActiveDropItemCharges ?? 0, recipient);
						}

						ActiveCommandTargeting = null;
						Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
					}
					else if (ActiveCommandTargeting != null)
					{
						var hit = RaycastFromMouse(mouseBtn.Position);
						if (hit != null && hit.ContainsKey("position"))
						{
							var hitPos = hit["position"].AsVector3();
							var collider = hit["collider"].As<Node>();
							var clickedUnit = FindUnit3DInParentChain(collider);
							var clickedProp = FindProp3DInParentChain(collider);

							bool shiftHeld = Input.IsKeyPressed(Key.Shift);
							if (ActiveCommandTargeting == "attack")
							{
								if (clickedUnit != null && clickedUnit.Entity != Entity.Null)
								{
									IssueAttackCommand(clickedUnit, shiftHeld);
								}
								else if (clickedProp != null && clickedProp.Visible && clickedProp.IsResource)
								{
									IssueGatherCommand(clickedProp, shiftHeld);
								}
								else
								{
									IssueAttackMoveCommand(hitPos, shiftHeld);
								}
							}
							else if (ActiveCommandTargeting == "move")
							{
								IssueMoveCommand(hitPos, shiftHeld);
							}
							else if (ActiveCommandTargeting == "patrol")
							{
								IssuePatrolCommand(hitPos, shiftHeld);
							}
							else if (ActiveCommandTargeting == "rally")
							{
								if (SelectedUnits.Count == 1 && GameContext.PerspectiveFilter.CanControl(SelectedUnits[0].Player) && CanProduceUnits(SelectedUnits[0]))
								{
									SetRallyPoint(SelectedUnits[0], hitPos);
								}
							}
						}

						ActiveCommandTargeting = null;
						Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
					}
					else
					{
						if (IsMouseOverUI()) return;

						_isDragging = true;
						_dragStart = mouseBtn.Position;
						_dragEnd = mouseBtn.Position;
					}
				}
				else if (_isDragging)
				{
					GameLog.LogToConsole($"[GameHost] Unhandled left-click release at position: {mouseBtn.Position}");

					_isDragging = false;
					if (GameContext.InGameHud != null)
					{
						Hud.UpdateDragBox(Vector2.Zero, Vector2.Zero, false);
					}

					ClearTemporarySelection();

					float dragDist = _dragStart.DistanceTo(_dragEnd);
					if (dragDist > DragThreshold)
					{
						PerformBoxSelection(_dragStart, _dragEnd);
					}
					else
					{
						PerformSingleClickSelection(_dragStart);
					}
				}
			}
			else if (mouseBtn.ButtonIndex == MouseButton.Right && mouseBtn.Pressed)
			{
				GameLog.LogToConsole($"[GameHost] Unhandled right-click press at position: {mouseBtn.Position}");

				if (ActiveBuildingPlacementType != null)
				{
					CancelBuildingPlacement();
					GetViewport().SetInputAsHandled();
					return;
				}

				if (ActivePingMode)
				{
					ActivePingMode = false;
					if (GameContext.InGameHud != null)
						Hud.ShowFeedbackText(TranslationServer.Translate("Ping Mode Cancelled"), new Color(0.8f, 0.8f, 0.8f));
					GetViewport().SetInputAsHandled();
					return;
				}

				if (ActiveSpellTargeting != null || ActiveCommandTargeting != null)
				{
					ActiveSpellTargeting = null;
					ActiveCommandTargeting = null;
					Input.SetCustomMouseCursor(null);
					Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
					if (GameContext.InGameHud != null)
						Hud.ShowFeedbackText(TranslationServer.Translate("Targeting Cancelled"), new Color(0.8f, 0.8f, 0.8f));
					return;
				}

				var hit = RaycastFromMouse(mouseBtn.Position);
				if (hit != null && hit.ContainsKey("position"))
				{
					var hitPos = hit["position"].AsVector3();
					var collider = hit["collider"].As<Node>();
					var clickedUnit = FindUnit3DInParentChain(collider);
					var clickedProp = FindProp3DInParentChain(collider);
					var clickedLoot = FindLootItemInParentChain(collider);

					if (SelectedUnits.Count == 1 && GameContext.PerspectiveFilter.CanControl(SelectedUnits[0].Player) && CanProduceUnits(SelectedUnits[0]))
					{
						SetRallyPoint(SelectedUnits[0], hitPos);
						GetViewport().SetInputAsHandled();
						return;
					}

					if (clickedUnit != null && clickedUnit.Entity != Entity.Null)
					{
						if (GameContext.PerspectiveFilter.IsHostileToObserved(clickedUnit.Player))
						{
							IssueAttackCommand(clickedUnit);
						}
						else
						{
							IssueFollowCommand(clickedUnit);
						}
					}
					else if (clickedProp != null && clickedProp.Visible && clickedProp.IsResource)
					{
						IssueGatherCommand(clickedProp);
					}
					else if (clickedLoot != null && clickedLoot.Visible)
					{
						IssuePickupCommand(clickedLoot);
					}
					else
					{
						IssueMoveCommand(hitPos);
					}
				}
			}
		}
		else if (@event is InputEventMouseMotion mouseMotion && _isDragging)
		{
			_dragEnd = mouseMotion.Position;
			if (GameContext.InGameHud != null)
			{
				Hud.UpdateDragBox(_dragStart, _dragEnd, true);
			}

			UpdateTemporarySelection(_dragStart, _dragEnd);
		}
	}
}
