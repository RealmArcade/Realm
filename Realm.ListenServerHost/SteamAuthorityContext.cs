using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Steamworks;

namespace Realm.ListenServerHost;

public sealed class SteamAuthorityContext : IDisposable
{
	private const string NativeLibraryName = "steam_api64";

	private const string AppIdVariable = "SteamAppId";

	private static bool _nativeLibraryResolverRegistered;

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
		RegisterNativeLibraryResolver();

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

	private static void RegisterNativeLibraryResolver()
	{
		if (_nativeLibraryResolverRegistered) return;
		_nativeLibraryResolverRegistered = true;

		try
		{
			NativeLibrary.SetDllImportResolver(typeof(SteamAPI).Assembly, ResolveNativeLibrary);
		}
		catch (InvalidOperationException)
		{
		}
	}

	private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
	{
		if (libraryName != NativeLibraryName) return IntPtr.Zero;

		if (NativeLibrary.TryLoad(libraryName, assembly, searchPath, out IntPtr handle)) return handle;

		string fileName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? NativeLibraryName + ".dll"
			: RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "libsteam_api.so"
			: "libsteam_api.dylib";

		var candidateDirs = new[]
		{
			AppContext.BaseDirectory,
			!string.IsNullOrEmpty(Environment.ProcessPath) ? Path.GetDirectoryName(Environment.ProcessPath) : null,
			!string.IsNullOrEmpty(assembly.Location) ? Path.GetDirectoryName(assembly.Location) : null
		};

		foreach (string? dir in candidateDirs)
		{
			if (string.IsNullOrEmpty(dir)) continue;

			foreach (string candidate in new[]
			{
				Path.Combine(dir, fileName),
				Path.Combine(dir, "ThirdPartyBinaries", fileName)
			})
			{
				if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out handle)) return handle;
			}
		}

		return IntPtr.Zero;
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

	public void Stop()
	{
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
		AppId = 0;
		SteamId = 0;
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		Stop();
	}
}
