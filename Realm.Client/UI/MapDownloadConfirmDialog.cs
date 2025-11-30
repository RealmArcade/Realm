using System;
using Godot;
using Realm.Client.Services;

namespace Realm.Client.UI;

[GlobalClass]
public partial class MapDownloadConfirmDialog : Control
{
	private readonly string _mapName;
	private readonly string _mapVersion;
	private readonly string _mapHash;
	private Action? _onConfirmed;

	public MapDownloadConfirmDialog(string mapName, string mapVersion, string mapHash, Action onConfirmed)
	{
		Name = "MapDownloadConfirmDialog";
		_mapName = mapName;
		_mapVersion = mapVersion;
		_mapHash = mapHash;
		_onConfirmed = onConfirmed;
	}

	public override void _Ready()
	{
		SetAnchorsPreset(LayoutPreset.FullRect);

		var backdrop = new ColorRect { Name = "MapDownloadBackdrop", Color = new Color(0, 0, 0, 0.6f) };
		backdrop.SetAnchorsPreset(LayoutPreset.FullRect);
		backdrop.MouseFilter = MouseFilterEnum.Stop;
		AddChild(backdrop);

		var center = new CenterContainer { Name = "MapDownloadCenter" };
		center.SetAnchorsPreset(LayoutPreset.FullRect);
		AddChild(center);

		var card = new PanelContainer { Name = "MapDownloadCard" };
		card.CustomMinimumSize = new Vector2(520, 0);
		card.AddThemeStyleboxOverride("panel", UIStyle.CreateArtworkPlate(
			"res://Assets/UI/player_profile_card_bg.webp", 24, 24, 24, 24, 40));
		center.AddChild(card);

		var margin = new MarginContainer { Name = "MapDownloadMargin" };
		margin.AddThemeConstantOverride("margin_left", 26);
		margin.AddThemeConstantOverride("margin_right", 26);
		margin.AddThemeConstantOverride("margin_top", 22);
		margin.AddThemeConstantOverride("margin_bottom", 22);
		card.AddChild(margin);

		var column = new VBoxContainer { Name = "MapDownloadColumn" };
		column.AddThemeConstantOverride("separation", 10);
		margin.AddChild(column);

		var title = new Label { Name = "MapDownloadTitle" };
		title.Text = TranslationServer.Translate("ADDITIONAL ASSETS REQUIRED");
		UIStyle.ApplyTitle(title, title.Text, 20);
		title.HorizontalAlignment = HorizontalAlignment.Center;
		column.AddChild(title);

		var message = new Label { Name = "MapDownloadMessage" };
		message.Text = TranslationServer.Translate("Additional assets required to play this map. Allow download?");
		message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		message.CustomMinimumSize = new Vector2(460, 0);
		message.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		message.HorizontalAlignment = HorizontalAlignment.Center;
		message.AddThemeColorOverride("font_color", Colors.White);
		message.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.05f, 0.07f, 0.9f));
		message.AddThemeConstantOverride("outline_size", 4);
		message.AddThemeFontSizeOverride("font_size", 13);
		column.AddChild(message);

		var map = new Label { Name = "MapDownloadMapLabel" };
		string versionDisplay = MapInfoHelper.FormatVersionDisplay(_mapVersion, _mapHash);
		map.Text = $"{_mapName}  {versionDisplay}";
		map.HorizontalAlignment = HorizontalAlignment.Center;
		map.AddThemeColorOverride("font_color", new Color(0.85f, 0.8f, 0.65f));
		map.AddThemeFontSizeOverride("font_size", 13);
		column.AddChild(map);

		var row = new HBoxContainer { Name = "MapDownloadButtons" };
		row.Alignment = BoxContainer.AlignmentMode.Center;
		row.AddThemeConstantOverride("separation", 10);
		column.AddChild(row);

		Button download = CreateButton(row, "MapDownloadConfirmButton", "DOWNLOAD");
		download.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			Action? confirmed = _onConfirmed;
			_onConfirmed = null;
			QueueFree();
			confirmed?.Invoke();
		};

		Button cancel = CreateButton(row, "MapDownloadCancelButton", "CANCEL");
		cancel.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			QueueFree();
		};
	}

	private static Button CreateButton(Node parent, string name, string textKey)
	{
		var button = new Button { Name = name };
		UIStyle.ApplyButtonStyleBoxesClearingFocus(button);
		UIStyle.ApplyButtonText(button, TranslationServer.Translate(textKey), 14);
		button.CustomMinimumSize = new Vector2(180, 42);
		parent.AddChild(button);
		return button;
	}
}
