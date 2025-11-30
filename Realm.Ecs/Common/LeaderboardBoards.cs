using System.Collections.Generic;

namespace Realm.Ecs.Common;

/// <summary>One line of a board, grouped by the player it describes and labelled with the value it shows.</summary>
public class LeaderboardBoardRow
{
	/// <summary>Seat the row belongs to, or -1 for a row that belongs to no seat.</summary>
	public int GroupPlayerIndex = -1;
	/// <summary>Heading the row sits under, so a reader knows whose numbers these are.</summary>
	public string GroupTitle = string.Empty;
	/// <summary>Name of the value the row shows.</summary>
	public string Label = string.Empty;
	/// <summary>The value as text, because a map decides how it is formatted.</summary>
	public string Value = string.Empty;
}

/// <summary>A heading that collects the rows of one seat, which a map may rename at any time.</summary>
public class LeaderboardBoardGroup
{
	/// <summary>Seat the group collects, or -1 for a group that belongs to no seat.</summary>
	public int PlayerIndex = -1;
	/// <summary>Heading the group shows.</summary>
	public string Title = string.Empty;
}

/// <summary>
/// One board a map can show, such as the score of every seat. A board is only visible when the map says so, and its rows
/// and groups are replaced in place so a reader never sees a half-built board.
/// </summary>
public class LeaderboardBoard
{
	/// <summary>Identifier the map addresses the board by.</summary>
	public string Id = string.Empty;
	/// <summary>Heading the player reads above the board.</summary>
	public string Title = string.Empty;
	/// <summary>Whether the board is shown now.</summary>
	public bool Visible;
	/// <summary>Headings of the board, one per seat it lists.</summary>
	public readonly List<LeaderboardBoardGroup> Groups = new();
	/// <summary>Rows of the board, in the order the map added them.</summary>
	public readonly List<LeaderboardBoardRow> Rows = new();
}

/// <summary>
/// The set of boards a map keeps. Every change bumps <see cref="Revision" /> so a reader that caches what it drew knows
/// when to draw again, instead of polling every board on every frame.
/// </summary>
public class LeaderboardBoards
{
	private readonly List<LeaderboardBoard> _boards = new();

	/// <summary>The boards in the order the map first created them.</summary>
	public IReadOnlyList<LeaderboardBoard> Boards => _boards;

	/// <summary>Counter that grows with every change, used to skip redrawing an unchanged set.</summary>
	public int Revision { get; private set; }

	/// <summary>Removes every board, which a map does when it rebuilds its scoring.</summary>
	public void ClearAll()
	{
		_boards.Clear();
		Revision++;
	}

	/// <summary>Finds a board by its identifier, or returns null when the map has no such board.</summary>
	public LeaderboardBoard? FindBoard(string boardId)
	{
		for (int index = 0; index < _boards.Count; index++)
		{
			if (string.Equals(_boards[index].Id, boardId, System.StringComparison.Ordinal))
				return _boards[index];
		}

		return null;
	}

	/// <summary>Returns the board with this identifier, creating it empty when it does not exist yet.</summary>
	public LeaderboardBoard GetOrCreateBoard(string boardId)
	{
		LeaderboardBoard? existing = FindBoard(boardId);
		if (existing != null)
			return existing;

		var board = new LeaderboardBoard { Id = boardId };
		_boards.Add(board);
		Revision++;
		return board;
	}

	/// <summary>Sets the heading and visibility of a board, creating the board when the map has not made it yet.</summary>
	public void SetBoard(string boardId, string title, bool visible)
	{
		LeaderboardBoard board = GetOrCreateBoard(boardId);
		board.Title = title;
		board.Visible = visible;
		Revision++;
	}

	/// <summary>Empties a board of its rows and groups but keeps the board itself, so its heading and visibility survive.</summary>
	public void ClearBoard(string boardId)
	{
		LeaderboardBoard? board = FindBoard(boardId);
		if (board == null)
			return;

		board.Rows.Clear();
		board.Groups.Clear();
		Revision++;
	}

	/// <summary>Adds or renames the heading of one seat's rows, keyed by the seat index.</summary>
	public void SetGroup(string boardId, int playerIndex, string title)
	{
		LeaderboardBoard board = GetOrCreateBoard(boardId);
		for (int index = 0; index < board.Groups.Count; index++)
		{
			LeaderboardBoardGroup existing = board.Groups[index];
			if (existing.PlayerIndex != playerIndex)
				continue;

			existing.Title = title;
			Revision++;
			return;
		}

		board.Groups.Add(new LeaderboardBoardGroup { PlayerIndex = playerIndex, Title = title });
		Revision++;
	}

	/// <summary>
	///     Adds a row, or updates the value of the row this seat already has under the same label. Updating in place keeps
	///     the order the map first added the rows in, so a board does not reorder itself as values change.
	/// </summary>
	public void AddRow(string boardId, int groupPlayerIndex, string groupTitle, string label, string value)
	{
		LeaderboardBoard board = GetOrCreateBoard(boardId);
		for (int index = 0; index < board.Rows.Count; index++)
		{
			LeaderboardBoardRow existing = board.Rows[index];
			if (existing.GroupPlayerIndex != groupPlayerIndex || !string.Equals(existing.Label, label, System.StringComparison.Ordinal))
				continue;

			existing.Value = value;
			existing.GroupTitle = groupTitle;
			Revision++;
			return;
		}

		board.Rows.Add(new LeaderboardBoardRow
		{
			GroupPlayerIndex = groupPlayerIndex,
			GroupTitle = groupTitle,
			Label = label,
			Value = value
		});
		Revision++;
	}
}
