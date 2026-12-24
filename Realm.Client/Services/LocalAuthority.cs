using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Realm.Shared.Network;

namespace Realm.Client.Services;

public readonly record struct LocalAuthorityReply(bool Started, string Failure, int Port, string MapHash, string WireTableHash, string LogPath, string ConsoleLogPath)
{
	public static LocalAuthorityReply Failed(string failure, string logPath) => new(false, failure, 0, string.Empty, string.Empty, logPath, logPath.Length == 0 ? string.Empty : ServerConsoleCapture.ResolvePath(logPath));
}

public class LocalAuthority : IDisposable
{
	public static string LogFileName { get; } = $"local_authority.listen_server.{Environment.ProcessId}.log";

	private readonly SemaphoreSlim _launchGate = new(1, 1);

	private ResidentAuthority? _resident;
	private ServerLaunchTarget? _target;
	private string _logPath = string.Empty;
	private string _dataFolderPath = string.Empty;
	private bool _disposed;

	public bool IsRunning => Resident is { IsRunning: true };

	public int ProcessId => Resident?.ProcessId ?? 0;

	public string LogPath => Resident?.LogPath ?? _logPath;

	public string LastLaunchFailure { get; private set; } = string.Empty;

	private ResidentAuthority? Resident => Volatile.Read(ref _resident);

	public void Configure(ServerLaunchTarget target, string logDirectory, string dataFolderPath)
	{
		_target = target;
		_logPath = Path.Combine(logDirectory, LogFileName);
		_dataFolderPath = dataFolderPath;
	}

	public async Task<bool> EnsureStartedAsync()
	{
		if (IsRunning) return true;

		await _launchGate.WaitAsync().ConfigureAwait(false);
		try
		{
			if (IsRunning) return true;
			if (_disposed) return false;

			ServerLaunchTarget? target = _target;
			if (target == null)
			{
				LastLaunchFailure = "this build has no authority to run its matches";
				return false;
			}

			ResidentAuthority? previous = Resident;
			if (previous != null)
			{
				Volatile.Write(ref _resident, null);
				previous.Dispose();
			}

			uint steamAppId = GameContext.Steam.AppId;
			if (steamAppId == 0)
			{
				GameLog.LogToConsole("[LocalAuthority] this screen has no Steam application yet, so the authority it is starting will not be able to host a networked match");
			}

			var request = new ResidentAuthorityLaunchRequest(target, _logPath, _dataFolderPath)
			{
				SteamAppId = steamAppId
			};
			ResidentAuthorityLaunchAttempt attempt = await ResidentAuthority.LaunchAsync(request).ConfigureAwait(false);
			if (!attempt.Started || attempt.Authority == null)
			{
				LastLaunchFailure = attempt.Failure;
				return false;
			}

			if (_disposed)
			{
				attempt.Authority.Dispose();
				return false;
			}

			LastLaunchFailure = string.Empty;
			Volatile.Write(ref _resident, attempt.Authority);
			return true;
		}
		finally
		{
			_launchGate.Release();
		}
	}

	public async Task<LocalAuthorityReply> StartMatchAsync(ServerControlCommand command)
	{
		string logPath = LogPath;

		if (!await EnsureStartedAsync().ConfigureAwait(false))
		{
			return LocalAuthorityReply.Failed(LastLaunchFailure, logPath);
		}

		ResidentAuthority? resident = Resident;
		if (resident == null) return LocalAuthorityReply.Failed("this build has no authority to run its matches", logPath);

		ServerControlReply reply = await resident.SendAsync(command, command.WasmDebug ? System.Threading.Timeout.Infinite : 0).ConfigureAwait(false);
		if (!reply.Accepted) return LocalAuthorityReply.Failed(reply.Failure, resident.LogPath);

		return new LocalAuthorityReply(true, string.Empty, reply.Port, reply.MapHash, reply.WireTableHash, resident.LogPath, resident.ConsoleLogPath);
	}

	public void Pause()
	{
		ResidentAuthority? resident = Resident;
		if (resident == null) return;

		_ = resident.SendAsync(new ServerControlCommand { Kind = ServerControlKind.Pause });
	}

	public async Task<bool> PauseAsync()
	{
		ResidentAuthority? resident = Resident;
		if (resident == null) return false;

		try
		{
			ServerControlReply reply = await resident.SendAsync(new ServerControlCommand { Kind = ServerControlKind.Pause }).ConfigureAwait(false);
			return reply.Accepted;
		}
		catch (Exception exception) when (exception is IOException or TimeoutException or InvalidOperationException)
		{
			return false;
		}
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		ResidentAuthority? resident = Resident;
		Volatile.Write(ref _resident, null);
		resident?.Dispose();
	}
}
