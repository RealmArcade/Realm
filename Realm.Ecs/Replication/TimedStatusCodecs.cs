using System;
using System.Runtime.InteropServices;
using Realm.Ecs.Components.Core;

namespace Realm.Ecs.Replication;

/// <summary>
///     The wire layout shared by every replicated timed-status component: a leading slot count followed by up to
///     <see cref="MaxReplicatedSlots" /> slots of a status string identifier and two quantized timers. Cooldowns, spell
///     cooldowns, buffs and buff states all travel in this one shape, so a single reader and writer cover them all.
/// </summary>
public static class TimedStatusPayload
{
	public const int MaxReplicatedSlots = 8;
	public const int SlotSizeInBytes = 12;
	public const int SizeInBytes = 1 + (MaxReplicatedSlots * SlotSizeInBytes);
	public const float RemainingQuantumSeconds = 0.1f;

	/// <summary>
	///     Rounds a remaining time to the shared quantum, so the authority and every client write the same value instead of
	///     a float that differs in its last bits.
	/// </summary>
	/// <param name="value">The remaining seconds to quantize.</param>
	/// <returns>The remaining seconds rounded to the nearest quantum.</returns>
	public static float QuantizeRemaining(float value)
	{
		return MathF.Round(value / RemainingQuantumSeconds) * RemainingQuantumSeconds;
	}

	/// <summary>
	///     Writes the live slots into the destination buffer and stores how many it wrote in the first byte. Slots that ran
	///     out or carry no status are skipped, and the extra slots stay cleared, so a client never reads a stale timer.
	/// </summary>
	/// <param name="slots">The slots to copy from.</param>
	/// <param name="count">How many slots of the source array are in use.</param>
	/// <param name="destination">The buffer that receives the payload.</param>
	public static void Write(ReadOnlySpan<BuffSlot> slots, int count, Span<byte> destination)
	{
		destination.Clear();
		int written = 0;
		for (int index = 0; index < count && written < MaxReplicatedSlots; index++)
		{
			var slot = slots[index];
			float remaining = QuantizeRemaining(slot.Remaining);
			if (remaining <= 0f || slot.StatusStringId == 0) continue;

			float duration = QuantizeRemaining(slot.Duration);
			int offset = 1 + (written * SlotSizeInBytes);
			MemoryMarshal.Write(destination.Slice(offset, sizeof(int)), in slot.StatusStringId);
			MemoryMarshal.Write(destination.Slice(offset + 4, sizeof(float)), in remaining);
			MemoryMarshal.Write(destination.Slice(offset + 8, sizeof(float)), in duration);
			written++;
		}

		destination[0] = (byte)written;
	}

	/// <summary>
	///     Replaces the slot array with the slots the payload carries, so the receiving process holds exactly the timers the
	///     authority sent and none of the ones it had before.
	/// </summary>
	/// <param name="source">The payload to read.</param>
	/// <param name="slots">The slot array that receives the entries.</param>
	/// <param name="count">Receives how many slots the payload held.</param>
	public static void Apply(ReadOnlySpan<byte> source, ref BuffSlotArray slots, ref int count)
	{
		slots = default;
		count = 0;

		int written = Math.Min((int)source[0], MaxReplicatedSlots);
		for (int index = 0; index < written; index++)
		{
			int offset = 1 + (index * SlotSizeInBytes);
			slots[index] = new BuffSlot
			{
				StatusStringId = MemoryMarshal.Read<int>(source.Slice(offset, sizeof(int))),
				Remaining = MemoryMarshal.Read<float>(source.Slice(offset + 4, sizeof(float))),
				Duration = MemoryMarshal.Read<float>(source.Slice(offset + 8, sizeof(float)))
			};
		}

		count = written;
	}
}

/// <summary>
///     Replicates the ability cooldowns of a unit as timed-status slots. It belongs to the unit that owns the abilities, so
///     only the players who can see that unit receive them.
/// </summary>
public class CooldownsCodec : INormalizingComponentCodec
{
	/// <summary>The component this codec carries, as the shared type identifier the wire uses.</summary>
	public int ComponentTypeId => ComponentType<Cooldowns>.Id;

	/// <summary>The name used in logs and verifier output.</summary>
	public string ComponentName => nameof(Cooldowns);

	/// <summary>Cooldowns follow the unit, so a player only receives them for units it can see.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;

	/// <summary>The payload size in bytes, fixed by <see cref="TimedStatusPayload" />.</summary>
	public int SizeInBytes => TimedStatusPayload.SizeInBytes;

	/// <summary>Writes the cooldown slots of an entity, and reports false when the entity has none to send.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity whose cooldowns are written.</param>
	/// <param name="destination">The buffer that receives the payload.</param>
	/// <returns>Whether the entity carried cooldowns.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Cooldowns>(entity)) return false;

