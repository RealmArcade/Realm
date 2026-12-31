using System.Collections.Generic;

namespace Realm.MapAPI;

/// <summary>
/// Defines the safe, public API exposed to map scripts to interact with the game engine.
/// </summary>
public partial interface IGameAPI
{
	/// <summary>
	/// Plays one automatic voice line for the specified unit by sound event, using the engine's normal voice selection policy
	/// over every voice set the unit's template references. The line is positional and heard only on the clients that can
	/// perceive the unit.
	/// </summary>
	/// <param name="unit">The unit instance that speaks.</param>
	/// <param name="soundEvent">The sound event name, one of Select, MoveOrder, AttackOrder, AttackImpact, Wounded, Death, Ready or SpellCast.</param>
	/// <returns>True when the unit has at least one clip tagged for the event and the request was sent to clients; otherwise false.</returns>
	bool PlayUnitVoiceLine(UnitId unit, string soundEvent);

	/// <summary>
	/// Plays one specific voice clip on the specified unit without waiting for the automatic event policy. The line is
	/// positional and heard only on the clients that can perceive the unit.
	/// </summary>
	/// <param name="unit">The unit instance that speaks.</param>
	/// <param name="clipId">The stable clip identifier returned by <see cref="GetUnitVoiceClips"/>, or a clip entry name.</param>
	/// <param name="bypassRateLimits">True to bypass the automatic rate limits, which is the default; false applies them.</param>
	/// <returns>True when the unit has the named clip and the request was sent to clients; otherwise false.</returns>
	bool PlayUnitVoiceClip(UnitId unit, string clipId, bool bypassRateLimits = true);

	/// <summary>
	/// Lists the voice clips available to the specified unit through the voice sets and legacy sound fields of its template.
	/// WASM scripts receive clip identifiers and never read audio archives themselves.
	/// </summary>
	/// <param name="unit">The unit instance whose template is inspected.</param>
	/// <param name="soundEvent">Optional sound event name used to keep only clips tagged for that event; an empty string returns every clip.</param>
	/// <returns>A read-only list of stable clip identifiers, or entry names for legacy clips without clip identifiers.</returns>
	IReadOnlyList<string> GetUnitVoiceClips(UnitId unit, string soundEvent = "");
}
