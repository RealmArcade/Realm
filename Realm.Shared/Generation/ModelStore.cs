using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Threading;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public record HuggingFaceFile(string Repo, string Revision, string RemotePath, string LocalName);

public record ToolArchive(string Url, string FileName, long EstimatedSizeBytes = 0);

public class ModelDownloadRequest
{
	private readonly TaskCompletionSource<bool> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public string PackageId { get; init; } = string.Empty;
	public string DisplayName { get; init; } = string.Empty;
	public string Description { get; init; } = string.Empty;
	public long EstimatedSizeBytes { get; init; }
	public string FormattedEstimatedSize => FormatBytes(EstimatedSizeBytes);

	public void Confirm()
	{
		_decision.TrySetResult(true);
	}

	public void Cancel()
	{
		_decision.TrySetResult(false);
	}

	public bool WaitForDecision(CancellationToken cancellationToken)
	{
		if (cancellationToken.IsCancellationRequested) _decision.TrySetCanceled(cancellationToken);
		using CancellationTokenRegistration registration = cancellationToken.Register(() => _decision.TrySetCanceled(cancellationToken));
		return _decision.Task.GetAwaiter().GetResult();
	}

	public static string FormatBytes(long bytes)
	{
		if (bytes < 1024) return $"{bytes} B";
		if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
		if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
		return $"{bytes / (1024.0 * 1024.0 * 1024.0):F1} GB";
	}
}

public class ModelDownloadUnavailableException : Exception
{
	public ModelDownloadUnavailableException(string message, Exception? innerException = null) : base(message, innerException) { }
}

public class ModelDownloadCancelledException : Exception
{
	public ModelDownloadCancelledException(string message) : base(message) { }
}

public static class ModelStore
{
	private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

	public static event Action<ModelDownloadRequest>? ModelDownloadRequested;

	public static string ApplicationDataDirectory => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli");

	public static string Root
	{
		get
		{
			string? overrideDir = Environment.GetEnvironmentVariable("REALM_MODELS_DIR");
			return string.IsNullOrWhiteSpace(overrideDir) ? Path.Combine(ApplicationDataDirectory, "Models") : overrideDir;
		}
	}

	public static string ToolRoot => Path.Combine(Root, "_tools");

	public static string ModelDirectory(string modelId) => Path.Combine(Root, modelId);

	public static string ModelFilePath(string modelId, HuggingFaceFile file) => Path.Combine(ModelDirectory(modelId), file.LocalName);

	public static bool IsFileReady(string path) => File.Exists(path) && new FileInfo(path).Length > 0;

	public static bool IsModelPackageReady(string packageId)
	{
		ModelPackage package = ModelPackageCatalog.Get(packageId);
		foreach (ModelPackageFile asset in package.Files)
		{
			if (!IsFileReady(ModelFilePath(asset.DirectoryId, asset.File))) return false;
		}

		if (package.Tool != null && !IsToolReady(package.Tool)) return false;
		if (!string.IsNullOrWhiteSpace(package.PythonEnvironmentId) && !PythonModelEnvironment.IsEnvironmentReady(package.PythonEnvironmentId)) return false;
		return true;
	}

	public static void EnsureModelPackage(string packageId, Action<string>? log = null)
	{
		ModelPackage package = ModelPackageCatalog.Get(packageId);
		List<ModelPackageFile> missingFiles = [];
		foreach (ModelPackageFile asset in package.Files)
		{
			if (!IsFileReady(ModelFilePath(asset.DirectoryId, asset.File)))
			{
				missingFiles.Add(asset);
			}
		}

		bool toolMissing = package.Tool != null && !IsToolReady(package.Tool);
		bool environmentMissing = !string.IsNullOrWhiteSpace(package.PythonEnvironmentId) &&
		                          !PythonModelEnvironment.IsEnvironmentReady(package.PythonEnvironmentId);

		if (missingFiles.Count == 0 && !toolMissing && !environmentMissing) return;

		long estimatedSizeBytes = 0;
		foreach (ModelPackageFile asset in missingFiles) estimatedSizeBytes += asset.EstimatedSizeBytes;
		if (toolMissing) estimatedSizeBytes += package.Tool!.EstimatedSizeBytes;
		if (environmentMissing) estimatedSizeBytes += package.PythonEnvironmentEstimatedSizeBytes;

		var request = new ModelDownloadRequest
		{
			PackageId = package.Id,
			DisplayName = package.DisplayName,
			Description = package.Description,
			EstimatedSizeBytes = estimatedSizeBytes
		};

		log?.Invoke($"[ModelStore] Waiting for download confirmation for {package.DisplayName} ({request.FormattedEstimatedSize}).");
		RequestDownloadConfirmation(request);

		foreach (ModelPackageFile asset in missingFiles)
		{
			EnsureModelFile(asset.DirectoryId, asset.File, log);
		}

		if (toolMissing) InstallTool(package.Tool!, log);
		if (environmentMissing) PythonModelEnvironment.EnsureEnvironment(package.PythonEnvironmentId!, log);
	}

