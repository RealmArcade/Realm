using System;
using System.Globalization;
using Steamworks;

namespace Realm.ListenServerHost;

public sealed class SteamAuthorityContext : IDisposable
{
	private const string AppIdVariable = "SteamAppId";

	private const string GameIdVariable = "SteamGameId";

	private bool _initialized;

	private bool _disposed;

	public bool IsAvailable => _initialized;

	public uint AppId { get; private set; }

	public ulong SteamId { get; private set; }

	public string InitializationMessage { get; private set; } = string.Empty;

	public bool TryStart(uint appId = 0)
	{
		if (_initialized || _disposed) return _initialized;

		ApplyAppId(appId);

		try
		{
			ESteamAPIInitResult result = SteamAPI.InitEx(out string message);
			if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
			{
				InitializationMessage = string.IsNullOrWhiteSpace(message) ? result.ToString() : message;
				Console.Error.WriteLine($"[authority][steam] Steamworks stays off: {result} {InitializationMessage}");
				return false;
			}

			_initialized = true;
			AppId = SteamUtils.GetAppID().m_AppId;
			SteamId = SteamUser.GetSteamID().m_SteamID;
			InitializationMessage = string.Empty;

			Console.Out.WriteLine($"[authority][steam] running as application {AppId}, hosting as {SteamId}");
			Console.Out.Flush();
			return true;
		}
		catch (Exception exception)
		{
			InitializationMessage = exception.Message;
			Console.Error.WriteLine($"[authority][steam] Steamworks is not usable in this process: {exception.Message}");
			return false;
		}
	}

	private static void ApplyAppId(uint appId)
	{
		if (appId == 0) return;

		string value = appId.ToString(CultureInfo.InvariantCulture);
		Environment.SetEnvironmentVariable(AppIdVariable, value);
		Environment.SetEnvironmentVariable(GameIdVariable, value);
	}

	public void Pump()
	{
		if (!_initialized || _disposed) return;

		try
		{
			SteamAPI.RunCallbacks();
		}
		catch (Exception exception)
		{
			Console.Error.WriteLine($"[authority][steam] callbacks stopped: {exception.Message}");
			_initialized = false;
			InitializationMessage = exception.Message;
		}
	}

	public string Describe()
	{
		if (!_initialized)
		{
			return string.IsNullOrEmpty(InitializationMessage)
				? "no Steam identity: Steamworks is not running in this process"
				: $"no Steam identity: {InitializationMessage}";
		}

		return $"Steam application {AppId}, hosting as {SteamId}";
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		if (!_initialized) return;

		try
		{
			SteamAPI.Shutdown();
		}
		catch (Exception exception)
		{
			Console.Error.WriteLine($"[authority][steam] shutdown failed: {exception.Message}");
		}

		_initialized = false;
	}
}
