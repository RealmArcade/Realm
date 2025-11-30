using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MemoryPack;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Stats;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;

namespace Realm.Ecs.Replication;

/// <summary>The kind of entity a replicated component is keyed by, which decides what a snapshot carries it against.</summary>
public enum ReplicatedScope : byte
{
	/// <summary>One component set for the world itself, keyed by the world entity.</summary>
	World = 0,

	/// <summary>One component set per player, keyed by the player entity.</summary>
	Player = 1,

	/// <summary>One component set per unit, keyed by the unit entity.</summary>
	Unit = 2
}

/// <summary>
///     One component change carried in a snapshot description: the key of the entity it belongs to, the component type
///     it carries, the replication scope that key is read in, and the component's payload bytes. A description states
///     only what changed since the one before it, so a component that did not change never appears here.
/// </summary>
[MemoryPackable]
public partial struct ComponentDelta
{
	/// <summary>The identifier of the entity the change belongs to, read in the scope this delta names.</summary>
	public int Key;
	/// <summary>The component type the payload carries, which selects the codec that reads it.</summary>
	public int ComponentTypeId;
	/// <summary>The replication scope the key is read in, from <see cref="ReplicatedScope" />.</summary>
	public byte Scope;
	/// <summary>The component payload, exactly as the codec for its type writes it.</summary>
	public byte[] Bytes;
}

/// <summary>Reads and writes one component type in the wire format a snapshot carries, and applies a payload on the receiving screen.</summary>
public interface IReplicatedComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	int ComponentTypeId { get; }

	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	string ComponentName { get; }

	/// <summary>The scope a key for this component is read in.</summary>
	ReplicatedScope Scope { get; }

	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	int SizeInBytes { get; }

	/// <summary>Writes the component the entity holds into the destination buffer.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination);

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity the component is written to.</param>
	/// <param name="source">The payload to read.</param>
	void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source);

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity the component is removed from.</param>
	void Remove(EcsWorld world, Entity entity);
}

/// <summary>A codec for a component that holds an entity reference, so a screen that numbers entities differently can point the reference at the right unit.</summary>
public interface INormalizingComponentCodec : IReplicatedComponentCodec
{
	/// <summary>
	///     Reads the server entity identifier a payload refers to, so a screen can resolve it before the payload is
	///     applied. A codec that holds no reference keeps the default and reports none.
	/// </summary>
	/// <param name="source">The payload to read.</param>
	/// <returns>The referenced entity identifier, or -1 when the payload holds no reference.</returns>
	int ReadReferencedServerEntityId(ReadOnlySpan<byte> source) => -1;

	/// <summary>
	///     Points the reference this component holds at the unit an identifier now names. It stands beside
	///     <see cref="IReplicatedComponentCodec.Apply" /> because a component that carries more than its reference - a
	///     build task carries the timings of the work beside the site - cannot be applied from a payload holding only
	///     the identifier, and applying the rest of it would state values this screen was never told.
	/// </summary>
	/// <param name="world">The world the referring unit lives in.</param>
	/// <param name="entity">The unit holding the component, which keeps every value it carries except the reference.</param>
	/// <param name="reference">The unit the reference resolves to now.</param>
	void Repoint(EcsWorld world, Entity entity, Entity reference) { }
}

/// <summary>Transfers the ReplicatedComponent component.</summary>
public class ReplicatedComponentCodec<T> : IReplicatedComponentCodec where T : unmanaged
{
	private readonly ReplicatedScope _scope;

	/// <summary>Creates the codec for a component that is replicated at the given scope.</summary>
	/// <param name="scope">The scope a key for this component is read in.</param>
	public ReplicatedComponentCodec(ReplicatedScope scope)
	{
		_scope = scope;
	}

	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<T>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => typeof(T).Name;
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => _scope;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => Unsafe.SizeOf<T>();

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<T>(entity)) return false;
		ref var component = ref world.Get<T>(entity);
		MemoryMarshal.Write(destination, in component);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		var value = MemoryMarshal.Read<T>(source);
		world.SetOrAdd(entity, in value);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<T>(entity)) return;
		world.Remove<T>(entity);
	}
}

/// <summary>Transfers the TagComponent component.</summary>
public class TagComponentCodec<T> : IReplicatedComponentCodec where T : unmanaged
{
	private readonly ReplicatedScope _scope;

	/// <summary>Creates the codec for a tag component that is replicated at the given scope.</summary>
	/// <param name="scope">The scope a key for this component is read in.</param>
	public TagComponentCodec(ReplicatedScope scope)
	{
		_scope = scope;
	}

	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<T>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => typeof(T).Name;
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => _scope;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => 1;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<T>(entity)) return false;
		destination[0] = 1;
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		if (source[0] != 0)
		{
			if (!world.Has<T>(entity)) world.Add<T>(entity, default);
		}
		else if (world.Has<T>(entity))
		{
			world.Remove<T>(entity);
		}
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<T>(entity)) return;
		world.Remove<T>(entity);
	}
}

