using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Realm.Shared.Generation;

public class GpuFlopsBenchmarkResult
{
	public int BenchmarkVersion { get; set; }
	public double Teraflops { get; set; }
	public int VramMegabytes { get; set; }
	public string Device { get; set; } = string.Empty;
	public string Backend { get; set; } = string.Empty;
	public string Dtype { get; set; } = string.Empty;
	public string MeasuredAtUtc { get; set; } = string.Empty;
}

public static class GpuFlopsBenchmarkService
{
	private const int CurrentBenchmarkVersion = 3;
	private const string ResultPrefix = "REALM_BENCHMARK_RESULT ";
	private const string ScriptFileName = "fp4_flops_benchmark.py";
	private const int BenchmarkTimeoutMilliseconds = 120000;

	private static readonly object SyncRoot = new();
	private static readonly JsonSerializerOptions CacheSerializerOptions = new() { WriteIndented = true };
	private static GpuFlopsBenchmarkResult? _cachedResult;
	private static bool _cacheLoaded;
	private static Task<GpuFlopsBenchmarkResult?>? _runningTask;

	public static string CacheDirectory => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Godot",
		"app_userdata",
		"Realm",
		"generation");

	public static string CacheFilePath => Path.Combine(CacheDirectory, "gpu_benchmark.json");

	private static string ScriptFilePath => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli",
		"benchmark",
		ScriptFileName);

	public static GpuFlopsBenchmarkResult? GetCachedResult()
	{
		lock (SyncRoot)
		{
			if (!_cacheLoaded)
			{
				_cachedResult = LoadFromDisk();
				_cacheLoaded = true;
			}
			return _cachedResult;
		}
	}

	public static bool IsRunning
	{
		get
		{
			lock (SyncRoot)
			{
				return _runningTask is { IsCompleted: false };
			}
		}
	}

	public static bool EnsureCachedInBackground(Action<string>? log = null)
	{
		return StartBenchmark(null, log, onlyWhenUncached: true);
	}

	public static bool RunInBackground(Action<GpuFlopsBenchmarkResult?>? onCompleted = null, Action<string>? log = null)
	{
		return StartBenchmark(onCompleted, log, onlyWhenUncached: false);
	}

	private static bool StartBenchmark(Action<GpuFlopsBenchmarkResult?>? onCompleted, Action<string>? log, bool onlyWhenUncached)
	{
		Task<GpuFlopsBenchmarkResult?> task;
		lock (SyncRoot)
		{
			if (_runningTask is { IsCompleted: false }) return false;
			_runningTask = Task.Run(() => RunBenchmarkTask(log, onlyWhenUncached));
			task = _runningTask;
		}
		task.ContinueWith(
			completed => onCompleted?.Invoke(completed.Status == TaskStatus.RanToCompletion ? completed.Result : null),
			TaskScheduler.Default);
		return true;
	}

	private static GpuFlopsBenchmarkResult? RunBenchmarkTask(Action<string>? log, bool onlyWhenUncached)
	{
		if (onlyWhenUncached && GetCachedResult() is { Teraflops: > 0.0 } cachedResult)
		{
			return cachedResult;
		}
		return ExecuteBenchmark(log);
	}

	private static GpuFlopsBenchmarkResult? ExecuteBenchmark(Action<string>? log)
	{
		try
		{
			string? pythonPath = ResolvePythonPath(log);
			if (string.IsNullOrEmpty(pythonPath))
			{
				log?.Invoke("[GpuFlopsBenchmark] No Python interpreter was found.");
				return null;
			}

			string scriptPath = ExtractScript();
			ProcessStartInfo psi = GenerationProcess.CreateInfo(pythonPath);
			psi.ArgumentList.Add(scriptPath);
			ProcessResult processResult = RunCapturing(psi, BenchmarkTimeoutMilliseconds);
			if (processResult.ExitCode != 0)
			{
				log?.Invoke($"[GpuFlopsBenchmark] Benchmark exited with code {processResult.ExitCode}. {processResult.StandardError.Trim()}");
				return null;
			}

			GpuFlopsBenchmarkResult? result = ParseResult(processResult.StandardOutput, log);
			if (result == null) return null;
			if (result.VramMegabytes <= 0)
			{
				result.VramMegabytes = GpuMemoryDetector.GetTotalVramMegabytes() ?? 0;
			}
			result.BenchmarkVersion = CurrentBenchmarkVersion;
			result.MeasuredAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
			SaveToDisk(result);
			lock (SyncRoot)
			{
				_cachedResult = result;
				_cacheLoaded = true;
			}
			log?.Invoke($"[GpuFlopsBenchmark] {result.Teraflops:F1} TFLOPS on {result.Device} ({result.Backend}, {result.Dtype}), VRAM {result.VramMegabytes} MB.");
			return result;
		}
		catch (Exception exception)
		{
			log?.Invoke($"[GpuFlopsBenchmark] Benchmark failed: {exception.Message}");
			return null;
		}
	}

	private static GpuFlopsBenchmarkResult? ParseResult(string standardOutput, Action<string>? log)
	{
		string[] lines = standardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
		for (int index = lines.Length - 1; index >= 0; index--)
		{
			string line = lines[index].Trim();
			if (!line.StartsWith(ResultPrefix, StringComparison.Ordinal)) continue;
			string payload = line[ResultPrefix.Length..];
			try
			{
				using JsonDocument document = JsonDocument.Parse(payload);
				JsonElement root = document.RootElement;
				bool ok = root.TryGetProperty("ok", out JsonElement okElement) && okElement.ValueKind == JsonValueKind.True;
				double teraflops = root.TryGetProperty("tflops", out JsonElement tflopsElement) && tflopsElement.ValueKind == JsonValueKind.Number
					? tflopsElement.GetDouble()
					: 0.0;
				if (!ok || teraflops <= 0.0)
				{
					string error = root.TryGetProperty("error", out JsonElement errorElement) ? errorElement.GetString() ?? string.Empty : string.Empty;
					log?.Invoke($"[GpuFlopsBenchmark] Benchmark did not report a result. {error}");
					return null;
				}

				return new GpuFlopsBenchmarkResult
				{
					Teraflops = teraflops,
					VramMegabytes = root.TryGetProperty("vram_mb", out JsonElement vramElement) && vramElement.TryGetInt32(out int vramMegabytes) ? vramMegabytes : 0,
					Device = root.TryGetProperty("device", out JsonElement deviceElement) ? deviceElement.GetString() ?? string.Empty : string.Empty,
					Backend = root.TryGetProperty("backend", out JsonElement backendElement) ? backendElement.GetString() ?? string.Empty : string.Empty,
					Dtype = root.TryGetProperty("dtype", out JsonElement dtypeElement) ? dtypeElement.GetString() ?? string.Empty : string.Empty
				};
			}
			catch (JsonException exception)
			{
				log?.Invoke($"[GpuFlopsBenchmark] Could not read the benchmark result: {exception.Message}");
				return null;
			}
		}
		log?.Invoke("[GpuFlopsBenchmark] Benchmark did not produce a result line.");
		return null;
	}

	private static string? ResolvePythonPath(Action<string>? log)
	{
		string environmentId = ResolveBenchmarkEnvironmentId();
		try
		{
			string environmentPython = PythonModelEnvironment.EnsureEnvironment(environmentId, log);
			if (File.Exists(environmentPython)) return environmentPython;
			log?.Invoke($"[GpuFlopsBenchmark] The benchmark Python environment is missing its interpreter at {environmentPython}.");
			return null;
		}
		catch (Exception exception)
		{
			log?.Invoke($"[GpuFlopsBenchmark] Could not prepare the benchmark Python environment. {exception.Message}");
			return null;
		}
	}

	private static string ResolveBenchmarkEnvironmentId()
	{
		if (PythonModelEnvironment.IsEnvironmentReady(PythonModelEnvironment.GpuBenchmarkEnvironmentId))
		{
			return PythonModelEnvironment.GpuBenchmarkEnvironmentId;
		}
		if (PythonModelEnvironment.IsEnvironmentReady(PythonModelEnvironment.ComfyUiEnvironmentId))
		{
			return PythonModelEnvironment.ComfyUiEnvironmentId;
		}
		return PythonModelEnvironment.GpuBenchmarkEnvironmentId;
	}

	private static string ExtractScript()
	{
		string? directory = Path.GetDirectoryName(ScriptFilePath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		string resourceName = $"Realm.Shared.Generation.Scripts.{ScriptFileName}";
		using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
		if (stream == null)
		{
			throw new FileNotFoundException($"Embedded python script not found: {resourceName}");
		}
		using var output = File.Create(ScriptFilePath);
		stream.CopyTo(output);
		return ScriptFilePath;
	}

	private static GpuFlopsBenchmarkResult? LoadFromDisk()
	{
		try
		{
			if (!File.Exists(CacheFilePath)) return null;
			string json = File.ReadAllText(CacheFilePath);
			GpuFlopsBenchmarkResult? result = JsonSerializer.Deserialize<GpuFlopsBenchmarkResult>(json);
			return result != null && result.BenchmarkVersion == CurrentBenchmarkVersion && result.Teraflops > 0.0 ? result : null;
		}
		catch
		{
			return null;
		}
	}

	private static void SaveToDisk(GpuFlopsBenchmarkResult result)
	{
		Directory.CreateDirectory(CacheDirectory);
		string temporaryPath = CacheFilePath + ".tmp";
		File.WriteAllText(temporaryPath, JsonSerializer.Serialize(result, CacheSerializerOptions));
		File.Move(temporaryPath, CacheFilePath, true);
	}

	private static ProcessResult RunCapturing(ProcessStartInfo psi, int timeoutMilliseconds)
	{
		using var process = new Process { StartInfo = psi };
		var standardOutput = new StringBuilder();
		var standardError = new StringBuilder();
		process.OutputDataReceived += (_, eventArgs) =>
		{
			if (eventArgs.Data == null) return;
			lock (standardOutput) standardOutput.AppendLine(eventArgs.Data);
		};
		process.ErrorDataReceived += (_, eventArgs) =>
		{
			if (eventArgs.Data == null) return;
			lock (standardError) standardError.AppendLine(eventArgs.Data);
		};
		if (!process.Start())
		{
			return new ProcessResult(-1, string.Empty, "Failed to start process.");
		}
		if (psi.RedirectStandardInput) process.StandardInput.Close();
		process.BeginOutputReadLine();
		process.BeginErrorReadLine();
		if (!process.WaitForExit(timeoutMilliseconds))
		{
			try
			{
				process.Kill(entireProcessTree: true);
				process.WaitForExit(2000);
			}
			catch
			{
			}
			return new ProcessResult(-1, string.Empty, "Process timed out.");
		}
		process.WaitForExit();
		lock (standardOutput)
		{
			lock (standardError)
			{
				return new ProcessResult(process.ExitCode, standardOutput.ToString(), standardError.ToString());
			}
		}
	}

	private readonly record struct ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
