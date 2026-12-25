// Extracted from IGameAPI.cs (task 6 decomposition).
using System;
using System.Numerics;


namespace Realm.MapAPI;


/// <summary>
/// Defines the safe, public API exposed to map scripts to interact with the game engine.
/// </summary>
public partial interface IGameAPI
{
	/// <summary>
	/// Spawns floating text in the 3D world that drifts upwards and fades out.
	/// </summary>
	/// <param name="text">The text to display.</param>
	/// <param name="position">The starting 3D world position.</param>
	/// <param name="color">The color of the text in RGB format.</param>
	/// <param name="duration">The time in seconds before the text fully fades out.</param>
	void CreateFloatingText(string text, Vector3 position, Vector3 color, float duration);

	/// <summary>
	/// Spawns a 3D visual effect at the specified position.
	/// </summary>
	/// <param name="effectTypeId">The identifier of the visual effect (e.g., "fireblast", "lightning", "holylight").</param>
	/// <param name="position">The coordinates in 3D world space.</param>
	/// <param name="scale">The visual scale multiplier.</param>
	void SpawnVisualEffect(string effectTypeId, Vector3 position, float scale = 1.0f);

	/// <summary>
	/// Spawns an overhead or area barrage volley of impact visual effects over time within a target area.
	/// </summary>
	/// <param name="effectTypeId">The type identifier of the impact visual effect.</param>
	/// <param name="targetAreaCenter">The center point of the barrage target area in 3D world space.</param>
	/// <param name="radius">The radius of the barrage volley impact area.</param>
	/// <param name="count">The total number of projectile/effect impacts to spawn.</param>
	/// <param name="intervalSeconds">The time interval in seconds between individual barrage impacts.</param>
	void SpawnBarrageVolley(string effectTypeId, Vector3 targetAreaCenter, float radius, int count, float intervalSeconds);

