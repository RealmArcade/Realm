namespace Realm.Client.UI;

public partial class MapEditorHUD
{
	private VoiceCallPanel? _editorVoicePanel;

	private void SetupVoiceCallPanel()
	{
		_editorVoicePanel = VoiceCallPanel.Create(this, 56f, 312f);
	}
}
