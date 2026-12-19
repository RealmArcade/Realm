using System.Numerics;
using Realm.MapAPI;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	/// <summary>
	///     Tells every screen where a cast is about to land. It is a statement of state rather than a moment: a screen
	///     that drops it would show a cast with no area, so it travels with the requests a screen cannot be left without,
	///     but it is not kept for a screen that joins later because the cast is over by then.
	/// </summary>
	/// <param name="shape">The area to show.</param>
	/// <param name="origin">Where the cast comes from, in world space.</param>
	/// <param name="target">The point aimed at, in world space.</param>
	/// <param name="width">The band's width in metres, or the circle's radius.</param>
	/// <param name="duration">How long the area is shown, in seconds.</param>
	/// <param name="color">The colour the area is drawn in.</param>
	public void DrawCastTelegraph(CastTelegraphShape shape, Vector3 origin, Vector3 target, float width, float duration, Vector3 color)
	{
		if (duration <= 0f) return;

		_presentation.Write(PresentationKind.CastTelegraph, AllPlayers, 0, string.Empty, string.Empty, string.Empty, string.Empty, null,
			origin, target, color, (int)shape, 0, width, 0f, duration, false);
	}
}
