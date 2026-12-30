using System.Text.Json.Nodes;
using Realm.Shared.Generation;

namespace Realm.Shared.Animation;

public static class GlbAutoRigger
{
	private static readonly Mutex RiggingMutex = CreateGlobalMutex();

	private static Mutex CreateGlobalMutex()
	{
		try
		{
			return new Mutex(false, @"Global\Realm_GlbAutoRigger_Mutex");
		}
		catch
		{
			return new Mutex(false, @"Local\Realm_GlbAutoRigger_Mutex");
		}
	}

	public static GlbAutoRiggerResult RigCreature(
		string inputPath,
		string outputPath,
		GlbAutoRiggerOptions? options = null)
	{
		options ??= new GlbAutoRiggerOptions();
		options.CreatureMode = true;
		return RigHumanoid(inputPath, outputPath, options);
	}

	public static GlbAutoRiggerResult RigHumanoid(
		string inputPath,
		string outputPath,
		GlbAutoRiggerOptions? options = null)
	{
		options ??= new GlbAutoRiggerOptions();

		void Log(string msg)
		{
			options.LogCallback?.Invoke(msg);
			Console.WriteLine(msg);
		}

		if (!File.Exists(inputPath))
		{
			return new GlbAutoRiggerResult
			{
				Success = false,
				ErrorMessage = $"Input file does not exist: {inputPath}"
			};
		}

		string fullInputPath = Path.GetFullPath(inputPath);
		string fullOutputPath = Path.GetFullPath(outputPath);

		if (!AcquireRiggingLock())
		{
			return new GlbAutoRiggerResult
			{
				Success = false,
				ErrorMessage = "Timed out waiting for SkinTokens GPU lock."
			};
		}

		try
		{
			return ExecuteRiggingPipeline(fullInputPath, fullOutputPath, options, Log);
		}
		catch (Exception ex)
		{
			return new GlbAutoRiggerResult
			{
				Success = false,
				ErrorMessage = $"Auto-rigging exception: {ex.Message}"
			};
		}
		finally
		{
			ReleaseRiggingLock();
		}
	}

	private static bool AcquireRiggingLock()
	{
		try
		{
			return RiggingMutex.WaitOne(TimeSpan.FromMinutes(15));
		}
		catch (AbandonedMutexException)
		{
			Console.Error.WriteLine("[GlbAutoRigger] the previous rigging run did not release its lock; continuing on the abandoned mutex");
			return true;
		}
	}

