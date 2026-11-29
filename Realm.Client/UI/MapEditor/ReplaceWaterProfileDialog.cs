using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Metadata;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class ReplaceWaterProfileDialog : FloatingDialogBase
{
	public ReplaceWaterProfileDialog() { }

	private OptionButton _optSource = null!;
	private OptionButton _optTarget = null!;
	private CheckBox _chkSwap = null!;

	private int _lastSourceIndex = -1;
	private int _lastTargetIndex = -1;

	public ReplaceWaterProfileDialog(MapEditorHUD hud) : base(hud, TranslationServer.Translate("SWAP OR REPLACE LIQUIDS"), new Vector2(460, 260))
	{
		BuildUI();
	}

	private void BuildUI()
	{
		var contentVBox = CreateContentColumn();
		BodyContainer.AddChild(contentVBox);

		AddSectionHeader(contentVBox, "🔀 " + TranslationServer.Translate("LIQUID SWAP SELECTION"), new Color(0.4f, 0.7f, 1.0f));

		var lblInfo = new Label();
		lblInfo.Name = "LblInfo_Label";
		lblInfo.Text = TranslationServer.Translate("Pick a source liquid profile and a target liquid profile. Swapping exchanges the two wherever the map paints them; with swap cleared every tile painted with the source becomes the target.");
		lblInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		lblInfo.CustomMinimumSize = new Vector2(400, 0);
		lblInfo.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		lblInfo.AddThemeFontSizeOverride("font_size", 11);
		lblInfo.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		contentVBox.AddChild(lblInfo);

		BuildSelectionRow(contentVBox, "RowSource_HBoxContainer", "LblSource_Label", "OptSource_OptionButton", "Source Liquid:", out _optSource);
		BuildSelectionRow(contentVBox, "RowTarget_HBoxContainer", "LblTarget_Label", "OptTarget_OptionButton", "Target Liquid:", out _optTarget);

		_chkSwap = new CheckBox();
		_chkSwap.Name = "ChkSwap_CheckBox";
		_chkSwap.Text = TranslationServer.Translate("Swap source and target");
		_chkSwap.ButtonPressed = true;
		_chkSwap.FocusMode = FocusModeEnum.None;
		_chkSwap.AddThemeFontSizeOverride("font_size", 11);
		_chkSwap.TooltipText = TranslationServer.Translate("Swap the two liquid profiles with each other instead of moving every tile painted with the source onto the target");
		UIStyle.ApplyCheckboxStyle(_chkSwap);
		contentVBox.AddChild(_chkSwap);

		CancelButton.Text = TranslationServer.Translate("CANCEL");
		ApplyButton.Text = TranslationServer.Translate("APPLY");
	}

	private static void BuildSelectionRow(Control parent, string rowName, string labelName, string optionName, string labelText, out OptionButton option)
	{
		var row = new HBoxContainer();
		row.Name = rowName;
		row.AddThemeConstantOverride("separation", 8);

		var label = new Label();
		label.Name = labelName;
		label.Text = TranslationServer.Translate(labelText);
		label.CustomMinimumSize = new Vector2(120, 0);
		label.AddThemeFontSizeOverride("font_size", 11);
		label.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		row.AddChild(label);

		option = new OptionButton();
		option.Name = optionName;
		option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		option.CustomMinimumSize = new Vector2(0, 26);
		option.AddThemeFontSizeOverride("font_size", 11);
		option.FocusMode = FocusModeEnum.None;
		row.AddChild(option);

		parent.AddChild(row);
	}

	public override void OpenDialog()
	{
		PopulateDropdowns();
		base.OpenDialog();
	}

	private void PopulateDropdowns()
	{
		if (_optSource == null || _optTarget == null) return;

		_optSource.Clear();
		_optTarget.Clear();

		List<WaterProfileSaveData> profiles = CollectProfiles();
		for (int index = 0; index < profiles.Count; index++)
		{
			WaterProfileSaveData profile = profiles[index];
			string label = $"{TranslationServer.Translate(profile.Name)} ({profile.ProfileIndex})";
			_optSource.AddItem(label, index);
			_optSource.SetItemMetadata(index, profile.ProfileIndex);
			_optTarget.AddItem(label, index);
			_optTarget.SetItemMetadata(index, profile.ProfileIndex);
		}

		SelectProfile(_optSource, _lastSourceIndex, 0);
		SelectProfile(_optTarget, _lastTargetIndex, profiles.Count > 1 ? 1 : 0);
	}

	private static List<WaterProfileSaveData> CollectProfiles()
	{
		var profiles = new List<WaterProfileSaveData>();
		var fromTerrain = GameContext.Terrain?.GetWaterProfiles();
		if (fromTerrain != null && fromTerrain.Count > 0)
		{
			foreach (WaterProfileSaveData profile in fromTerrain.Values) profiles.Add(profile);
		}
		else
		{
			profiles.AddRange(WaterProfileSaveData.CreateDefaultProfiles());
		}

		profiles.Sort((left, right) => left.ProfileIndex.CompareTo(right.ProfileIndex));
		return profiles;
	}

	private static void SelectProfile(OptionButton option, int profileIndex, int fallbackIndex)
	{
		if (option.ItemCount <= 0) return;

		int selected = fallbackIndex;
		if (profileIndex >= 0)
		{
			for (int index = 0; index < option.ItemCount; index++)
			{
				Variant metadata = option.GetItemMetadata(index);
				if (metadata.VariantType != Variant.Type.Nil && (int)metadata == profileIndex)
				{
					selected = index;
					break;
				}
			}
		}

		option.Selected = Math.Clamp(selected, 0, option.ItemCount - 1);
	}

	private static int ReadProfileIndex(OptionButton option)
	{
		if (option.ItemCount <= 0 || option.Selected < 0 || option.Selected >= option.ItemCount) return -1;

		Variant metadata = option.GetItemMetadata(option.Selected);
		return metadata.VariantType == Variant.Type.Nil ? -1 : (int)metadata;
	}

	protected override void OnApply()
	{
		int sourceIndex = ReadProfileIndex(_optSource);
		int targetIndex = ReadProfileIndex(_optTarget);
		bool swap = _chkSwap.ButtonPressed;

		string sourceLabel = _optSource.ItemCount > 0 ? _optSource.GetItemText(_optSource.Selected) : string.Empty;
		string targetLabel = _optTarget.ItemCount > 0 ? _optTarget.GetItemText(_optTarget.Selected) : string.Empty;

		WaterProfileSwapOutcome outcome = EditorWaterProfileSwap.Apply((byte)Math.Clamp(sourceIndex, 0, 255), (byte)Math.Clamp(targetIndex, 0, 255), swap);
		if (!outcome.Success)
		{
			Hud?.ShowFeedback(DescribeFailure(outcome.Failure, sourceLabel));
			return;
		}

		_lastSourceIndex = sourceIndex;
		_lastTargetIndex = targetIndex;

		string message = swap
			? string.Format(TranslationServer.Translate("Swapped {0} terrain tiles between {1} and {2}"), outcome.ChangedCells, sourceLabel, targetLabel)
			: string.Format(TranslationServer.Translate("Replaced {0} terrain tiles of {1} with {2}"), outcome.ChangedCells, sourceLabel, targetLabel);
		Hud?.ShowFeedback(message);
	}

	private static string DescribeFailure(WaterProfileSwapFailure failure, string sourceLabel)
	{
		return failure switch
		{
			WaterProfileSwapFailure.SameProfile => TranslationServer.Translate("Choose two different liquid profiles."),
			WaterProfileSwapFailure.NoTerrain => TranslationServer.Translate("The editor has no terrain whose liquid could be changed."),
			WaterProfileSwapFailure.NoInstances => string.Format(TranslationServer.Translate("The map paints no terrain with {0}."), sourceLabel),
			_ => TranslationServer.Translate("The liquid profiles could not be changed.")
		};
	}
}
