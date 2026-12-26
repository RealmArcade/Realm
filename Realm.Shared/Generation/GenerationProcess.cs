using System.Diagnostics;
using System.Text;

namespace Realm.Shared.Generation;

public static class GenerationProcess
{
	public static int Run(ProcessStartInfo psi, Action<string>? log = null)
	{
		using var proc = new Process { StartInfo = psi };
		proc.OutputDataReceived += (_, e) =>
		{
			if (e.Data == null) return;
			if (log != null) log(e.Data);
			else Console.WriteLine(e.Data);
		};
		proc.ErrorDataReceived += (_, e) =>
		{
			if (e.Data == null) return;
			if (log != null) log(e.Data);
			else Console.Error.WriteLine(e.Data);
		};

		if (!proc.Start())
		{
			throw new InvalidOperationException($"Failed to start process: {psi.FileName}");
		}

		if (psi.RedirectStandardInput)
		{
			proc.StandardInput.Close();
		}

		proc.BeginOutputReadLine();
		proc.BeginErrorReadLine();
		proc.WaitForExit();
		return proc.ExitCode;
	}

	public static (int ExitCode, string StdOut, string StdErr) Capture(ProcessStartInfo psi)
	{
		using var proc = new Process { StartInfo = psi };
		var stdout = new StringBuilder();
		var stderr = new StringBuilder();
		proc.OutputDataReceived += (_, e) =>
		{
			if (e.Data != null) stdout.AppendLine(e.Data);
		};
		proc.ErrorDataReceived += (_, e) =>
		{
			if (e.Data != null) stderr.AppendLine(e.Data);
		};

		if (!proc.Start())
		{
			throw new InvalidOperationException($"Failed to start process: {psi.FileName}");
		}

		if (psi.RedirectStandardInput)
		{
			proc.StandardInput.Close();
		}

		proc.BeginOutputReadLine();
		proc.BeginErrorReadLine();
		proc.WaitForExit();
		return (proc.ExitCode, stdout.ToString(), stderr.ToString());
	}

	public static ProcessStartInfo CreateInfo(string fileName, string? workingDirectory = null)
	{
		return new ProcessStartInfo
		{
			FileName = fileName,
			WorkingDirectory = workingDirectory ?? string.Empty,
			UseShellExecute = false,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			CreateNoWindow = true
		};
	}
}
