using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	/// <summary>
	///     Tells every screen that a unit took damage, carrying the point it stands at, the damage dealt and how hard the
	///     hit read. A screen does not run combat, so this is the only way a hit reaches the player as a flash, a spark and
	///     a number; the map does not have to draw it itself.
	/// </summary>
	/// <param name="target">The unit that took the damage.</param>
	/// <param name="attacker">The unit that dealt it, or an invalid handle when nothing did.</param>
	/// <param name="amount">The damage dealt, before mitigation.</param>
	/// <param name="tier">How hard the hit read: zero light, one solid, two heavy.</param>
	public void NotifyCombatHit(Entity target, Entity attacker, float amount, int tier)
	{
		if (!_context.World.IsAlive(target)) return;
		if (!_context.World.TryGet(target, out Position position)) return;
		if (amount <= 0f) return;

		int attackerId = _context.World.IsAlive(attacker) ? attacker.Id : 0;

		_presentation.Write(PresentationKind.CombatHit, AllPlayers, target.Id, string.Empty, string.Empty, string.Empty, string.Empty, null,
			position.Value, Vector3.Zero, Vector3.Zero, attackerId, 0, amount, Math.Clamp(tier, 0, 2), 0f, false);
	}
}
