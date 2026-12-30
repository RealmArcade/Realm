using System.Diagnostics;
using System.Reflection;
using System.Text;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public static class PythonModelEnvironment
{
	public const string ComfyUiEnvironmentId = "ultratex";
	public const string GpuBenchmarkEnvironmentId = "gpu_benchmark";

	private const string ComfyUiReadyVersion = "chimera-animation-v7";
	private const string GpuBenchmarkReadyVersion = "torch-cu130-v1";

	private const string ComfyUiRepositoryUrl = "https://github.com/comfyanonymous/ComfyUI.git";
	private const string ComfyUiRepositoryCommit = "bc5f880dbdd43e426077f42ccec53bb577ffee9f";
	private const string Ben3RepositoryUrl = "https://github.com/T8mars/Comfyui-BEN3-T8.git";
	private const string Ben3RepositoryCommit = "bd8991b9f22f19fe312fc5425d6bd8cf36a97b0e";
	private const string QwenTtsRepositoryUrl = "https://github.com/jesse890423/ComfyUI-Qwen-TTS-5x.git";
	private const string QwenTtsRepositoryCommit = "c159dc4eaf590165deace1a7c38a870a5cbdeb31";
	private const string UltraTexNodesRepositoryUrl = "https://github.com/Mstafa-awad/UltraTex-ComfyUI-nodes.git";
	private const string UltraTexNodesRepositoryCommit = "8b3715605fa5f08d4de7f858d3ba8c16f94e7b0c";
	private const string UltraTexRepositoryUrl = "https://github.com/visualbruno/ComfyUI-UltraTex.git";
	private const string UltraTexRepositoryCommit = "66108f9f897b7c828751c56e1902a074dee8f6b8";
	private const string GameAssetTexRepositoryUrl = "https://github.com/studie-tech/GameAsset-Tex-4B.git";
	private const string GameAssetTexRepositoryCommit = "ef766e81298774e88704bd7ca6ca88f0637b0339";
	private const string SuperMatRepositoryUrl = "https://github.com/hyj542682306/SuperMat.git";
	private const string SuperMatRepositoryCommit = "4fe25bc6cb8cb7a3ed81ce74512f760dd33f80f4";
	private const string ChimeraRepositoryUrl = "https://github.com/0xC4LL3/chimera.git";
	private const string ChimeraRepositoryCommit = "ac02edb40c75f2ba3a38298b9f07906b601d1abc";
	private const string SkinTokensRepositoryUrl = "https://github.com/VAST-AI-Research/SkinTokens.git";
	private const string SkinTokensRepositoryCommit = "273b691d35989d71cd17ff2895fdc735097b92d1";
	private const string AllTrackerRepositoryUrl = "https://github.com/aharley/alltracker.git";
	private const string AllTrackerRepositoryCommit = "e7553135e7b361590dbccd10e2b274b024f41cd6";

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

		Directory.CreateDirectory(environmentDirectory);
		using FileStream installLock = AcquireInstallLock(environmentDirectory, environmentId, log);
		if (IsEnvironmentReady(environmentId))
		{
			return pythonPath;
		}

		log?.Invoke($"[PythonModelEnvironment] Installing environment '{environmentId}'...");
		switch (environmentId)
		{
			case ComfyUiEnvironmentId:
				SetupComfyUi(environmentDirectory, pythonPath, log);
				break;
			case GpuBenchmarkEnvironmentId:
				SetupGpuBenchmark(environmentDirectory, pythonPath, log);
				break;
		}

		File.WriteAllText(markerPath, expectedMarker);
		log?.Invoke($"[PythonModelEnvironment] Environment '{environmentId}' is ready.");
		return pythonPath;
	}

	private static FileStream AcquireInstallLock(string environmentDirectory, string environmentId, Action<string>? log)
	{
		string lockPath = Path.Combine(environmentDirectory, ".install.lock");
		bool waitLogged = false;
		while (true)
		{
			try
			{
				return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
			}
			catch (IOException)
			{
				if (!waitLogged)
				{
					log?.Invoke($"[PythonModelEnvironment] Waiting for another installation of environment '{environmentId}' to finish...");
					waitLogged = true;
				}
				Thread.Sleep(500);
			}
		}
	}

	private static string ExpectedReadyVersion(string environmentId)
	{
		return environmentId switch
		{
			ComfyUiEnvironmentId => ComfyUiReadyVersion,
			GpuBenchmarkEnvironmentId => GpuBenchmarkReadyVersion,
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

	private static void SetupGpuBenchmark(string environmentDirectory, string pythonPath, Action<string>? log)
	{
		if (!File.Exists(pythonPath))
		{
			CreateVenv(environmentDirectory, "3.13", log);
		}

		if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
		{
			InstallPackages(pythonPath, ["--index-url", TorchCu130Index, "torch==2.10.0+cu130"], log);
		}
		else
		{
			InstallPackages(pythonPath, ["torch"], log);
		}
	}

	private static void SetupComfyUi(string environmentDirectory, string pythonPath, Action<string>? log)
	{
		string comfyDirectory = Path.Combine(environmentDirectory, "comfyui");
		ClonePinnedRepository(ComfyUiRepositoryUrl, ComfyUiRepositoryCommit, comfyDirectory, log);
		string customNodesDirectory = Path.Combine(comfyDirectory, "custom_nodes");
		string ben3Directory = Path.Combine(customNodesDirectory, "ben3-t8");
		ClonePinnedRepository(Ben3RepositoryUrl, Ben3RepositoryCommit, ben3Directory, log);
		PatchBen3VideoContainer(ben3Directory);
		ClonePinnedRepository(QwenTtsRepositoryUrl, QwenTtsRepositoryCommit, Path.Combine(customNodesDirectory, "ComfyUI-Qwen-TTS-5x"), log);
		string ultraTexRendererDirectory = Path.Combine(customNodesDirectory, "ComfyUI-UltraTex");
		ClonePinnedRepository(UltraTexRepositoryUrl, UltraTexRepositoryCommit, ultraTexRendererDirectory, log);
		PatchUltraTexRenderer(ultraTexRendererDirectory);
		string ultraTexDirectory = Path.Combine(customNodesDirectory, "UltraTex-ComfyUI-nodes");
		ClonePinnedRepository(UltraTexNodesRepositoryUrl, UltraTexNodesRepositoryCommit, ultraTexDirectory, log);
		InstallUltraTexRealmNodes(ultraTexDirectory);
		ClonePinnedRepository(GameAssetTexRepositoryUrl, GameAssetTexRepositoryCommit, Path.Combine(customNodesDirectory, "GameAsset-Tex-4B"), log);
		ClonePinnedRepository(SuperMatRepositoryUrl, SuperMatRepositoryCommit, Path.Combine(environmentDirectory, "supermat"), log);
		string chimeraDirectory = Path.Combine(customNodesDirectory, "Chimera");
		ClonePinnedRepository(ChimeraRepositoryUrl, ChimeraRepositoryCommit, chimeraDirectory, log);
		ClonePinnedRepository(SkinTokensRepositoryUrl, SkinTokensRepositoryCommit, Path.Combine(chimeraDirectory, "third_party", "SkinTokens"), log);
		ClonePinnedRepository(AllTrackerRepositoryUrl, AllTrackerRepositoryCommit, Path.Combine(chimeraDirectory, "third_party", "alltracker"), log);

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

		List<string> packageArguments =
		[
			"-r", Path.Combine(comfyDirectory, "requirements.txt"),
			"trimesh",
			"moderngl",
			"glcontext",
			"psutil",
			"threadpoolctl",
			"einops",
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
			"meshlib",
			"bpy==5.2.2",
			"av==19.0.2",
			"lightning==2.6.6",
			"bottle==0.13.4",
			"tornado==6.6"
		];
		if (OperatingSystem.IsWindows()) packageArguments.Add("triton-windows==3.6.0.post26");
		else if (OperatingSystem.IsLinux()) packageArguments.Add("triton==3.6.0");
		InstallPackages(pythonPath, packageArguments, log);
		string skinTokensDirectory = Path.Combine(chimeraDirectory, "third_party", "SkinTokens");
		if (File.Exists(Path.Combine(skinTokensDirectory, "download.py")))
		{
			RunTool(pythonPath, ["download.py", "--model"], skinTokensDirectory, log);
		}
	}

	private static void PatchBen3VideoContainer(string ben3Directory)
	{
		string videoPath = Path.Combine(ben3Directory, "video.py");
		if (!File.Exists(videoPath))
		{
			throw new InvalidOperationException($"BEN3 video module was not found in {videoPath}.");
		}

		const string marker = "if format == VideoContainer.MP4:\n";
		string originalText = File.ReadAllText(videoPath).Replace("\r\n", "\n");
		if (!originalText.Contains("VideoContainer.MOV", StringComparison.Ordinal))
		{
			return;
		}

		var replacements = new (string Old, string New)[]
		{
			("    VideoContainer.MOV: \"mov\",\n", string.Empty),
			("\".mov\": VideoContainer.MOV,", "\".mov\": VideoContainer.MP4,"),
			("{VideoCodec.PRORES: VideoContainer.MOV, VideoCodec.VP9: VideoContainer.WEBM}", "{VideoCodec.PRORES: VideoContainer.MKV, VideoCodec.VP9: VideoContainer.WEBM}"),
			("if codec == VideoCodec.PRORES and format not in (VideoContainer.MOV, VideoContainer.MKV):\n        raise ValueError(\"ProRes output requires a MOV or MKV container\")", "if codec == VideoCodec.PRORES and format != VideoContainer.MKV:\n        raise ValueError(\"ProRes output requires an MKV container\")"),
			("if format in (VideoContainer.MP4, VideoContainer.MOV):", marker.TrimEnd('\n')),
			("if container_format in (VideoContainer.MP4, VideoContainer.MOV):", "if container_format == VideoContainer.MP4:"),
			("if output_format in (VideoContainer.MP4, VideoContainer.MOV) and video_encoding in (\"vp8\", \"vp9\")", "if output_format == VideoContainer.MP4 and video_encoding in (\"vp8\", \"vp9\")"),
			("self.save_to(buffer, format=VideoContainer.MOV, codec=VideoCodec.PRORES, chroma_subsampling=\"444\")", "self.save_to(buffer, format=VideoContainer.MKV, codec=VideoCodec.PRORES, chroma_subsampling=\"444\")")
		};
		string patchedText = originalText;
		foreach ((string oldText, string newText) in replacements)
		{
			if (!patchedText.Contains(oldText, StringComparison.Ordinal))
			{
				throw new InvalidOperationException($"BEN3 video module layout was not recognized in {videoPath}.");
			}

			patchedText = patchedText.Replace(oldText, newText, StringComparison.Ordinal);
		}

		if (patchedText.Contains("VideoContainer.MOV", StringComparison.Ordinal))
		{
			throw new InvalidOperationException($"BEN3 video module still references VideoContainer.MOV in {videoPath}.");
		}

		File.WriteAllText(videoPath, patchedText, new UTF8Encoding(false));
	}

	private static void PatchUltraTexRenderer(string ultraTexDirectory)
	{
		string rendererPath = Path.Combine(ultraTexDirectory, "ultratex_core", "render.py");
		if (!File.Exists(rendererPath))
		{
			throw new InvalidOperationException($"UltraTex renderer module was not found in {rendererPath}.");
		}

		const string cachedContextBlock =
			"_CTX = None\n\n\n" +
			"def _context():\n" +
			"    global _CTX\n" +
			"    if _CTX is None:\n" +
			"        import moderngl\n\n" +
			"        _CTX = moderngl.create_standalone_context(require=330)\n" +
			"    return _CTX\n";
		const string freshContextBlock =
			"def _context():\n" +
			"    import moderngl\n\n" +
			"    return moderngl.create_standalone_context(require=330)\n";
		const string releaseBlock =
			"    def release(self):\n" +
			"        for obj in (self.vao, self.vbo, self.ibo, self.prog):\n" +
			"            obj.release()\n";
		const string patchedReleaseBlock =
			"    def release(self):\n" +
			"        for obj in (self.vao, self.vbo, self.ibo, self.prog):\n" +
			"            obj.release()\n" +
			"        self.ctx.release()\n";
		string originalText = File.ReadAllText(rendererPath).Replace("\r\n", "\n");
		if (originalText.Contains(patchedReleaseBlock, StringComparison.Ordinal)) return;
		if (!originalText.Contains(cachedContextBlock, StringComparison.Ordinal) || !originalText.Contains(releaseBlock, StringComparison.Ordinal))
		{
			throw new InvalidOperationException($"UltraTex renderer layout was not recognized in {rendererPath}.");
		}

		string patchedText = originalText
			.Replace(cachedContextBlock, freshContextBlock, StringComparison.Ordinal)
			.Replace(releaseBlock, patchedReleaseBlock, StringComparison.Ordinal);
		File.WriteAllText(rendererPath, patchedText, new UTF8Encoding(false));
	}

	private static void InstallUltraTexRealmNodes(string ultraTexDirectory)
	{
		CopyEmbeddedScript("utx_mr_upscale.py", Path.Combine(ultraTexDirectory, "realm_mr_upscale.py"));
		CopyEmbeddedScript("utx_ultratex_bake_bridge.py", Path.Combine(ultraTexDirectory, "realm_ultratex_bake_bridge.py"));
		AppendUltraTexExtensionNode(ultraTexDirectory, "from .realm_mr_upscale import UpscaleMRBranch", "NODES.append(UpscaleMRBranch)");
		AppendUltraTexExtensionNode(ultraTexDirectory, "from .realm_ultratex_bake_bridge import UltraTexBakeBridge", "NODES.append(UltraTexBakeBridge)");
		PatchUltraTexNodeAttention(ultraTexDirectory);
	}

	private static void PatchUltraTexNodeAttention(string ultraTexDirectory)
	{
		string simplePath = Path.Combine(ultraTexDirectory, "simple.py");
		if (!File.Exists(simplePath))
		{
			throw new InvalidOperationException($"UltraTex node module was not found in {simplePath}.");
		}

		const string schemaInputAnchor = "            ],\n            [VIEWS.Output(), io.Image.Output(display_name=\"all_views_512\")";
		const string schemaInputReplacement = "                io.Combo.Input(\"attention\", options=[\"ultratex_sparse\", \"comfy_default\"], default=\"ultratex_sparse\", optional=True, advanced=True,\n" +
			"                    tooltip=\"ultratex_sparse uses top-k block-sparse attention; comfy_default uses ComfyUI dense attention.\"),\n" +
			"            ],\n            [VIEWS.Output(), io.Image.Output(display_name=\"all_views_512\")";
		const string executeSignatureAnchor = "        negative=None,\n        guide_atlas_resolution=\"auto\",\n    ):";
		const string executeSignatureReplacement = "        negative=None,\n        guide_atlas_resolution=\"auto\",\n        attention=\"ultratex_sparse\",\n    ):";
		const string policyAnchor = "        policy = setup.runtime\n";
		const string policyReplacement = "        policy = setup.runtime\n        backend = \"dense_debug\" if attention == \"comfy_default\" else \"sparse\"\n";
		const string firstPassAnchor = "float(denoise), \"sparse\", float(sparse_retention))";
		const string firstPassReplacement = "float(denoise), backend, float(sparse_retention))";
		const string secondPassAnchor = "actual_denoise, \"sparse\", float(sparse_retention)";
		const string secondPassReplacement = "actual_denoise, backend, float(sparse_retention)";
		const string backendMarker = "backend = \"dense_debug\" if attention == \"comfy_default\" else \"sparse\"";

		string originalText = File.ReadAllText(simplePath).Replace("\r\n", "\n");
		if (originalText.Contains(backendMarker, StringComparison.Ordinal)) return;
		if (!originalText.Contains(schemaInputAnchor, StringComparison.Ordinal) ||
		    !originalText.Contains(executeSignatureAnchor, StringComparison.Ordinal) ||
		    !originalText.Contains(policyAnchor, StringComparison.Ordinal) ||
		    !originalText.Contains(firstPassAnchor, StringComparison.Ordinal) ||
		    !originalText.Contains(secondPassAnchor, StringComparison.Ordinal))
		{
			throw new InvalidOperationException($"UltraTex node module layout was not recognized in {simplePath}.");
		}

		string patchedText = originalText
			.Replace(schemaInputAnchor, schemaInputReplacement, StringComparison.Ordinal)
			.Replace(executeSignatureAnchor, executeSignatureReplacement, StringComparison.Ordinal)
			.Replace(policyAnchor, policyReplacement, StringComparison.Ordinal)
			.Replace(firstPassAnchor, firstPassReplacement, StringComparison.Ordinal)
			.Replace(secondPassAnchor, secondPassReplacement, StringComparison.Ordinal);
		File.WriteAllText(simplePath, patchedText, new UTF8Encoding(false));
	}

	private static void AppendUltraTexExtensionNode(string ultraTexDirectory, string importLine, string appendLine)
	{
		string extensionSourcePath = Path.Combine(ultraTexDirectory, "extension.py");
		if (!File.Exists(extensionSourcePath))
		{
			throw new InvalidOperationException($"UltraTex extension module was not found in {extensionSourcePath}.");
		}

		string originalText = File.ReadAllText(extensionSourcePath).Replace("\r\n", "\n");
		if (originalText.Contains(importLine, StringComparison.Ordinal))
		{
			return;
		}

		string patchedText = originalText.TrimEnd() + "\n\n" + importLine + "\n" + appendLine + "\n";
		File.WriteAllText(extensionSourcePath, patchedText, new UTF8Encoding(false));
	}

	private static void CreateVenv(string environmentDirectory, string pythonVersion, Action<string>? log)
	{
		string uvPath = UvTool.EnsureInstalled(log);
		RunTool(uvPath, ["venv", "--python", pythonVersion, Path.Combine(environmentDirectory, "venv")], environmentDirectory, log);
	}

	private static void InstallPackages(string pythonPath, IReadOnlyList<string> packageArguments, Action<string>? log)
	{
		string environmentDirectory = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(pythonPath))) ?? string.Empty;
		string uvPath = UvTool.EnsureInstalled(log);
		List<string> arguments = ["pip", "install", "--python", pythonPath];
		arguments.AddRange(packageArguments);
		RunTool(uvPath, arguments, environmentDirectory, log);
	}

	private static void DeleteDirectory(string directory)
	{
		if (!Directory.Exists(directory)) return;
		foreach (string filePath in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
		{
			File.SetAttributes(filePath, FileAttributes.Normal);
		}
		Directory.Delete(directory, true);
	}

	private static void ClonePinnedRepository(string repositoryUrl, string commit, string targetDirectory, Action<string>? log)
	{
		if (Directory.Exists(Path.Combine(targetDirectory, ".git")))
		{
			if (string.Equals(TryCaptureTool("git", ["-C", targetDirectory, "rev-parse", "HEAD"]).Trim(), commit, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			DeleteDirectory(targetDirectory);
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
		string destinationPath = Path.Combine(scriptDirectory, scriptFileName);
		CopyEmbeddedScript(scriptFileName, destinationPath);
		return destinationPath;
	}

	private static void CopyEmbeddedScript(string scriptFileName, string destinationPath)
	{
		string? directory = Path.GetDirectoryName(destinationPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		string resourceName = $"Realm.Shared.Generation.Scripts.{scriptFileName}";
		using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
		if (stream == null)
		{
			throw new FileNotFoundException($"Embedded python script not found: {resourceName}");
		}

		using var output = File.Create(destinationPath);
		stream.CopyTo(output);
	}
}