	/// <summary>
	/// Spawns a multi-segment ribbon beam that chains sequentially between target positions.
	/// </summary>
	/// <param name="effectTypeId">The type identifier or texture asset name of the beam effect.</param>
	/// <param name="points">An array of 3D positions through which the beam chains.</param>
	/// <param name="jumpDelay">Delay in seconds between beam segments extending to the next point.</param>
	/// <param name="forkCount">The number of extra fork/branch lines emitting from each node.</param>
	/// <param name="fadeLifetime">Duration in seconds before the beam fully fades out after reaching final point.</param>
	/// <param name="width">The width/thickness of the beam ribbon.</param>
	/// <param name="color">Optional RGB tint for the beam emission color.</param>
	void SpawnChainBeam(string effectTypeId, Vector3[] points, float jumpDelay = 0.05f, int forkCount = 0, float fadeLifetime = 0.4f, float width = 0.35f, Vector3? color = null)
	{
		// The points travel as a list, which is not something the map's side of the boundary can hand to the engine, so the
		// chain is drawn here out of the requests that do cross: a line on the ground for each jump and a burst where it
		// lands. A chain therefore reads as a chain in every map without a new way for a map to talk to the engine.
		if (points == null || points.Length < 2) return;

		Vector3 beamColor = color ?? new Vector3(0.7f, 0.85f, 1f);
		float lifetime = MathF.Max(0.05f, fadeLifetime);

		for (int index = 1; index < points.Length; index++)
		{
			Vector3 from = points[index - 1];
			Vector3 to = points[index];

			DrawLineOnTerrain(new Vector2(from.X, from.Z), new Vector2(to.X, to.Z), beamColor, lifetime, width);
			SpawnExpandingBurstSphere(to, MathF.Max(0.6f, width * 2.4f), 9f, lifetime, beamColor);

			for (int fork = 0; fork < forkCount; fork++)
			{
				float angle = (MathF.Tau / MathF.Max(1, forkCount)) * fork;
				var offset = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle)) * 1.2f;
				DrawLineOnTerrain(new Vector2(to.X, to.Z), new Vector2(to.X + offset.X, to.Z + offset.Z), beamColor, lifetime, width * 0.6f);
			}
		}
	}

	/// <summary>
	/// Spawns a moving planar ground shockwave along a directional vector.
	/// </summary>
	/// <param name="position">The starting center position in 3D world space.</param>
	/// <param name="direction">The direction vector along which the shockwave advances.</param>
	/// <param name="maxRadius">The maximum forward travel distance / radius.</param>
	/// <param name="speed">The speed of propagation in units per second.</param>
	/// <param name="duration">Total lifespan in seconds before fading out.</param>
	/// <param name="color">Optional RGB color tint for the shockwave.</param>
	void SpawnGroundShockwave(Vector3 position, Vector3 direction, float maxRadius = 8.0f, float speed = 12.0f, float duration = 1.0f, Vector3? color = null)
	{
		// The colour is optional, and a value that may be absent is not something the map's side of the boundary can hand
		// to the engine, so it is settled here and the wave itself is one call with a colour that always has a value.
		SpawnDirectionalGroundWave(position, direction, maxRadius, speed, duration, color ?? Vector3.One);
	}

	/// <summary>
	/// Spawns a moving planar ground shockwave along a directional vector, in a fixed colour.
	/// </summary>
	/// <param name="position">The starting center position in 3D world space.</param>
	/// <param name="direction">The direction vector along which the shockwave advances.</param>
	/// <param name="maxRadius">The maximum forward travel distance / radius.</param>
	/// <param name="speed">The speed of propagation in units per second.</param>
	/// <param name="duration">Total lifespan in seconds before fading out.</param>
	/// <param name="color">RGB color tint for the shockwave.</param>
	void SpawnDirectionalGroundWave(Vector3 position, Vector3 direction, float maxRadius, float speed, float duration, Vector3 color);

	/// <summary>
	/// Spawns an expanding ground ring / crack visual effect that conforms to terrain contours.
	/// </summary>
	/// <param name="position">The center position in 3D world space.</param>
	/// <param name="maxRadius">The maximum expansion radius in world units.</param>
	/// <param name="speed">The expansion speed in units per second.</param>
	/// <param name="duration">Total lifespan in seconds before fading out.</param>
	/// <param name="color">Optional RGB color tint for the ground ring.</param>
	void SpawnExpandingGroundRing(Vector3 position, float maxRadius = 8.0f, float speed = 12.0f, float duration = 1.0f, Vector3? color = null);

	/// <summary>
	/// Draws a visual line on the terrain surface between two ground coordinates.
	/// The line automatically conforms to the terrain height mesh along its path.
	/// </summary>
	/// <param name="start">The starting ground position (X, Z coordinates on the map plane).</param>
	/// <param name="end">The ending ground position (X, Z coordinates on the map plane).</param>
	/// <param name="color">Optional RGB color tint for the line.</param>
	/// <param name="duration">Duration in seconds before the line fully fades out.</param>
	/// <param name="width">The visual width/thickness of the line in world units.</param>
	void DrawLineOnTerrain(Vector2 start, Vector2 end, Vector3? color = null, float duration = 1.0f, float width = 0.2f);

	/// <summary>
	/// Fills the ground of a rectangle between two radii around its centre with a colour, following the terrain surface.
	/// The inner radius leaves a hole in the middle and the outer radius bounds the fill; the rectangle clips both.
	/// The fill drapes over the terrain as it is, so slopes, steps and lower ground inside the rectangle are covered too.
	/// A new fill for the same rectangle replaces the previous one instead of stacking on top of it.
	/// </summary>
	/// <param name="boundsMin">The lower corner (X, Z) of the rectangle to fill.</param>
	/// <param name="boundsMax">The upper corner (X, Z) of the rectangle to fill.</param>
	/// <param name="innerRadius">The radius of the unfilled hole in the middle of the rectangle, in world units.</param>
	/// <param name="outerRadius">The outer radius of the filled area around the centre, in world units.</param>
	/// <param name="color">RGB color of the filled ground.</param>
	/// <param name="duration">Duration in seconds before the fill fully fades out.</param>
	void DrawGroundArea(Vector2 boundsMin, Vector2 boundsMax, float innerRadius, float outerRadius, Vector3 color, float duration);

	/// <summary>
	/// Spawns an expanding 3D spherical / dome burst shockwave effect.
	/// </summary>
	/// <param name="position">The center position in 3D world space.</param>
	/// <param name="maxRadius">The maximum burst radius in world units.</param>
	/// <param name="speed">The burst expansion speed in units per second.</param>
	/// <param name="duration">Total lifespan in seconds before fading out.</param>
	/// <param name="color">Optional RGB color tint for the burst sphere.</param>
	void SpawnExpandingBurstSphere(Vector3 position, float maxRadius = 6.0f, float speed = 15.0f, float duration = 0.8f, Vector3? color = null);

	/// <summary>
	/// Attaches a persistent volume shield or aura visual effect to a unit.
	/// </summary>
	/// <param name="unit">The target unit identifier.</param>
	/// <param name="auraVfxId">The identifier of the visual effect or attachment configuration.</param>
	/// <param name="scale">The visual scale multiplier.</param>
	void AttachPersistentAura(UnitId unit, string auraVfxId, float scale = 1.0f);

	/// <summary>
	/// Spawns a visual projectile moving from a starting position to a target position. A shot an ability fires belongs in
	/// that ability's template as ProjectileId instead, which lets the engine fly it and report its landing through
	/// <see cref="OnSpellImpact"/>; a projectile spawned here is only ever seen.
	/// </summary>
	/// <param name="projectileTypeId">The type identifier of the projectile (e.g., "arrow", "fireball").</param>
	/// <param name="start">The starting 3D coordinates.</param>
	/// <param name="target">The ending 3D coordinates.</param>
	/// <param name="speed">The speed of the projectile in units per second.</param>
	void SpawnProjectile(string projectileTypeId, Vector3 start, Vector3 target, float speed);

	/// <summary>
	/// Shows the area a cast is about to land on, before it lands. A player who can see the band of a skillshot can step
	/// out of it, which is the difference between a hit they can dodge and one that simply happened to them.
	/// </summary>
	/// <param name="shape">The area to show: a band from the caster, or a circle on the aim point.</param>
	/// <param name="origin">Where the cast comes from, in world space.</param>
	/// <param name="target">The point aimed at, in world space. For a circle it is the centre.</param>
	/// <param name="width">The band's width in metres, or the circle's radius.</param>
	/// <param name="duration">How long the area is shown, in seconds. It fades away over the last quarter second.</param>
	/// <param name="color">The colour the area is drawn in.</param>
	void DrawCastTelegraph(CastTelegraphShape shape, Vector3 origin, Vector3 target, float width, float duration, Vector3 color);

	/// <summary>
	/// Places an effect that stays in the world for a while, such as a wall raised on the ground, and hands back a handle
	/// to take it down with. The effect is drawn from the state the authority holds, so a screen that joins late still sees
	/// it standing where it was raised.
	/// </summary>
	/// <param name="vfxId">The effect to place, named by the map.</param>
	/// <param name="position">The centre of the effect, in world space.</param>
	/// <param name="size">The effect's extents in metres, before the rotation: X is the thickness, Y the height and Z the length.</param>
	/// <param name="rotationDegrees">How far the effect is turned around the vertical axis.</param>
	/// <param name="duration">How long it stays in the world, in seconds.</param>
	/// <returns>A handle that takes the effect down, or zero when it could not be placed.</returns>
	int SpawnWorldVfx(string vfxId, Vector3 position, Vector3 size, float rotationDegrees, float duration);

	/// <summary>
	/// Takes down an effect placed with <see cref="SpawnWorldVfx"/>. A handle that is no longer standing does nothing.
	/// </summary>
	/// <param name="handle">The handle the effect was placed with.</param>
	void DestroyWorldVfx(int handle);

	/// <summary>
	/// Pushes or pulls a unit over a moment instead of placing it at the end of the movement in one tick. A knockback is
	/// seen to travel and stop, which is what gives the hit that caused it weight; the unit lands where its distance says.
	/// </summary>
	/// <param name="unit">The unit to move.</param>
	/// <param name="from">The point the push comes from. The unit is moved away from it, or towards it when the distance is negative.</param>
	/// <param name="distance">How far to move the unit in metres, or how far to pull it when negative.</param>
	/// <param name="duration">How long the movement takes, in seconds.</param>
	/// <param name="pathMode">Whether ground the unit could not walk over stops the push.</param>
	void PushUnit(UnitId unit, Vector3 from, float distance, float duration, PushPathMode pathMode = PushPathMode.IgnorePathing);

	/// <summary>
	/// Spawns a visual projectile that leaves the shooter unit at its weapon socket. The socket is the unit template's
	/// WeaponSocket, and when that is empty a humanoid unit fires from its right hand and any other unit from its model
	/// center. Use <see cref="SpawnProjectile"/> when the shot has to start from a position that is not the shooter.
	/// </summary>
	/// <param name="projectileTypeId">The type identifier of the projectile (e.g., "arrow", "fireball").</param>
	/// <param name="shooter">The unit the projectile leaves.</param>
	/// <param name="target">The ending 3D coordinates.</param>
	/// <param name="speed">The speed of the projectile in units per second.</param>
	void SpawnProjectileFromUnit(string projectileTypeId, UnitId shooter, Vector3 target, float speed);

	/// <summary>
	/// Spawns a visual projectile that leaves the shooter unit at its weapon socket and flies at a target unit. The
	/// projectile follows the target unit when its weapon template uses the homing target mode, and flies to the target's
	/// current position when the weapon uses the skill shot target mode.
	/// </summary>
	/// <param name="projectileTypeId">The type identifier of the projectile (e.g., "arrow", "fireball").</param>
	/// <param name="shooter">The unit the projectile leaves.</param>
	/// <param name="target">The unit the projectile flies at.</param>
	/// <param name="speed">The speed of the projectile in units per second.</param>
	void SpawnProjectileFromUnitToUnit(string projectileTypeId, UnitId shooter, UnitId target, float speed);

	/// <summary>
	/// Triggers a transient mesh deformation or hit impulse on a unit.
	/// </summary>
	/// <param name="unit">The target unit.</param>
	/// <param name="strength">The peak strength of the impulse deformation.</param>
	/// <param name="duration">The duration of the impulse oscillation in seconds.</param>
	/// <param name="frequency">The oscillation frequency in Hz.</param>
	void TriggerMeshImpulse(UnitId unit, float strength = 1.0f, float duration = 0.5f, float frequency = 12.0f);

	/// <summary>
	/// Triggers a transient mesh deformation or harvest shake impulse on a resource node.
	/// </summary>
	/// <param name="node">The target resource node.</param>
	/// <param name="strength">The peak strength of the impulse deformation.</param>
	/// <param name="duration">The duration of the impulse oscillation in seconds.</param>
	/// <param name="frequency">The oscillation frequency in Hz.</param>
	void TriggerResourceMeshImpulse(ResourceNodeId node, float strength = 1.0f, float duration = 0.5f, float frequency = 12.0f);

	/// <summary>
	/// Creates a persistent, stationary text label in the 3D world that stays in place until destroyed.
	/// Unlike <see cref="CreateFloatingText"/> it does not drift or fade.
	/// </summary>
	/// <param name="text">The initial text to display.</param>
	/// <param name="position">The 3D world position of the label.</param>
	/// <param name="color">The color of the text in RGB format.</param>
	/// <param name="fontSize">The font size of the label. The default of 48 matches <see cref="CreateFloatingText"/>.</param>
	/// <returns>A handle used with <see cref="SetStaticText"/>, <see cref="SetStaticTextVisible"/> and <see cref="DestroyStaticText"/>.</returns>
	int CreateStaticText(string text, Vector3 position, Vector3 color, int fontSize = 48);

	/// <summary>
	/// Changes the text displayed by a static world label.
	/// </summary>
	/// <param name="handle">The handle returned by <see cref="CreateStaticText"/>.</param>
	/// <param name="text">The new text to display.</param>
	void SetStaticText(int handle, string text);

	/// <summary>
	/// Changes the color of a static world label without recreating it.
	/// </summary>
	/// <param name="handle">The handle returned by <see cref="CreateStaticText"/>.</param>
	/// <param name="color">The new text color in RGB format.</param>
	void SetStaticTextColor(int handle, Vector3 color);

	/// <summary>
	/// Shows or hides a static world label without destroying it.
	/// </summary>
	/// <param name="handle">The handle returned by <see cref="CreateStaticText"/>.</param>
	/// <param name="visible">True to show the label, false to hide it.</param>
	void SetStaticTextVisible(int handle, bool visible);

	/// <summary>
	/// Destroys a static world label.
	/// </summary>
	/// <param name="handle">The handle returned by <see cref="CreateStaticText"/>.</param>
	void DestroyStaticText(int handle);

	/// <summary>
	/// Plays a sound at a point in the world, so a hit is heard where it landed instead of at the same volume everywhere.
	/// The engine mixes it with the sounds it already plays and drops the quietest voice when too many are playing, so a
	/// map that plays a sound on every tick cannot silence the match.
	/// </summary>
	/// <param name="soundId">The sound to play, named by the map, such as "fireball_blast_roar.raud".</param>
	/// <param name="position">Where the sound comes from, in world space.</param>
	void PlaySoundAt(string soundId, Vector3 position);

	/// <summary>
	/// Places a short-lived mark on the ground, such as the scorch a hit leaves. The mark is drawn by each screen from the
	/// effect the map registered under that id and is never kept as world state, so a trail cannot use up the effects the
	/// authority keeps for walls and other things that block movement. A screen holds a limited number of marks and drops
	/// the oldest one first.
	/// </summary>
	/// <param name="vfxId">The effect to draw, named by the map.</param>
	/// <param name="position">The centre of the mark, in world space.</param>
	/// <param name="size">The mark's extents in metres, before the rotation: X is the thickness, Y the height and Z the length.</param>
	/// <param name="rotationDegrees">How far the mark is turned around the vertical axis.</param>
	/// <param name="duration">How long the mark stays on the ground, in seconds.</param>
	void SpawnGroundDecal(string vfxId, Vector3 position, Vector3 size, float rotationDegrees, float duration);
}
