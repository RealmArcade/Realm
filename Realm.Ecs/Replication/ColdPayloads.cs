using System;
using System.Collections.Generic;
using MemoryPack;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;

namespace Realm.Ecs.Replication;

/// <summary>
///     What a cold payload carries. The kind selects the codec that reads the bytes, so a peer that meets a kind it does
///     not know can leave the payload alone instead of decoding it as something else.
/// </summary>
public enum ColdPayloadKind : byte
{
	/// <summary>Bytes addressed by their own content id rather than by a component, which is how large shared data travels.</summary>
	ContentIdPayload = 0,

	/// <summary>The leaderboard boards a score screen shows.</summary>
	LeaderboardBoards = 1,

	/// <summary>The summary table a map fills with column headers and rows of its own.</summary>
	SummaryTable = 2
}

/// <summary>
///     Which component a cold payload belongs to on the receiving side. Several payloads can hang off one entity, so the
///     role tells the apply step which of them the bytes replace.
/// </summary>
public enum ColdPayloadRole : byte
{
	/// <summary>No client component consumes the payload; it is addressed by content id alone.</summary>
	None = 0,

	/// <summary>The zones an ability or aura covers, held per entity.</summary>
	ZoneList = 1,

	/// <summary>The queue a building builds from, held per entity.</summary>
	ProductionQueue = 2,

	/// <summary>The abilities a unit owns, held per entity.</summary>
	AbilityList = 3
}

/// <summary>
///     One change to a cold payload: the scope and key it belongs to, the kind of content it carries, and either the new
///     bytes or a destroy marker. Cold payloads are the replicated data that does not change every tick - content blobs,
///     leaderboards and summary tables - so they travel only when they change rather than inside the snapshot stream.
/// </summary>
[MemoryPackable]
public partial struct ColdPayloadDelta
{
	/// <summary>Which replicated scope the payload belongs to, so two objects of the same kind keep separate entries.</summary>
	public byte Scope;

	/// <summary>The identity of the payload inside its scope; the scope and the key together name one payload.</summary>
	public int Key;

	/// <summary>The <see cref="ColdPayloadKind" /> of the bytes, carried as a byte so a kind a reader does not know survives.</summary>
	public byte Kind;

	/// <summary>The <see cref="ColdPayloadRole" /> the payload fills, which names the client component its bytes replace.</summary>
	public byte Role;

	/// <summary>The content family the bytes are registered under, which decides what a content id stands for.</summary>
	public byte ContentKind;

	/// <summary>The id the bytes are known by, so a payload that has not changed costs an id rather than its contents.</summary>
	public int ContentId;

	/// <summary>Non-zero when the payload was removed, so the receiver drops what it holds for this scope and key.</summary>
	public byte Destroyed;

	/// <summary>The payload itself, or null for a delta that only states that the payload is gone.</summary>
	public byte[] Bytes;
}

/// <summary>
///     The wire form of every leaderboard board. The live boards are lists that change in place, so they are copied into
///     this shape and serialized whole rather than described as a delta.
/// </summary>
[MemoryPackable]
public partial class LeaderboardBoardsSnapshot
{
	/// <summary>One entry per board, in the order the map created them.</summary>
	public LeaderboardBoardSnapshot[] Boards = Array.Empty<LeaderboardBoardSnapshot>();
}

/// <summary>One leaderboard board on the wire: its identity, its title and the groups and rows it shows.</summary>
[MemoryPackable]
public partial class LeaderboardBoardSnapshot
{
	/// <summary>The board id the map states, which the receiver reads the board back by.</summary>
	public string Id = string.Empty;

	/// <summary>The heading the score screen prints above the board.</summary>
	public string Title = string.Empty;

	/// <summary>Whether the board is shown to players; a hidden board still replicates so it can be revealed later.</summary>
	public bool Visible;

	/// <summary>The groups the rows below are filed under.</summary>
	public LeaderboardBoardGroupSnapshot[] Groups = Array.Empty<LeaderboardBoardGroupSnapshot>();

	/// <summary>Every row of the board, each naming the group it belongs to.</summary>
	public LeaderboardBoardRowSnapshot[] Rows = Array.Empty<LeaderboardBoardRowSnapshot>();
}

/// <summary>One heading a board files rows under, owned by one player slot.</summary>
[MemoryPackable]
public partial class LeaderboardBoardGroupSnapshot
{
	/// <summary>The player slot the group stands for.</summary>
	public int PlayerIndex;