/// <summary>Transfers the WorldState component.</summary>
public class WorldStateCodec : IReplicatedComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<WorldState>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(WorldState);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.World;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => 13;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<WorldState>(entity)) return false;
		ref var state = ref world.Get<WorldState>(entity);
		BitConverter.TryWriteBytes(destination.Slice(0, 4), state.GameElapsedTime);
		MemoryMarshal.Write(destination.Slice(4, 4), in state.TimeOfDayIndex);
		BitConverter.TryWriteBytes(destination.Slice(8, 4), state.TimeOfDayTimer);
		destination[12] = state.DayNightCycleEnabledByte;
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		float gameElapsedTime = BitConverter.ToSingle(source.Slice(0, 4));
		int timeOfDayIndex = MemoryMarshal.Read<int>(source.Slice(4, 4));
		float timeOfDayTimer = BitConverter.ToSingle(source.Slice(8, 4));
		byte dayNightCycleEnabled = source[12];

		if (world.Has<WorldState>(entity))
		{
			ref var state = ref world.Get<WorldState>(entity);
			state.GameElapsedTime = gameElapsedTime;
			state.TimeOfDayIndex = timeOfDayIndex;
			state.TimeOfDayTimer = timeOfDayTimer;
			state.DayNightCycleEnabledByte = dayNightCycleEnabled;
			return;
		}

		var created = new WorldState(gameElapsedTime, timeOfDayIndex, timeOfDayTimer, dayNightCycleEnabled != 0);
		created.DayNightCycleEnabledByte = dayNightCycleEnabled;
		world.Add(entity, created);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<WorldState>(entity)) return;
		world.Remove<WorldState>(entity);
	}
}

/// <summary>Transfers the PlayerTeam component.</summary>
public class PlayerTeamCodec : IReplicatedComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<PlayerTeam>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(PlayerTeam);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Player;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => sizeof(int) * 2;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<PlayerTeam>(entity)) return false;
		ref var team = ref world.Get<PlayerTeam>(entity);
		MemoryMarshal.Write(destination.Slice(0, sizeof(int)), in team.TeamIndex);
		MemoryMarshal.Write(destination.Slice(sizeof(int), sizeof(int)), in team.TeamNameStringId);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		int teamIndex = MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
		int teamNameStringId = MemoryMarshal.Read<int>(source.Slice(sizeof(int), sizeof(int)));
		if (world.Has<PlayerTeam>(entity))
		{
			ref var team = ref world.Get<PlayerTeam>(entity);
			team.TeamIndex = teamIndex;
			team.TeamNameStringId = teamNameStringId;
		}
		else
		{
			world.Add(entity, new PlayerTeam(teamIndex, teamNameStringId));
		}
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<PlayerTeam>(entity)) return;
		world.Remove<PlayerTeam>(entity);
	}
}

/// <summary>Transfers the AttackNumbers component.</summary>
public class AttackNumbersCodec : IReplicatedComponentCodec
{
	private const int FloatCount = 14;
	private const int PayloadSize = FloatCount * 4 + 1;

	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<Attack>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(Attack);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => PayloadSize;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Attack>(entity)) return false;
		ref var attack = ref world.Get<Attack>(entity);
		WriteFloat(destination, 0, attack.Damage);
		WriteFloat(destination, 4, attack.Range);
		WriteFloat(destination, 8, attack.Cooldown);
		WriteFloat(destination, 12, attack.DamageVariance);
		WriteFloat(destination, 16, attack.FlatArmorPenetration);
		WriteFloat(destination, 20, attack.PercentArmorPenetration);
		WriteFloat(destination, 24, attack.CritChance);
		WriteFloat(destination, 28, attack.CritMultiplier);
		WriteFloat(destination, 32, attack.SplashInnerRadius);
		WriteFloat(destination, 36, attack.SplashMediumRadius);
		WriteFloat(destination, 40, attack.SplashOuterRadius);
		WriteFloat(destination, 44, attack.SplashInnerRatio);
		WriteFloat(destination, 48, attack.SplashMediumRatio);
		WriteFloat(destination, 52, attack.SplashOuterRatio);
		destination[56] = attack.FriendlyFireByte;
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Attack>(entity)) return;
		ref var attack = ref world.Get<Attack>(entity);
		attack.Damage = ReadFloat(source, 0);
		attack.Range = ReadFloat(source, 4);
		attack.Cooldown = ReadFloat(source, 8);
		attack.DamageVariance = ReadFloat(source, 12);
		attack.FlatArmorPenetration = ReadFloat(source, 16);
		attack.PercentArmorPenetration = ReadFloat(source, 20);
		attack.CritChance = ReadFloat(source, 24);
		attack.CritMultiplier = ReadFloat(source, 28);
		attack.SplashInnerRadius = ReadFloat(source, 32);
		attack.SplashMediumRadius = ReadFloat(source, 36);
		attack.SplashOuterRadius = ReadFloat(source, 40);
		attack.SplashInnerRatio = ReadFloat(source, 44);
		attack.SplashMediumRatio = ReadFloat(source, 48);
		attack.SplashOuterRatio = ReadFloat(source, 52);
		attack.FriendlyFireByte = source[56];
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Attack>(entity)) return;
		world.Remove<Attack>(entity);
	}

	private static void WriteFloat(Span<byte> destination, int offset, float value)
	{
		BitConverter.TryWriteBytes(destination.Slice(offset, 4), value);
	}

	private static float ReadFloat(ReadOnlySpan<byte> source, int offset)
	{
		return BitConverter.ToSingle(source.Slice(offset, 4));
	}
}

