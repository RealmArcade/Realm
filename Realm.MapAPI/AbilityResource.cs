namespace Realm.MapAPI;

/// <summary>
/// Names one resource an ability can cost. A map passes these values, cast to <see cref="int"/>, in the
/// <c>resourceKinds</c> array of <see cref="IGameAPI.SetAbilityCosts"/>.
/// </summary>
public enum AbilityResource
{
	/// <summary>Gold that the map moves itself.</summary>
	Gold = 0,

	/// <summary>Wood that the map moves itself.</summary>
	Wood = 1,

	/// <summary>Stone that the map moves itself.</summary>
	Stone = 2,

	/// <summary>Mana that the engine takes when the ability is cast.</summary>
	Mana = 3,
}
