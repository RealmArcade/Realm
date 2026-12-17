using System;
using System.Collections.Generic;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public class ServerSteamCloud
{
	private const int PlayerSlots = Realm.Ecs.EcsSharedMemory.MAX_PLAYERS;

	private class SeatCloud
	{
		public bool Synced;
		public int RequestId;
		public readonly List<(string Name, string Content)> Files = new();
	}

	private readonly SeatCloud[] _seats = new SeatCloud[PlayerSlots];
	private readonly ServerLog _log;
	private int _lastRequestId;

	public ServerSteamCloud(ServerLog log)
	{
		_log = log;
		for (int slot = 0; slot < _seats.Length; slot++) _seats[slot] = new SeatCloud();
	}

	public int BeginRequest(int playerSlot)
	{
		if (!IsKnownSlot(playerSlot)) return 0;

		SeatCloud seat = _seats[playerSlot];
		seat.Synced = false;
		seat.RequestId = NextRequestId();

		return seat.RequestId;
	}

	public void SettleEmpty(int playerSlot, int requestId)
	{
		if (!IsKnownSlot(playerSlot)) return;

		SeatCloud seat = _seats[playerSlot];
		if (seat.RequestId != requestId || seat.Synced) return;

		seat.Files.Clear();
		seat.Synced = true;
	}

	public bool ApplyUpload(int playerSlot, in SteamCloudUpload upload)
	{
		if (!IsKnownSlot(playerSlot)) return false;

		SeatCloud seat = _seats[playerSlot];
		if (seat.RequestId == 0 || seat.RequestId != upload.RequestId)
		{
			_log.Write($"player {playerSlot} uploaded cloud files for request {upload.RequestId}, which is not the request this match is waiting on");
			return false;
		}

		seat.Files.Clear();

		SteamCloudUploadFile[]? files = upload.Files;
		if (files != null && SteamCloudLimits.IsAcceptableUpload(files))
		{
			for (int index = 0; index < files.Length; index++)
			{
				string? name = files[index].Name;
				string? content = files[index].Content;
				if (!SteamCloudLimits.IsAcceptableFileName(name) || !SteamCloudLimits.IsAcceptableContent(content)) continue;

				SetFile(seat, name!, content!);
			}
		}
		else if (files != null)
		{
			_log.Write($"player {playerSlot} uploaded {files.Length} cloud file(s), which is more than one map may hold; the upload was not kept");
		}

		seat.Synced = true;
		return true;
	}

	public bool IsSynced(int playerSlot) => IsKnownSlot(playerSlot) && _seats[playerSlot].Synced;

	public int FileCount(int playerSlot) => IsKnownSlot(playerSlot) ? _seats[playerSlot].Files.Count : 0;

	public string FileName(int playerSlot, int index)
	{
		if (!IsKnownSlot(playerSlot)) return string.Empty;

		List<(string Name, string Content)> files = _seats[playerSlot].Files;
		return index >= 0 && index < files.Count ? files[index].Name : string.Empty;
	}

	public bool Has(int playerSlot, string fileName)
	{
		if (!IsKnownSlot(playerSlot) || !SteamCloudLimits.IsAcceptableFileName(fileName)) return false;

		return IndexOf(_seats[playerSlot].Files, fileName) >= 0;
	}

	public string Read(int playerSlot, string fileName)
	{
		if (!IsKnownSlot(playerSlot) || !SteamCloudLimits.IsAcceptableFileName(fileName)) return string.Empty;

		List<(string Name, string Content)> files = _seats[playerSlot].Files;
		int index = IndexOf(files, fileName);
		return index >= 0 ? files[index].Content : string.Empty;
	}

	public bool Write(int playerSlot, string fileName, string content)
	{
		if (!IsKnownSlot(playerSlot)) return false;
		if (!SteamCloudLimits.IsAcceptableFileName(fileName) || !SteamCloudLimits.IsAcceptableContent(content)) return false;

		SeatCloud seat = _seats[playerSlot];
		int existing = IndexOf(seat.Files, fileName);
		if (existing < 0 && seat.Files.Count >= SteamCloudLimits.MaximumFilesPerPlayer)
		{
			_log.Write($"player {playerSlot} cannot hold another cloud file for this map: it already holds {seat.Files.Count}");
			return false;
		}

		int othersTotal = 0;
		for (int index = 0; index < seat.Files.Count; index++)
		{
			if (index == existing) continue;
			othersTotal += seat.Files[index].Content.Length;
		}

		if (othersTotal + content.Length > SteamCloudLimits.MaximumUploadCharacters)
		{
			_log.Write($"player {playerSlot} cannot hold a {content.Length} character cloud file for this map: it already holds {othersTotal} characters");
			return false;
		}

		SetFile(seat, fileName, content);
		return true;
	}

	public bool Delete(int playerSlot, string fileName)
	{
		if (!IsKnownSlot(playerSlot) || !SteamCloudLimits.IsAcceptableFileName(fileName)) return false;

		List<(string Name, string Content)> files = _seats[playerSlot].Files;
		int index = IndexOf(files, fileName);
		if (index >= 0) files.RemoveAt(index);

		return true;
	}

	private static void SetFile(SeatCloud seat, string fileName, string content)
	{
		int index = IndexOf(seat.Files, fileName);
		if (index >= 0)
		{
			seat.Files[index] = (fileName, content);
			return;
		}

		seat.Files.Add((fileName, content));
	}

	private static int IndexOf(List<(string Name, string Content)> files, string fileName)
	{
		for (int index = 0; index < files.Count; index++)
		{
			if (string.Equals(files[index].Name, fileName, StringComparison.Ordinal)) return index;
		}

		return -1;
	}

	private int NextRequestId()
	{
		_lastRequestId = _lastRequestId == int.MaxValue ? 1 : _lastRequestId + 1;
		return _lastRequestId;
	}

	private static bool IsKnownSlot(int playerSlot) => playerSlot > 0 && playerSlot < PlayerSlots;
}
