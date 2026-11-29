using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.MapAPI;
using Realm.Shared.Network;

namespace Realm.ListenServer;

/// <summary>What an effect standing in the world is made of, kept so a screen that joins late can be told what is there.</summary>
public readonly record struct ScriptWorldVfx(string VfxId, Vector3 Position, Vector3 Size, float RotationDegrees, float RemainingSeconds);

public partial class ServerGameAPI
{
	private const int MaximumActiveWorldVfx = 24;

	private readonly Dictionary<int, ScriptWorldVfx> _worldVfx = new();
	private readonly List<int> _expiredWorldVfx = new(8);
	private int _nextWorldVfxHandle = 1;

	/// <summary>
	///     Places an effect that stands in the world, such as a wall raised across the ground, and keeps it as state: a
	///     screen is told it exists, and a screen that joins after it appeared is told it exists too. Effects are capped so
	///     a map that raises them in a loop cannot bury the arena or the network.
	/// </summary>
	/// <param name="vfxId">The effect to place, named by the map.</param>
	/// <param name="position">The centre of the effect, in world space.</param>
	/// <param name="size">The effect's extents in metres: length, height and thickness, before the rotation.</param>
	/// <param name="rotationDegrees">How far the effect is turned around the vertical axis.</param>
	/// <param name="duration">
	///     How long it stays in the world, in seconds. Zero leaves it standing until the map takes it down, which is how a
	///     wall under the map's own clock is drawn.
	/// </param>
	/// <returns>A handle that takes the effect down, or zero when it could not be placed.</returns>
	public int SpawnWorldVfx(string vfxId, Vector3 position, Vector3 size, float rotationDegrees, float duration)
	{
		if (string.IsNullOrWhiteSpace(vfxId)) return 0;
		if (_worldVfx.Count >= MaximumActiveWorldVfx) return 0;

		int handle = _nextWorldVfxHandle++;
		if (_nextWorldVfxHandle <= 0) _nextWorldVfxHandle = 1;

		float lifetimeSeconds = duration <= 0f ? 0f : MathF.Max(0.1f, duration);
		var vfx = new ScriptWorldVfx(vfxId, position, size, rotationDegrees, lifetimeSeconds);
		_worldVfx[handle] = vfx;

		_presentation.Write(PresentationKind.WorldVfxSpawned, AllPlayers, handle, vfxId, string.Empty, string.Empty, string.Empty, null,
			position, size, Vector3.One, 0, 0, rotationDegrees, 0f, vfx.RemainingSeconds, false);

		return handle;
	}

	/// <summary>Takes down an effect placed with <see cref="SpawnWorldVfx"/>.</summary>
	/// <param name="handle">The handle the effect was placed with.</param>
	public void DestroyWorldVfx(int handle)
	{
		if (handle <= 0) return;
		if (!_worldVfx.Remove(handle)) return;

		_presentation.Write(PresentationKind.WorldVfxDestroyed, AllPlayers, handle, Vector3.Zero);
	}

	/// <summary>
	///     Counts down the effects standing in the world and takes down the ones whose time has run out, so a wall
	///     disappears at the same moment on every screen instead of each screen deciding for itself.
	/// </summary>
	/// <param name="deltaSeconds">The seconds this tick covers.</param>
	public void StepWorldVfx(float deltaSeconds)
	{
		if (_worldVfx.Count == 0) return;
		if (_expiredWorldVfx.Count > 0) _expiredWorldVfx.Clear();

		foreach (KeyValuePair<int, ScriptWorldVfx> entry in _worldVfx)
		{
			ScriptWorldVfx vfx = entry.Value;
			if (vfx.RemainingSeconds <= 0f) continue;

			float remaining = vfx.RemainingSeconds - deltaSeconds;

			if (remaining <= 0f)
			{
				_expiredWorldVfx.Add(entry.Key);
				continue;
			}

			_worldVfx[entry.Key] = vfx with { RemainingSeconds = remaining };
		}

		for (int index = 0; index < _expiredWorldVfx.Count; index++) DestroyWorldVfx(_expiredWorldVfx[index]);
	}

	/// <summary>
	///     States every effect still standing in the world, so a screen that has just joined draws the wall it would
	///     otherwise walk into without seeing. This is a statement of what is there now, not a history of what happened.
	/// </summary>
	/// <param name="destination">The events describing the world to the joining screen.</param>
	public void AppendActiveWorldVfxDescription(List<ServerPresentationEvent> destination)
	{
		if (_worldVfx.Count == 0) return;

		foreach (KeyValuePair<int, ScriptWorldVfx> entry in _worldVfx)
		{
			ScriptWorldVfx vfx = entry.Value;
			destination.Add(new ServerPresentationEvent(
				PresentationKind.WorldVfxSpawned,
				AllPlayers,
				entry.Key,
				vfx.VfxId,
				string.Empty,
				string.Empty,
				string.Empty,
				null,
				vfx.Position,
				vfx.Size,
				Vector3.One,
				0,
				0,
				vfx.RotationDegrees,
				0f,
				vfx.RemainingSeconds,
				false));
		}
	}
}
