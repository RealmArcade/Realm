namespace Realm.MapAPI;

/// <summary>
///     States whether a push is allowed to carry a unit across ground it could not walk over. A push that ignores
///     pathing lands exactly where its distance says, which is what lets a knockback throw a unit over the arena's edge;
///     a push that stops at an obstacle is held on the last ground it could stand on.
/// </summary>
public enum PushPathMode
{
	/// <summary>
	///     The push lands on the point its distance names, whatever it crosses. This is the behaviour every existing push
	///     already had, and the one a map wants when the arena's edge is the point.
	/// </summary>
	IgnorePathing,

	/// <summary>
	///     The push stops on the last ground short of the point its distance names, so a wall or a cliff stops it.
	/// </summary>
	StopAtObstacle
}
