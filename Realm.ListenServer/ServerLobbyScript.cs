using Realm.Shared.Maps;

namespace Realm.ListenServer;

public class ServerLobbyScript : IDisposable
{
	private readonly WasmScriptHost _host;
	private readonly ServerLobbyRoster _roster;
	private readonly ServerLog _log;
	private bool _disposed;

	private ServerLobbyScript(WasmScriptHost host, ServerLobbyRoster roster, ServerLog log)
	{
		_host = host;
		_roster = roster;
		_log = log;
	}

	public static ServerLobbyScript? Start(LoadedMap map, ServerMatchPaths paths, ServerLog log, ServerLobbyRoster roster, bool wasmDebug, string? mapWorkspacePath)
	{
		if (!ServerMapScript.TryFindScript(paths.MapPath, wasmDebug, out string wasmPath, out bool flavorMatched))
		{
			log.Write("the lobby's map brought no compiled script; its roster states no factions of its own");
			return null;
		}

		if (!flavorMatched)
		{
			log.Write(wasmDebug
				? $"the lobby's map script '{wasmPath}' carries debug information, so a debugger can step it, but the map has no optimized build to seat its roster with"
				: $"the lobby's map script '{wasmPath}' carries debug information because the map has no optimized build, so the lobby runs the build meant for a debugger");
		}

		try
		{
			var api = new ServerLobbyAPI(roster);
			var host = new WasmScriptHost(wasmPath, paths.MapName, map.Simulation, map.World, 0, paths.LogDirectory, mapWorkspacePath, wasmDebug && flavorMatched);
			host.LobbyApi = api;
			roster.BindSharedMemory(host.SharedMemoryPointer);

			if (host.RunLobbyInit()) return new ServerLobbyScript(host, roster, log);

			log.Write("the lobby's map left its roster unstated; its roster states no factions of its own");
			return new ServerLobbyScript(host, roster, log);
		}
		catch (Exception exception)
		{
			log.Write($"the lobby's map script could not be started, so its roster states no factions of its own: {exception.Message}");
			return null;
		}
	}

	public bool HandlesLobby => _host.LobbyInitHandled;

	public bool TryGetStartWarning(out string message)
	{
		message = string.Empty;
		if (_disposed) return false;

		return _host.TryGetLobbyStartWarning(out message);
	}

	public void Tick(float deltaSeconds)
	{
		_roster.Publish();

		if (_host.LobbyInitHandled) _host.RunLobbyUpdate(deltaSeconds);
	}

	public WasmScriptHost? DetachHost()
	{
		if (_disposed) return null;

		_disposed = true;
		_host.LobbyApi = null;
		_log.Write("the lobby's script is carried into the match, so the match starts on a module that is already warm");
		return _host;
	}

	public void Dispose()
	{
		if (_disposed) return;

		_disposed = true;
		_host.Dispose();
	}
}
