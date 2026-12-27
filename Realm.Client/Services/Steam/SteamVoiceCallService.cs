using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Godot;
using Steamworks;

namespace Realm.Client.Services;

public enum VoiceCallState
{
	Idle,
	Calling,
	InCall
}

public class VoiceCallParticipant
{
	public ulong SteamId { get; init; }

	public string Name { get; init; } = string.Empty;

	public bool IsLocal { get; init; }

	public bool IsSpeaking { get; internal set; }

	public long LastSeenUtcTicks { get; internal set; }

	public long LastHeardUtcTicks { get; internal set; }
}

public sealed class VoiceSignalMember
{
	public ulong Id { get; set; }

	public string Name { get; set; } = string.Empty;
}

public class VoiceCallInvite
{
	public string CallId { get; init; } = string.Empty;

	public ulong SenderId { get; init; }

	public string SenderName { get; init; } = string.Empty;

	public List<VoiceSignalMember> Members { get; init; } = new();

	public long ReceivedUtcTicks { get; init; }
}

public class SteamVoiceCallService
{
	private const int VoiceChannel = 0;

	private const byte EnvelopeSignal = 0;

	private const byte EnvelopeVoice = 1;

	private const double InviteTimeoutSeconds = 30.0;

	private const double IncomingInviteTimeoutSeconds = 90.0;

	private const double PeerTimeoutSeconds = 15.0;

	private const double PingIntervalSeconds = 2.0;

	private const double SpeakingWindowMilliseconds = 450.0;

	private const int MaximumVoiceFramesPerPump = 8;

	private const int InitialCaptureBufferBytes = 48 * 1024;

	private const int InitialDecompressBufferBytes = 96 * 1024;

	private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

	private SteamP2PMessages? _link;

	private readonly Dictionary<ulong, VoiceCallParticipant> _participants = new();

	private readonly Dictionary<ulong, OutgoingInvite> _outgoing = new();

	private readonly Dictionary<ulong, bool> _reportedSpeaking = new();

	private readonly Queue<float> _playbackQueue = new();

	private AudioStreamPlayer? _playbackPlayer;

	private AudioStreamGeneratorPlayback? _generatorPlayback;

	private byte[] _captureBuffer = new byte[InitialCaptureBufferBytes];

	private byte[] _decompressBuffer = new byte[InitialDecompressBufferBytes];

	private byte[] _incomingCompressedBuffer = new byte[16 * 1024];

	private VoiceCallState _state = VoiceCallState.Idle;

	private string _callId = string.Empty;

	private VoiceCallInvite? _pendingIncoming;

	private bool _muted;

	private bool _capturing;

	private bool _localSpeaking;

	private uint _sampleRate = 48000;

	private float _mixRate = 48000;

	private long _lastPingUtcTicks;

	private long _lastSentVoiceUtcTicks;

	public event Action? Changed;

	public VoiceCallState State => _state;

	public bool IsInCall => _state != VoiceCallState.Idle;

	public bool IsMuted => _muted;

	public bool IsAvailable => GameContext.Steam.IsAvailable;

	public bool IsCapturing => _capturing;

	public string CallId => _callId;

	public VoiceCallInvite? PendingIncomingCall => _pendingIncoming;

	public string OutgoingTargetName
	{
		get
		{
			foreach (OutgoingInvite invite in _outgoing.Values) return invite.Name;
			return string.Empty;
		}
	}

	public IReadOnlyList<SteamFriend> GetFriends() => GameContext.Steam.GetFriends();

	public List<VoiceCallParticipant> GetParticipants()
	{
		var participants = new List<VoiceCallParticipant>(_participants.Count);
		participants.AddRange(_participants.Values);
		participants.Sort(static (first, second) =>
		{
			if (first.IsLocal != second.IsLocal) return first.IsLocal ? -1 : 1;
			return string.Compare(first.Name, second.Name, StringComparison.OrdinalIgnoreCase);
		});
		return participants;
	}

	public void InitializeAudio(Node host)
	{
		if (host == null) return;
		if (_playbackPlayer != null && GodotObject.IsInstanceValid(_playbackPlayer)) return;

		try
		{
			AudioService.EnsureAudioBuses();
			_playbackPlayer = new AudioStreamPlayer
			{
				Name = "VoiceCallAudioPlayer",
				Bus = AudioService.VoiceBusName
			};
			host.AddChild(_playbackPlayer);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[VoiceCall] the playback player could not be created: {exception.Message}");
		}
	}

