using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public static class AudioCppServer
{
	private static readonly HttpClient HealthHttp = new() { Timeout = TimeSpan.FromSeconds(2) };
	private static readonly HttpClient RequestHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

	public static GenerationResult RunTask(
		string toolPath,
		string modelPath,
		string family,
		string task,
		string modelId,
		string? backend,
		JsonObject requestFields,
		string outputPath,
		Action<string>? log = null)
	{
		int port = FindFreePort();
		string baseUrl = $"http://127.0.0.1:{port}";
		string workingDirectory = Path.GetDirectoryName(toolPath) ?? string.Empty;
		var psi = GenerationProcess.CreateInfo(toolPath, workingDirectory);
		psi.ArgumentList.Add("--model");
		psi.ArgumentList.Add(modelPath);
		psi.ArgumentList.Add("--family");
		psi.ArgumentList.Add(family);
		psi.ArgumentList.Add("--task");
		psi.ArgumentList.Add(task);
		psi.ArgumentList.Add("--backend");
		psi.ArgumentList.Add(backend ?? ModelCatalog.AudioCppDefaultBackend);
		psi.ArgumentList.Add("--device");
		psi.ArgumentList.Add("0");
		psi.ArgumentList.Add("--host");
		psi.ArgumentList.Add("127.0.0.1");
		psi.ArgumentList.Add("--port");
		psi.ArgumentList.Add(port.ToString());
		psi.ArgumentList.Add("--no-ui");

		var outputTail = new StringBuilder();
		using var process = new Process { StartInfo = psi };
		string? sessionId = null;
		void AppendLine(string line)
		{
			lock (outputTail)
			{
				outputTail.AppendLine(line);
				if (outputTail.Length > 8000) outputTail.Remove(0, outputTail.Length - 8000);
			}
			log?.Invoke(line);
		}

		process.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLine(e.Data); };
		process.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendLine(e.Data); };

		try
		{
			if (!process.Start())
			{
				return new GenerationResult(false, Error: $"Failed to start audio.cpp server: {toolPath}");
			}

			sessionId = AssetWorkflowQueue.CurrentSessionId;
			GenerationProcess.RegisterSessionProcess(sessionId, process);
			if (psi.RedirectStandardInput) process.StandardInput.Close();
			process.BeginOutputReadLine();
			process.BeginErrorReadLine();

			if (!WaitForHealth(baseUrl, process, outputTail, log))
			{
				return new GenerationResult(false, Error: $"audio.cpp server did not become ready. {Tail(outputTail)}");
			}

			string requestBody = new JsonObject
			{
				["model"] = modelId,
				["request"] = requestFields
			}.ToJsonString();
			using var content = new StringContent(requestBody, Encoding.UTF8, "application/json");
			using var response = RequestHttp.PostAsync($"{baseUrl}/v1/tasks/run", content).GetAwaiter().GetResult();
			string responseBody = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
			if (!response.IsSuccessStatusCode)
			{
				return new GenerationResult(false, Error: $"audio.cpp server returned {(int)response.StatusCode}: {responseBody}");
			}

			using var document = JsonDocument.Parse(responseBody);
			if (!document.RootElement.TryGetProperty("audio", out var audioProperty) || audioProperty.ValueKind != JsonValueKind.String)
			{
				return new GenerationResult(false, Error: $"audio.cpp server response has no audio: {Truncate(responseBody)}");
			}

			byte[] audioBytes = Convert.FromBase64String(audioProperty.GetString() ?? string.Empty);
			string fullOutputPath = Path.GetFullPath(outputPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);
			File.WriteAllBytes(fullOutputPath, audioBytes);
			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
		finally
		{
			GenerationProcess.UnregisterSessionProcess(sessionId, process);
			try
			{
				if (!process.HasExited)
				{
					process.Kill(entireProcessTree: true);
					process.WaitForExit(5000);
				}
			}
			catch
			{
			}
		}
	}

	private static bool WaitForHealth(string baseUrl, Process process, StringBuilder outputTail, Action<string>? log)
	{
		var stopwatch = Stopwatch.StartNew();
		while (stopwatch.Elapsed < TimeSpan.FromMinutes(5))
		{
			if (process.HasExited) return false;
			try
			{
				using var response = HealthHttp.GetAsync($"{baseUrl}/health").GetAwaiter().GetResult();
				if (response.IsSuccessStatusCode)
				{
					log?.Invoke("[AudioCppServer] Server is ready.");
					return true;
				}
			}
			catch
			{
			}
			Thread.Sleep(500);
		}

		return false;
	}

	private static string Tail(StringBuilder outputTail)
	{
		lock (outputTail)
		{
			return outputTail.ToString().Trim();
		}
	}

	private static string Truncate(string value)
	{
		return value.Length <= 500 ? value : value[..500] + "...";
	}

	private static int FindFreePort()
	{
		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		int port = ((IPEndPoint)listener.LocalEndpoint).Port;
		listener.Stop();
		return port;
	}
}
