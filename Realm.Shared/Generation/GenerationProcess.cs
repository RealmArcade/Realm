using System.Diagnostics;
using System.Text;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public static class GenerationProcess
{
	private static readonly object SessionProcessSyncRoot = new();
	private static readonly Dictionary<string, List<Process>> SessionProcesses = new(StringComparer.Ordinal);
	private static bool _shuttingDown;

	static GenerationProcess()
	{
		AppDomain.CurrentDomain.ProcessExit += (_, _) => KillAllProcesses();
	}

	private static string ProcessKey(string? sessionId)
	{
		return string.IsNullOrWhiteSpace(sessionId) ? string.Empty : sessionId;
	}

	public static void RegisterSessionProcess(string? sessionId, Process process)
	{
		string key = ProcessKey(sessionId);
		bool shouldKill;
		lock (SessionProcessSyncRoot)
		{
			if (!SessionProcesses.TryGetValue(key, out List<Process>? processes))
			{
				processes = new List<Process>();
				SessionProcesses[key] = processes;
			}
			processes.Add(process);
			shouldKill = _shuttingDown || (key.Length > 0 && AssetWorkflowQueue.IsSessionCancelled(key));
		}
		if (shouldKill) KillProcess(process);
	}

	public static void UnregisterSessionProcess(string? sessionId, Process process)
	{
		string key = ProcessKey(sessionId);
		lock (SessionProcessSyncRoot)
		{
			if (!SessionProcesses.TryGetValue(key, out List<Process>? processes)) return;
			processes.Remove(process);
			if (processes.Count == 0) SessionProcesses.Remove(key);
		}
	}

	public static void KillSessionProcesses(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return;
		List<Process>? processes;
		lock (SessionProcessSyncRoot)
		{
			if (!SessionProcesses.TryGetValue(sessionId, out List<Process>? existing)) return;
			processes = new List<Process>(existing);
			SessionProcesses.Remove(sessionId);
		}

		foreach (Process process in processes)
		{
			KillProcess(process);
		}
	}

	public static void KillAllProcesses()
	{
		var processes = new List<Process>();
		lock (SessionProcessSyncRoot)
		{
			_shuttingDown = true;
			foreach (List<Process> sessionProcesses in SessionProcesses.Values)
			{
				processes.AddRange(sessionProcesses);
			}
			SessionProcesses.Clear();
		}

		foreach (Process process in processes)
		{
			KillProcess(process);
		}
	}

	private static void KillProcess(Process process)
	{
		try
		{
			if (process.HasExited) return;
			process.Kill(entireProcessTree: true);
			process.WaitForExit(2000);
		}
		catch
		{
		}
	}

	public static int Run(ProcessStartInfo psi, Action<string>? log = null)
	{
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		using var proc = new Process { StartInfo = psi };
		proc.OutputDataReceived += (_, e) =>
		{
			if (e.Data == null) return;
			WorkflowTiming.CaptureSubprocessLine(e.Data);
			if (log != null) log(e.Data);
			else Console.WriteLine(e.Data);
		};
		proc.ErrorDataReceived += (_, e) =>
		{
			if (e.Data == null) return;
			WorkflowTiming.CaptureSubprocessLine(e.Data);
			if (log != null) log(e.Data);
			else Console.Error.WriteLine(e.Data);
		};

		if (!proc.Start())
		{
			throw new InvalidOperationException($"Failed to start process: {psi.FileName}");
		}

		string? sessionId = AssetWorkflowQueue.CurrentSessionId;
		RegisterSessionProcess(sessionId, proc);
		try
		{
			if (psi.RedirectStandardInput)
			{
				proc.StandardInput.Close();
			}

			proc.BeginOutputReadLine();
			proc.BeginErrorReadLine();
			proc.WaitForExit();
			return proc.ExitCode;
		}
		finally
		{
			UnregisterSessionProcess(sessionId, proc);
		}
	}

	public static (int ExitCode, string StdOut, string StdErr) Capture(ProcessStartInfo psi)
	{
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		using var proc = new Process { StartInfo = psi };
		var stdout = new StringBuilder();
		var stderr = new StringBuilder();
		proc.OutputDataReceived += (_, e) =>
		{
			if (e.Data == null) return;
			WorkflowTiming.CaptureSubprocessLine(e.Data);
			stdout.AppendLine(e.Data);
		};
		proc.ErrorDataReceived += (_, e) =>
		{
			if (e.Data == null) return;
			WorkflowTiming.CaptureSubprocessLine(e.Data);
			stderr.AppendLine(e.Data);
		};

		if (!proc.Start())
		{
			throw new InvalidOperationException($"Failed to start process: {psi.FileName}");
		}

		string? sessionId = AssetWorkflowQueue.CurrentSessionId;
		RegisterSessionProcess(sessionId, proc);
		try
		{
			if (psi.RedirectStandardInput)
			{
				proc.StandardInput.Close();
			}

			proc.BeginOutputReadLine();
			proc.BeginErrorReadLine();
			proc.WaitForExit();
			return (proc.ExitCode, stdout.ToString(), stderr.ToString());
		}
		finally
		{
			UnregisterSessionProcess(sessionId, proc);
		}
	}

	public static ProcessStartInfo CreateInfo(string fileName, string? workingDirectory = null)
	{
		var info = new ProcessStartInfo
		{
			FileName = fileName,
			WorkingDirectory = workingDirectory ?? string.Empty,
			UseShellExecute = false,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			CreateNoWindow = true
		};
		info.Environment["PYTHONUTF8"] = "1";
		info.Environment["PYTHONIOENCODING"] = "utf-8";
		return info;
	}
}