	private static void ReleaseRiggingLock()
	{
		try
		{
			RiggingMutex.ReleaseMutex();
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"[GlbAutoRigger] could not release the rigging mutex: {ex.GetType().Name}: {ex.Message}");
		}
	}

	private static GlbAutoRiggerResult ExecuteRiggingPipeline(
		string fullInputPath,
		string fullOutputPath,
		GlbAutoRiggerOptions options,
		Action<string> log)
	{
		long setupStartTimestamp = WorkflowTiming.Start();
		try
		{
			SkinTokensSetup.EnsureSetup(options.LogCallback);
		}
		catch (Exception ex)
		{
			return new GlbAutoRiggerResult
			{
				Success = false,
				ErrorMessage = $"SkinTokens setup failed: {ex.Message}"
			};
		}
		WorkflowTiming.Record("autorig.skintokens_setup", setupStartTimestamp);

		EnsureDirectoryExists(fullOutputPath);

		var optimizer = new GlbOptimizer();
		byte[] sourceBytes = File.ReadAllBytes(fullInputPath);
		bool wasOptimized = optimizer.IsOptimized(sourceBytes);

		string tempJobDir = Path.Combine(Path.GetTempPath(), $"realm_rig_job_{Guid.NewGuid():N}");
		Directory.CreateDirectory(tempJobDir);
		string rigSourcePath = Path.Combine(tempJobDir, "input_for_rigging.glb");

		try
		{
			long prepareStartTimestamp = WorkflowTiming.Start();
			var prepResult = PrepareRigSource(fullInputPath, rigSourcePath, sourceBytes, wasOptimized, optimizer, log);
			WorkflowTiming.Record("autorig.prepare_source", prepareStartTimestamp, $"wasOptimized={wasOptimized}");
			if (!prepResult.Success)
			{
				return prepResult;
			}

			long runStartTimestamp = WorkflowTiming.Start();
			var rigResult = RunRiggingProcess(fullInputPath, fullOutputPath, rigSourcePath, options, log);
			WorkflowTiming.Record("autorig.skintokens_run", runStartTimestamp);
			if (!rigResult.Success)
			{
				return rigResult;
			}
		}
		finally
		{
			CleanupTempDir(tempJobDir);
		}

		long optimizeStartTimestamp = WorkflowTiming.Start();
		GlbAutoRiggerResult optimizeResult = OptimizeRiggedBaseMesh(fullOutputPath, optimizer, log);
		WorkflowTiming.Record("autorig.optimize_rigged_base", optimizeStartTimestamp);
		return optimizeResult;
	}

	private static void EnsureDirectoryExists(string filePath)
	{
		string? dir = Path.GetDirectoryName(filePath);
		if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}
	}

	private static GlbAutoRiggerResult PrepareRigSource(
		string fullInputPath,
		string rigSourcePath,
		byte[] sourceBytes,
		bool wasOptimized,
		GlbOptimizer optimizer,
		Action<string> log)
	{
		if (!wasOptimized)
		{
			File.Copy(fullInputPath, rigSourcePath, true);
			return new GlbAutoRiggerResult { Success = true };
		}

		log("  Detected pre-optimized GLB — unoptimizing first to restore mesh topology...");
		var unoptResult = optimizer.Unoptimize(sourceBytes);
		if (!unoptResult.Success || unoptResult.OutputGlbBytes == null)
		{
			return new GlbAutoRiggerResult
			{
				Success = false,
				ErrorMessage = $"Failed to unoptimize {fullInputPath}: {unoptResult.ErrorMessage}"
			};
		}

		File.WriteAllBytes(rigSourcePath, unoptResult.OutputGlbBytes);
		return new GlbAutoRiggerResult { Success = true };
	}

	private static GlbAutoRiggerResult RunRiggingProcess(
		string fullInputPath,
		string fullOutputPath,
		string rigSourcePath,
		GlbAutoRiggerOptions options,
		Action<string> log)
	{
		var kwargs = new JsonObject
		{
			["seed"] = options.Seed,
			["num_beams"] = options.NumBeams,
			["top_k"] = options.TopK,
			["top_p"] = options.TopP,
			["temperature"] = options.Temperature,
			["repetition_penalty"] = options.RepetitionPenalty,
			["use_skeleton"] = options.UseSkeleton,
			["postprocess"] = options.Postprocess,
			["creature_mode"] = options.CreatureMode,
			["transfer_target"] = rigSourcePath
		};

		log($"Rigging with SkinTokens: {fullInputPath}");
		log($"  Output:             {fullOutputPath}");
		log($"  seed:               {options.Seed}");
		log($"  num_beams:          {options.NumBeams}");
		log($"  top_k:              {options.TopK}");
		log($"  top_p:              {options.TopP}");
		log($"  temperature:        {options.Temperature}");
		log($"  repetition_penalty: {options.RepetitionPenalty}");
		log($"  use_skeleton:       {options.UseSkeleton}");
		log($"  postprocess:        {options.Postprocess}");
		log($"  creature_mode:      {options.CreatureMode}");

		var psi = GenerationProcess.CreateInfo(SkinTokensSetup.PythonExePath, SkinTokensSetup.RepoDir);
		psi.Environment["PYTHONUNBUFFERED"] = "1";
		psi.Environment["PYTHONIOENCODING"] = "utf-8";
		psi.Environment["PYTHONPATH"] = SkinTokensSetup.ShimDir + Path.PathSeparator + SkinTokensSetup.RepoDir;
		psi.ArgumentList.Add("-u");
		psi.ArgumentList.Add(SkinTokensSetup.ServerScriptPath);
		psi.ArgumentList.Add("--input");
		psi.ArgumentList.Add(rigSourcePath);
		psi.ArgumentList.Add("--output");
		psi.ArgumentList.Add(fullOutputPath);
		psi.ArgumentList.Add("--kwargs");
		psi.ArgumentList.Add(kwargs.ToJsonString());

		int exitCode = GenerationProcess.Run(psi, log);

		bool outputCreated = File.Exists(fullOutputPath) && new FileInfo(fullOutputPath).Length > 0;

		if (exitCode != 0)
		{
			return new GlbAutoRiggerResult
			{
				Success = false,
				ErrorMessage = $"SkinTokens pipeline exited with code {exitCode}."
			};
		}

		if (!outputCreated)
		{
			return new GlbAutoRiggerResult
			{
				Success = false,
				ErrorMessage = $"Output rigged file was not created: {fullOutputPath}"
			};
		}

		return new GlbAutoRiggerResult { Success = true };
	}

	private static GlbAutoRiggerResult OptimizeRiggedBaseMesh(
		string fullOutputPath,
		GlbOptimizer optimizer,
		Action<string> log)
	{
		log("  Packing rigged base mesh (LOD tiers are generated by the caller from the rigged bone structure)...");
		var optimizeResult = optimizer.OptimizeBaseMeshFile(
			fullOutputPath,
			fullOutputPath,
			new OptimizationOptions { ForceReDecimate = true });

		if (!optimizeResult.Success)
		{
			log($"  Warning: Base mesh packing failed: {optimizeResult.ErrorMessage}");
			return new GlbAutoRiggerResult
			{
				Success = true,
				OutputPath = fullOutputPath,
				ErrorMessage = $"Rigged successfully, but base mesh packing warning: {optimizeResult.ErrorMessage}"
			};
		}

		log($"  Successfully rigged and packed: {fullOutputPath} ({optimizeResult.OriginalSize} -> {optimizeResult.OptimizedSize} bytes)");

		return new GlbAutoRiggerResult
		{
			Success = true,
			OutputPath = fullOutputPath
		};
	}

	private static void CleanupTempDir(string tempJobDir)
	{
		try
		{
			if (Directory.Exists(tempJobDir))
			{
				Directory.Delete(tempJobDir, true);
			}
		}
		catch
		{
		}
	}
}
