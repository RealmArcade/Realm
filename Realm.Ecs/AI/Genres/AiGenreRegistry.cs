using System.Collections.Concurrent;

namespace Realm.Ecs.AI.Genres;

/// <summary>
/// The genres a bot profile may name, mapped to the provider that supplies them. Several names may point at one provider,
/// so the name a map uses works without an engine change.
/// </summary>
public static class AiGenreRegistry
{
	private static readonly ConcurrentDictionary<string, Func<IAiGenreProvider>> _factories = new(StringComparer.OrdinalIgnoreCase);

	static AiGenreRegistry()
	{
		Register("rts", () => new StandardRtsGenreProvider());
		Register("melee", () => new StandardRtsGenreProvider());
		Register("tower_defense", () => new TowerDefenseGenreProvider());
		Register("td", () => new TowerDefenseGenreProvider());
		Register("auto_battler", () => new AutoBattlerGenreProvider());
		Register("autobattler", () => new AutoBattlerGenreProvider());
		Register("tug_of_war", () => new TugOfWarGenreProvider());
		Register("tugofwar", () => new TugOfWarGenreProvider());
		Register("castle_fight", () => new TugOfWarGenreProvider());
		Register("castlefight", () => new TugOfWarGenreProvider());
		Register("desert_strike", () => new TugOfWarGenreProvider());
		Register("desertstrike", () => new TugOfWarGenreProvider());
		Register("nexus_wars", () => new TugOfWarGenreProvider());
		Register("hero_arena", () => new HeroArenaGenreProvider());
		Register("heroarena", () => new HeroArenaGenreProvider());
		Register("moba", () => new HeroArenaGenreProvider());
		Register("dota", () => new HeroArenaGenreProvider());
		Register("footman_frenzy", () => new HeroArenaGenreProvider());
		Register("footmanfrenzy", () => new HeroArenaGenreProvider());
		Register("aos", () => new HeroArenaGenreProvider());
		Register("custom", () => new CustomGenreProvider());
	}

	/// <summary>Adds the provider a genre name resolves to, or replaces the provider that name had.</summary>
	/// <param name="genreName">The name a bot profile states. Case is ignored.</param>
	/// <param name="factory">The factory that creates a provider for a bot.</param>
	public static void Register(string genreName, Func<IAiGenreProvider> factory)
	{
		if (string.IsNullOrWhiteSpace(genreName) || factory == null) return;
		_factories[genreName.Trim()] = factory;
	}

	/// <summary>
	/// Resolves a genre name to a provider. A name nothing registered falls back to the standard RTS genre, so a bot
	/// always has a genre to decide by.
	/// </summary>
	/// <param name="genreName">The name a bot profile states. Case is ignored.</param>
	/// <returns>The provider the name resolves to, or a standard RTS provider.</returns>
	public static IAiGenreProvider Get(string genreName)
	{
		if (TryGet(genreName, out var provider) && provider != null)
		{
			return provider;
		}

		return new StandardRtsGenreProvider();
	}

	/// <summary>Resolves a genre name to a new provider, without falling back to another genre.</summary>
	/// <param name="genreName">The name a bot profile states. Case is ignored.</param>
	/// <param name="provider">Receives the provider the name resolves to, or null.</param>
	/// <returns>Whether a provider was registered for the name.</returns>
	public static bool TryGet(string genreName, out IAiGenreProvider? provider)
	{
		provider = null;
		if (string.IsNullOrWhiteSpace(genreName)) return false;

		if (_factories.TryGetValue(genreName.Trim(), out var factory) && factory != null)
		{
			provider = factory();
			return true;
		}

		return false;
	}

	/// <summary>The genre names a bot profile may state.</summary>
	/// <returns>Every registered name.</returns>
	public static IReadOnlyCollection<string> GetRegisteredGenres()
	{
		return _factories.Keys.ToArray();
	}
}