using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using HttpClient = System.Net.Http.HttpClient;

namespace Realm.Client.Utils;

public static class RemoteTextureLoader
{
	private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
	private static readonly Dictionary<string, Texture2D> Cache = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, Task<Texture2D?>> Pending = new(StringComparer.OrdinalIgnoreCase);

	public static bool IsRemote(string? source)
	{
		return !string.IsNullOrWhiteSpace(source) &&
		       (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
		        source.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
	}

	public static Texture2D? GetCached(string? source)
	{
		if (!IsRemote(source)) return null;

		string url = source!;
		if (Cache.TryGetValue(url, out Texture2D? cached) && GodotObject.IsInstanceValid(cached)) return cached;

		string cachePath = GetCachePath(url);
		if (!File.Exists(cachePath)) return null;

		try
		{
			Texture2D? texture = Decode(File.ReadAllBytes(cachePath));
			if (texture != null) Cache[url] = texture;
			return texture;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[RemoteTextureLoader] Could not read the cached preview '{url}': {exception.Message}");
			return null;
		}
	}

	public static Task<Texture2D?> LoadAsync(string? source)
	{
		if (!IsRemote(source)) return Task.FromResult<Texture2D?>(null);

		string url = source!;
		if (Cache.TryGetValue(url, out Texture2D? cached) && GodotObject.IsInstanceValid(cached)) return Task.FromResult<Texture2D?>(cached);
		if (Pending.TryGetValue(url, out Task<Texture2D?>? pending)) return pending;

		Task<Texture2D?> task = DownloadAndDecodeAsync(url);
		Pending[url] = task;
		return task;
	}

	private static async Task<Texture2D?> DownloadAndDecodeAsync(string url)
	{
		try
		{
			string cachePath = GetCachePath(url);
			byte[] bytes;
			if (File.Exists(cachePath))
			{
				bytes = File.ReadAllBytes(cachePath);
			}
			else
			{
				bytes = await Client.GetByteArrayAsync(url).ConfigureAwait(true);
				string? directory = Path.GetDirectoryName(cachePath);
				if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
				File.WriteAllBytes(cachePath, bytes);
			}

			Texture2D? texture = Decode(bytes);
			if (texture == null)
			{
				GameLog.LogError($"[RemoteTextureLoader] The preview image from '{url}' has an unsupported format.");
				return null;
			}

			Cache[url] = texture;
			return texture;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[RemoteTextureLoader] Could not download the preview image '{url}': {exception.Message}");
			return null;
		}
		finally
		{
			Pending.Remove(url);
		}
	}

	private static string GetCachePath(string url)
	{
		string directory = ProjectSettings.GlobalizePath("user://workshop_previews");
		string fileName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant() + ".img";
		return Path.Combine(directory, fileName);
	}

	private static Texture2D? Decode(byte[] bytes)
	{
		if (bytes.Length < 12) return null;

		var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
		Error error;
		if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
		{
			error = image.LoadPngFromBuffer(bytes);
		}
		else if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
		{
			error = image.LoadJpgFromBuffer(bytes);
		}
		else if (bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
		         bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
		{
			error = image.LoadWebpFromBuffer(bytes);
		}
		else
		{
			image.Dispose();
			return null;
		}

		if (error != Error.Ok || image.IsEmpty())
		{
			image.Dispose();
			return null;
		}

		return ImageTexture.CreateFromImage(image);
	}
}
