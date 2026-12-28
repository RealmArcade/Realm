using Godot;

namespace Realm.Client.UI;

public partial class MapEditorHUD
{
	private VoiceCallPanel? _editorVoicePanel;

	private void SetupVoiceCallPanel()
	{
		if (_topLeftBox == null || _topToolbar == null) return;
		var slot = new Control
		{
			Name = "VoiceCallPanelSlot",
			CustomMinimumSize = new Vector2(48, 40),
			SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_topLeftBox.AddChild(slot);
		int collaborationIndex = _topToolbar.CollaborationButton.GetIndex();
		if (collaborationIndex >= 0)
		{
			_topLeftBox.MoveChild(slot, collaborationIndex + 1);
		}
		_editorVoicePanel = VoiceCallPanel.Create(slot, 0f, 0f, anchored: false);
	}
}
