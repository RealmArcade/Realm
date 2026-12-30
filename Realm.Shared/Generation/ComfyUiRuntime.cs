using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Realm.Shared.Generation;

public static class ComfyUiRuntime
{
	private const int ExistingServerWaitSeconds = 30;
	private const int ServerReadyTimeoutSeconds = 300;

	private class ComfyUiServer
	{
		public ComfyUiServer(Process process, string baseUrl, string inputDirectory, string outputDirectory, string serverLogPath)
		{
			Process = process;
			BaseUrl = baseUrl;
			InputDirectory = inputDirectory;
			OutputDirectory = outputDirectory;
			ServerLogPath = serverLogPath;
		}

		public Process Process { get; }
		public string BaseUrl { get; }
		public string InputDirectory { get; }
		public string OutputDirectory { get; }
		public string ServerLogPath { get; }
	}

	private static readonly object SyncRoot = new();
	private static readonly object LogSyncRoot = new();
	private static readonly HttpClient ProbeHttp = new() { Timeout = TimeSpan.FromSeconds(3) };
	private static ComfyUiServer? _server;
	private static Thread? _warmupThread;
	private static long _stopGeneration;

	static ComfyUiRuntime()
	{
		AppDomain.CurrentDomain.ProcessExit += (_, _) => StopServer();
	}

	public static void StartServerInBackground(Action<string>? log = null)
	{
		if (!PythonModelEnvironment.IsEnvironmentReady(PythonModelEnvironment.ComfyUiEnvironmentId)) return;
		lock (SyncRoot)
		{
			if (_server != null && IsProcessAlive(_server.Process) && IsServerReachable(_server.BaseUrl))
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
			ComfyUiServer server = EnsureServer(log);
			List<string> scriptArguments =
			[
				"--task", task,
				"--base-url", server.BaseUrl,
				"--input-dir", server.InputDirectory,
				"--output-dir", server.OutputDirectory,
				"--server-log", server.ServerLogPath
			];
			scriptArguments.AddRange(arguments);
			GenerationResult result = PythonModelEnvironment.RunPythonScript(PythonModelEnvironment.ComfyUiEnvironmentId, "comfyui_generate.py", scriptArguments, log);
			if (!result.Success) ResetServerIfExited(server);
			return result;
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static bool IsProcessAlive(Process process)
	{
		try
		{
			return !process.HasExited;
		}
		catch
		{
			return false;
		}
	}

	private static void ResetServerIfExited(ComfyUiServer server)
	{
		lock (SyncRoot)
		{
			if (!ReferenceEquals(_server, server)) return;
			if (!IsProcessAlive(server.Process)) ResetServerState();
		}
	}

	private static bool IsStartCancelled(long? requiredStopGeneration)
	{
		return requiredStopGeneration.HasValue && requiredStopGeneration.Value != Volatile.Read(ref _stopGeneration);
	}

	private static bool WaitForExistingServer(ComfyUiServer server, Action<string>? log, long? requiredStopGeneration)
	{
		if (!IsProcessAlive(server.Process)) return false;
		if (IsServerReachable(server.BaseUrl)) return true;
		log?.Invoke("[ComfyUI] Waiting for the shared ComfyUI runtime...");
		DateTime deadline = DateTime.UtcNow.AddSeconds(ExistingServerWaitSeconds);
		while (DateTime.UtcNow < deadline)
		{
			if (IsStartCancelled(requiredStopGeneration))
			{
				ResetServerState();
				throw new OperationCanceledException();
			}
			if (!IsProcessAlive(server.Process)) return false;
			if (IsServerReachable(server.BaseUrl)) return true;
			Thread.Sleep(500);
		}
		return false;
	}

	private static ComfyUiServer EnsureServer(Action<string>? log, long? requiredStopGeneration = null)
	{
		lock (SyncRoot)
		{
			if (IsStartCancelled(requiredStopGeneration))
			{
				ResetServerState();
				throw new OperationCanceledException();
			}
			if (_server != null && WaitForExistingServer(_server, log, requiredStopGeneration))
			{
				return _server;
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
				"--dont-print-server",
				"--cache-ram", "12"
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
			ComfyUiServer server = new(process, baseUrl, inputDirectory, outputDirectory, serverLogPath);
			_server = server;

			DateTime deadline = DateTime.UtcNow.AddSeconds(ServerReadyTimeoutSeconds);
			while (DateTime.UtcNow < deadline)
			{
				if (IsStartCancelled(requiredStopGeneration))
				{
					ResetServerState();
					throw new OperationCanceledException();
				}

				if (!IsProcessAlive(process))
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

					return server;
				}

				Thread.Sleep(500);
			}

			string timeoutTail = ReadTail(serverLogPath);
			ResetServerState();
			throw new InvalidOperationException($"ComfyUI did not become ready in {ServerReadyTimeoutSeconds}s.\n{timeoutTail}");
		}
	}

	private static void ResetServerState()
	{
		ComfyUiServer? server = _server;
		_server = null;
		if (server == null) return;
		Process process = server.Process;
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
			("diffusion_models", ["flux2-klein-4b", "ultratex/diffusion_models", "trellis2-turbo", "wan2.2-ti2v-5b"]),
			("text_encoders", ["qwen3-4b", "gemma4", "stable-audio-3", "wan2.2-ti2v-5b"]),
			("vae", ["flux2-vae", "trellis2-turbo", "wan2.2-ti2v-5b"]),
			("clip_vision", ["trellis2-turbo"]),
			("checkpoints", ["stable-audio-3"]),
			("background_removal", ["ben3"]),
			("qwen-tts", ["qwen3-tts"]),
			("loras", ["ultratex/loras"]),
			("ultratex", ["ultratex"])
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
