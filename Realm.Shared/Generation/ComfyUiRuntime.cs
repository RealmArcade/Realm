using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Realm.Shared.Generation;

public static class ComfyUiRuntime
{
	private static readonly object SyncRoot = new();
	private static readonly object LogSyncRoot = new();
	private static readonly HttpClient ProbeHttp = new() { Timeout = TimeSpan.FromSeconds(3) };
	private static Process? _serverProcess;
	private static Thread? _warmupThread;
	private static long _stopGeneration;
	private static string? _baseUrl;
	private static string? _inputDirectory;
	private static string? _outputDirectory;
	private static string? _serverLogPath;

	static ComfyUiRuntime()
	{
		AppDomain.CurrentDomain.ProcessExit += (_, _) => StopServer();
	}

	public static void StartServerInBackground(Action<string>? log = null)
	{
		if (!PythonModelEnvironment.IsEnvironmentReady(PythonModelEnvironment.ComfyUiEnvironmentId)) return;
		lock (SyncRoot)
		{
			if (_serverProcess is { HasExited: false } && !string.IsNullOrEmpty(_baseUrl) && IsServerReachable(_baseUrl))
			{
				return;
			}

			if (_warmupThread is { IsAlive: true }) return;
			long startGeneration = Volatile.Read(ref _stopGeneration);
			Thread? warmupThread = null;
			warmupThread = new Thread(() =>
			{
				try
				{
					EnsureServer(log, startGeneration);
				}
				catch (OperationCanceledException)
				{
				}
				catch (Exception ex)
				{
					log?.Invoke($"[ComfyUI] Background startup failed: {ex.Message}");
				}
				finally
				{
					lock (SyncRoot)
					{
						if (ReferenceEquals(_warmupThread, warmupThread)) _warmupThread = null;
					}
				}
			})
			{
				Name = "RealmComfyUiWarmup",
				IsBackground = true
			};
			_warmupThread = warmupThread;
			warmupThread.Start();
		}
	}

	public static void StopServer()
	{
		Interlocked.Increment(ref _stopGeneration);
		lock (SyncRoot)
		{
			_warmupThread = null;
			ResetServerState();
		}
	}