	public void StartCall(ulong friendId)
	{
		if (!IsAvailable || friendId == 0) return;

		ulong ownId = GameContext.Steam.SteamId;
		if (ownId == 0 || friendId == ownId) return;

		EnsureLink();

		if (_state == VoiceCallState.Idle)
		{
			_callId = Guid.NewGuid().ToString("N");
			_participants.Clear();
			_sampleRate = GameContext.Steam.GetVoiceOptimalSampleRate();
			_participants[ownId] = new VoiceCallParticipant
			{
				SteamId = ownId,
				Name = GameContext.Steam.UserName,
				IsLocal = true,
				LastSeenUtcTicks = DateTime.UtcNow.Ticks
			};
			_state = VoiceCallState.Calling;
		}

		if (_participants.ContainsKey(friendId) || _outgoing.ContainsKey(friendId)) return;

		string name = GameContext.Steam.GetVoiceName(friendId);
		_outgoing[friendId] = new OutgoingInvite(name, DateTime.UtcNow.Ticks);

		SendSignal(friendId, new VoiceSignal
		{
			Type = "Invite",
			CallId = _callId,
			SenderId = ownId,
			SenderName = GameContext.Steam.UserName,
			Members = CaptureMembers()
		});

		RaiseChanged();
	}

	public void AcceptIncomingCall()
	{
		VoiceCallInvite? invite = _pendingIncoming;
		if (invite == null || !IsAvailable) return;

		_pendingIncoming = null;
		if (_state != VoiceCallState.Idle)
		{
			SendSignal(invite.SenderId, new VoiceSignal { Type = "Decline", CallId = invite.CallId, SenderId = GameContext.Steam.SteamId });
			RaiseChanged();
			return;
		}

		EnsureLink();
		ulong ownId = GameContext.Steam.SteamId;
		if (ownId == 0) return;

		_callId = invite.CallId;
		_sampleRate = GameContext.Steam.GetVoiceOptimalSampleRate();
		_participants.Clear();
		_participants[ownId] = new VoiceCallParticipant
		{
			SteamId = ownId,
			Name = GameContext.Steam.UserName,
			IsLocal = true,
			LastSeenUtcTicks = DateTime.UtcNow.Ticks
		};

		foreach (VoiceSignalMember member in invite.Members)
		{
			AddParticipant(member.Id, string.IsNullOrWhiteSpace(member.Name) ? GameContext.Steam.GetVoiceName(member.Id) : member.Name);
		}

		AddParticipant(invite.SenderId, string.IsNullOrWhiteSpace(invite.SenderName) ? GameContext.Steam.GetVoiceName(invite.SenderId) : invite.SenderName);
		_state = VoiceCallState.InCall;

		SendSignal(invite.SenderId, new VoiceSignal
		{
			Type = "Accept",
			CallId = _callId,
			SenderId = ownId,
			SenderName = GameContext.Steam.UserName,
			Members = CaptureMembers()
		});

		StartCallAudio();
		RaiseChanged();
	}

	public void DeclineIncomingCall()
	{
		VoiceCallInvite? invite = _pendingIncoming;
		if (invite == null) return;

		_pendingIncoming = null;
		SendSignal(invite.SenderId, new VoiceSignal
		{
			Type = "Decline",
			CallId = invite.CallId,
			SenderId = GameContext.Steam.SteamId,
			SenderName = GameContext.Steam.UserName
		});
		RaiseChanged();
	}

	public void EndCall()
	{
		if (_state == VoiceCallState.Idle) return;

		ulong ownId = GameContext.Steam.SteamId;
		var signal = new VoiceSignal
		{
			Type = "End",
			CallId = _callId,
			SenderId = ownId,
			SenderName = GameContext.Steam.UserName
		};

		foreach (VoiceCallParticipant participant in _participants.Values)
		{
			if (participant.IsLocal) continue;
			SendSignal(participant.SteamId, signal);
		}

		foreach (ulong pendingTarget in _outgoing.Keys)
		{
			SendSignal(pendingTarget, signal);
		}

		EndLocally();
	}

	public void SetMuted(bool muted)
	{
		if (_muted == muted) return;
		_muted = muted;

		if (_state == VoiceCallState.Idle)
		{
			RaiseChanged();
			return;
		}

		if (muted)
		{
			GameContext.Steam.StopVoiceCapture();
			_capturing = false;
			_localSpeaking = false;
		}
		else
		{
			_capturing = GameContext.Steam.StartVoiceCapture();
		}

		RaiseChanged();
	}

