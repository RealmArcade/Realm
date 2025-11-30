using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Genres;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;

namespace Realm.Ecs.AI.Simulation;

/// <summary>
/// Runs a match of the simulation with no rendering, so a bot's weights can be measured quickly and a run can be replayed
/// from a seed. It owns the world it plays in and drives it one tick at a time.
/// </summary>
public class HeadlessSimulationRunner
{
	private static readonly QueryDescription MoveQuery = new QueryDescription().WithAll<Position, MoveTo>().WithNone<Dead>();
	private static readonly QueryDescription AttackQuery = new QueryDescription().WithAll<Position, AttackTarget, Attack>().WithNone<Dead>();
	private static readonly QueryDescription ProductionQuery = new QueryDescription().WithAll<ProductionQueue, UnitOwnerPlayer, Position>().WithNone<Dead>();
	private static readonly QueryDescription AliveUnitsQuery = new QueryDescription().WithAll<UnitOwnerPlayer, Health>().WithNone<Dead>();

	private EcsWorld _world = null!;
	private IAiGenreProvider _genreProvider;
	private readonly LinearUtilityPolicy _policy = new();
	private readonly List<GenericAffordance> _affordanceBuffer = new(64);
	private readonly List<Entity> _deadEntitiesBuffer = new(32);
	private readonly SeededRandom _random;

	/// <summary>The world the current match simulates.</summary>
	public EcsWorld World => _world;

	/// <summary>The random source the match draws from, which a seeded run starts over.</summary>
	public SeededRandom Random => _random;

	/// <summary>
	/// The genre that states what a bot may see in its world and what it may do. Setting null falls back to the
	/// standard RTS genre, so a runner always has a genre to ask.
	/// </summary>
	public IAiGenreProvider GenreProvider
	{
		get => _genreProvider;
		set => _genreProvider = value ?? new StandardRtsGenreProvider();
	}

	/// <summary>The callback that reports an action a genre cannot perform itself, or null when nothing listens.</summary>
	public Action<int, string, Vector3, string, string>? CustomActionCallback { get; set; }

	/// <summary>Creates a runner and starts its default match.</summary>
	/// <param name="genreProvider">The genre the bots decide by, or null for the standard RTS genre.</param>
	/// <param name="random">The random source, or null for the shared source.</param>
	public HeadlessSimulationRunner(IAiGenreProvider? genreProvider = null, SeededRandom? random = null)
	{
		_random = random ?? SeededRandom.Shared;
		_genreProvider = genreProvider ?? new StandardRtsGenreProvider();
		ResetGame();
	}

	/// <summary>Starts a new world, through the caller's initializer when it supplies one.</summary>
	/// <param name="customInitializer">The initializer that fills the world, or null for the default two-base game.</param>
	public void ResetGame(MapSimulationInitializer? customInitializer = null)
	{
		_world = new EcsWorld();

		if (customInitializer != null)
		{
			customInitializer(_world);
		}
		else
		{
			SpawnDefaultGame();
		}
	}

	private void SpawnDefaultGame()
	{
		var p0 = _world.Create(
			new Player(),
			new UnitOwnerPlayer(0),
			new PlayerResources(1000)
		);

		var p1 = _world.Create(
			new Player(),
			new UnitOwnerPlayer(1),
			new PlayerResources(1000)
		);

		SpawnStartingBase(0, new Vector3(-20, 0, 0));
		SpawnStartingBase(1, new Vector3(20, 0, 0));
	}

	private void SpawnStartingBase(int playerIndex, Vector3 pos)
	{
		var baseEntity = _world.Create(
			new Position(pos),
			new Health(1000f, 1000f),
			new UnitOwnerPlayer(playerIndex),
			new ProductionQueue()
		);

		for (int i = 0; i < 3; i++)
		{
			var unitEntity = _world.Create(
				new Position(pos + new Vector3((i - 1) * 2f, 0, 3f)),
				new Health(100f, 100f),
				new Attack(15f, 3f, 1f),
				new MovementStats(5f, 10f, 10f),
				new UnitOwnerPlayer(playerIndex)
			);
		}
	}

	/// <summary>
	/// Runs one tick: both players decide from their weights, then movement, combat and production advance by the
	/// elapsed time.
	/// </summary>
	/// <param name="delta">The simulation step, in seconds.</param>
	/// <param name="p0Weights">The weights the first player decides by, one per feature.</param>
	/// <param name="p1Weights">The weights the second player decides by, one per feature.</param>
	/// <param name="p0Temperature">How randomly the first player chooses, where zero always takes the best action.</param>
	/// <param name="p1Temperature">How randomly the second player chooses, where zero always takes the best action.</param>
	/// <param name="epsilon">The chance that a player takes a random action instead of the best one.</param>
	public void Tick(float delta, float[] p0Weights, float[] p1Weights, float p0Temperature = 0.0f, float p1Temperature = 0.0f, float epsilon = 0.0f)
	{
		ExecuteAgentDecisions(0, p0Weights, p0Temperature, epsilon);
		ExecuteAgentDecisions(1, p1Weights, p1Temperature, epsilon);

		StepMovement(delta);
		StepCombat(delta);
		StepProduction(delta);
	}

