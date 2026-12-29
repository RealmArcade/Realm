using System.Diagnostics;
using System.Reflection;
using System.Text;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public static class PythonModelEnvironment
{
	public const string ComfyUiEnvironmentId = "ultratex";
	public const string UltraTexEnvironmentId = ComfyUiEnvironmentId;

	private const string ComfyUiReadyVersion = "ultratex-v5";

	private const string ComfyUiRepositoryUrl = "https://github.com/comfyanonymous/ComfyUI.git";
	private const string ComfyUiRepositoryCommit = "42fcf290e59d10fc02f0ffeda9a2be8232402b88";
	private const string Ben3RepositoryUrl = "https://github.com/T8mars/Comfyui-BEN3-T8.git";
	private const string Ben3RepositoryCommit = "bd8991b9f22f19fe312fc5425d6bd8cf36a97b0e";
	private const string QwenTtsRepositoryUrl = "https://github.com/jesse890423/ComfyUI-Qwen-TTS-5x.git";
	private const string QwenTtsRepositoryCommit = "c159dc4eaf590165deace1a7c38a870a5cbdeb31";
	private const string Hunyuan3DWrapperRepositoryUrl = "https://github.com/visualbruno/ComfyUI-Hunyuan3DWrapper.git";
	private const string Hunyuan3DWrapperRepositoryCommit = "9d9c4d5882fcd9a44445691074b04751570e1c24";
	private const string UltraTexRepositoryUrl = "https://github.com/visualbruno/ComfyUI-UltraTex.git";
	private const string UltraTexRepositoryCommit = "66108f9f897b7c828751c56e1902a074dee8f6b8";

	private const string TorchCu130Index = "https://download.pytorch.org/whl/cu130";

	private static readonly string DefaultAppDataRoot = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli");

	public static string EnvironmentsRoot
	{
		get
		{
			string? overrideDirectory = Environment.GetEnvironmentVariable("REALM_GENERATION_ENVS_DIR");
			return string.IsNullOrWhiteSpace(overrideDirectory) ? Path.Combine(DefaultAppDataRoot, "GenerationEnvs") : overrideDirectory;
		}
	}

	public static string EnvironmentDirectory(string environmentId) => Path.Combine(EnvironmentsRoot, environmentId);

	public static string VenvPythonPath(string environmentId)
	{
		string venvDirectory = Path.Combine(EnvironmentDirectory(environmentId), "venv");
		return OperatingSystem.IsWindows()
			? Path.Combine(venvDirectory, "Scripts", "python.exe")
			: Path.Combine(venvDirectory, "bin", "python");
	}

	public static bool IsEnvironmentReady(string environmentId)
	{
		string environmentDirectory = EnvironmentDirectory(environmentId);
		string pythonPath = VenvPythonPath(environmentId);
		string markerPath = Path.Combine(environmentDirectory, ".ready");
		string expectedMarker = ExpectedReadyVersion(environmentId);
		return File.Exists(pythonPath) &&
		       File.Exists(markerPath) &&
		       string.Equals(File.ReadAllText(markerPath).Trim(), expectedMarker, StringComparison.Ordinal);
	}

	public static string EnsureEnvironment(string environmentId, Action<string>? log = null)
	{
		string environmentDirectory = EnvironmentDirectory(environmentId);
		string pythonPath = VenvPythonPath(environmentId);
		string markerPath = Path.Combine(environmentDirectory, ".ready");
		string expectedMarker = ExpectedReadyVersion(environmentId);

		if (IsEnvironmentReady(environmentId))
		{
			return pythonPath;
		}

		log?.Invoke($"[PythonModelEnvironment] Installing environment '{environmentId}'...");
		Directory.CreateDirectory(environmentDirectory);
		switch (environmentId)
		{
			case ComfyUiEnvironmentId:
				SetupComfyUi(environmentDirectory, pythonPath, log);
				break;
		}

		File.WriteAllText(markerPath, expectedMarker);
		log?.Invoke($"[PythonModelEnvironment] Environment '{environmentId}' is ready.");
		return pythonPath;
	}

	private static string ExpectedReadyVersion(string environmentId)
	{
		return environmentId switch
		{
			ComfyUiEnvironmentId => ComfyUiReadyVersion,
			_ => throw new ArgumentException($"Unknown python model environment: {environmentId}", nameof(environmentId))
		};
	}

	public static GenerationResult RunPythonScript(
		string environmentId,
		string scriptFileName,
		IReadOnlyList<string> arguments,
		Action<string>? log = null,
		IReadOnlyDictionary<string, string>? environmentVariables = null)
	{
		try
		{
			string pythonPath = EnsureEnvironment(environmentId, log);
			string scriptPath = ExtractScript(environmentId, scriptFileName);
			ProcessStartInfo psi = GenerationProcess.CreateInfo(pythonPath, EnvironmentDirectory(environmentId));
			psi.ArgumentList.Add(scriptPath);
			foreach (string argument in arguments) psi.ArgumentList.Add(argument);
			if (environmentVariables != null)
			{
				foreach (KeyValuePair<string, string> pair in environmentVariables) psi.Environment[pair.Key] = pair.Value;
			}

			(int exitCode, string tail) = RunCapturing(psi, log);
			if (exitCode != 0)
			{
				return new GenerationResult(false, Error: $"Python script '{scriptFileName}' exited with code {exitCode}. {tail}");
			}

			return new GenerationResult(true);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static void SetupComfyUi(string environmentDirectory, string pythonPath, Action<string>? log)
	{
		string comfyDirectory = Path.Combine(environmentDirectory, "comfyui");
		ClonePinnedRepository(ComfyUiRepositoryUrl, ComfyUiRepositoryCommit, comfyDirectory, log);
		string customNodesDirectory = Path.Combine(comfyDirectory, "custom_nodes");
		ClonePinnedRepository(Ben3RepositoryUrl, Ben3RepositoryCommit, Path.Combine(customNodesDirectory, "ben3-t8"), log);
		ClonePinnedRepository(QwenTtsRepositoryUrl, QwenTtsRepositoryCommit, Path.Combine(customNodesDirectory, "ComfyUI-Qwen-TTS-5x"), log);
		string hunyuan3DWrapperDirectory = Path.Combine(customNodesDirectory, "ComfyUI-Hunyuan3DWrapper");
		ClonePinnedRepository(Hunyuan3DWrapperRepositoryUrl, Hunyuan3DWrapperRepositoryCommit, hunyuan3DWrapperDirectory, log);
		ClonePinnedRepository(UltraTexRepositoryUrl, UltraTexRepositoryCommit, Path.Combine(customNodesDirectory, "ComfyUI-UltraTex"), log);
		PatchHunyuan3DWrapperModuleResolution(hunyuan3DWrapperDirectory);
		PatchHunyuan3DWrapperRemBgLazyImport(hunyuan3DWrapperDirectory);

		if (!File.Exists(pythonPath))
		{
			CreateVenv(environmentDirectory, "3.13", log);
			if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
			{
				InstallPackages(pythonPath,
				[
					"--index-url", TorchCu130Index,
					"torch==2.10.0+cu130",
					"torchvision==0.25.0+cu130",
					"torchaudio==2.10.0+cu130"
				], log);
			}
			else
			{
				InstallPackages(pythonPath, ["torch", "torchvision", "torchaudio"], log);
			}
		}

		InstallPackages(pythonPath,
		[
			"-r", Path.Combine(comfyDirectory, "requirements.txt"),
			"trimesh",
			"moderngl",
			"xatlas",
			"scipy",
			"pygltflib",
			"accelerate",
			"librosa",
			"soundfile",
			"tiktoken",
			"sox",
			"onnxruntime",
			"fast-simplification",
			"transformers==5.14.1",
			"diffusers>=0.31.0",
			"huggingface_hub",
			"omegaconf",
			"opencv-contrib-python",
			"pymeshlab",
			"scikit-learn",
			"scikit-image",
			"pybind11",
			"meshlib"
		], log);
	}

	private static void CreateVenv(string environmentDirectory, string pythonVersion, Action<string>? log)
	{
		RunTool("uv", ["venv", "--python", pythonVersion, Path.Combine(environmentDirectory, "venv")], environmentDirectory, log);
	}

	private static void InstallPackages(string pythonPath, IReadOnlyList<string> packageArguments, Action<string>? log)
	{
		string environmentDirectory = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(pythonPath))) ?? string.Empty;
		List<string> arguments = ["pip", "install", "--python", pythonPath];
		arguments.AddRange(packageArguments);
		RunTool("uv", arguments, environmentDirectory, log);
	}

	private static void PatchHunyuan3DWrapperModuleResolution(string wrapperDirectory)
	{
		const string legacyResolver =
			"    try:\n" +
			"        obj = getattr(importlib.import_module(module, package=os.path.basename(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))), cls)\n" +
			"    except:\n" +
			"        obj = getattr(importlib.import_module(module, package=os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath( __file__ ))))), cls)\n";
		const string packageResolver =
			"    package = __package__.rsplit(\".\", 2)[0] if __package__ else os.path.basename(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))\n" +
			"    obj = getattr(importlib.import_module(module, package=package), cls)\n";
		string[] pipelinePaths =
		[
			Path.Combine(wrapperDirectory, "hy3dgen", "shapegen", "pipelines.py"),
			Path.Combine(wrapperDirectory, "hy3dshape", "hy3dshape", "pipelines.py")
		];
		foreach (string pipelinePath in pipelinePaths)
		{
			string originalText = File.ReadAllText(pipelinePath).Replace("\r\n", "\n");
			if (originalText.Contains(packageResolver, StringComparison.Ordinal))
			{
				continue;
			}

			if (!originalText.Contains(legacyResolver, StringComparison.Ordinal))
			{
				throw new InvalidOperationException($"Hunyuan3D wrapper module resolver was not found in {pipelinePath}.");
			}

			string patchedText = originalText.Replace(legacyResolver, packageResolver, StringComparison.Ordinal);
			File.WriteAllText(pipelinePath, patchedText, new UTF8Encoding(false));
		}
	}

	private static void PatchHunyuan3DWrapperRemBgLazyImport(string wrapperDirectory)
	{
		const string rembgImport = "from rembg import remove, new_session\n";
		const string lazyInitImport = "        from rembg import new_session\n";
		string[] rembgPaths =
		[
			Path.Combine(wrapperDirectory, "hy3dshape", "hy3dshape", "rembg.py"),
			Path.Combine(wrapperDirectory, "hy3dgen", "rembg.py")
		];
		foreach (string rembgPath in rembgPaths)
		{
			string originalText = File.ReadAllText(rembgPath).Replace("\r\n", "\n");
			if (originalText.Contains(lazyInitImport, StringComparison.Ordinal))
			{
				continue;
			}

			if (!originalText.Contains(rembgImport, StringComparison.Ordinal))
			{
				throw new InvalidOperationException($"Hunyuan3D wrapper rembg import was not found in {rembgPath}.");
			}

			string patchedText = originalText.Replace(rembgImport, string.Empty, StringComparison.Ordinal);
			patchedText = patchedText.Replace(
				"    def __init__(self):\n        self.session = new_session()\n",
				"    def __init__(self):\n        from rembg import new_session\n        self.session = new_session()\n",
				StringComparison.Ordinal);
			patchedText = patchedText.Replace(
				"    def __call__(self, image: Image.Image):\n        output = remove(image, session=self.session, bgcolor=[255, 255, 255, 0])\n",
				"    def __call__(self, image: Image.Image):\n        from rembg import remove\n        output = remove(image, session=self.session, bgcolor=[255, 255, 255, 0])\n",
				StringComparison.Ordinal);
			if (!patchedText.Contains(lazyInitImport, StringComparison.Ordinal)
				|| !patchedText.Contains("        from rembg import remove\n", StringComparison.Ordinal))
			{
				throw new InvalidOperationException($"Hunyuan3D wrapper rembg lazy import patch could not be applied to {rembgPath}.");
			}

			File.WriteAllText(rembgPath, patchedText, new UTF8Encoding(false));
		}
	}

	private static void ClonePinnedRepository(string repositoryUrl, string commit, string targetDirectory, Action<string>? log)
	{
		if (Directory.Exists(Path.Combine(targetDirectory, ".git")))
		{
			if (string.Equals(TryCaptureTool("git", ["-C", targetDirectory, "rev-parse", "HEAD"]).Trim(), commit, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			foreach (string filePath in Directory.EnumerateFiles(targetDirectory, "*", SearchOption.AllDirectories))
			{
				File.SetAttributes(filePath, FileAttributes.Normal);
			}
			Directory.Delete(targetDirectory, true);
		}

		Directory.CreateDirectory(targetDirectory);
		RunTool("git", ["-C", targetDirectory, "init"], targetDirectory, log);
		RunTool("git", ["-C", targetDirectory, "remote", "add", "origin", repositoryUrl], targetDirectory, log);
		RunTool("git", ["-C", targetDirectory, "fetch", "--depth", "1", "origin", commit], targetDirectory, log);
		RunTool("git", ["-C", targetDirectory, "checkout", "FETCH_HEAD"], targetDirectory, log);
	}

	private static void RunTool(string fileName, IReadOnlyList<string> arguments, string workingDirectory, Action<string>? log)
	{
		ProcessStartInfo psi = GenerationProcess.CreateInfo(fileName, workingDirectory);
		foreach (string argument in arguments) psi.ArgumentList.Add(argument);
		(int exitCode, string tail) = RunCapturing(psi, log);
		if (exitCode != 0)
		{
			throw new InvalidOperationException($"{fileName} exited with code {exitCode}: {tail}");
		}
	}

	private static string TryCaptureTool(string fileName, IReadOnlyList<string> arguments)
	{
		try
		{
			ProcessStartInfo psi = GenerationProcess.CreateInfo(fileName);
			psi.RedirectStandardOutput = true;
			psi.RedirectStandardError = true;
			foreach (string argument in arguments) psi.ArgumentList.Add(argument);
			(int exitCode, string tail) = RunCapturing(psi, null);
			return exitCode == 0 ? tail : string.Empty;
		}
		catch
		{
			return string.Empty;
		}
	}

	private static (int ExitCode, string Tail) RunCapturing(ProcessStartInfo psi, Action<string>? log)
	{
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		using var process = new Process { StartInfo = psi };
		var tail = new StringBuilder();
		void AppendLine(string? line)
		{
			if (line == null) return;
			WorkflowTiming.CaptureSubprocessLine(line);
			lock (tail)
			{
				tail.AppendLine(line);
				if (tail.Length > 6000) tail.Remove(0, tail.Length - 6000);
			}
			log?.Invoke(line);
		}

		process.OutputDataReceived += (_, e) => AppendLine(e.Data);
		process.ErrorDataReceived += (_, e) => AppendLine(e.Data);
		if (!process.Start())
		{
			throw new InvalidOperationException($"Failed to start process: {psi.FileName}");
		}

		string? itemId = AssetWorkflowQueue.CurrentItemId;
		GenerationProcess.RegisterItemProcess(itemId, process);
		try
		{
			if (psi.RedirectStandardInput) process.StandardInput.Close();
			process.BeginOutputReadLine();
			process.BeginErrorReadLine();
			process.WaitForExit();
			lock (tail)
			{
				return (process.ExitCode, tail.ToString().Trim());
			}
		}
		finally
		{
			GenerationProcess.UnregisterItemProcess(itemId, process);
		}
	}

	private static string ExtractScript(string environmentId, string scriptFileName)
	{
		string scriptDirectory = Path.Combine(EnvironmentDirectory(environmentId), "scripts");
		Directory.CreateDirectory(scriptDirectory);
		string destinationPath = Path.Combine(scriptDirectory, scriptFileName);
		string resourceName = $"Realm.Shared.Generation.Scripts.{scriptFileName}";
		using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
		if (stream == null)
		{
			throw new FileNotFoundException($"Embedded python script not found: {resourceName}");
		}

		using var output = File.Create(destinationPath);
		stream.CopyTo(output);
		return destinationPath;
	}
}
