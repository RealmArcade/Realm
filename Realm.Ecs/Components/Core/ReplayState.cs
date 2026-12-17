using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Holds replay recording and playback metadata, tracking tick progress and resource fallbacks.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct ReplayState
	{
		/// <summary>How many simulation ticks the recording has covered.</summary>
		public int ReplayTickCounter;
		/// <summary>The gold the player held at the last recorded tick, which a replay restores.</summary>
		public float GoldBackup;
		/// <summary>The wood the player held at the last recorded tick.</summary>
		public float WoodBackup;
		/// <summary>The stone the player held at the last recorded tick.</summary>
		public float StoneBackup;

		/// <summary>Reports the progress and the resource snapshot one recording tick captured.</summary>
		/// <param name="replayTickCounter">How many ticks the recording has covered.</param>
		/// <param name="goldBackup">The gold the player held.</param>
		/// <param name="woodBackup">The wood the player held.</param>
		/// <param name="stoneBackup">The stone the player held.</param>
		public ReplayState(int replayTickCounter, float goldBackup, float woodBackup, float stoneBackup)
		{
			ReplayTickCounter = replayTickCounter;
			GoldBackup = goldBackup;
			WoodBackup = woodBackup;
			StoneBackup = stoneBackup;
		}
	}
}