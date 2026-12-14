using System;
using MemoryPack;
using Realm.Shared.Network;
using Realm.Shared.Steam;

namespace Realm.ListenServer;

public partial class ListenServerHost
{
	public const int MinimumMatchSecondsBeforeVote = 300;

	private readonly System.Collections.Generic.Dictionary<ulong, PlaytestVote> _playtestVotes = new();

	private string? _playtestMapTitle;

	private void HandlePlaytestVote(int peerId, ReadOnlySpan<byte> payload)
	{
		PlaytestVoteMessage message;
		try
		{
			message = MemoryPackSerializer.Deserialize<PlaytestVoteMessage>(payload);
		}
		catch (Exception exception) when (exception is System.IO.IOException or InvalidDataException or ArgumentException)
		{
			_log.Write($"peer {peerId} sent a playtest vote that could not be read: {exception.Message}");
			return;
		}

		if (message.Vote != (int)PlaytestVote.Playtested && message.Vote != (int)PlaytestVote.NotReady) return;

		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		if (!_seatedPeers.ContainsKey(peerId) || !_transport.TryGetPeerSteamId(peerId, out ulong steamId) || steamId == 0)
		{
			SendPlaytestAnswer(peerId, false, string.Empty, "Only a seat with a Steam account behind it can answer for a map.");
			return;
		}

		int playedSeconds = (int)(simulation.TickCount / MatchTiming.SimulationTickRateHz);
		if (playedSeconds < MinimumMatchSecondsBeforeVote)
		{
			int remaining = MinimumMatchSecondsBeforeVote - playedSeconds;
			SendPlaytestAnswer(peerId, false, string.Empty, $"Play a little longer before answering: {remaining} second(s) to go.");
			return;
		}

		string mapTitle = ResolvePlaytestMapTitle();
		string mapKey = PlaytestStore.BuildNameKey(mapTitle);
		var vote = (PlaytestVote)message.Vote;
		string code = PlaytestVoteCode.Create(steamId, mapKey, vote, DateTimeOffset.UtcNow);

		bool replaced = _playtestVotes.ContainsKey(steamId);
		_playtestVotes[steamId] = vote;

		_log.Write(replaced
			? $"seat {steamId} changed its playtest answer for '{mapKey}' to {vote}"
			: $"seat {steamId} answered {vote} for '{mapKey}', which is vote {_playtestVotes.Count} of this match");

		SendPlaytestAnswer(peerId, true, code, string.Empty);
		BroadcastPlaytestRecord(mapKey, mapTitle, vote, code);
	}

	private string ResolvePlaytestMapTitle()
	{
		if (_playtestMapTitle != null) return _playtestMapTitle;

		string fallback = _lobby?.MapName ?? _arguments.MapName;
		try
		{
			string title = Realm.Shared.Services.MapFileService.LoadMetadata(_arguments.MapPath).MapProperties?.MapName ?? string.Empty;
			_playtestMapTitle = string.IsNullOrWhiteSpace(title) ? fallback : title;
		}
		catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
		{
			_log.Write($"the map's title could not be read, so playtest votes name '{fallback}': {exception.Message}");
			_playtestMapTitle = fallback;
		}

		return _playtestMapTitle;
	}

	private void BroadcastPlaytestRecord(string mapKey, string mapTitle, PlaytestVote vote, string code)
	{
		var record = new PlaytestVoteRecordMessage
		{
			MapKey = mapKey,
			MapTitle = mapTitle,
			Vote = (int)vote,
			Code = code
		};

		byte[] bytes = MemoryPackSerializer.Serialize(record);
		foreach (int seatedPeerId in _seatedPeers.Keys)
		{
			_transport.Send(seatedPeerId, NetworkFrameKind.PlaytestVoteRecord, bytes, FrameDelivery.Reliable);
		}
	}

	private void SendPlaytestAnswer(int peerId, bool accepted, string code, string failure)
	{
		var answer = new PlaytestVoteAnswerMessage
		{
			Accepted = accepted,
			Code = code,
			Failure = failure
		};

		_transport.Send(peerId, NetworkFrameKind.PlaytestVoteAnswer, MemoryPackSerializer.Serialize(answer), FrameDelivery.Reliable);
	}
}