	private void ExecuteAgentDecisions(int playerIndex, float[] weights, float temperature, float epsilon)
	{
		if (weights == null || weights.Length == 0) return;

		_genreProvider.ScanAffordances(_world, playerIndex, _affordanceBuffer);
		var action = _policy.SelectAction(_affordanceBuffer, weights, epsilon, temperature, 1.0f, _random);

		if (action.HasValue)
		{
			_genreProvider.ExecuteAction(_world, playerIndex, action.Value, CustomActionCallback);
		}
	}

	private void StepMovement(float delta)
	{
		_world.Query(in MoveQuery, (Entity e, ref Position pos, ref MoveTo move) =>
		{
			Vector3 dir = move.Target - pos.Value;
			float dist = dir.Length();
			if (dist < 0.5f)
			{
				_world.Remove<MoveTo>(e);
			}
			else
			{
				float speed = _world.Has<MovementStats>(e) ? _world.Get<MovementStats>(e).Speed : 5.0f;
				pos.Value += Vector3.Normalize(dir) * MathF.Min(dist, speed * delta);
			}
		});
	}

	private void StepCombat(float delta)
	{
		_deadEntitiesBuffer.Clear();

		_world.Query(in AttackQuery, (Entity attacker, ref Position aPos, ref AttackTarget target, ref Attack atk) =>
		{
			if (!_world.IsAlive(target.Target) || _world.Has<Dead>(target.Target))
			{
				_world.Remove<AttackTarget>(attacker);
				return;
			}

			var tPos = _world.Get<Position>(target.Target).Value;
			float dist = Vector3.Distance(aPos.Value, tPos);

			if (dist > atk.Range)
			{
				_world.AddOrGet(attacker, new MoveTo(tPos));
			}
			else
			{
				_world.Remove<MoveTo>(attacker);
				if (_world.Has<Health>(target.Target))
				{
					ref var hp = ref _world.Get<Health>(target.Target);
					hp.CurrentHp -= atk.Damage * delta;
					if (hp.CurrentHp <= 0f)
					{
						_deadEntitiesBuffer.Add(target.Target);
					}
				}
			}
		});

		for (int i = 0; i < _deadEntitiesBuffer.Count; i++)
		{
			var deadEnt = _deadEntitiesBuffer[i];
			if (_world.IsAlive(deadEnt) && !_world.Has<Dead>(deadEnt))
			{
				_world.Add<Dead>(deadEnt);
			}
		}
	}

	private void StepProduction(float delta)
	{
		_world.Query(in ProductionQuery, (Entity bld, ref ProductionQueue q, ref UnitOwnerPlayer owner, ref Position pos) =>
		{
			if (q.Count > 0)
			{
				q.CurrentProgress += delta;
				if (q.CurrentProgress >= q.BuildTime)
				{
					q.CurrentProgress = 0f;
					q.RemoveAt(0);

					_world.Create(
						new Position(pos.Value + new Vector3(0, 0, 3f)),
						new Health(100f, 100f),
						new Attack(15f, 3f, 1f),
						new MovementStats(5f, 10f, 10f),
						new UnitOwnerPlayer(owner.PlayerIndex)
					);
				}
			}
		});
	}

	private int? CheckEarlyWinCondition(WinConditionEvaluator? winConditionEvaluator, float currentDuration)
	{
		if (winConditionEvaluator != null)
		{
			return winConditionEvaluator(_world, currentDuration);
		}

		int p0Alive = CountAliveUnits(0);
		int p1Alive = CountAliveUnits(1);

		if (p0Alive == 0 || p1Alive == 0)
		{
			return p0Alive > 0 ? 0 : (p1Alive > 0 ? 1 : -1);
		}

		return null;
	}

	private int EvaluateFinalWinner()
	{
		int finalP0Count = CountAliveUnits(0);
		int finalP1Count = CountAliveUnits(1);
		return finalP0Count > finalP1Count ? 0 : (finalP1Count > finalP0Count ? 1 : -1);
	}

	/// <summary>
	/// Plays the same seeded match twice and compares the two runs, so a change that makes a match depend on anything
	/// but its seed is reported instead of passing unnoticed.
	/// </summary>
	/// <param name="seed">The seed both runs start from.</param>
	/// <param name="weights">The weights both players decide by.</param>
	/// <param name="maxTicks">The longest match either run may play.</param>
	/// <param name="epsilon">The chance that a player takes a random action.</param>
	/// <returns>A report that states whether the runs matched, and what differed when they did not.</returns>
	public string VerifyDeterminism(int seed, float[] weights, int maxTicks = 500, float epsilon = 0.1f)
	{
		ulong firstDigest = RunSeededMatch(seed, weights, maxTicks, epsilon, out int firstWinner, out int firstTicks);
		ulong secondDigest = RunSeededMatch(seed, weights, maxTicks, epsilon, out int secondWinner, out int secondTicks);

		bool identical = firstDigest == secondDigest && firstWinner == secondWinner && firstTicks == secondTicks;
		if (identical)
		{
			return $"Determinism verified for seed {seed}: matching simulation digest {firstDigest:X16}, winner {firstWinner}, ticks {firstTicks}.";
		}

		return $"Determinism failed for seed {seed}: first digest {firstDigest:X16} (winner {firstWinner}, ticks {firstTicks}) differs from second digest {secondDigest:X16} (winner {secondWinner}, ticks {secondTicks}).";
	}

