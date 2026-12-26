using System.Diagnostics;
using System.Reflection;
using Realm.Shared.Generation;

namespace Realm.Shared.Animation;

public static class SkinTokensSetup
{
	private const string RepoUrl = "https://github.com/VAST-AI-Research/SkinTokens.git";
	private const string RepoCommit = "273b691d35989d71cd17ff2895fdc735097b92d1";
	private const string ModelRepoId = "VAST-AI/SkinTokens";
	private const string ModelRevision = "79736cad0fd84de384d5eede659b4ebd24effe33";
	private const string LlmRepoId = "Qwen/Qwen3-0.6B";
	private const string LlmRevision = "c1899de289a04d12100db370d81485cdf75e47ca";
	private const string CheckpointRelativePath = "experiments/articulation_xl_quantization_256_token_4/grpo_1400.ckpt";
	private const string TorchVersion = "2.7.0";
	private const string PythonVersion = "3.11";

	private static readonly string AppDataRoot = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli");

	private static readonly string[] Requirements =
	{
		"transformers==5.27.1",
		"diffusers==0.35.2",
		"numpy==1.26.4",
		"python-box",
		"einops",
		"omegaconf",
		"lightning",
		"addict",
		"fast-simplification",
		"bpy==5.0.1",
		"trimesh",
		"open3d",
		"huggingface_hub",
		"bottle",
		"tornado",
		"requests",
		"tqdm",
		"safetensors",
		"scipy"
	};

	public static string NodeDir
	{
		get
		{
			string? overrideDir = Environment.GetEnvironmentVariable("SKINTOKENS_DIR");
			return string.IsNullOrWhiteSpace(overrideDir) ? Path.Combine(AppDataRoot, "SkinTokens") : overrideDir;
		}
	}

	public static string RepoDir => Path.Combine(NodeDir, "repo");
	public static string VenvDir => Path.Combine(NodeDir, "venv");
	public static string ShimDir => Path.Combine(NodeDir, "shim");
	public static string ServerScriptPath => Path.Combine(RepoDir, "server.py");

	public static string PythonExePath
	{
		get
		{
			bool isWindows = OperatingSystem.IsWindows();
			return Path.Combine(VenvDir, isWindows ? Path.Combine("Scripts", "python.exe") : Path.Combine("bin", "python"));
		}
	}

	private static string CheckpointPath => Path.Combine([RepoDir, .. CheckpointRelativePath.Split('/')]);
	private static string LlmConfigPath => Path.Combine(RepoDir, "models", "Qwen3-0.6B", "config.json");
	private static string VenvMarkerPath => Path.Combine(VenvDir, "install_completed.marker");

	public static bool IsSetupComplete() =>
		File.Exists(ServerScriptPath) &&
		File.Exists(PythonExePath) &&
		File.Exists(VenvMarkerPath) &&
		File.Exists(CheckpointPath) &&
		File.Exists(LlmConfigPath);

	public static void EnsureSetup(Action<string>? logCallback = null)
	{
		void Log(string message)
		{
			logCallback?.Invoke(message);
			Console.WriteLine(message);
		}

		if (IsSetupComplete())
		{
			WriteWrapperFiles();
			Log("[SkinTokens] Environment is ready.");
			return;
		}

		Directory.CreateDirectory(NodeDir);
		Directory.CreateDirectory(RepoDir);

		WriteWrapperFiles();
		EnsureShim(Log);
		EnsureRepo(Log);
		EnsureVenv(Log);
		EnsureModels(Log);

		Log("[SkinTokens] Setup complete.");
	}

	public static void WriteWrapperFiles()
	{
		var assembly = Assembly.GetExecutingAssembly();
		ExtractResource(assembly, "Realm.Shared.SkinTokensSetup.server.py", ServerScriptPath);
		ExtractResource(assembly, "Realm.Shared.SkinTokensSetup.download_skintokens.py", Path.Combine(NodeDir, "download_skintokens.py"));
	}