/// <summary>Transfers the ResistanceNumbers component.</summary>
public class ResistanceNumbersCodec : IReplicatedComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<Resistances>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(Resistances);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => 8;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Resistances>(entity)) return false;
		ref var resistances = ref world.Get<Resistances>(entity);
		BitConverter.TryWriteBytes(destination.Slice(0, 4), resistances.Physical);
		BitConverter.TryWriteBytes(destination.Slice(4, 4), resistances.Magic);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Resistances>(entity)) return;
		ref var resistances = ref world.Get<Resistances>(entity);
		resistances.Physical = BitConverter.ToSingle(source.Slice(0, 4));
		resistances.Magic = BitConverter.ToSingle(source.Slice(4, 4));
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Resistances>(entity)) return;
		world.Remove<Resistances>(entity);
	}
}

/// <summary>Transfers the ConsumableAttachment component.</summary>
public class ConsumableAttachmentCodec : IReplicatedComponentCodec
{
	private const int PayloadSize = 12;

	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<ConsumableAttachment>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(ConsumableAttachment);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => PayloadSize;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<ConsumableAttachment>(entity)) return false;

		ref var attachment = ref world.Get<ConsumableAttachment>(entity);
		if (!attachment.HasDefinition) return false;

		int definitionStringId = attachment.DefinitionStringId;
		int slotGroupStringId = attachment.SlotGroupStringId;
		int purchasedByPlayer = attachment.PurchasedByPlayer;
		MemoryMarshal.Write(destination.Slice(0, 4), in definitionStringId);
		MemoryMarshal.Write(destination.Slice(4, 4), in slotGroupStringId);
		MemoryMarshal.Write(destination.Slice(8, 4), in purchasedByPlayer);
		return true;
	}

	/// <summary>
	///     Rebuilds what a unit carries. The identifiers are content hashes, so a peer renders the consumable it is told
	///     about without having registered its text itself, and no text crosses the wire.
	/// </summary>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var attachment = default(ConsumableAttachment);
		attachment.DefinitionStringId = MemoryMarshal.Read<int>(source.Slice(0, 4));
		attachment.SlotGroupStringId = MemoryMarshal.Read<int>(source.Slice(4, 4));
		attachment.PurchasedByPlayer = MemoryMarshal.Read<int>(source.Slice(8, 4));
		world.SetOrAdd(entity, in attachment);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<ConsumableAttachment>(entity)) return;
		world.Remove<ConsumableAttachment>(entity);
	}
}

/// <summary>Transfers the GroundLoot component.</summary>
public class GroundLootCodec : IReplicatedComponentCodec
{
	private const int PayloadSize = 4 + 4 + 4 + 4 + 4 + 1 + 4 + 12;

	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<GroundLoot>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(GroundLoot);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => PayloadSize;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<GroundLoot>(entity)) return false;

		ref var loot = ref world.Get<GroundLoot>(entity);
		int stringId = loot.StringId;
		int charges = loot.Charges;
		int ownerPlayerIndex = loot.OwnerPlayerIndex;
		MemoryMarshal.Write(destination.Slice(0, 4), in stringId);
		MemoryMarshal.Write(destination.Slice(4, 4), in charges);
		BitConverter.TryWriteBytes(destination.Slice(8, 4), loot.Lifetime);
		BitConverter.TryWriteBytes(destination.Slice(12, 4), loot.RemainingLifetime);
		BitConverter.TryWriteBytes(destination.Slice(16, 4), loot.PickupRadius);
		destination[20] = loot.AutoPickupByte;
		MemoryMarshal.Write(destination.Slice(21, 4), in ownerPlayerIndex);

		System.Numerics.Vector3 position = world.Has<Position>(entity) ? world.Get<Position>(entity).Value : System.Numerics.Vector3.Zero;
		BitConverter.TryWriteBytes(destination.Slice(25, 4), position.X);
		BitConverter.TryWriteBytes(destination.Slice(29, 4), position.Y);
		BitConverter.TryWriteBytes(destination.Slice(33, 4), position.Z);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var loot = world.Has<GroundLoot>(entity) ? world.Get<GroundLoot>(entity) : default;
		loot.UniqueId = entity.Id;
		loot.StringId = MemoryMarshal.Read<int>(source.Slice(0, 4));
		loot.Charges = MemoryMarshal.Read<int>(source.Slice(4, 4));
		loot.Lifetime = BitConverter.ToSingle(source.Slice(8, 4));
		loot.RemainingLifetime = BitConverter.ToSingle(source.Slice(12, 4));
		loot.PickupRadius = BitConverter.ToSingle(source.Slice(16, 4));
		loot.AutoPickupByte = source[20];
		loot.OwnerPlayerIndex = MemoryMarshal.Read<int>(source.Slice(21, 4));
		world.SetOrAdd(entity, in loot);

		var position = new Position(new System.Numerics.Vector3(
			BitConverter.ToSingle(source.Slice(25, 4)),
			BitConverter.ToSingle(source.Slice(29, 4)),
			BitConverter.ToSingle(source.Slice(33, 4))));
		world.SetOrAdd(entity, in position);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<GroundLoot>(entity)) return;
		world.Remove<GroundLoot>(entity);
	}
}