	private ulong RunSeededMatch(int seed, float[] weights, int maxTicks, float epsilon, out int winner, out int ticks)
	{
		_random.Reset(seed);
		SimulationMatchResult result = RunMatch(weights, weights, maxTicks, epsilon: epsilon);
		winner = result.WinnerPlayerIndex;
		ticks = result.TotalTicksExecuted;
		return MixDigest(ComputeWorldDigest(), (ulong)_random.DrawCount);
	}

	private ulong ComputeWorldDigest()
	{
		ulong digest = 14695981039346656037UL;
		_world.Query(in AliveUnitsQuery, (Entity entity, ref UnitOwnerPlayer owner) =>
		{
			digest = MixDigest(digest, (ulong)entity.Id);
			digest = MixDigest(digest, (ulong)(uint)owner.PlayerIndex);

			if (_world.Has<Position>(entity))
			{
				Vector3 position = _world.Get<Position>(entity).Value;
				digest = MixDigest(digest, BitConverter.SingleToUInt32Bits(position.X));
				digest = MixDigest(digest, BitConverter.SingleToUInt32Bits(position.Y));
				digest = MixDigest(digest, BitConverter.SingleToUInt32Bits(position.Z));
			}

			if (_world.Has<Health>(entity))
			{
				digest = MixDigest(digest, BitConverter.SingleToUInt32Bits(_world.Get<Health>(entity).CurrentHp));
			}
		});
		return digest;
	}

	private static ulong MixDigest(ulong digest, ulong value)
	{
		digest ^= value;
		digest *= 1099511628211UL;
		return digest;
	}

	/// <summary>Plays a whole match to a win or to the tick limit and reports how it ended.</summary>
	/// <param name="p0Weights">The weights the first player decides by, one per feature.</param>
	/// <param name="p1Weights">The weights the second player decides by, one per feature.</param>
	/// <param name="maxTicks">The most ticks the match may run before the remaining units decide it.</param>
	/// <param name="fixedDelta">The simulation step, in seconds.</param>
	/// <param name="winConditionEvaluator">The map's own win condition, or null to win by units left standing.</param>
	/// <param name="customInitializer">The initializer that fills the world, or null for the default two-base game.</param>
	/// <param name="p0Temperature">How randomly the first player chooses.</param>
	/// <param name="p1Temperature">How randomly the second player chooses.</param>
	/// <param name="genreProvider">The genre both bots decide by, or null to keep the runner's genre.</param>
	/// <param name="epsilon">The chance that a player takes a random action.</param>
	/// <returns>The winner, the tick count and the duration the match reached.</returns>
	public SimulationMatchResult RunMatch(
		float[] p0Weights,
		float[] p1Weights,
		int maxTicks = 1000,
		float fixedDelta = 0.1f,
		WinConditionEvaluator? winConditionEvaluator = null,
		MapSimulationInitializer? customInitializer = null,
		float p0Temperature = 0.0f,
		float p1Temperature = 0.0f,
		IAiGenreProvider? genreProvider = null,
		float epsilon = 0.0f)
	{
		if (genreProvider != null)
		{
			_genreProvider = genreProvider;
		}

		ResetGame(customInitializer);

		for (int tick = 0; tick < maxTicks; tick++)
		{
			Tick(fixedDelta, p0Weights, p1Weights, p0Temperature, p1Temperature, epsilon);

			float currentDuration = (tick + 1) * fixedDelta;
			int? winner = CheckEarlyWinCondition(winConditionEvaluator, currentDuration);

			if (winner.HasValue)
			{
				return new SimulationMatchResult
				{
					WinnerPlayerIndex = winner.Value,
					TotalTicksExecuted = tick + 1,
					MatchDurationSeconds = currentDuration,
					Player0UnitsBuilt = 0,
					Player1UnitsBuilt = 0
				};
			}
		}

		return new SimulationMatchResult
		{
			WinnerPlayerIndex = EvaluateFinalWinner(),
			TotalTicksExecuted = maxTicks,
			MatchDurationSeconds = maxTicks * fixedDelta,
			Player0UnitsBuilt = 0,
			Player1UnitsBuilt = 0
		};
	}

	/// <summary>Counts the units one player still has alive.</summary>
	/// <param name="playerIndex">The player to count for.</param>
	/// <returns>The number of living units the player owns.</returns>
	public int CountAliveUnits(int playerIndex)
	{
		int count = 0;
		_world.Query(in AliveUnitsQuery, (Entity e, ref UnitOwnerPlayer owner) =>
		{
			if (owner.PlayerIndex == playerIndex)
			{
				count++;
			}
		});
		return count;
	}
}
