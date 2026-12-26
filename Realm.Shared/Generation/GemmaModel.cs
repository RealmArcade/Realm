using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public record TextModelRequest(string Prompt, string? ImagePath = null, bool Think = false);

public record TextModelResult(bool Success, string Text, string? Error = null);

public static class GemmaModel
{
	public const int RecommendedVramMegabytes = 8192;

	private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
	private static readonly HttpClient ProbeHttp = new() { Timeout = TimeSpan.FromSeconds(2) };

	public static string OllamaUrl
	{
		get
		{
			string? host = Environment.GetEnvironmentVariable("OLLAMA_HOST");
			return string.IsNullOrWhiteSpace(host) ? "http://127.0.0.1:11434" : host.TrimEnd('/');
		}
	}

	public static TextModelResult Generate(TextModelRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.Prompt))
		{
			return new TextModelResult(false, string.Empty, "Prompt is empty.");
		}

		string? currentSessionId = AssetWorkflowQueue.CurrentSessionId;
		CancellationToken cancellationToken = currentSessionId != null
			? AssetWorkflowQueue.GetSessionCancellationToken(currentSessionId)
			: CancellationToken.None;
		if (cancellationToken.IsCancellationRequested)
		{
			return new TextModelResult(false, string.Empty, "The generation session was deleted.");
		}

		try
		{
			EnsureServerRunning(log);

			var payload = new Dictionary<string, object?>
			{
				["model"] = ModelCatalog.Gemma4OllamaModel,
				["prompt"] = request.Prompt,
				["stream"] = false,
				["think"] = request.Think,
				["keep_alive"] = 0,
				["options"] = new { temperature = 1.0, top_p = 0.95, top_k = 64, num_ctx = 4096 }
			};

			if (!string.IsNullOrWhiteSpace(request.ImagePath))
			{
				if (!File.Exists(request.ImagePath))
				{
					return new TextModelResult(false, string.Empty, $"Image not found: {request.ImagePath}");
				}
				payload["images"] = new[] { Convert.ToBase64String(File.ReadAllBytes(request.ImagePath)) };
			}

			using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
			using var response = Http.PostAsync($"{OllamaUrl}/api/generate", content, cancellationToken).GetAwaiter().GetResult();
			string body = response.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
			if (!response.IsSuccessStatusCode)
			{
				return new TextModelResult(false, string.Empty, $"Ollama returned {(int)response.StatusCode}: {body}");
			}

			using var document = JsonDocument.Parse(body);
			string text = document.RootElement.TryGetProperty("response", out var responseProperty)
				? responseProperty.GetString() ?? string.Empty
				: string.Empty;
			return new TextModelResult(true, text);
		}
		catch (OperationCanceledException)
		{
			return new TextModelResult(false, string.Empty, "The generation session was deleted.");
		}
		catch (Exception ex)
		{
			return new TextModelResult(false, string.Empty, ex.Message);
		}
	}

	private static void EnsureServerRunning(Action<string>? log)
	{
		if (IsServerReachable()) return;

		log?.Invoke("[Gemma] Starting ollama serve...");
		var psi = new ProcessStartInfo
		{
			FileName = "ollama",
			ArgumentList = { "serve" },
			UseShellExecute = false,
			CreateNoWindow = true
		};
		Process? serverProcess = Process.Start(psi);
		if (serverProcess != null) GenerationProcess.RegisterSessionProcess(null, serverProcess);

		for (int attempt = 0; attempt < 30; attempt++)
		{
			if (IsServerReachable()) return;
			Thread.Sleep(1000);
		}

		throw new InvalidOperationException("Ollama server did not start on " + OllamaUrl);
	}

	private static bool IsServerReachable()
	{
		try
		{
			using var response = ProbeHttp.GetAsync($"{OllamaUrl}/api/tags").GetAwaiter().GetResult();
			return response.IsSuccessStatusCode;
		}
		catch
		{
			return false;
		}
	}
}
