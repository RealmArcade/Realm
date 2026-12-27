using System;
using Steamworks;

namespace Realm.Client.Services;

public partial class SteamService
{
	public bool StartVoiceCapture()
	{
		if (!_initialized) return false;

		try
		{
			SteamUser.StartVoiceRecording();
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] voice capture could not start: {exception.Message}");
			return false;
		}
	}

	public void StopVoiceCapture()
	{
		if (!_initialized) return;

		try
		{
			SteamUser.StopVoiceRecording();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] voice capture could not stop: {exception.Message}");
		}
	}

	public EVoiceResult ReadVoiceFrame(byte[] buffer, out int bytesWritten)
	{
		bytesWritten = 0;
		if (!_initialized) return EVoiceResult.k_EVoiceResultNotInitialized;

		try
		{
			EVoiceResult available = SteamUser.GetAvailableVoice(out uint availableBytes);
			if (available != EVoiceResult.k_EVoiceResultOK || availableBytes == 0) return available;
			if (availableBytes > buffer.Length)
			{
				bytesWritten = -(int)availableBytes;
				return EVoiceResult.k_EVoiceResultBufferTooSmall;
			}

			EVoiceResult read = SteamUser.GetVoice(true, buffer, (uint)buffer.Length, out uint written);
			if (read == EVoiceResult.k_EVoiceResultOK) bytesWritten = (int)written;
			return read;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] voice capture could not be read: {exception.Message}");
			return EVoiceResult.k_EVoiceResultNotInitialized;
		}
	}

	public EVoiceResult DecompressVoice(byte[] compressed, int compressedLength, byte[] output, out int bytesWritten, uint sampleRate)
	{
		bytesWritten = 0;
		if (!_initialized || compressedLength <= 0) return EVoiceResult.k_EVoiceResultNoData;

		try
		{
			EVoiceResult decompressed = SteamUser.DecompressVoice(compressed, (uint)compressedLength, output, (uint)output.Length, out uint written, sampleRate);
			if (decompressed == EVoiceResult.k_EVoiceResultOK) bytesWritten = (int)written;
			return decompressed;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] a voice frame could not be decoded: {exception.Message}");
			return EVoiceResult.k_EVoiceResultDataCorrupted;
		}
	}

	public uint GetVoiceOptimalSampleRate()
	{
		if (!_initialized) return 48000;

		try
		{
			uint sampleRate = SteamUser.GetVoiceOptimalSampleRate();
			return sampleRate == 0 ? 48000 : sampleRate;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the voice sample rate could not be read: {exception.Message}");
			return 48000;
		}
	}

	public void SetVoiceSpeaking(ulong steamId, bool speaking)
	{
		if (!_initialized || steamId == 0) return;

		try
		{
			SteamFriends.SetInGameVoiceSpeaking(new CSteamID(steamId), speaking);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the voice speaking state could not be set: {exception.Message}");
		}
	}

	public string GetVoiceName(ulong steamId)
	{
		if (!_initialized || steamId == 0) return string.Empty;

		try
		{
			if (steamId == SteamId)
			{
				string ownName = SteamFriends.GetPersonaName();
				return string.IsNullOrWhiteSpace(ownName) ? steamId.ToString(System.Globalization.CultureInfo.InvariantCulture) : ownName;
			}

			string name = SteamFriends.GetFriendPersonaName(new CSteamID(steamId));
			return string.IsNullOrWhiteSpace(name) ? steamId.ToString(System.Globalization.CultureInfo.InvariantCulture) : name;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the persona name of {steamId} could not be read: {exception.Message}");
			return steamId.ToString(System.Globalization.CultureInfo.InvariantCulture);
		}
	}

	public bool OpenInviteDialog()
	{
		if (!_initialized) return false;

		try
		{
			SteamFriends.ActivateGameOverlayInviteDialog(new CSteamID(SteamId));
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the invite dialog could not be opened: {exception.Message}");
			return false;
		}
	}
}