	public void Pump()
	{
		if (!IsAvailable)
		{
			if (_state != VoiceCallState.Idle || _pendingIncoming != null)
			{
				_pendingIncoming = null;
				EndLocally();
			}

			return;
		}

		EnsureLink();
		_link?.Poll(OnP2PMessage);

		long now = DateTime.UtcNow.Ticks;
		double nowSeconds = now / (double)TimeSpan.TicksPerSecond;

		if (_pendingIncoming != null && (now - _pendingIncoming.ReceivedUtcTicks) / (double)TimeSpan.TicksPerSecond > IncomingInviteTimeoutSeconds)
		{
			DeclineIncomingCall();
		}

		if (_state == VoiceCallState.Idle) return;

		PruneOutgoing(now);
		if (_state == VoiceCallState.Idle) return;

		if (nowSeconds - _lastPingUtcTicks / (double)TimeSpan.TicksPerSecond >= PingIntervalSeconds)
		{
			_lastPingUtcTicks = now;
			var ping = new VoiceSignal { Type = "Ping", CallId = _callId, SenderId = GameContext.Steam.SteamId, SenderName = GameContext.Steam.UserName };
			foreach (VoiceCallParticipant participant in _participants.Values)
			{
				if (participant.IsLocal) continue;
				SendSignal(participant.SteamId, ping);
			}
		}

		PruneStaleParticipants(now);
		if (_state == VoiceCallState.Idle) return;

		PumpCapture();
		UpdateSpeakingStates(now);
		DrainPlayback();
	}

	public void Shutdown()
	{
		EndLocally();
		_pendingIncoming = null;

		_link?.Dispose();
		_link = null;

		if (_playbackPlayer != null && GodotObject.IsInstanceValid(_playbackPlayer))
		{
			_playbackPlayer.QueueFree();
		}

		_playbackPlayer = null;
		_generatorPlayback = null;
	}

	private void EnsureLink()
	{
		if (_link != null) return;
		if (!GameContext.Steam.IsAvailable) return;

		try
		{
			_link = new SteamP2PMessages(VoiceChannel, acceptSessions: true);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[VoiceCall] the Steam voice channel could not be opened: {exception.Message}");
		}
	}

	private void StartCallAudio()
	{
		_mixRate = _sampleRate == 0 ? 48000 : _sampleRate;

		try
		{
			if (_playbackPlayer == null || !GodotObject.IsInstanceValid(_playbackPlayer)) return;

			var generator = new AudioStreamGenerator
			{
				MixRate = _mixRate,
				BufferLength = 0.25f
			};
			_playbackPlayer.Stream = generator;
			_playbackPlayer.Play();
			_generatorPlayback = _playbackPlayer.GetStreamPlayback() as AudioStreamGeneratorPlayback;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[VoiceCall] the voice playback stream could not start: {exception.Message}");
			_generatorPlayback = null;
		}

		_playbackQueue.Clear();
		_localSpeaking = false;
		_lastSentVoiceUtcTicks = 0;
		_lastPingUtcTicks = DateTime.UtcNow.Ticks;

		_capturing = !_muted && GameContext.Steam.StartVoiceCapture();
	}

	private void EndLocally()
	{
		ClearSpeakingIndicator(GameContext.Steam.SteamId);

		foreach (VoiceCallParticipant participant in _participants.Values)
		{
			ClearSpeakingIndicator(participant.SteamId);
		}

		if (_capturing)
		{
			GameContext.Steam.StopVoiceCapture();
			_capturing = false;
		}

		_localSpeaking = false;
		_participants.Clear();
		_outgoing.Clear();
		_callId = string.Empty;
		_state = VoiceCallState.Idle;
		_playbackQueue.Clear();

		try
		{
			_playbackPlayer?.Stop();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[VoiceCall] the voice playback stream could not stop: {exception.Message}");
		}

		_generatorPlayback = null;
		RaiseChanged();
	}

	private void PruneOutgoing(long now)
	{
		List<ulong>? expired = null;
		foreach (KeyValuePair<ulong, OutgoingInvite> entry in _outgoing)
		{
			if ((now - entry.Value.SentUtcTicks) / (double)TimeSpan.TicksPerSecond <= InviteTimeoutSeconds) continue;
			expired ??= new List<ulong>();
			expired.Add(entry.Key);
		}

		if (expired == null) return;

		foreach (ulong steamId in expired) _outgoing.Remove(steamId);

		if (_state == VoiceCallState.Calling && _outgoing.Count == 0)
		{
			EndLocally();
			return;
		}

		RaiseChanged();
	}

