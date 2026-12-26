using System.Diagnostics;
using System.Reflection;
using System.Text;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public static class PythonModelEnvironment
{
	public const string Ben3EnvironmentId = "ben3";
	public const string Hunyuan3DEnvironmentId = "hunyuan3d";
	public const string UltraTexEnvironmentId = "ultratex";

	private const string Ben3ReadyVersion = "ben3-v1";
	private const string Hunyuan3DReadyVersion = "hunyuan3d-v1";
	private const string UltraTexReadyVersion = "ultratex-v1";

	private const string Ben3RepositoryUrl = "https://github.com/PramaLLC/BEN3.git";
	private const string Ben3RepositoryCommit = "4187bdda0c63b1d294a1d695f226b1ef683c4c8f";
	private const string Hunyuan3DRepositoryUrl = "https://github.com/Tencent-Hunyuan/Hunyuan3D-2.git";
	private const string Hunyuan3DRepositoryCommit = "f8db63096c8282cb27354314d896feba5ba6ff8a";
	private const string ComfyUiRepositoryUrl = "https://github.com/comfyanonymous/ComfyUI.git";
	private const string ComfyUiRepositoryCommit = "42fcf290e59d10fc02f0ffeda9a2be8232402b88";

	private const string TorchCu128Index = "https://download.pytorch.org/whl/cu128";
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
			case Ben3EnvironmentId:
				SetupBen3(environmentDirectory, pythonPath, log);
				break;
			case Hunyuan3DEnvironmentId:
				SetupHunyuan3D(environmentDirectory, pythonPath, log);
				break;
			case UltraTexEnvironmentId:
				SetupUltraTex(environmentDirectory, pythonPath, log);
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
			Ben3EnvironmentId => Ben3ReadyVersion,
			Hunyuan3DEnvironmentId => Hunyuan3DReadyVersion,
			UltraTexEnvironmentId => UltraTexReadyVersion,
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

	private static void SetupBen3(string environmentDirectory, string pythonPath, Action<string>? log)
	{
		CreateVenv(environmentDirectory, "3.12", log);
		InstallTorchCu128(pythonPath, log);
		InstallPackages(pythonPath, [$"git+{Ben3RepositoryUrl}@{Ben3RepositoryCommit}"], log);
		InstallPackages(pythonPath, ["transformers==4.57.6"], log);
	}

	private static void SetupHunyuan3D(string environmentDirectory, string pythonPath, Action<string>? log)
	{
		string repositoryDirectory = Path.Combine(environmentDirectory, "repo");
		ClonePinnedRepository(Hunyuan3DRepositoryUrl, Hunyuan3DRepositoryCommit, repositoryDirectory, log);
		CreateVenv(environmentDirectory, "3.12", log);
		InstallTorchCu128(pythonPath, log);
		InstallPackages(pythonPath,
		[
			"diffusers==0.35.2",
			"transformers==4.57.6",
			"einops",
			"opencv-python-headless",
			"numpy==1.26.4",
			"omegaconf",
			"trimesh",
			"pymeshlab",
			"pygltflib",
			"xatlas",
			"accelerate",
			"safetensors",
			"PyYAML",
			"tqdm",
			"scipy",
			"pillow",
			"scikit-image",
			"fast-simplification"
		], log);
		InstallPackages(pythonPath, ["--no-deps", "-e", repositoryDirectory], log);
	}

	private static void SetupUltraTex(string environmentDirectory, string pythonPath, Action<string>? log)
	{
		string comfyDirectory = Path.Combine(environmentDirectory, "comfyui");
		ClonePinnedRepository(ComfyUiRepositoryUrl, ComfyUiRepositoryCommit, comfyDirectory, log);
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

		InstallPackages(pythonPath, ["-r", Path.Combine(comfyDirectory, "requirements.txt")], log);
		InstallPackages(pythonPath, ["trimesh", "moderngl", "xatlas", "scipy", "pygltflib"], log);
	}

	private static void CreateVenv(string environmentDirectory, string pythonVersion, Action<string>? log)
	{
		RunTool("uv", ["venv", "--python", pythonVersion, Path.Combine(environmentDirectory, "venv")], environmentDirectory, log);
	}

	private static void InstallTorchCu128(string pythonPath, Action<string>? log)
	{
		if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
		{
			InstallPackages(pythonPath, ["--index-url", TorchCu128Index, "torch", "torchvision"], log);
			return;
		}

		InstallPackages(pythonPath, ["torch", "torchvision"], log);
	}

	private static void InstallPackages(string pythonPath, IReadOnlyList<string> packageArguments, Action<string>? log)
	{
		string environmentDirectory = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(pythonPath))) ?? string.Empty;
		List<string> arguments = ["pip", "install", "--python", pythonPath];
		arguments.AddRange(packageArguments);
		RunTool("uv", arguments, environmentDirectory, log);
	}

	private static void ClonePinnedRepository(string repositoryUrl, string commit, string targetDirectory, Action<string>? log)
	{
		if (Directory.Exists(Path.Combine(targetDirectory, ".git")))
		{
			if (string.Equals(TryCaptureTool("git", ["-C", targetDirectory, "rev-parse", "HEAD"]).Trim(), commit, StringComparison.OrdinalIgnoreCase))
			{
				return;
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
		AssetWorkflowQueue.ThrowIfCurrentSessionCancelled();
		using var process = new Process { StartInfo = psi };
		var tail = new StringBuilder();
		void AppendLine(string? line)
		{
			if (line == null) return;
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

		string? sessionId = AssetWorkflowQueue.CurrentSessionId;
		GenerationProcess.RegisterSessionProcess(sessionId, process);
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
			GenerationProcess.UnregisterSessionProcess(sessionId, process);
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
