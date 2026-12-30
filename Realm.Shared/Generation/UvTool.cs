using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;

namespace Realm.Shared.Generation;

public static class UvTool
{
	private const string ReleaseDownloadBaseUrl = "https://github.com/astral-sh/uv/releases/latest/download";

	private static readonly object InstallLock = new();
	private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

	public static string ToolDirectory => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli",
		"uv");

	public static string ExecutablePath => Path.Combine(ToolDirectory, OperatingSystem.IsWindows() ? "uv.exe" : "uv");

	public static string EnsureInstalled(Action<string>? log = null)
	{
		if (IsInstalled()) return ExecutablePath;

		lock (InstallLock)
		{
			if (IsInstalled()) return ExecutablePath;

			string target = ResolveTarget();
			string extension = OperatingSystem.IsWindows() ? ".zip" : ".tar.gz";
			string url = $"{ReleaseDownloadBaseUrl}/uv-{target}{extension}";
			string archivePath = Path.Combine(ToolDirectory, $"uv-{target}{extension}");

			log?.Invoke($"[UvTool] Downloading uv into {ToolDirectory}...");
			Directory.CreateDirectory(ToolDirectory);
			try
			{
				Download(url, archivePath);
				Extract(archivePath);
			}
			finally
			{
				TryDeleteFile(archivePath);
			}

			if (!IsInstalled())
			{
				throw new InvalidOperationException($"uv executable was not found after downloading {url}.");
			}

			log?.Invoke($"[UvTool] uv is ready at {ExecutablePath}");
			return ExecutablePath;
		}
	}

	private static bool IsInstalled()
	{
		string path = ExecutablePath;
		return File.Exists(path) && new FileInfo(path).Length > 0;
	}

	private static string ResolveTarget()
	{
		Architecture architecture = RuntimeInformation.ProcessArchitecture;
		if (OperatingSystem.IsWindows())
		{
			return architecture switch
			{
				Architecture.X64 => "x86_64-pc-windows-msvc",
				Architecture.Arm64 => "aarch64-pc-windows-msvc",
				Architecture.X86 => "i686-pc-windows-msvc",
				_ => throw new PlatformNotSupportedException($"uv is not available for Windows architecture {architecture}.")
			};
		}

		if (OperatingSystem.IsMacOS())
		{
			return architecture switch
			{
				Architecture.X64 => "x86_64-apple-darwin",
				Architecture.Arm64 => "aarch64-apple-darwin",
				_ => throw new PlatformNotSupportedException($"uv is not available for macOS architecture {architecture}.")
			};
		}

		return architecture switch
		{
			Architecture.X64 => "x86_64-unknown-linux-gnu",
			Architecture.Arm64 => "aarch64-unknown-linux-gnu",
			_ => throw new PlatformNotSupportedException($"uv is not available for architecture {architecture}.")
		};
	}

	private static void Download(string url, string targetPath)
	{
		string partPath = targetPath + ".part";
		using var request = new HttpRequestMessage(HttpMethod.Get, url);
		long existingLength = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
		if (existingLength > 0) request.Headers.Range = new RangeHeaderValue(existingLength, null);

		using HttpResponseMessage response = Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
		if (!response.IsSuccessStatusCode)
		{
			throw new HttpRequestException($"uv download failed ({(int)response.StatusCode}) for {url}.");
		}

		bool resume = existingLength > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
		using (Stream input = response.Content.ReadAsStream())
		using (var output = new FileStream(partPath, resume ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
		{
			input.CopyTo(output);
		}

		File.Move(partPath, targetPath, true);
	}

	private static void Extract(string archivePath)
	{
		if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
		{
			string extractDirectory = Path.Combine(ToolDirectory, "extract");
			TryDeleteDirectory(extractDirectory);
			ZipFile.ExtractToDirectory(archivePath, extractDirectory);
			string executableName = Path.GetFileName(ExecutablePath);
			string? extracted = Directory.EnumerateFiles(extractDirectory, executableName, SearchOption.AllDirectories)
				.FirstOrDefault(candidate => new FileInfo(candidate).Length > 0);
			if (extracted == null) return;
			File.Move(extracted, ExecutablePath, true);
			TryDeleteDirectory(extractDirectory);
			return;
		}

		string fileName = Path.GetFileName(ExecutablePath);
		using FileStream fileStream = File.OpenRead(archivePath);
		using var gzip = new GZipStream(fileStream, CompressionMode.Decompress);
		using var reader = new TarReader(gzip);
		while (reader.GetNextEntry() is { } entry)
		{
			if (entry.DataStream == null) continue;
			if (!string.Equals(Path.GetFileName(entry.Name), fileName, StringComparison.Ordinal)) continue;
			using var output = File.Create(ExecutablePath);
			entry.DataStream.CopyTo(output);
			break;
		}

		if (!OperatingSystem.IsWindows() && File.Exists(ExecutablePath))
		{
			File.SetUnixFileMode(ExecutablePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
			                                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
			                                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
		}
	}

	private static void TryDeleteFile(string path)
	{
		try
		{
			if (File.Exists(path)) File.Delete(path);
		}
		catch
		{
		}
	}

	private static void TryDeleteDirectory(string path)
	{
		try
		{
			if (Directory.Exists(path)) Directory.Delete(path, true);
		}
		catch
		{
		}
	}
}
