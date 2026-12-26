using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;

namespace Realm.Shared.Generation;

public record HuggingFaceFile(string Repo, string Revision, string RemotePath, string LocalName);

public record ToolArchive(string Url, string FileName);

public static class ModelStore
{
	private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

	private static readonly string AppDataRoot = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli");

	public static string Root
	{
		get
		{
			string? overrideDir = Environment.GetEnvironmentVariable("REALM_MODELS_DIR");
			return string.IsNullOrWhiteSpace(overrideDir) ? Path.Combine(AppDataRoot, "Models") : overrideDir;
		}
	}

	public static string ToolRoot => Path.Combine(Root, "_tools");

	public static string ModelDirectory(string modelId) => Path.Combine(Root, modelId);

	public static bool IsFileReady(string path) => File.Exists(path) && new FileInfo(path).Length > 0;

	public static string EnsureModelFile(HuggingFaceFile file, string modelId, Action<string>? log = null)
	{
		string targetPath = Path.Combine(ModelDirectory(modelId), file.LocalName);
		if (IsFileReady(targetPath)) return targetPath;

		Directory.CreateDirectory(ModelDirectory(modelId));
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

		using var response = Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
		if (!response.IsSuccessStatusCode)
		{
			throw new HttpRequestException($"Download failed ({(int)response.StatusCode}) for {url}");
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

	public static string EnsureTool(string toolId, IReadOnlyList<ToolArchive> archives, string executableName, Action<string>? log = null)
	{
		string toolDir = Path.Combine(ToolRoot, toolId);
		string? existing = FindExecutable(toolDir, executableName);
		if (existing != null) return existing;

		Directory.CreateDirectory(toolDir);
		foreach (ToolArchive archive in archives)
		{
			string archivePath = Path.Combine(toolDir, archive.FileName);
			log?.Invoke($"[ModelStore] Installing tool {toolId}: {archive.FileName}");
			Download(archive.Url, archivePath, log);
			ExtractArchive(archivePath, toolDir);
			File.Delete(archivePath);
		}

		return FindExecutable(toolDir, executableName)
			?? throw new FileNotFoundException($"Executable '{executableName}' was not found after extracting tool '{toolId}'");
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