	private void PruneStaleParticipants(long now)
	{
		List<ulong>? stale = null;
		foreach (VoiceCallParticipant participant in _participants.Values)
		{
			if (participant.IsLocal) continue;
			if ((now - participant.LastSeenUtcTicks) / (double)TimeSpan.TicksPerSecond <= PeerTimeoutSeconds) continue;
			stale ??= new List<ulong>();
			stale.Add(participant.SteamId);
		}

		if (stale == null) return;

		foreach (ulong steamId in stale)
		{
			_participants.Remove(steamId);
		}

		if (_participants.Count <= 1 && _outgoing.Count == 0)
		{
			EndLocally();
			return;
		}

		RaiseChanged();
	}

	private void PumpCapture()
	{
		if (!_capturing) return;

		for (int index = 0; index < MaximumVoiceFramesPerPump; index++)
		{
			EVoiceResult result = GameContext.Steam.ReadVoiceFrame(_captureBuffer, out int written);
			if (result == EVoiceResult.k_EVoiceResultBufferTooSmall && written < 0)
			{
				_captureBuffer = new byte[-written];
				continue;
			}

			if (result != EVoiceResult.k_EVoiceResultOK || written <= 0) break;

			_lastSentVoiceUtcTicks = DateTime.UtcNow.Ticks;
			SendVoiceFrame(written);
		}
	}

	private void SendVoiceFrame(int compressedBytes)
	{
		var envelope = new byte[1 + compressedBytes];
		envelope[0] = EnvelopeVoice;
		Buffer.BlockCopy(_captureBuffer, 0, envelope, 1, compressedBytes);

		foreach (VoiceCallParticipant participant in _participants.Values)
		{
			if (participant.IsLocal) continue;
			_link?.Send(participant.SteamId, envelope, 0, envelope.Length, reliable: false);
		}
	}

	private void UpdateSpeakingStates(long now)
	{
		_localSpeaking = _capturing && _lastSentVoiceUtcTicks != 0 && (now - _lastSentVoiceUtcTicks) / (double)TimeSpan.TicksPerMillisecond < SpeakingWindowMilliseconds;
		UpdateSpeakingIndicator(GameContext.Steam.SteamId, _localSpeaking);

		var participants = GetParticipants();
		foreach (VoiceCallParticipant participant in participants)
		{
			if (participant.IsLocal) continue;
			bool speaking = participant.LastHeardUtcTicks != 0 && (now - participant.LastHeardUtcTicks) / (double)TimeSpan.TicksPerMillisecond < SpeakingWindowMilliseconds;
			participant.IsSpeaking = speaking;
			UpdateSpeakingIndicator(participant.SteamId, speaking);
		}
	}

	private void UpdateSpeakingIndicator(ulong steamId, bool speaking)
	{
		if (steamId == 0) return;
		if (_reportedSpeaking.TryGetValue(steamId, out bool previous) && previous == speaking) return;

		_reportedSpeaking[steamId] = speaking;
		GameContext.Steam.SetVoiceSpeaking(steamId, speaking);
	}

	private void ClearSpeakingIndicator(ulong steamId)
	{
		if (steamId == 0) return;
		if (_reportedSpeaking.TryGetValue(steamId, out bool previous) && !previous)
		{
			_reportedSpeaking.Remove(steamId);
			return;
		}

		_reportedSpeaking[steamId] = false;
		GameContext.Steam.SetVoiceSpeaking(steamId, false);
	}