/// <summary>Transfers the AbsorbShield component.</summary>
public class AbsorbShieldCodec : INormalizingComponentCodec
{
	private const int SlotSize = 16;
	private const int PayloadSize = 1 + AbsorbShieldSlotArray.Capacity * SlotSize;

	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<AbsorbShield>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(AbsorbShield);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => PayloadSize;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<AbsorbShield>(entity)) return false;

		ref var shield = ref world.Get<AbsorbShield>(entity);
		int count = shield.Count < 0 ? 0 : (shield.Count > AbsorbShieldSlotArray.Capacity ? AbsorbShieldSlotArray.Capacity : shield.Count);
		destination[0] = (byte)count;

		for (int index = 0; index < AbsorbShieldSlotArray.Capacity; index++)
		{
			int offset = 1 + index * SlotSize;
			if (index >= count)
			{
				destination.Slice(offset, SlotSize).Clear();
				continue;
			}

			int sourceStringId = shield.Slots[index].SourceStringId;
			MemoryMarshal.Write(destination.Slice(offset, 4), in sourceStringId);
			BitConverter.TryWriteBytes(destination.Slice(offset + 4, 4), shield.Slots[index].Amount);
			BitConverter.TryWriteBytes(destination.Slice(offset + 8, 4), shield.Slots[index].Remaining);
			BitConverter.TryWriteBytes(destination.Slice(offset + 12, 4), shield.Slots[index].Duration);
		}

		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var shield = world.Has<AbsorbShield>(entity) ? world.Get<AbsorbShield>(entity) : default;
		shield.Clear();

		int count = source[0] > AbsorbShieldSlotArray.Capacity ? AbsorbShieldSlotArray.Capacity : source[0];
		for (int index = 0; index < count; index++)
		{
			int offset = 1 + index * SlotSize;
			shield.Slots[index] = new AbsorbShieldSlot
			{
				SourceStringId = MemoryMarshal.Read<int>(source.Slice(offset, 4)),
				Amount = BitConverter.ToSingle(source.Slice(offset + 4, 4)),
				Remaining = BitConverter.ToSingle(source.Slice(offset + 8, 4)),
				Duration = BitConverter.ToSingle(source.Slice(offset + 12, 4))
			};
		}

		shield.Count = count;
		world.SetOrAdd(entity, in shield);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<AbsorbShield>(entity)) return;
		world.Remove<AbsorbShield>(entity);
	}
}

/// <summary>Transfers the BuildTask component.</summary>
public class BuildTaskCodec : INormalizingComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<BuildTask>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(BuildTask);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => 12;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<BuildTask>(entity)) return false;
		ref var task = ref world.Get<BuildTask>(entity);
		int buildingEntityId = task.BuildingEntity.Id;
		MemoryMarshal.Write(destination.Slice(0, sizeof(int)), in buildingEntityId);
		BitConverter.TryWriteBytes(destination.Slice(4, 4), task.TotalBuildTime);
		BitConverter.TryWriteBytes(destination.Slice(8, 4), task.Progress);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		int buildingEntityId = MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
		float totalBuildTime = BitConverter.ToSingle(source.Slice(4, 4));
		float progress = BitConverter.ToSingle(source.Slice(8, 4));
		var task = new BuildTask(ReplicatedEntityReferences.Resolve(new Entity(buildingEntityId)), totalBuildTime)
		{
			Progress = progress
		};
		world.SetOrAdd(entity, in task);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<BuildTask>(entity)) return;
		world.Remove<BuildTask>(entity);
	}

	/// <summary>Reads the server entity identifier a payload refers to, so a screen can resolve it before the payload is applied.</summary>
	/// <param name="source">The payload to read.</param>
	/// <returns>The referenced entity identifier, or -1 when the payload holds no reference.</returns>
	public int ReadReferencedServerEntityId(ReadOnlySpan<byte> source)
	{
		return source.Length < sizeof(int) ? -1 : MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
	}

	/// <summary>Points the component's entity reference at the unit an identifier now names, and keeps every other value the component carries.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="reference">The unit the reference resolves to now.</param>
	public void Repoint(EcsWorld world, Entity entity, Entity reference)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<BuildTask>(entity)) return;

		ref var held = ref world.Get<BuildTask>(entity);
		var task = new BuildTask(reference, held.TotalBuildTime)
		{
			Progress = held.Progress
		};
		world.SetOrAdd(entity, in task);
	}
}

