using System;
using Godot;
using Realm.Client.Utils;

namespace Realm.Client.UI.InGame;

public sealed class SpectatorPerspectiveOverlay
{
	private static (string Label, int Perspective, string NodeName)[] BuildOptions() => new[]
	{
		((string)TranslationServer.Translate("ALL"), -1, "BtnAll_Button"),
		((string)TranslationServer.Translate("BLUE"), 1, "BtnBlue_Button"),
		((string)TranslationServer.Translate("RED"), 2, "BtnRed_Button"),
		((string)TranslationServer.Translate("GREEN"), 3, "BtnGreen_Button"),
		((string)TranslationServer.Translate("YELLOW"), 4, "BtnYellow_Button"),
	};

	public PanelContainer? Root { get; private set; }
	public void PlaceCentered(float viewportWidth)
	{
		if (Root == null || !GodotObject.IsInstanceValid(Root)) return;
		Root.Position = new Vector2((viewportWidth - 300f) / 2.0f, 10f);
	}



	public void Build(Node owner, Action<int> setPerspective)
	{
		Root = new PanelContainer();
		Root.Name = "SpectatorPanel";
		Root.AddThemeStyleboxOverride("panel", UIStyle.CreateStonePanel());

		var specVBox = new VBoxContainer();
		specVBox.Name = "SpecVBox_VBoxContainer";
		Root.AddChild(specVBox);

		var title = new Label();
		title.Name = "Title_Label";
		title.Text = TranslationServer.Translate("SPECTATOR MODE");
		UIStyle.ApplyTitle(title, TranslationServer.Translate("SPECTATOR MODE"), 12);
		title.HorizontalAlignment = HorizontalAlignment.Center;
		specVBox.AddChild(title);

		var specHBox = new HBoxContainer();
		specHBox.Name = "SpecHBox_HBoxContainer";
		specHBox.Alignment = BoxContainer.AlignmentMode.Center;
		specHBox.AddThemeConstantOverride("separation", 10);
		specVBox.AddChild(specHBox);

		foreach (var (label, perspective, nodeName) in BuildOptions())
		{
			var button = new Button();
			button.Name = nodeName;
			button.Text = label;
			int chosen = perspective;
			button.Pressed += () => setPerspective(chosen);
			specHBox.AddChild(button);
		}

		owner.AddChild(Root);
	}
}
