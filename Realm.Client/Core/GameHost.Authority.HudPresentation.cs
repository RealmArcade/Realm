using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.VFX;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Replication;
using Realm.Ecs.Services;
using Realm.Shared.Metadata;
using Realm.Shared.Network;

namespace Realm.Client.Core;


public partial class GameHost
{
	private readonly List<PresentationMessage> _heldHudPresentation = new();

	private const int MaximumHeldHudPresentation = 1024;

	private void PresentSummaryTable(PresentationMessage message)
	{
		HoldHudPresentation(message);
	}

	private void PresentInstructionsSection(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;

		HoldHudPresentation(message);
	}

	private void HoldHudPresentation(PresentationMessage message)
	{
		InGameHUD? hud = GameContext.InGameHud;
		if (hud == null || !GodotObject.IsInstanceValid(hud))
		{
			if (_heldHudPresentation.Count >= MaximumHeldHudPresentation) _heldHudPresentation.RemoveAt(0);
			_heldHudPresentation.Add(message);
			return;
		}

		ApplyHudPresentation(hud, message);
	}

	private static void ApplyHudPresentation(InGameHUD hud, PresentationMessage message)
	{
		string[] values = message.Values ?? Array.Empty<string>();

		switch ((PresentationKind)message.Kind)
		{
			case PresentationKind.SummaryTableVisible:
				hud.ShowSummaryTable(message.Key, message.Flag);
				break;
			case PresentationKind.SummaryTableHeaders:
				hud.ClearSummaryTable();
				hud.SetSummaryTableHeaders(values);
				break;
			case PresentationKind.SummaryTableRow:
				hud.SetSummaryTableRow(message.Key, values);
				break;
			case PresentationKind.SummaryTableCleared:
				hud.ClearSummaryTable();
				break;
			case PresentationKind.InstructionsSectionAdded:
				hud.AddInstructionsSection(message.Key, message.Text);
				break;
			case PresentationKind.TooltipNumberSet:
				GameContext.RegistryService?.TooltipValues.SetNumber(
					TooltipValueStore.OwnerKey(message.Key, message.Text), message.Text2, message.Value);
				break;
			case PresentationKind.TooltipTextSet:
				GameContext.RegistryService?.TooltipValues.SetText(
					TooltipValueStore.OwnerKey(message.Key, message.Text), message.Text2, message.Text3);
				break;
		}
	}

	public void OnInGameHudReady()
	{
		InGameHUD? hud = GameContext.InGameHud;
		if (hud == null || !GodotObject.IsInstanceValid(hud)) return;

		for (int index = 0; index < _heldHudPresentation.Count; index++)
		{
			ApplyHudPresentation(hud, _heldHudPresentation[index]);
		}

		_heldHudPresentation.Clear();
		FlushLeaderboardUpdates();
	}

}