/// <summary>Transfers the RepairTask component.</summary>
public class RepairTaskCodec : INormalizingComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<RepairTask>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(RepairTask);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => 4;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<RepairTask>(entity)) return false;
		ref var task = ref world.Get<RepairTask>(entity);
		int buildingEntityId = task.BuildingEntity.Id;
		MemoryMarshal.Write(destination.Slice(0, sizeof(int)), in buildingEntityId);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		int buildingEntityId = MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
		world.SetOrAdd(entity, new RepairTask(ReplicatedEntityReferences.Resolve(new Entity(buildingEntityId))));
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<RepairTask>(entity)) return;
		world.Remove<RepairTask>(entity);
	}

	/// <summary>Reads the server entity identifier a payload refers to, so a screen can resolve it before the payload is applied.</summary>
	/// <param name="source">The payload to read.</param>
	/// <returns>The referenced entity identifier, or -1 when the payload holds no reference.</returns>
	public int ReadReferencedServerEntityId(ReadOnlySpan<byte> source)
	{
		return source.Length < sizeof(int) ? -1 : MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
	}

	/// <summary>Points the component's entity reference at the unit an identifier now names, and keeps every other value the component carries.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="reference">The unit the reference resolves to now.</param>
	public void Repoint(EcsWorld world, Entity entity, Entity reference)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<RepairTask>(entity)) return;
		world.SetOrAdd(entity, new RepairTask(reference));
	}
}

/// <summary>Transfers the Gatherer component.</summary>
public class GathererCodec : INormalizingComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<Gatherer>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(Gatherer);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => 16;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Gatherer>(entity)) return false;

		ref var gather = ref world.Get<Gatherer>(entity);
		int targetEntityId = gather.TargetEntity.Id;
		MemoryMarshal.Write(destination.Slice(0, sizeof(int)), in targetEntityId);
		MemoryMarshal.Write(destination.Slice(4, sizeof(int)), in gather.ResourceTypeStringId);
		MemoryMarshal.Write(destination.Slice(8, sizeof(int)), in gather.ItemStringId);
		destination[12] = gather.ReturningToBaseByte;
		destination[13] = 0;
		destination[14] = 0;
		destination[15] = 0;
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		int targetEntityId = MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
		var gather = new Gatherer
		{
			TargetEntity = ReplicatedEntityReferences.Resolve(new Entity(targetEntityId)),
			ResourceTypeStringId = MemoryMarshal.Read<int>(source.Slice(4, sizeof(int))),
			ItemStringId = MemoryMarshal.Read<int>(source.Slice(8, sizeof(int))),
			ReturningToBase = source[12] != 0
		};
		world.SetOrAdd(entity, in gather);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Gatherer>(entity)) return;
		world.Remove<Gatherer>(entity);
	}

	/// <summary>Reads the server entity identifier a payload refers to, so a screen can resolve it before the payload is applied.</summary>
	/// <param name="source">The payload to read.</param>
	/// <returns>The referenced entity identifier, or -1 when the payload holds no reference.</returns>
	public int ReadReferencedServerEntityId(ReadOnlySpan<byte> source)
	{
		return source.Length < sizeof(int) ? -1 : MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
	}

	/// <summary>Points the component's entity reference at the unit an identifier now names, and keeps every other value the component carries.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="reference">The unit the reference resolves to now.</param>
	public void Repoint(EcsWorld world, Entity entity, Entity reference)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Gatherer>(entity)) return;

		ref var held = ref world.Get<Gatherer>(entity);
		held.TargetEntity = reference;
	}
}

/// <summary>Transfers the Follow component.</summary>
public class FollowCodec : INormalizingComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<Follow>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(Follow);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => sizeof(int);

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Follow>(entity)) return false;
		ref var follow = ref world.Get<Follow>(entity);
		int targetEntityId = follow.Target.Id;
		MemoryMarshal.Write(destination.Slice(0, sizeof(int)), in targetEntityId);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		int targetEntityId = MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
		var follow = new Follow(ReplicatedEntityReferences.Resolve(new Entity(targetEntityId)));
		world.SetOrAdd(entity, in follow);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Follow>(entity)) return;
		world.Remove<Follow>(entity);
	}

	/// <summary>Reads the server entity identifier a payload refers to, so a screen can resolve it before the payload is applied.</summary>
	/// <param name="source">The payload to read.</param>
	/// <returns>The referenced entity identifier, or -1 when the payload holds no reference.</returns>
	public int ReadReferencedServerEntityId(ReadOnlySpan<byte> source)
	{
		return source.Length < sizeof(int) ? -1 : MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
	}

	/// <summary>Points the component's entity reference at the unit an identifier now names, and keeps every other value the component carries.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="reference">The unit the reference resolves to now.</param>
	public void Repoint(EcsWorld world, Entity entity, Entity reference)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Follow>(entity)) return;

		var follow = new Follow(reference);
		world.SetOrAdd(entity, in follow);
	}
}