	/// <summary>The text printed above the group's rows, such as the player's name.</summary>
	public string Title = string.Empty;
}

/// <summary>One line of a board: the group it belongs to, its label and the value shown beside it.</summary>
[MemoryPackable]
public partial class LeaderboardBoardRowSnapshot
{
	/// <summary>The player slot of the group this row is filed under.</summary>
	public int GroupPlayerIndex;

	/// <summary>The title of that group, repeated so a row reads correctly on its own once it is reordered.</summary>
	public string GroupTitle = string.Empty;

	/// <summary>What the row is about, such as a stat name.</summary>
	public string Label = string.Empty;

	/// <summary>The value printed beside the label.</summary>
	public string Value = string.Empty;
}

/// <summary>
///     The wire form of a map's summary table. The live table keeps its rows in a dictionary, which a serializer would
///     write in an order of its own, so the keys and values are laid out as parallel arrays instead.
/// </summary>
[MemoryPackable]
public partial class SummaryTableSnapshot
{
	/// <summary>Whether the table is shown; a hidden table still replicates so it can be revealed later.</summary>
	public bool Visible;

	/// <summary>The string the table's title is read from, or zero when the table has no title.</summary>
	public int TitleStringId;

	/// <summary>The column headers, in the order the table prints them.</summary>
	public string[] Headers = Array.Empty<string>();

	/// <summary>The key of each row, in the order the values below are written.</summary>
	public string[] RowKeys = Array.Empty<string>();

	/// <summary>The cells of each row, index for index with the headers.</summary>
	public string[][] RowValues = Array.Empty<string[]>();
}

/// <summary>
///     Turns the leaderboards and the summary table into bytes and back. Each of them is replicated whole, because a
///     board or a table is small next to the state it sits in and a delta would cost more bookkeeping than it saves.
/// </summary>
public static class ColdPayloadCodecs
{
	/// <summary>Computes the content id of a payload from its bytes, so two peers name the same bytes the same way.</summary>
	/// <param name="bytes">The payload to name.</param>
	/// <returns>A non-zero content id: the 32-bit FNV-1a hash of the bytes, or one when that hash is zero.</returns>
	public static int ComputeContentId(ReadOnlySpan<byte> bytes)
	{
		uint hash = 2166136261u;
		for (int index = 0; index < bytes.Length; index++)
		{
			hash ^= bytes[index];
			hash *= 16777619u;
		}

		int contentId = unchecked((int)hash);
		return contentId == 0 ? 1 : contentId;
	}

	/// <summary>Writes every leaderboard board as bytes, so a peer can rebuild the boards it is sent.</summary>
	/// <param name="boards">The boards to write, or null for a world that holds none.</param>
	/// <returns>The serialized boards, which read as an empty board list when <paramref name="boards" /> is null.</returns>
	public static byte[] SerializeLeaderboards(LeaderboardBoards? boards)
	{
		var snapshot = new LeaderboardBoardsSnapshot();
		if (boards != null)
		{
			snapshot.Boards = new LeaderboardBoardSnapshot[boards.Boards.Count];
			for (int boardIndex = 0; boardIndex < boards.Boards.Count; boardIndex++)
			{
				LeaderboardBoard board = boards.Boards[boardIndex];
				var boardSnapshot = new LeaderboardBoardSnapshot
				{
					Id = board.Id,
					Title = board.Title,
					Visible = board.Visible,
					Groups = new LeaderboardBoardGroupSnapshot[board.Groups.Count],
					Rows = new LeaderboardBoardRowSnapshot[board.Rows.Count]
				};

				for (int groupIndex = 0; groupIndex < board.Groups.Count; groupIndex++)
				{
					LeaderboardBoardGroup group = board.Groups[groupIndex];
					boardSnapshot.Groups[groupIndex] = new LeaderboardBoardGroupSnapshot
					{
						PlayerIndex = group.PlayerIndex,
						Title = group.Title
					};
				}

				for (int rowIndex = 0; rowIndex < board.Rows.Count; rowIndex++)
				{
					LeaderboardBoardRow row = board.Rows[rowIndex];
					boardSnapshot.Rows[rowIndex] = new LeaderboardBoardRowSnapshot
					{
						GroupPlayerIndex = row.GroupPlayerIndex,
						GroupTitle = row.GroupTitle,
						Label = row.Label,
						Value = row.Value
					};
				}

				snapshot.Boards[boardIndex] = boardSnapshot;
			}
		}

		return MemoryPackSerializer.Serialize(snapshot);
	}

