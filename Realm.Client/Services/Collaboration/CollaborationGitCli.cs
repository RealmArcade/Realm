using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Realm.Client.Services.Collaboration;

public readonly record struct CollaborationGitCommandResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut)
{
	public bool Success => ExitCode == 0 && !TimedOut;

	public string CombinedOutput
	{
		get
		{
			string first = StandardError.Trim();
			string second = StandardOutput.Trim();
			if (first.Length == 0) return second;
			if (second.Length == 0) return first;
			return first + Environment.NewLine + second;
		}
	}
}

public static class CollaborationGitCli
{
	private static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(45);
	private static readonly TimeSpan AvailabilityTimeout = TimeSpan.FromSeconds(10);

	public static async Task<CollaborationGitCommandResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, TimeSpan? timeout = null)
	{
		var startInfo = new ProcessStartInfo("git")
		{
			WorkingDirectory = workingDirectory,
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};

		for (int index = 0; index < arguments.Count; index++)
		{
			startInfo.ArgumentList.Add(arguments[index]);
		}

		startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
		startInfo.Environment["GCM_INTERACTIVE"] = "never";
		startInfo.Environment["GIT_ASKPASS"] = "echo";

		using var process = new Process { StartInfo = startInfo };
		try
		{
			if (!process.Start()) return new CollaborationGitCommandResult(-1, string.Empty, "Git could not be started.", false);
		}
		catch (Win32Exception exception)
		{
			return new CollaborationGitCommandResult(-1, string.Empty, "Git is not installed or cannot be started: " + exception.Message, false);
		}

		Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
		Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();
		using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeoutSource.CancelAfter(timeout ?? DefaultCommandTimeout);

		try
		{
			await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			KillProcessQuietly(process);
			string timedOutOutput = await ReadOutputQuietly(standardOutputTask).ConfigureAwait(false);
			string timedOutError = await ReadOutputQuietly(standardErrorTask).ConfigureAwait(false);
			if (cancellationToken.IsCancellationRequested) throw;
			return new CollaborationGitCommandResult(-1, timedOutOutput, "Git timed out. " + timedOutError, true);
		}

		string standardOutput = await ReadOutputQuietly(standardOutputTask).ConfigureAwait(false);
		string standardError = await ReadOutputQuietly(standardErrorTask).ConfigureAwait(false);
		return new CollaborationGitCommandResult(process.ExitCode, standardOutput, standardError, false);
	}

	public static async Task<string> EnsureAvailableAsync(string workingDirectory, CancellationToken cancellationToken)
	{
		CollaborationGitCommandResult result = await RunAsync(workingDirectory, new[] { "--version" }, cancellationToken, AvailabilityTimeout).ConfigureAwait(false);
		if (result.Success) return string.Empty;
		string output = result.CombinedOutput;
		return output.Length == 0 ? "Git is not installed or cannot be started." : output;
	}

	private static async Task<string> ReadOutputQuietly(Task<string> outputTask)
	{
		try
		{
			return await outputTask.ConfigureAwait(false);
		}
		catch (Exception)
		{
			return string.Empty;
		}
	}

	private static void KillProcessQuietly(Process process)
	{
		try
		{
			if (!process.HasExited) process.Kill(true);
		}
		catch (Exception)
		{
		}
	}
}