/// <summary>Transfers the AttackTarget component.</summary>
public class AttackTargetCodec : INormalizingComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<AttackTarget>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(AttackTarget);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => sizeof(int);

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<AttackTarget>(entity)) return false;
		ref var target = ref world.Get<AttackTarget>(entity);
		int targetEntityId = target.Target.Id;
		MemoryMarshal.Write(destination.Slice(0, sizeof(int)), in targetEntityId);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		int targetEntityId = MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
		var target = new AttackTarget(ReplicatedEntityReferences.Resolve(new Entity(targetEntityId)));
		world.SetOrAdd(entity, in target);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<AttackTarget>(entity)) return;
		world.Remove<AttackTarget>(entity);
	}

	/// <summary>Reads the server entity identifier a payload refers to, so a screen can resolve it before the payload is applied.</summary>
	/// <param name="source">The payload to read.</param>
	/// <returns>The referenced entity identifier, or -1 when the payload holds no reference.</returns>
	public int ReadReferencedServerEntityId(ReadOnlySpan<byte> source)
	{
		return source.Length < sizeof(int) ? -1 : MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
	}

	/// <summary>Points the component's entity reference at the unit an identifier now names, and keeps every other value the component carries.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="reference">The unit the reference resolves to now.</param>
	public void Repoint(EcsWorld world, Entity entity, Entity reference)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<AttackTarget>(entity)) return;

		var target = new AttackTarget(reference);
		world.SetOrAdd(entity, in target);
	}
}

/// <summary>Transfers the LastAttacker component.</summary>
public class LastAttackerCodec : INormalizingComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<LastAttacker>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(LastAttacker);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => sizeof(int);

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<LastAttacker>(entity)) return false;
		ref var attacker = ref world.Get<LastAttacker>(entity);
		int attackerEntityId = attacker.Value.Id;
		MemoryMarshal.Write(destination.Slice(0, sizeof(int)), in attackerEntityId);
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		int attackerEntityId = MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
		var attacker = new LastAttacker(ReplicatedEntityReferences.Resolve(new Entity(attackerEntityId)));
		world.SetOrAdd(entity, in attacker);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<LastAttacker>(entity)) return;
		world.Remove<LastAttacker>(entity);
	}

	/// <summary>Reads the server entity identifier a payload refers to, so a screen can resolve it before the payload is applied.</summary>
	/// <param name="source">The payload to read.</param>
	/// <returns>The referenced entity identifier, or -1 when the payload holds no reference.</returns>
	public int ReadReferencedServerEntityId(ReadOnlySpan<byte> source)
	{
		return source.Length < sizeof(int) ? -1 : MemoryMarshal.Read<int>(source.Slice(0, sizeof(int)));
	}

	/// <summary>Points the component's entity reference at the unit an identifier now names, and keeps every other value the component carries.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="reference">The unit the reference resolves to now.</param>
	public void Repoint(EcsWorld world, Entity entity, Entity reference)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<LastAttacker>(entity)) return;

		var attacker = new LastAttacker(reference);
		world.SetOrAdd(entity, in attacker);
	}
}

/// <summary>Transfers the Patrol component.</summary>
public class PatrolCodec : IReplicatedComponentCodec
{
	/// <summary>The wire identifier of the component this codec reads and writes.</summary>
	public int ComponentTypeId => ComponentType<Patrol>.Id;
	/// <summary>The component name, which the wire table hash and the diagnostics report.</summary>
	public string ComponentName => nameof(Patrol);
	/// <summary>The scope a key for this component is read in.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;
	/// <summary>The payload size this codec writes, in bytes, which the snapshot reserves before it is written.</summary>
	public int SizeInBytes => 25;

	/// <summary>Writes the component the entity holds into the destination buffer, in the layout this codec reads back.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="destination">The buffer the payload is written into.</param>
	/// <returns>Whether the entity carries the component, so false means nothing was written.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Patrol>(entity)) return false;
		ref var patrol = ref world.Get<Patrol>(entity);
		MemoryMarshal.Write(destination.Slice(0, 12), in patrol.PointA);
		MemoryMarshal.Write(destination.Slice(12, 12), in patrol.PointB);
		destination[24] = patrol.GoingToBByte;
		return true;
	}

	/// <summary>Reads a payload into the entity's component, adding the component when the entity does not carry it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;
		var patrol = new Patrol
		{
			PointA = MemoryMarshal.Read<System.Numerics.Vector3>(source.Slice(0, 12)),
			PointB = MemoryMarshal.Read<System.Numerics.Vector3>(source.Slice(12, 12)),
			GoingToBByte = source[24]
		};
		world.SetOrAdd(entity, in patrol);
	}

	/// <summary>Removes the component from the entity, which is what a payload reporting the component gone means.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that holds the component.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Patrol>(entity)) return;
		world.Remove<Patrol>(entity);
	}
}