	private void DrainPlayback()
	{
		if (_generatorPlayback == null || _playbackQueue.Count == 0) return;

		try
		{
			int framesAvailable = _generatorPlayback.GetFramesAvailable();
			while (framesAvailable > 0 && _playbackQueue.Count > 0)
			{
				float sample = _playbackQueue.Dequeue();
				if (!_generatorPlayback.PushFrame(new Vector2(sample, sample))) break;
				framesAvailable--;
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[VoiceCall] voice playback failed: {exception.Message}");
			_generatorPlayback = null;
		}
	}

	private void OnP2PMessage(ulong senderId, byte[] payload)
	{
		if (senderId == 0 || payload == null || payload.Length == 0) return;

		long now = DateTime.UtcNow.Ticks;

		if (payload[0] == EnvelopeVoice)
		{
			if (_state == VoiceCallState.Idle) return;
			if (!_participants.TryGetValue(senderId, out VoiceCallParticipant? participant) || participant.IsLocal) return;

			participant.LastSeenUtcTicks = now;
			DecodeVoiceFrame(participant, payload, 1, payload.Length - 1, now);
			return;
		}

		if (payload[0] != EnvelopeSignal) return;

		VoiceSignal? signal;
		try
		{
			string json = Encoding.UTF8.GetString(payload, 1, payload.Length - 1);
			signal = JsonSerializer.Deserialize<VoiceSignal>(json, JsonOptions);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[VoiceCall] a call signal from {senderId} could not be read: {exception.Message}");
			return;
		}

		if (signal == null) return;
		HandleSignal(senderId, signal, now);
	}

	private void DecodeVoiceFrame(VoiceCallParticipant participant, byte[] payload, int offset, int length, long now)
	{
		if (length <= 0) return;

		if (_incomingCompressedBuffer.Length < length) _incomingCompressedBuffer = new byte[length];
		Buffer.BlockCopy(payload, offset, _incomingCompressedBuffer, 0, length);

		uint sampleRate = _sampleRate == 0 ? 48000 : _sampleRate;
		EVoiceResult result = GameContext.Steam.DecompressVoice(_incomingCompressedBuffer, length, _decompressBuffer, out int written, sampleRate);
		if (result == EVoiceResult.k_EVoiceResultBufferTooSmall)
		{
			_decompressBuffer = new byte[_decompressBuffer.Length * 2];
			result = GameContext.Steam.DecompressVoice(_incomingCompressedBuffer, length, _decompressBuffer, out written, sampleRate);
		}

		if (result != EVoiceResult.k_EVoiceResultOK || written < 2) return;

		participant.LastHeardUtcTicks = now;

		int maximumQueuedSamples = (int)(_mixRate * 0.5f);
		int sampleCount = written / 2;
		for (int index = 0; index < sampleCount; index++)
		{
			if (_playbackQueue.Count >= maximumQueuedSamples) break;
			int byteIndex = index * 2;
			short sample = (short)(_decompressBuffer[byteIndex] | (_decompressBuffer[byteIndex + 1] << 8));
			_playbackQueue.Enqueue(sample / 32768f);
		}
	}

	private void HandleSignal(ulong senderId, VoiceSignal signal, long now)
	{
		if (senderId == 0 || string.IsNullOrWhiteSpace(signal.Type)) return;

		string senderName = string.IsNullOrWhiteSpace(signal.SenderName) ? GameContext.Steam.GetVoiceName(senderId) : signal.SenderName;

		switch (signal.Type)
		{
			case "Invite":
			{
				if (string.IsNullOrWhiteSpace(signal.CallId)) return;
				if (_state != VoiceCallState.Idle || _pendingIncoming != null)
				{
					SendSignal(senderId, new VoiceSignal
					{
						Type = "Decline",
						CallId = signal.CallId,
						SenderId = GameContext.Steam.SteamId,
						SenderName = GameContext.Steam.UserName
					});
					return;
				}

				var members = new List<VoiceSignalMember>(signal.Members ?? new List<VoiceSignalMember>());
				if (!members.Exists(member => member.Id == senderId))
				{
					members.Add(new VoiceSignalMember { Id = senderId, Name = senderName });
				}

				_pendingIncoming = new VoiceCallInvite
				{
					CallId = signal.CallId,
					SenderId = senderId,
					SenderName = senderName,
					Members = members,
					ReceivedUtcTicks = now
				};
				RaiseChanged();
				break;
			}

			case "Accept":
			{
				if (_state == VoiceCallState.Idle || !string.Equals(signal.CallId, _callId, StringComparison.Ordinal)) return;
				_outgoing.Remove(senderId);
				AddParticipant(senderId, senderName);

				if (_state != VoiceCallState.InCall)
				{
					_state = VoiceCallState.InCall;
					StartCallAudio();
				}

				var members = new List<VoiceSignalMember> { new() { Id = senderId, Name = senderName } };
				members.AddRange(CaptureMembers());
				var joined = new VoiceSignal
				{
					Type = "MemberJoined",
					CallId = _callId,
					SenderId = GameContext.Steam.SteamId,
					SenderName = GameContext.Steam.UserName,
					Members = members
				};

				foreach (VoiceCallParticipant participant in GetParticipants())
				{
					if (participant.IsLocal) continue;
					SendSignal(participant.SteamId, joined);
				}

				RaiseChanged();
				break;
			}

			case "Decline":
			{
				if (string.Equals(signal.CallId, _callId, StringComparison.Ordinal))
				{
					_outgoing.Remove(senderId);
					if (_state == VoiceCallState.Calling && _outgoing.Count == 0)
					{
						EndLocally();
						return;
					}
				}

				RaiseChanged();
				break;
			}

			case "MemberJoined":
			{
				if (_state == VoiceCallState.Idle || !string.Equals(signal.CallId, _callId, StringComparison.Ordinal)) return;
				if (signal.Members == null) return;

				bool added = false;
				foreach (VoiceSignalMember member in signal.Members)
				{
					if (member.Id == 0) continue;
					if (_participants.ContainsKey(member.Id))
					{
						TouchParticipant(member.Id, now);
						continue;
					}

					string name = string.IsNullOrWhiteSpace(member.Name) ? GameContext.Steam.GetVoiceName(member.Id) : member.Name;
					AddParticipant(member.Id, name);
					added = true;
				}

				TouchParticipant(senderId, now);
				if (added) RaiseChanged();
				break;
			}

			case "End":
			{
				if (string.Equals(signal.CallId, _callId, StringComparison.Ordinal))
				{
					_outgoing.Remove(senderId);
					_participants.Remove(senderId);

					if (_participants.Count <= 1 && _outgoing.Count == 0)
					{
						EndLocally();
						return;
					}

					RaiseChanged();
				}

				if (_pendingIncoming != null && _pendingIncoming.SenderId == senderId && string.Equals(_pendingIncoming.CallId, signal.CallId, StringComparison.Ordinal))
				{
					_pendingIncoming = null;
					RaiseChanged();
				}

				break;
			}

			case "Ping":
			{
				if (!string.Equals(signal.CallId, _callId, StringComparison.Ordinal)) return;
				TouchParticipant(senderId, now);
				break;
			}
		}
	}

	private void AddParticipant(ulong steamId, string name)
	{
		if (steamId == 0) return;
		ulong ownId = GameContext.Steam.SteamId;
		if (steamId == ownId && _participants.ContainsKey(ownId)) return;

		_participants[steamId] = new VoiceCallParticipant
		{
			SteamId = steamId,
			Name = string.IsNullOrWhiteSpace(name) ? GameContext.Steam.GetVoiceName(steamId) : name,
			IsLocal = steamId == ownId,
			LastSeenUtcTicks = DateTime.UtcNow.Ticks
		};
	}

	private void TouchParticipant(ulong steamId, long now)
	{
		if (_participants.TryGetValue(steamId, out VoiceCallParticipant? participant))
		{
			participant.LastSeenUtcTicks = now;
		}
	}

	private List<VoiceSignalMember> CaptureMembers()
	{
		var members = new List<VoiceSignalMember>(_participants.Count + _outgoing.Count);
		foreach (VoiceCallParticipant participant in _participants.Values)
		{
			members.Add(new VoiceSignalMember { Id = participant.SteamId, Name = participant.Name });
		}

		foreach (KeyValuePair<ulong, OutgoingInvite> entry in _outgoing)
		{
			members.Add(new VoiceSignalMember { Id = entry.Key, Name = entry.Value.Name });
		}

		return members;
	}

	private void SendSignal(ulong steamId, VoiceSignal signal)
	{
		if (_link == null || steamId == 0) return;

		byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(signal));
		var envelope = new byte[1 + json.Length];
		envelope[0] = EnvelopeSignal;
		Buffer.BlockCopy(json, 0, envelope, 1, json.Length);
		_link.Send(steamId, envelope, 0, envelope.Length, reliable: true);
	}

	private void RaiseChanged()
	{
		try
		{
			Changed?.Invoke();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[VoiceCall] a call state listener failed: {exception.Message}");
		}
	}

	private readonly record struct OutgoingInvite(string Name, long SentUtcTicks);

	private sealed class VoiceSignal
	{
		public string Type { get; set; } = string.Empty;

		public string CallId { get; set; } = string.Empty;

		public ulong SenderId { get; set; }

		public string SenderName { get; set; } = string.Empty;

		public List<VoiceSignalMember>? Members { get; set; }
	}
}
