using System;
using System.Numerics;
using Realm.Ecs;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	private readonly ServerSteamCloud _steamCloud;
	private Func<int, bool>? _steamSeatProvider;

	public void BindSteamSeats(Func<int, bool>? steamSeatProvider)
	{
		_steamSeatProvider = steamSeatProvider;
	}

	public bool IsSteamAvailable(int playerIndex)
	{
		if (playerIndex <= 0) return false;

		return _steamSeatProvider != null && _steamSeatProvider(playerIndex);
	}

	public void UnlockSteamAchievement(int playerIndex, string achievementId)
	{
		if (!CanAddressSteam(playerIndex, achievementId, "an achievement")) return;

		_presentation.Write(PresentationKind.SteamAchievementUnlocked, playerIndex, 0, achievementId, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, false);
	}

	public void IndicateSteamAchievementProgress(int playerIndex, string achievementId, int progress, int maxProgress)
	{
		if (!CanAddressSteam(playerIndex, achievementId, "an achievement")) return;
		if (maxProgress <= 0)
		{
			_log.Write($"player {playerIndex} was shown progress toward '{achievementId}' out of {maxProgress}, which states no goal");
			return;
		}

		int clampedProgress = Math.Clamp(progress, 0, maxProgress);
		_presentation.Write(PresentationKind.SteamAchievementProgress, playerIndex, 0, achievementId, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, clampedProgress, maxProgress, 0f, 0f, 0f, false);
	}

	public void SetSteamStatInt(int playerIndex, string statId, int value)
	{
		if (!CanAddressSteam(playerIndex, statId, "a stat")) return;

		_presentation.Write(PresentationKind.SteamStatIntSet, playerIndex, 0, statId, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, value, 0, 0f, 0f, 0f, false);
	}

	public void AddSteamStatInt(int playerIndex, string statId, int delta)
	{
		if (!CanAddressSteam(playerIndex, statId, "a stat")) return;
		if (delta == 0) return;

		_presentation.Write(PresentationKind.SteamStatIntAdd, playerIndex, 0, statId, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, delta, 0, 0f, 0f, 0f, false);
	}

	public void SetSteamStatFloat(int playerIndex, string statId, float value)
	{
		if (!CanAddressSteam(playerIndex, statId, "a stat")) return;
		if (!float.IsFinite(value))
		{
			_log.Write($"player {playerIndex} was given the value {value} for Steam stat '{statId}', which is not a number Steam can store");
			return;
		}

		_presentation.Write(PresentationKind.SteamStatFloatSet, playerIndex, 0, statId, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, value, 0f, 0f, false);
	}

	public void RequestSteamCloudFiles(int playerIndex)
	{
		if (playerIndex <= 0) return;
		if (!IsSteamAvailable(playerIndex))
		{
			_steamCloud.SettleEmpty(playerIndex, _steamCloud.BeginRequest(playerIndex));
			return;
		}

		int requestId = _steamCloud.BeginRequest(playerIndex);
		_presentation.Write(PresentationKind.SteamCloudFilesRequested, playerIndex, requestId, string.Empty, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, false);
	}

	public bool IsSteamCloudSynced(int playerIndex) => _steamCloud.IsSynced(playerIndex);

	public int GetSteamCloudFileCount(int playerIndex) => _steamCloud.FileCount(playerIndex);

	public string GetSteamCloudFileName(int playerIndex, int index) => _steamCloud.FileName(playerIndex, index);

	public bool HasSteamCloudFile(int playerIndex, string fileName) => _steamCloud.Has(playerIndex, fileName);

	public string ReadSteamCloudFile(int playerIndex, string fileName) => _steamCloud.Read(playerIndex, fileName);

	public bool WriteSteamCloudFile(int playerIndex, string fileName, string content)
	{
		if (playerIndex <= 0) return false;
		if (!_steamCloud.Write(playerIndex, fileName, content))
		{
			_log.Write($"player {playerIndex} could not hold cloud file '{fileName}' ({content?.Length ?? 0} character(s)) for this map");
			return false;
		}

		if (!IsSteamAvailable(playerIndex)) return true;

		_presentation.Write(PresentationKind.SteamCloudFileWritten, playerIndex, 0, fileName, content ?? string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, false);
		return true;
	}

	public bool DeleteSteamCloudFile(int playerIndex, string fileName)
	{
		if (playerIndex <= 0) return false;
		if (!_steamCloud.Delete(playerIndex, fileName)) return false;
		if (!IsSteamAvailable(playerIndex)) return true;

		_presentation.Write(PresentationKind.SteamCloudFileDeleted, playerIndex, 0, fileName, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, false);
		return true;
	}

	public void ApplySteamCloudUpload(int playerSlot, in SteamCloudUpload upload) => _steamCloud.ApplyUpload(playerSlot, in upload);

	private bool CanAddressSteam(int playerIndex, string identifier, string description)
	{
		if (playerIndex <= 0) return false;
		if (string.IsNullOrWhiteSpace(identifier))
		{
			_log.Write($"player {playerIndex} was given no identifier for {description}");
			return false;
		}

		return IsSteamAvailable(playerIndex);
	}
}