	private static void RequestDownloadConfirmation(ModelDownloadRequest request)
	{
		Action<ModelDownloadRequest>? handler = ModelDownloadRequested;
		if (handler == null)
		{
			throw new ModelDownloadUnavailableException($"Download of '{request.DisplayName}' requires confirmation, but no confirmation dialog is available.");
		}

		try
		{
			handler(request);
		}
		catch (Exception exception)
		{
			throw new ModelDownloadUnavailableException($"Could not request confirmation to download '{request.DisplayName}': {exception.Message}", exception);
		}

		string? currentSessionId = AssetWorkflowQueue.CurrentSessionId;
		CancellationToken cancellationToken = currentSessionId != null
			? AssetWorkflowQueue.GetSessionCancellationToken(currentSessionId)
			: CancellationToken.None;

		bool confirmed;
		try
		{
			confirmed = request.WaitForDecision(cancellationToken);
		}
		catch (OperationCanceledException)
		{
			request.Cancel();
			throw;
		}

		if (!confirmed)
		{
			throw new ModelDownloadCancelledException($"Download of '{request.DisplayName}' was cancelled.");
		}
	}

	private static string EnsureModelFile(string directoryId, HuggingFaceFile file, Action<string>? log)
	{
		string targetPath = ModelFilePath(directoryId, file);
		if (IsFileReady(targetPath)) return targetPath;

		Directory.CreateDirectory(ModelDirectory(directoryId));
		string url = $"https://huggingface.co/{file.Repo}/resolve/{file.Revision}/{file.RemotePath}";
		log?.Invoke($"[ModelStore] Downloading {file.Repo}/{file.RemotePath}");
		Download(url, targetPath, log);
		return targetPath;
	}

