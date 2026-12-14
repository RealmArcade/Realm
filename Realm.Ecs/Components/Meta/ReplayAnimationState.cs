using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Meta
{
	/// <summary>
	/// Represents the current animation state for a unit during replay playback.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct ReplayAnimationState
	{
		/// <summary>The string registry id of the animation playing.</summary>
		public int StringId;

		/// <summary>Records the animation a replay starts this unit with.</summary>
		/// <param name="animation">The animation that plays.</param>
		public ReplayAnimationState(string animation)
		{
			StringId = StringRegistry.GetOrAdd(animation);
		}

		/// <summary>The animation playing, resolved through the string registry.</summary>
		public string Animation
		{
			get => StringRegistry.Get(StringId);
			set => StringId = StringRegistry.GetOrAdd(value);
		}
	}
}