/// <summary>
///     The registry of every replicated component, one codec per component type, which together define the wire
///     vocabulary of a snapshot. A registered codec states how a component reaches a screen; nothing is replicated
///     unless it is registered here.
/// </summary>
public static class ReplicatedComponents
{
	private static readonly List<IReplicatedComponentCodec> _codecs = new();

	static ReplicatedComponents()
	{
		Register(new WorldStateCodec());
		Register(new ReplicatedComponentCodec<PlayerPopulation>(ReplicatedScope.Player));
		Register(new ReplicatedComponentCodec<PlayerResources>(ReplicatedScope.Player));
		Register(new ReplicatedComponentCodec<PlayerUpgrades>(ReplicatedScope.Player));
		Register(new SpellCooldownsCodec());
		Register(new CooldownsCodec());
		Register(new ReplicatedComponentCodec<ConstructionState>(ReplicatedScope.Unit));
		Register(new BuildTaskCodec());
		Register(new GathererCodec());
		Register(new ReplicatedComponentCodec<BuildQueue>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<MoveTo>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<AttackMove>(ReplicatedScope.Unit));
		Register(new FollowCodec());
		Register(new TagComponentCodec<HoldPosition>(ReplicatedScope.Unit));
		Register(new PatrolCodec());
		Register(new ReplicatedComponentCodec<WaypointQueue>(ReplicatedScope.Unit));
		Register(new AttackTargetCodec());
		Register(new LastAttackerCodec());
		Register(new ReplicatedComponentCodec<CombatTargeting>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<AutoCombatState>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<Realm.Ecs.Components.Abilities.AutoCastState>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<CombatAlertState>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<UnitAttributes>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<UnitBaseStats>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<DerivedCombatStats>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<Stats>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<HealthStat>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<MovementSpeed>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<AttackSpeedStat>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<Inventory>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<SoulboundItems>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<IncludeInDefaultHotkeySelection>(ReplicatedScope.Unit));
		Register(new ConsumableAttachmentCodec());
		Register(new ReplicatedComponentCodec<RallyPoint>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<ResourceNode>(ReplicatedScope.Unit));
		Register(new GroundLootCodec());
		Register(new AbsorbShieldCodec());
		Register(new BuffsCodec());
		Register(new BuffStateCodec());
		Register(new ModifierStateCodec());
		Register(new ReplicatedComponentCodec<AbilityState>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<ScriptZonesState>(ReplicatedScope.World));
		Register(new ReplicatedComponentCodec<ScriptPlayersState>(ReplicatedScope.World));
		Register(new ReplicatedComponentCodec<PlayerRelationshipMatrix>(ReplicatedScope.World));
		Register(new ReplicatedComponentCodec<ProductionQueue>(ReplicatedScope.Unit));
		Register(new PlayerTeamCodec());
		Register(new ReplicatedComponentCodec<Mana>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<MovementStats>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<ModelScale>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<CollisionRadius>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<SelectionRadius>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<CollisionScale>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<Level>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<Experience>(ReplicatedScope.Unit));
		Register(new AttackNumbersCodec());
		Register(new ResistanceNumbersCodec());
		Register(new TagComponentCodec<Invulnerable>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<CommandsFrozen>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<PlayerOrdersLocked>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<StandardCommandsHidden>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<AnimationsFrozen>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<OverheadBarsHidden>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<OverheadBadge>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<SpellImmune>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<UnderConstruction>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<Dormant>(ReplicatedScope.Unit));
		Register(new TagComponentCodec<RepairableBuilding>(ReplicatedScope.Unit));
		Register(new ReplicatedComponentCodec<RepairWorker>(ReplicatedScope.Unit));
		Register(new RepairTaskCodec());
	}

	/// <summary>Adds a codec to the registry. A second codec for a component type that is already registered is ignored, so registering twice is safe.</summary>
	/// <param name="codec">The codec to register.</param>
	public static void Register(IReplicatedComponentCodec codec)
	{
		for (int i = 0; i < _codecs.Count; i++)
		{
			if (_codecs[i].ComponentTypeId == codec.ComponentTypeId) return;
		}
		_codecs.Add(codec);
	}

	/// <summary>Every registered codec, in registration order.</summary>
	public static IReadOnlyList<IReplicatedComponentCodec> All => _codecs;

	/// <summary>Folds the registered component names, identifiers, scopes and unit slots into one hash, so two screens can tell they agree on the wire table before a snapshot is read.</summary>
	/// <returns>The hash as eight hexadecimal digits.</returns>
	public static string ComputeWireTableHash()
	{
		uint hash = ReplicatedStateFingerprint.Seed;
		IReadOnlyList<IReplicatedComponentCodec> codecs = _codecs;
		for (int index = 0; index < codecs.Count; index++)
		{
			IReplicatedComponentCodec codec = codecs[index];
			hash = ReplicatedStateFingerprint.Combine(hash, codec.ComponentName);
			hash = ReplicatedStateFingerprint.Combine(hash, codec.ComponentTypeId);
			hash = ReplicatedStateFingerprint.Combine(hash, (int)codec.Scope);
		}

		IReadOnlyList<IReplicatedComponentCodec> slots = ReplicatedUnitComponentSlots.Slots;
		hash = ReplicatedStateFingerprint.Combine(hash, slots.Count);
		for (int index = 0; index < slots.Count; index++)
		{
			hash = ReplicatedStateFingerprint.Combine(hash, slots[index].ComponentTypeId);
		}

		return hash.ToString("x8");
	}

