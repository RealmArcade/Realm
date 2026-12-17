using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using MemoryPack;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class ServerLobby
{
	private string _joinCode = string.Empty;

	private readonly Dictionary<int, WaitingForJoinCode> _waitingJoins = new();

	private readonly HashSet<ulong> _joinCodeGrantedSteamIds = new();

	private readonly HashSet<ulong> _refusedSteamIds = new();

	private void ApplyJoinCode(string? joinCode)
	{
		_joinCode = LobbyLimits.Sanitize(joinCode, LobbyLimits.MaximumJoinCodeLength);
		if (_joinCode.Length > 0) _log.Write("this lobby gates its seats with a join code");
	}

	private bool WaitsForJoinCode(ulong steamId, bool proveAdmin)
	{
		if (_joinCode.Length == 0) return false;
		if (proveAdmin) return false;
		if (steamId == 0) return true;

		return !_joinCodeGrantedSteamIds.Contains(steamId);
	}

	private void WaitForJoinCode(int peerId, string name, ulong steamId)
	{
		_waitingJoins[peerId] = new WaitingForJoinCode(name, steamId);
		_log.Write($"peer {peerId} stands in this lobby without a seat: it gates its seats with a join code");
	}

	public void PresentJoinCode(int peerId, string presented)
	{
		if (_matchStarted) return;
		if (!_waitingJoins.TryGetValue(peerId, out WaitingForJoinCode waiting)) return;

		if (_joinCode.Length == 0)
		{
			SeatWaitingMember(peerId, waiting);
			return;
		}

		if (!MatchesJoinCode(presented))
		{
			_log.Write($"peer {peerId} presented a join code that does not match, so its seat stays refused");
			SendJoinCodeAnswer(peerId, accepted: false);
			return;
		}

		if (waiting.SteamId != 0) _joinCodeGrantedSteamIds.Add(waiting.SteamId);
		SeatWaitingMember(peerId, waiting);
	}

	private void SeatWaitingMember(int peerId, in WaitingForJoinCode waiting)
	{
		_waitingJoins.Remove(peerId);

		string rejection = SeatPeer(peerId, waiting.Name, waiting.SteamId, proveAdmin: false, out bool isAdmin);
		if (rejection.Length > 0)
		{
			_log.Write($"peer {peerId} presented the join code but could not be seated: {rejection}");
			SendJoinCodeAnswer(peerId, accepted: false);
			return;
		}

		_log.Write($"peer {peerId} presented the join code and was seated as '{(isAdmin ? "administrator" : "member")}'");
		SendJoinCodeAnswer(peerId, accepted: true);
		BroadcastState();
	}

	private void SetJoinCode(string? joinCode)
	{
		string sanitized = LobbyLimits.Sanitize(joinCode, LobbyLimits.MaximumJoinCodeLength);
		if (string.Equals(sanitized, _joinCode, StringComparison.Ordinal)) return;

		_joinCode = sanitized;

		if (_joinCode.Length == 0)
		{
			_log.Write("this lobby no longer gates its seats with a join code; the members waiting for one are being seated");
			foreach (var pair in new Dictionary<int, WaitingForJoinCode>(_waitingJoins)) SeatWaitingMember(pair.Key, pair.Value);
		}
		else
		{
			_log.Write("this lobby now gates its seats with a join code");
			_joinCodeGrantedSteamIds.Clear();
		}

		AddSystemChat(_joinCode.Length == 0
			? "This lobby no longer asks for a join code; its seats are open."
			: "This lobby now asks for a join code before it seats a player.");
		BroadcastState();
	}

	private bool MatchesJoinCode(string? presented)
	{
		byte[] expected = Encoding.UTF8.GetBytes(_joinCode);
		byte[] actual = Encoding.UTF8.GetBytes(LobbyLimits.Sanitize(presented, LobbyLimits.MaximumJoinCodeLength));
		return CryptographicOperations.FixedTimeEquals(expected, actual);
	}

	private void SendJoinCodeAnswer(int peerId, bool accepted)
	{
		var answer = new LobbyJoinCodeAnswerMessage { Accepted = accepted };
		_send(peerId, NetworkFrameKind.LobbyJoinCodeAnswer, MemoryPackSerializer.Serialize(answer), FrameDelivery.Reliable);
	}

	public bool IsWaitingForJoinCode(int peerId) => _waitingJoins.ContainsKey(peerId);

	private IEnumerable<int> WaitingJoinPeers => _waitingJoins.Keys;

	private readonly record struct WaitingForJoinCode(string Name, ulong SteamId);
}
