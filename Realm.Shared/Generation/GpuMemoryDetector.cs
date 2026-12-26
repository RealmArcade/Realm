using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public static class GpuMemoryDetector
{
	private static readonly Lazy<int?> CachedTotalVramMegabytes = new(DetectTotalVramMegabytes);

	public static int? GetTotalVramMegabytes() => CachedTotalVramMegabytes.Value;

	public static int? DetectTotalVramMegabytes()
	{
		string? overrideValue = Environment.GetEnvironmentVariable("REALM_GPU_VRAM_MB");
		if (int.TryParse(overrideValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int overrideMegabytes) && overrideMegabytes > 0)
		{
			return overrideMegabytes;
		}

		int? nvidiaMegabytes = DetectNvidiaVramMegabytes();
		if (nvidiaMegabytes.HasValue) return nvidiaMegabytes;

		int? amdMegabytes = DetectAmdVramMegabytes();
		if (amdMegabytes.HasValue) return amdMegabytes;

		if (OperatingSystem.IsMacOS())
		{
			int? appleMegabytes = DetectAppleVramMegabytes();
			if (appleMegabytes.HasValue) return appleMegabytes;
		}

		if (OperatingSystem.IsWindows())
		{
			int? windowsMegabytes = DetectWindowsVramMegabytes();
			if (windowsMegabytes.HasValue) return windowsMegabytes;
		}

		return null;
	}

	private static int? DetectNvidiaVramMegabytes()
	{
		string? output = RunCapture("nvidia-smi", ["--query-gpu=memory.total", "--format=csv,noheader,nounits"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		int maximumMegabytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int megabytes) && megabytes > maximumMegabytes)
			{
				maximumMegabytes = megabytes;
			}
		}

		return maximumMegabytes > 0 ? maximumMegabytes : null;
	}

	private static int? DetectAmdVramMegabytes()
	{
		if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return null;
		string? output = RunCapture("rocm-smi", ["--showmeminfo", "vram"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		long maximumBytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		{
			if (!line.Contains("VRAM Total Memory", StringComparison.OrdinalIgnoreCase)) continue;
			Match match = Regex.Match(line, @"(\d{6,})");
			if (!match.Success) continue;
			if (long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes) && bytes > maximumBytes)
			{
				maximumBytes = bytes;
			}
		}

		return maximumBytes > 0 ? (int)(maximumBytes / (1024 * 1024)) : null;
	}

	private static int? DetectAppleVramMegabytes()
	{
		string? output = RunCapture("system_profiler", ["SPDisplaysDataType"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		int maximumMegabytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		{
			if (!line.Contains("VRAM", StringComparison.OrdinalIgnoreCase)) continue;
			Match match = Regex.Match(line, @"(\d+(?:\.\d+)?)\s*(MB|GB)", RegexOptions.IgnoreCase);
			if (!match.Success) continue;
			double value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
			bool isGigabytes = match.Groups[2].Value.Equals("GB", StringComparison.OrdinalIgnoreCase);
			int megabytes = (int)Math.Round(isGigabytes ? value * 1024.0 : value);
			if (megabytes > maximumMegabytes) maximumMegabytes = megabytes;
		}

		return maximumMegabytes > 0 ? maximumMegabytes : null;
	}

	private static int? DetectWindowsVramMegabytes()
	{
		const string script = "$keys = Get-ChildItem 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}' -ErrorAction SilentlyContinue; $values = foreach ($key in $keys) { $item = Get-ItemProperty $key.PSPath -ErrorAction SilentlyContinue; $property = $item.PSObject.Properties['HardwareInformation.qwMemorySize']; if ($property -and $property.Value) { [math]::Round([double]$property.Value / 1MB) } }; ($values | Measure-Object -Maximum).Maximum";
		string? output = RunCapture("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], 8000);
		if (string.IsNullOrWhiteSpace(output)) return null;
		string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		int maximumMegabytes = 0;
		foreach (string line in lines)
		{
			if (double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out double megabytes) && megabytes > maximumMegabytes)
			{
				maximumMegabytes = (int)Math.Round(megabytes);
			}
		}

		return maximumMegabytes > 0 ? maximumMegabytes : null;
	}

	private static string? RunCapture(string fileName, IReadOnlyList<string> arguments, int timeoutMilliseconds)
	{
		try
		{
			var psi = new ProcessStartInfo
			{
				FileName = fileName,
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true
			};
			foreach (string argument in arguments) psi.ArgumentList.Add(argument);
			using var process = new Process { StartInfo = psi };
			if (!process.Start()) return null;
			string? sessionId = AssetWorkflowQueue.CurrentSessionId;
			GenerationProcess.RegisterSessionProcess(sessionId, process);
			try
			{
				Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
				process.ErrorDataReceived += (_, _) => { };
				process.BeginErrorReadLine();
				if (!process.WaitForExit(timeoutMilliseconds))
				{
					try
					{
						process.Kill(true);
					}
					catch
					{
					}
					return null;
				}

				outputTask.Wait(1000);
				return outputTask.IsCompletedSuccessfully ? outputTask.Result : null;
			}
			finally
			{
				GenerationProcess.UnregisterSessionProcess(sessionId, process);
			}
		}
		catch
		{
			return null;
		}
	}
}