	/// <summary>Rebuilds the leaderboards from bytes and stores them on the world entity.</summary>
	/// <param name="world">The world to write into.</param>
	/// <param name="worldEntity">The entity that carries the world's shared state.</param>
	/// <param name="bytes">The serialized boards.</param>
	public static void ApplyLeaderboards(EcsWorld world, Entity worldEntity, ReadOnlySpan<byte> bytes)
	{
		if (world == null || worldEntity == Entity.Null || !world.IsAlive(worldEntity)) return;

		var snapshot = MemoryPackSerializer.Deserialize<LeaderboardBoardsSnapshot>(bytes.ToArray())!;
		var boards = new LeaderboardBoards();
		for (int boardIndex = 0; boardIndex < snapshot.Boards.Length; boardIndex++)
		{
			LeaderboardBoardSnapshot boardSnapshot = snapshot.Boards[boardIndex];
			boards.SetBoard(boardSnapshot.Id, boardSnapshot.Title, boardSnapshot.Visible);
			for (int groupIndex = 0; groupIndex < boardSnapshot.Groups.Length; groupIndex++)
			{
				LeaderboardBoardGroupSnapshot group = boardSnapshot.Groups[groupIndex];
				boards.SetGroup(boardSnapshot.Id, group.PlayerIndex, group.Title);
			}

			for (int rowIndex = 0; rowIndex < boardSnapshot.Rows.Length; rowIndex++)
			{
				LeaderboardBoardRowSnapshot row = boardSnapshot.Rows[rowIndex];
				boards.AddRow(boardSnapshot.Id, row.GroupPlayerIndex, row.GroupTitle, row.Label, row.Value);
			}
		}

		var state = new LeaderboardState(boards);
		world.SetOrAdd(worldEntity, in state);
	}

	/// <summary>Writes a summary table as bytes, keying its rows by their dictionary keys so the order is stated.</summary>
	/// <param name="state">The table to write.</param>
	/// <returns>The serialized table.</returns>
	public static byte[] SerializeSummaryTable(in SummaryTableState state)
	{
		string[] headers = state.Headers ?? Array.Empty<string>();
		Dictionary<string, string[]> rows = state.Rows;
		int rowCount = rows?.Count ?? 0;
		var snapshot = new SummaryTableSnapshot
		{
			Visible = state.Visible,
			TitleStringId = state.TitleStringId,
			Headers = headers,
			RowKeys = new string[rowCount],
			RowValues = new string[rowCount][]
		};

		if (rows != null)
		{
			int rowIndex = 0;
			foreach (var pair in rows)
			{
				snapshot.RowKeys[rowIndex] = pair.Key;
				snapshot.RowValues[rowIndex] = pair.Value ?? Array.Empty<string>();
				rowIndex++;
			}
		}

		return MemoryPackSerializer.Serialize(snapshot);
	}

	/// <summary>
	///     Rebuilds a summary table from bytes and stores it on the world entity, updating the table already there rather
	///     than replacing it so a reader holding a reference keeps a valid one.
	/// </summary>
	/// <param name="world">The world to write into.</param>
	/// <param name="worldEntity">The entity that carries the world's shared state.</param>
	/// <param name="bytes">The serialized table.</param>
	public static void ApplySummaryTable(EcsWorld world, Entity worldEntity, ReadOnlySpan<byte> bytes)
	{
		if (world == null || worldEntity == Entity.Null || !world.IsAlive(worldEntity)) return;

		var snapshot = MemoryPackSerializer.Deserialize<SummaryTableSnapshot>(bytes.ToArray())!;
		var rows = new Dictionary<string, string[]>(snapshot.RowKeys.Length, StringComparer.Ordinal);
		for (int index = 0; index < snapshot.RowKeys.Length; index++)
		{
			rows[snapshot.RowKeys[index]] = snapshot.RowValues[index] ?? Array.Empty<string>();
		}

		if (world.Has<SummaryTableState>(worldEntity))
		{
			ref var state = ref world.Get<SummaryTableState>(worldEntity);
			state.Visible = snapshot.Visible;
			state.TitleStringId = snapshot.TitleStringId;
			state.Headers = snapshot.Headers;
			state.Rows = rows;
			return;
		}

		world.Add(worldEntity, new SummaryTableState(snapshot.Visible, string.Empty, snapshot.Headers, rows)
		{
			TitleStringId = snapshot.TitleStringId
		});
	}
}
