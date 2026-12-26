using System;
using Godot;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class NoiseTextureDialog : FloatingDialogBase
{
	private NoiseTexturePanel _panel = null!;

	public NoiseTextureDialog() { }

	public NoiseTextureDialog(MapEditorHUD hud) : base(hud, TranslationServer.Translate("Procedural Noise Texture Generator"), new Vector2(740, 560))
	{
		BuildDialogUi();
		SetFooterCloseOnly();
	}

	private void BuildDialogUi()
	{
		_panel = new NoiseTexturePanel();
		BodyContainer.AddChild(_panel);
		_panel.AfterSave = CloseDialog;
		_panel.Initialize(Hud);
	}

	public override void OpenDialog()
	{
		base.OpenDialog();
		_panel?.PrepareForOpen();
	}

	public void OpenWithCallback(Action<string>? onSaved = null)
	{
		_panel.SetOnSavedCallback(onSaved);
		OpenDialog();
	}
}