		ref var cooldowns = ref world.Get<Cooldowns>(entity);
		TimedStatusPayload.Write(cooldowns.Slots, cooldowns.Count, destination);
		return true;
	}

	/// <summary>Applies a received payload, adding the component when the entity does not have it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that receives the cooldowns.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var cooldowns = world.Has<Cooldowns>(entity) ? world.Get<Cooldowns>(entity) : default;
		TimedStatusPayload.Apply(source, ref cooldowns.Slots, ref cooldowns.Count);
		world.SetOrAdd(entity, in cooldowns);
	}

	/// <summary>Removes the component, which a snapshot compaction or a replicated removal asks for.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that loses its cooldowns.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Cooldowns>(entity)) return;
		world.Remove<Cooldowns>(entity);
	}
}

/// <summary>
///     Replicates the per-player spell cooldowns. They belong to the player rather than to a unit, so every client
///     receives them even when it cannot see the units that cast the spells.
/// </summary>
public class SpellCooldownsCodec : INormalizingComponentCodec
{
	/// <summary>The component this codec carries, as the shared type identifier the wire uses.</summary>
	public int ComponentTypeId => ComponentType<SpellCooldowns>.Id;

	/// <summary>The name used in logs and verifier output.</summary>
	public string ComponentName => nameof(SpellCooldowns);

	/// <summary>Spell cooldowns follow the player, so they are replicated to every client.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Player;

	/// <summary>The payload size in bytes, fixed by <see cref="TimedStatusPayload" />.</summary>
	public int SizeInBytes => TimedStatusPayload.SizeInBytes;

	/// <summary>Writes the spell cooldown slots of a player entity, and reports false when it has none to send.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The player entity whose spell cooldowns are written.</param>
	/// <param name="destination">The buffer that receives the payload.</param>
	/// <returns>Whether the entity carried spell cooldowns.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<SpellCooldowns>(entity)) return false;

		ref var cooldowns = ref world.Get<SpellCooldowns>(entity);
		TimedStatusPayload.Write(cooldowns.Slots, cooldowns.Count, destination);
		return true;
	}

	/// <summary>Applies a received payload, adding the component when the player does not have it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The player entity that receives the cooldowns.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var cooldowns = world.Has<SpellCooldowns>(entity) ? world.Get<SpellCooldowns>(entity) : default;
		TimedStatusPayload.Apply(source, ref cooldowns.Slots, ref cooldowns.Count);
		world.SetOrAdd(entity, in cooldowns);
	}

	/// <summary>Removes the component, which a snapshot compaction or a replicated removal asks for.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The player entity that loses its spell cooldowns.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<SpellCooldowns>(entity)) return;
		world.Remove<SpellCooldowns>(entity);
	}
}

/// <summary>
///     Replicates the buffs of a unit as timed-status slots. A buff is the effect an applied ability leaves on the unit, and
///     each slot carries the status it shows and the timers that run it out.
/// </summary>
public class BuffsCodec : INormalizingComponentCodec
{
	/// <summary>The component this codec carries, as the shared type identifier the wire uses.</summary>
	public int ComponentTypeId => ComponentType<Buffs>.Id;

	/// <summary>The name used in logs and verifier output.</summary>
	public string ComponentName => nameof(Buffs);

	/// <summary>Buffs follow the unit, so a player only receives them for units it can see.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;

	/// <summary>The payload size in bytes, fixed by <see cref="TimedStatusPayload" />.</summary>
	public int SizeInBytes => TimedStatusPayload.SizeInBytes;

	/// <summary>Writes the buff slots of an entity, and reports false when the entity has none to send.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity whose buffs are written.</param>
	/// <param name="destination">The buffer that receives the payload.</param>
	/// <returns>Whether the entity carried buffs.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Buffs>(entity)) return false;

		ref var buffs = ref world.Get<Buffs>(entity);
		TimedStatusPayload.Write(buffs.Slots, buffs.Count, destination);
		return true;
	}

	/// <summary>Applies a received payload, adding the component when the entity does not have it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that receives the buffs.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var buffs = world.Has<Buffs>(entity) ? world.Get<Buffs>(entity) : default;
		TimedStatusPayload.Apply(source, ref buffs.Slots, ref buffs.Count);
		world.SetOrAdd(entity, in buffs);
	}

	/// <summary>Removes the component, which a snapshot compaction or a replicated removal asks for.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that loses its buffs.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<Buffs>(entity)) return;
		world.Remove<Buffs>(entity);
	}
}

/// <summary>
///     Replicates the buff state of a unit: the timed slots a client needs to show what is active on the unit and for how
///     long. It is kept apart from <see cref="Buffs" /> because the state is presentation data the client only reads.
/// </summary>
public class BuffStateCodec : INormalizingComponentCodec
{
	/// <summary>The component this codec carries, as the shared type identifier the wire uses.</summary>
	public int ComponentTypeId => ComponentType<BuffState>.Id;