	private static void ExtractResource(Assembly assembly, string resourceName, string destinationPath)
	{
		using Stream stream = assembly.GetManifestResourceStream(resourceName)
			?? throw new FileNotFoundException($"Embedded resource not found: {resourceName}");
		string? directory = Path.GetDirectoryName(destinationPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		using var file = File.Create(destinationPath);
		stream.CopyTo(file);
	}

	private static void EnsureShim(Action<string> log)
	{
		string packageDir = Path.Combine(ShimDir, "flash_attn");
		Directory.CreateDirectory(packageDir);
		File.WriteAllText(Path.Combine(packageDir, "__init__.py"), string.Empty);
		File.WriteAllText(Path.Combine(packageDir, "flash_attn_interface.py"),
			"import torch\n" +
			"import torch.nn.functional as F\n" +
			"\n" +
			"def flash_attn_func(q, k, v, *args, **kwargs):\n" +
			"    out = F.scaled_dot_product_attention(q.transpose(1, 2), k.transpose(1, 2), v.transpose(1, 2))\n" +
			"    return out.transpose(1, 2), None\n");
		log($"[SkinTokens] Wrote attention shim to {ShimDir}");
	}

	private static void EnsureRepo(Action<string> log)
	{
		if (Directory.Exists(Path.Combine(RepoDir, ".git")) && Directory.Exists(Path.Combine(RepoDir, "src")))
		{
			return;
		}

		if (Directory.Exists(RepoDir))
		{
			foreach (string entry in Directory.EnumerateFileSystemEntries(RepoDir))
			{
				string name = Path.GetFileName(entry);
				if (name.Equals("server.py", StringComparison.OrdinalIgnoreCase)) continue;
				if (Directory.Exists(entry)) Directory.Delete(entry, true);
				else File.Delete(entry);
			}
		}

		log($"[SkinTokens] Cloning {RepoUrl} at {RepoCommit[..8]}...");
		RunGit(RepoDir, log, "init");
		RunGit(RepoDir, log, "remote", "add", "origin", RepoUrl);
		RunGit(RepoDir, log, "fetch", "--depth", "1", "origin", RepoCommit);
		RunGit(RepoDir, log, "checkout", "FETCH_HEAD");
		WriteWrapperFiles();
	}

	private static void RunGit(string workingDirectory, Action<string> log, params string[] arguments)
	{
		var psi = GenerationProcess.CreateInfo("git", workingDirectory);
		foreach (string argument in arguments) psi.ArgumentList.Add(argument);
		int exitCode = GenerationProcess.Run(psi, log);
		if (exitCode != 0)
		{
			throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed with exit code {exitCode}");
		}
	}

	private static void EnsureVenv(Action<string> log)
	{
		if (File.Exists(VenvMarkerPath) && File.Exists(PythonExePath))
		{
			return;
		}

		CheckUvAvailable();

		log($"[SkinTokens] Creating Python {PythonVersion} virtual environment...");
		RunUv(log, ["venv", "--python", PythonVersion, "--clear", VenvDir]);

		if (OperatingSystem.IsMacOS())
		{
			RunUv(log, ["pip", "install", "--python", PythonExePath, $"torch=={TorchVersion}"]);
		}
		else
		{
			RunUv(log, ["pip", "install", "--python", PythonExePath, "--index-url", "https://download.pytorch.org/whl/cu128", $"torch=={TorchVersion}"]);
		}

		log("[SkinTokens] Installing Python dependencies...");
		RunUv(log, ["pip", "install", "--python", PythonExePath, "--extra-index-url", "https://download.pytorch.org/whl/cu128", .. Requirements]);

		File.WriteAllText(VenvMarkerPath, DateTime.UtcNow.ToString("O"));
		log("[SkinTokens] Python environment ready.");
	}

	private static void CheckUvAvailable()
	{
		try
		{
			var psi = GenerationProcess.CreateInfo("uv");
			psi.ArgumentList.Add("--version");
			using var probe = Process.Start(psi);
			probe?.WaitForExit(5000);
		}
		catch
		{
			throw new InvalidOperationException("uv is required to create the Python environment. Install it from https://github.com/astral-sh/uv");
		}
	}

	private static void RunUv(Action<string> log, IReadOnlyList<string> arguments)
	{
		var psi = GenerationProcess.CreateInfo("uv");
		foreach (string argument in arguments) psi.ArgumentList.Add(argument);
		int exitCode = GenerationProcess.Run(psi, log);
		if (exitCode != 0)
		{
			throw new InvalidOperationException($"uv {arguments[0]} failed with exit code {exitCode}");
		}
	}

	private static void EnsureModels(Action<string> log)
	{
		if (File.Exists(CheckpointPath) && File.Exists(LlmConfigPath))
		{
			return;
		}

		log("[SkinTokens] Downloading model weights from HuggingFace...");
		var psi = GenerationProcess.CreateInfo(PythonExePath, NodeDir);
		psi.ArgumentList.Add("-u");
		psi.ArgumentList.Add(Path.Combine(NodeDir, "download_skintokens.py"));
		psi.ArgumentList.Add(RepoDir);
		psi.ArgumentList.Add(ModelRepoId);
		psi.ArgumentList.Add(ModelRevision);
		psi.ArgumentList.Add(LlmRepoId);
		psi.ArgumentList.Add(LlmRevision);
		int exitCode = GenerationProcess.Run(psi, log);
		if (exitCode != 0)
		{
			throw new InvalidOperationException($"SkinTokens model download failed with exit code {exitCode}");
		}
	}
}
