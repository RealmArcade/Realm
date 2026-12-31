using Godot;

namespace Realm.Client.Services;

[GlobalClass]
public partial class MapEditorReplayInputRecorder : Node
{
	public Window? SourceWindow { get; set; }

	public override void _Ready()
	{
		SetProcessInput(true);
	}

	public override void _Input(InputEvent @event)
	{
		GameContext.MapEditorReplayService.RecordInput(@event, SourceWindow);
	}
}
