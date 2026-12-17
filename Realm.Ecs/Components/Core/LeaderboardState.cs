using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Holds the leaderboard boards published by the active map script.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct LeaderboardState
	{
		/// <summary>The handle of the boards the map published, or 0 when none were published.</summary>
		public int BoardsHandle;

		/// <summary>Publishes the boards a map starts with and remembers their handle.</summary>
		/// <param name="boards">The boards the map script builds.</param>
		public LeaderboardState(LeaderboardBoards boards)
		{
			BoardsHandle = ColdPayloadRegistry<LeaderboardBoards>.Register(boards);
		}

		/// <summary>The boards the map published, read through the payload registry that owns them.</summary>
		public LeaderboardBoards Boards
		{
			get => ColdPayloadRegistry<LeaderboardBoards>.Get(BoardsHandle)!;
			set => BoardsHandle = ColdPayloadRegistry<LeaderboardBoards>.Register(value);
		}
	}
}
