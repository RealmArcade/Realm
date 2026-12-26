using Realm.Client.Services;

namespace Realm.Client.UI;

public partial class MapEditorHUD
{
	private void BeginEditorReplayRecording()
	{
		string editingDirectory = GetActiveEditingDirectory();
		if (string.IsNullOrEmpty(editingDirectory))
		{
			editingDirectory = GameContext.EditorService._editingDirectory;
		}

		if (string.IsNullOrEmpty(editingDirectory))
		{
			return;
		}

		GameContext.MapEditorReplayService.StartRecording(editingDirectory);
	}

	private void StopEditorReplayRecording()
	{
		GameContext.MapEditorReplayService.StopRecording();
	}
}
