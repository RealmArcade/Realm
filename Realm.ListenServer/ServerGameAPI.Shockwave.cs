using System.Numerics;
using Realm.MapAPI;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	/// <summary>
	///     Starts a ground wave that travels forwards along a direction, so the player can see which way a slam is going
	///     and step out of it. Until now this call was accepted and drew nothing, which is why a slam read as an invisible
	///     push rather than an attack.
	/// </summary>
	/// <param name="position">Where the wave starts, in world space.</param>
	/// <param name="direction">The direction the wave travels in.</param>
	/// <param name="maxRadius">How far forward it travels, in metres.</param>
	/// <param name="speed">How fast it travels, in metres per second.</param>
	/// <param name="duration">How long it lives, in seconds.</param>
	/// <param name="color">The colour the wave is drawn in.</param>
	public void SpawnDirectionalGroundWave(Vector3 position, Vector3 direction, float maxRadius, float speed, float duration, Vector3 color)
	{
		if (direction.LengthSquared() <= 0.0001f) direction = new Vector3(0f, 0f, 1f);

		_presentation.Write(PresentationKind.GroundRing, AllPlayers, 0, string.Empty, string.Empty, string.Empty, string.Empty, null,
			position, direction, color, 0, 0, speed, maxRadius, duration, false);
	}
}
