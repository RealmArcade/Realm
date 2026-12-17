using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Genres;

/// <summary>
///     A genre's own scan for the actions a bot may take. The delegate fills the destination list itself, so a genre that
///     knows its own board never has to translate its options into a generic shape.
/// </summary>
/// <param name="world">The world the scan reads.</param>
/// <param name="playerIndex">The player the bot decides for.</param>
/// <param name="destinationList">The list the scan fills with the actions it found.</param>
/// <param name="customContext">The genre's own state, which the caller passes through untouched.</param>
public delegate void CustomAffordanceScannerDelegate(EcsWorld world, int playerIndex, List<GenericAffordance> destinationList, object? customContext);