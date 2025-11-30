using Godot;

namespace Realm.Client.Services;

[GlobalClass]
public partial class DiagnosticsRuntime : Node
{
	public override void _Ready()
	{
		DiagnosticsService.InstallCrashHandlers("client");
		DiagnosticsService.TrimLogFolder();
	}
}