	public static GenerationResult RunTask(string task, IReadOnlyList<string> arguments, Action<string>? log = null)
	{
		try
		{
			string baseUrl = EnsureServer(log);
			List<string> scriptArguments =
			[
				"--task", task,
				"--base-url", baseUrl,
				"--input-dir", _inputDirectory!,
				"--output-dir", _outputDirectory!,
				"--server-log", _serverLogPath!
			];
			scriptArguments.AddRange(arguments);
			GenerationResult result = PythonModelEnvironment.RunPythonScript(PythonModelEnvironment.ComfyUiEnvironmentId, "comfyui_generate.py", scriptArguments, log);
			if (!result.Success && _serverProcess is { HasExited: true })
			{
				ResetServerState();
			}
			return result;
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static bool IsStartCancelled(long? requiredStopGeneration)
	{
		return requiredStopGeneration.HasValue && requiredStopGeneration.Value != Volatile.Read(ref _stopGeneration);
	}

	private static string EnsureServer(Action<string>? log, long? requiredStopGeneration = null)
	{
		lock (SyncRoot)
		{
			if (IsStartCancelled(requiredStopGeneration)) throw new OperationCanceledException();
			if (_serverProcess is { HasExited: false } && !string.IsNullOrEmpty(_baseUrl) && IsServerReachable(_baseUrl))
			{
				return _baseUrl;
			}

			ResetServerState();
			log?.Invoke("[ComfyUI] Starting the ComfyUI runtime...");
			string pythonPath = PythonModelEnvironment.EnsureEnvironment(PythonModelEnvironment.ComfyUiEnvironmentId, log);
			string environmentDirectory = PythonModelEnvironment.EnvironmentDirectory(PythonModelEnvironment.ComfyUiEnvironmentId);
			string comfyDirectory = Path.Combine(environmentDirectory, "comfyui");
			string comfyMain = Path.Combine(comfyDirectory, "main.py");
			if (!File.Exists(comfyMain))
			{
				throw new FileNotFoundException($"ComfyUI runtime not found at {comfyMain}");
			}

			string runtimeDirectory = Path.Combine(environmentDirectory, "comfyui_runtime");
			string inputDirectory = Path.Combine(runtimeDirectory, "input");
			string outputDirectory = Path.Combine(runtimeDirectory, "output");
			string tempDirectory = Path.Combine(runtimeDirectory, "temp");
			string userDirectory = Path.Combine(runtimeDirectory, "user");
			foreach (string directory in new[] { runtimeDirectory, inputDirectory, outputDirectory, tempDirectory, userDirectory })
			{
				Directory.CreateDirectory(directory);
			}

			Directory.CreateDirectory(Path.Combine(comfyDirectory, "models", "qwen-tts", "Qwen3-TTS-Tokenizer-12Hz"));
			string extraPathsPath = Path.Combine(runtimeDirectory, "extra_model_paths.yaml");
			WriteExtraModelPaths(extraPathsPath);
			string serverLogPath = Path.Combine(runtimeDirectory, "comfyui.log");
			File.WriteAllText(serverLogPath, string.Empty);

			int port = FindFreePort();
			string baseUrl = $"http://127.0.0.1:{port}";
			ProcessStartInfo psi = GenerationProcess.CreateInfo(pythonPath, comfyDirectory);
			psi.Environment["USE_HUB_KERNELS"] = "NO";
			foreach (string argument in new[]
			{
				comfyMain,
				"--listen", "127.0.0.1",
				"--port", port.ToString(),
				"--input-directory", inputDirectory,
				"--output-directory", outputDirectory,
				"--temp-directory", tempDirectory,
				"--user-directory", userDirectory,
				"--extra-model-paths-config", extraPathsPath,
				"--disable-auto-launch",
				"--dont-print-server"
			})
			{
				psi.ArgumentList.Add(argument);
			}

			Process process = new() { StartInfo = psi };
			process.OutputDataReceived += (_, e) => AppendServerLog(serverLogPath, e.Data);
			process.ErrorDataReceived += (_, e) => AppendServerLog(serverLogPath, e.Data);
			if (!process.Start())
			{
				throw new InvalidOperationException("Failed to start the ComfyUI runtime.");
			}

			if (psi.RedirectStandardInput) process.StandardInput.Close();
			process.BeginOutputReadLine();
			process.BeginErrorReadLine();
			_serverProcess = process;
			_baseUrl = baseUrl;
			_inputDirectory = inputDirectory;
			_outputDirectory = outputDirectory;
			_serverLogPath = serverLogPath;

			DateTime deadline = DateTime.UtcNow.AddSeconds(300);
			while (DateTime.UtcNow < deadline)
			{
				if (IsStartCancelled(requiredStopGeneration))
				{
					ResetServerState();
					throw new OperationCanceledException();
				}

				if (process.HasExited)
				{
					string tail = ReadTail(serverLogPath);
					ResetServerState();
					throw new InvalidOperationException($"ComfyUI exited with code {process.ExitCode}.\n{tail}");
				}

				if (IsServerReachable(baseUrl))
				{
					if (IsStartCancelled(requiredStopGeneration))
					{
						ResetServerState();
						throw new OperationCanceledException();
					}

					return baseUrl;
				}

				Thread.Sleep(500);
			}

			string timeoutTail = ReadTail(serverLogPath);
			ResetServerState();
			throw new InvalidOperationException($"ComfyUI did not become ready in 300s.\n{timeoutTail}");
		}
	}

	private static void ResetServerState()
	{
		Process? process = _serverProcess;
		_serverProcess = null;
		_baseUrl = null;
		_inputDirectory = null;
		_outputDirectory = null;
		_serverLogPath = null;
		if (process == null) return;
		try
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
				process.WaitForExit(2000);
			}
		}
		catch
		{
		}
		finally
		{
			process.Dispose();
		}
	}

	private static bool IsServerReachable(string baseUrl)
	{
		try
		{
			using HttpResponseMessage response = ProbeHttp.GetAsync($"{baseUrl}/api/system_stats").GetAwaiter().GetResult();
			return response.IsSuccessStatusCode;
		}
		catch
		{
			return false;
		}
	}

	private static int FindFreePort()
	{
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint)listener.LocalEndpoint).Port;
	}

	private static void AppendServerLog(string path, string? line)
	{
		if (line == null) return;
		lock (LogSyncRoot)
		{
			try
			{
				File.AppendAllText(path, line + Environment.NewLine);
			}
			catch
			{
			}
		}
	}

	private static string ReadTail(string path)
	{
		try
		{
			if (!File.Exists(path)) return string.Empty;
			string text = File.ReadAllText(path);
			return text.Length <= 4000 ? text : text[^4000..];
		}
		catch
		{
			return string.Empty;
		}
	}

	private static void WriteExtraModelPaths(string path)
	{
		string root = ModelStore.Root.Replace('\\', '/');
		var sections = new (string Name, string[] Directories)[]
		{
			("diffusion_models", ["ultratex/diffusion_models", "qwen-image-2.1"]),
			("text_encoders", ["qwen3-8b", "qwen3-vl-8b", "gemma4", "stable-audio-3"]),
			("vae", ["flux2-vae", "qwen-image-2.1-vae", "ultratex/vae"]),
			("checkpoints", ["stable-audio-3", "hunyuan3d-v2.1"]),
			("background_removal", ["ben3"]),
			("qwen-tts", ["qwen3-tts"]),
			("loras", ["ultratex/loras"]),
			("embeddings", ["ultratex/embeddings"])
		};

		var builder = new StringBuilder();
		builder.AppendLine("realm_models:");
		builder.AppendLine($"    base_path: \"{root}\"");
		foreach ((string name, string[] directories) in sections)
		{
			builder.AppendLine($"    {name}: |");
			foreach (string directory in directories)
			{
				builder.AppendLine($"        {directory}");
			}
		}

		File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
	}
}