	/// <summary>Finds the codec for a component type.</summary>
	/// <param name="componentTypeId">The wire identifier of the component type.</param>
	/// <returns>The codec, or null when the type is not replicated.</returns>
	public static IReplicatedComponentCodec? Find(int componentTypeId)
	{
		for (int i = 0; i < _codecs.Count; i++)
		{
			if (_codecs[i].ComponentTypeId == componentTypeId) return _codecs[i];
		}
		return null;
	}
}

/// <summary>
///     The unit scoped codecs in slot order. A unit's presence bits and payload slots are addressed by this order, so it
///     must be identical on every screen; more unit scoped components than there are bits are refused at startup rather
///     than silently dropped.
/// </summary>
public static class ReplicatedUnitComponentSlots
{
	public const int SlotCount = 64;

	private static readonly List<IReplicatedComponentCodec> _slots = new();
	private static readonly Dictionary<int, int> _slotByComponentTypeId = new();

	static ReplicatedUnitComponentSlots()
	{
		IReadOnlyList<IReplicatedComponentCodec> codecs = ReplicatedComponents.All;
		for (int index = 0; index < codecs.Count; index++)
		{
			var codec = codecs[index];
			if (codec.Scope != ReplicatedScope.Unit) continue;

			_slotByComponentTypeId[codec.ComponentTypeId] = _slots.Count;
			_slots.Add(codec);
		}

		if (_slots.Count > SlotCount)
		{
			throw new InvalidOperationException($"{_slots.Count} unit-scoped replicated components do not fit in {SlotCount} presence bits, so a peer could not tell a component it holds from one the authority does not have.");
		}
	}

	/// <summary>The unit scoped codecs, in the slot order every screen reads.</summary>
	public static IReadOnlyList<IReplicatedComponentCodec> Slots => _slots;

	/// <summary>Finds the slot a unit scoped component type occupies in a unit's payload.</summary>
	/// <param name="componentTypeId">The wire identifier of the component type.</param>
	/// <param name="slot">The slot the type occupies, when it has one.</param>
	/// <returns>Whether the component type occupies a unit slot.</returns>
	public static bool TryGetSlot(int componentTypeId, out int slot) => _slotByComponentTypeId.TryGetValue(componentTypeId, out slot);
}

/// <summary>
///     The hash two screens compare to tell they hold the same replicated state. It is FNV-1a folded in the same order
///     on both sides, so a component that reaches one screen and not the other shows up as a different value.
/// </summary>
public static class ReplicatedStateFingerprint
{
	public const uint Seed = 2166136261u;

	/// <summary>Folds one integer into the hash, byte by byte, so the result never depends on the machine.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static uint Combine(uint hash, int value)
	{
		unchecked
		{
			for (int i = 0; i < 4; i++)
			{
				hash ^= (byte)(value >> (i * 8));
				hash *= 16777619u;
			}
			return hash;
		}
	}

	/// <summary>Folds raw payload bytes into the hash.</summary>
	public static uint Combine(uint hash, ReadOnlySpan<byte> bytes)
	{
		unchecked
		{
			for (int i = 0; i < bytes.Length; i++)
			{
				hash ^= bytes[i];
				hash *= 16777619u;
			}
			return hash;
		}
	}

	/// <summary>Folds a string into the hash one UTF-16 character at a time, so the value hashes the same on every screen.</summary>
	public static uint Combine(uint hash, string? value)
	{
		if (string.IsNullOrEmpty(value)) return Combine(hash, 0);
		unchecked
		{
			for (int i = 0; i < value.Length; i++)
			{
				hash ^= (byte)value[i];
				hash *= 16777619u;
				hash ^= (byte)(value[i] >> 8);
				hash *= 16777619u;
			}
			return hash;
		}
	}

	/// <summary>Folds the identity of a cold payload, its scope, key, kind, role and content, into the hash.</summary>
	public static uint CombineColdPayload(uint hash, int scope, int key, int kind, int role, int contentId)
	{
		hash = Combine(hash, 7);
		hash = Combine(hash, scope);
		hash = Combine(hash, key);
		hash = Combine(hash, kind);
		hash = Combine(hash, role);
		return Combine(hash, contentId);
	}

	/// <summary>Folds the weather a world currently runs into the hash, and leaves the hash untouched when the world carries no weather.</summary>
	public static uint CombineWeatherState(uint hash, EcsWorld world, Entity worldEntity)
	{
		if (world == null || worldEntity == Entity.Null || !world.IsAlive(worldEntity) || !world.Has<WeatherState>(worldEntity)) return hash;

		var weather = world.Get<WeatherState>(worldEntity);
		hash = Combine(hash, 6);
		return Combine(hash, (int)weather.Type);
	}
}
