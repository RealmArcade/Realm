using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Represents the active countdown timer state.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct CountdownState
	{
		/// <summary>Whether the countdown runs, kept as a byte so the component stays blittable.</summary>
		public byte ActiveByte;

		/// <summary>Whether the countdown runs, read and written through the byte the struct stores.</summary>
		public bool Active
		{
			get => ActiveByte != 0;
			set => ActiveByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>How long the countdown runs for, in seconds.</summary>
		public float Duration;

		/// <summary>The registered identifier of the text the countdown shows.</summary>
		public int TextStringId;

		/// <summary>Creates the countdown state and registers the text it shows.</summary>
		/// <param name="active">Whether the countdown starts running.</param>
		/// <param name="duration">How long the countdown runs for, in seconds.</param>
		/// <param name="text">The text the countdown shows.</param>
		public CountdownState(bool active, float duration, string text)
		{
			ActiveByte = active ? (byte)1 : (byte)0;
			Duration = duration;
			TextStringId = StringRegistry.GetOrAdd(text);
		}

		/// <summary>The text the countdown shows, read and written through its registered identifier.</summary>
		public string Text
		{
			get => StringRegistry.Get(TextStringId);
			set => TextStringId = StringRegistry.GetOrAdd(value);
		}
	}
}