	/// <summary>The name used in logs and verifier output.</summary>
	public string ComponentName => nameof(BuffState);

	/// <summary>Buff state follows the unit, so a player only receives it for units it can see.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;

	/// <summary>The payload size in bytes, fixed by <see cref="TimedStatusPayload" />.</summary>
	public int SizeInBytes => TimedStatusPayload.SizeInBytes;

	/// <summary>Writes the buff state slots of an entity, and reports false when the entity has none to send.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity whose buff state is written.</param>
	/// <param name="destination">The buffer that receives the payload.</param>
	/// <returns>Whether the entity carried buff state.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<BuffState>(entity)) return false;

		ref var buffState = ref world.Get<BuffState>(entity);
		TimedStatusPayload.Write(buffState.Slots, buffState.Count, destination);
		return true;
	}

	/// <summary>Applies a received payload, adding the component when the entity does not have it yet.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that receives the buff state.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var buffState = world.Has<BuffState>(entity) ? world.Get<BuffState>(entity) : default;
		TimedStatusPayload.Apply(source, ref buffState.Slots, ref buffState.Count);
		world.SetOrAdd(entity, in buffState);
	}

	/// <summary>Removes the component, which a snapshot compaction or a replicated removal asks for.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that loses its buff state.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<BuffState>(entity)) return;
		world.Remove<BuffState>(entity);
	}
}

/// <summary>
///     Replicates the stat modifiers applied to a unit. Unlike the other timed statuses these slots carry no timers, so the
///     codec writes the modifier records whole and lets the client compute the stats they add.
/// </summary>
public class ModifierStateCodec : INormalizingComponentCodec
{
	public const int MaxReplicatedModifiers = 8;
	private static readonly int SlotSizeInBytes = System.Runtime.CompilerServices.Unsafe.SizeOf<Realm.Ecs.Components.Stats.StatModifier>();
	private static readonly int SizeInBytesValue = 1 + (MaxReplicatedModifiers * SlotSizeInBytes);

	/// <summary>The component this codec carries, as the shared type identifier the wire uses.</summary>
	public int ComponentTypeId => ComponentType<ModifierState>.Id;

	/// <summary>The name used in logs and verifier output.</summary>
	public string ComponentName => nameof(ModifierState);

	/// <summary>Modifiers follow the unit, so a player only receives them for units it can see.</summary>
	public ReplicatedScope Scope => ReplicatedScope.Unit;

	/// <summary>The payload size in bytes, which follows the size of one modifier record.</summary>
	public int SizeInBytes => SizeInBytesValue;

	/// <summary>
	///     Writes the modifier slots of an entity. Only the first <see cref="MaxReplicatedModifiers" /> are sent, because the
	///     payload has one fixed slot per modifier.
	/// </summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity whose modifiers are written.</param>
	/// <param name="destination">The buffer that receives the payload.</param>
	/// <returns>Whether the entity carried modifiers.</returns>
	public bool TryWrite(EcsWorld world, Entity entity, Span<byte> destination)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<ModifierState>(entity)) return false;

		destination.Clear();
		ref var state = ref world.Get<ModifierState>(entity);
		int written = Math.Min(state.Count, MaxReplicatedModifiers);
		for (int index = 0; index < written; index++)
		{
			var modifier = state.Slots[index];
			int offset = 1 + (index * SlotSizeInBytes);
			MemoryMarshal.Write(destination.Slice(offset, SlotSizeInBytes), in modifier);
		}

		destination[0] = (byte)written;
		return true;
	}

	/// <summary>
	///     Replaces the modifier slots of an entity with the ones the payload carries. The existing slots are cleared first,
	///     so a modifier the authority dropped does not stay on the client.
	/// </summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that receives the modifiers.</param>
	/// <param name="source">The payload to read.</param>
	public void Apply(EcsWorld world, Entity entity, ReadOnlySpan<byte> source)
	{
		if (world == null || !world.IsAlive(entity)) return;

		var state = world.Has<ModifierState>(entity) ? world.Get<ModifierState>(entity) : default;
		state.Clear();

		int written = Math.Min((int)source[0], MaxReplicatedModifiers);
		for (int index = 0; index < written; index++)
		{
			int offset = 1 + (index * SlotSizeInBytes);
			state.Add(MemoryMarshal.Read<Realm.Ecs.Components.Stats.StatModifier>(source.Slice(offset, SlotSizeInBytes)));
		}

		world.SetOrAdd(entity, in state);
	}

	/// <summary>Removes the component, which a snapshot compaction or a replicated removal asks for.</summary>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity that loses its modifiers.</param>
	public void Remove(EcsWorld world, Entity entity)
	{
		if (world == null || !world.IsAlive(entity) || !world.Has<ModifierState>(entity)) return;
		world.Remove<ModifierState>(entity);
	}
}