	public static void Download(string url, string targetPath, Action<string>? log = null)
	{
		string? directory = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

		string partPath = targetPath + ".part";
		long existingLength = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;

		using var request = new HttpRequestMessage(HttpMethod.Get, url);
		if (existingLength > 0) request.Headers.Range = new RangeHeaderValue(existingLength, null);
		Uri requestUri = new(url);
		if (requestUri.Host.EndsWith("huggingface.co", StringComparison.OrdinalIgnoreCase) || requestUri.Host.EndsWith("hf.co", StringComparison.OrdinalIgnoreCase))
		{
			string? token = ResolveHuggingFaceToken();
			if (!string.IsNullOrWhiteSpace(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		}

		using var response = Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
		if (!response.IsSuccessStatusCode)
		{
			string hint = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
				? " Set HF_TOKEN or accept the model license on Hugging Face."
				: string.Empty;
			throw new HttpRequestException($"Download failed ({(int)response.StatusCode}) for {url}.{hint}");
		}

		bool resume = existingLength > 0 && response.StatusCode == HttpStatusCode.PartialContent;
		long total = (response.Content.Headers.ContentLength ?? 0) + (resume ? existingLength : 0);
		long written = resume ? existingLength : 0;
		long nextReport = written + 256L * 1024 * 1024;

		using (var input = response.Content.ReadAsStream())
		using (var output = new FileStream(partPath, resume ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
		{
			byte[] buffer = new byte[1024 * 1024];
			int read;
			while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
			{
				output.Write(buffer, 0, read);
				written += read;
				if (written >= nextReport)
				{
					log?.Invoke($"[ModelStore] {written / (1024 * 1024)} MB / {total / (1024 * 1024)} MB");
					nextReport += 256L * 1024 * 1024;
				}
			}
		}

		File.Move(partPath, targetPath, true);
		log?.Invoke($"[ModelStore] Saved {Path.GetFileName(targetPath)}");
	}

	private static string? ResolveHuggingFaceToken()
	{
		string? token = Environment.GetEnvironmentVariable("HF_TOKEN");
		if (string.IsNullOrWhiteSpace(token)) token = Environment.GetEnvironmentVariable("HUGGING_FACE_HUB_TOKEN");
		if (!string.IsNullOrWhiteSpace(token)) return token.Trim();

		string? tokenPath = ResolveHuggingFaceTokenPath();
		if (string.IsNullOrWhiteSpace(tokenPath) || !File.Exists(tokenPath)) return null;
		token = File.ReadAllText(tokenPath).Trim();
		return string.IsNullOrWhiteSpace(token) ? null : token;
	}

	private static string? ResolveHuggingFaceTokenPath()
	{
		string? hfHome = Environment.GetEnvironmentVariable("HF_HOME");
		if (!string.IsNullOrWhiteSpace(hfHome)) return Path.Combine(hfHome, "token");

		string? xdgCacheHome = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
		if (!string.IsNullOrWhiteSpace(xdgCacheHome)) return Path.Combine(xdgCacheHome, "huggingface", "token");

		string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		if (string.IsNullOrWhiteSpace(userProfile)) return null;
		return Path.Combine(userProfile, ".cache", "huggingface", "token");
	}

	private static bool IsToolReady(ModelPackageTool tool)
	{
		if (!string.IsNullOrWhiteSpace(tool.OverrideEnvironmentVariable) &&
		    !string.IsNullOrWhiteSpace(ResolveExecutableOverride(tool.OverrideEnvironmentVariable)))
		{
			return true;
		}

		return FindExecutable(Path.Combine(ToolRoot, tool.ToolId), tool.ExecutableName) != null;
	}

	private static string InstallTool(ModelPackageTool tool, Action<string>? log)
	{
		string toolDirectory = Path.Combine(ToolRoot, tool.ToolId);
		string? existing = FindExecutable(toolDirectory, tool.ExecutableName);
		if (existing != null) return existing;

		Directory.CreateDirectory(toolDirectory);
		foreach (ToolArchive archive in tool.Archives)
		{
			string archivePath = Path.Combine(toolDirectory, archive.FileName);
			log?.Invoke($"[ModelStore] Installing tool {tool.ToolId}: {archive.FileName}");
			Download(archive.Url, archivePath, log);
			ExtractArchive(archivePath, toolDirectory);
			File.Delete(archivePath);
		}

		return FindExecutable(toolDirectory, tool.ExecutableName)
			?? throw new FileNotFoundException($"Executable '{tool.ExecutableName}' was not found after extracting tool '{tool.ToolId}'");
	}

	public static string ResolveToolPath(string toolId, string executableName)
	{
		string toolDirectory = Path.Combine(ToolRoot, toolId);
		return FindExecutable(toolDirectory, executableName)
			?? throw new FileNotFoundException($"Tool '{toolId}' is not installed. Its download must be confirmed first.");
	}

	public static string? ResolveExecutableOverride(string environmentVariable)
	{
		string? overridePath = Environment.GetEnvironmentVariable(environmentVariable);
		return string.IsNullOrWhiteSpace(overridePath) ? null : overridePath;
	}

	private static string? FindExecutable(string directory, string executableName)
	{
		if (!Directory.Exists(directory)) return null;
		string direct = Path.Combine(directory, executableName);
		if (File.Exists(direct)) return direct;
		return Directory.EnumerateFiles(directory, executableName, SearchOption.AllDirectories).FirstOrDefault();
	}

	private static void ExtractArchive(string archivePath, string destinationDirectory)
	{
		if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
		{
			ZipFile.ExtractToDirectory(archivePath, destinationDirectory, overwriteFiles: true);
			return;
		}

		if (archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
		{
			using var fileStream = File.OpenRead(archivePath);
			using var gzip = new GZipStream(fileStream, CompressionMode.Decompress);
			using var reader = new TarReader(gzip);
			while (reader.GetNextEntry() is { } entry)
			{
				string entryName = entry.Name.Replace('\\', '/');
				int skip = 0;
				while (skip < entryName.Length && entryName[skip] == '.') skip++;
				if (entryName.StartsWith("./", StringComparison.Ordinal)) entryName = entryName[2..];
				if (string.IsNullOrEmpty(entryName)) continue;
				string targetPath = Path.Combine(destinationDirectory, entryName.Replace('/', Path.DirectorySeparatorChar));
				if (entry.EntryType == TarEntryType.Directory)
				{
					Directory.CreateDirectory(targetPath);
					continue;
				}
				if (entry.DataStream == null) continue;
				string? parent = Path.GetDirectoryName(targetPath);
				if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
				using var output = File.Create(targetPath);
				entry.DataStream.CopyTo(output);
			}
			return;
		}

		throw new InvalidOperationException($"Unsupported archive format: {archivePath}");
	}
}
