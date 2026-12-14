using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Realm.Ecs.Services;

namespace Realm.Ecs;

/// <inheritdoc/>
public partial class EcsWorld
{
	/// <summary>
	///     States that this thread is about to do parallel work over the world and may only read it. Structural writes
	///     attempted while a lease is held are the defect this counter exists to catch, so it is asserted rather than
	///     enforced at run time.
	/// </summary>
	public void EnterWorkerLease() => Interlocked.Increment(ref _activeWorkerLeases);

	/// <summary>Ends the parallel read a worker lease started, which re-allows structural writes.</summary>
	public void ExitWorkerLease() => Interlocked.Decrement(ref _activeWorkerLeases);

	/// <summary>True while any thread holds a worker lease, in which case the world may only be read.</summary>
	public bool IsForkedIntoWorkers => Volatile.Read(ref _activeWorkerLeases) != 0;

	[Conditional("DEBUG")]
	private void AssertNotForkedIntoWorkers(string operation)
	{
		Debug.Assert(
			Volatile.Read(ref _activeWorkerLeases) == 0,
			operation + " mutated the world while parallel workers held it; structural changes belong to the owner thread between fork and join");
	}

	/// <summary>Points the alive flags at memory the caller owns, such as the shared WASM heap.</summary>
	/// <param name="pointer">The start of that memory.</param>
	/// <param name="lengthInBytes">How many bytes the caller guarantees there.</param>
	public void BindExternalAliveMemory(IntPtr pointer, int lengthInBytes)
	{
		_alive.BindExternalMemory(pointer, lengthInBytes);
	}

	/// <summary>Points the entity component masks at memory the caller owns.</summary>
	/// <param name="pointer">The start of that memory.</param>
	/// <param name="lengthInBytes">How many bytes the caller guarantees there.</param>
	public void BindExternalEntityMasksMemory(IntPtr pointer, int lengthInBytes)
	{
		_entityMasks.BindExternalMemory(pointer, lengthInBytes);
	}

	/// <summary>
	///     Maps every component array and the entity bookkeeping onto one shared block, which is how a map script reads and
	///     writes game state without crossing the host boundary. The component offsets and strides are written into the
	///     block as well, so the guest finds each array without asking the host.
	/// </summary>
	/// <param name="basePtr">Start of the shared block.</param>
	/// <param name="guestBaseOffset">Address the guest sees the block at, or zero to use the block's own address.</param>
	public unsafe void BindSharedMemory(IntPtr basePtr, int guestBaseOffset = 0)
	{
		if (basePtr == IntPtr.Zero) return;

		SharedMemoryBasePointer = basePtr;
		SharedMemoryGuestBaseOffset = guestBaseOffset;

		_externalActiveEntityBitset = (ulong*)(basePtr + EcsSharedMemory.ACTIVE_ENTITY_BITSET_OFFSET);
		new ReadOnlySpan<ulong>(_activeEntityBitset).CopyTo(new Span<ulong>(_externalActiveEntityBitset, BITSET_CHUNKS));

		_alive.BindExternalMemory(basePtr + EcsSharedMemory.ALIVE_OFFSET, MAX_ENTITIES * sizeof(byte), MAX_ENTITIES);
		_entityMasks.BindExternalMemory(basePtr + EcsSharedMemory.ENTITY_MASKS_OFFSET, MAX_ENTITIES * sizeof(ComponentMask), MAX_ENTITIES);

		int* tableDir = (int*)(basePtr + EcsSharedMemory.COMPONENT_ARRAY_BASE_OFFSETS_OFFSET);
		int* stridesDir = (int*)(basePtr + EcsSharedMemory.COMPONENT_STRIDES_OFFSET);
		int baseAddr = guestBaseOffset != 0 ? guestBaseOffset : (int)basePtr;

		int currentOffset = EcsSharedMemory.COMPONENTS_START_OFFSET;
		void BindComponent<T>(int componentId, int count) where T : unmanaged
		{
			int offset = currentOffset;
			tableDir[componentId] = baseAddr + offset;
			stridesDir[componentId] = sizeof(T);
			BindExternalComponentMemory<T>(basePtr + offset, count * sizeof(T), count);
			currentOffset += count * sizeof(T);
		}

		BindComponent<Position>(ComponentIds.Position, MAX_ENTITIES);
		BindComponent<PreviousPosition>(ComponentIds.PreviousPosition, MAX_ENTITIES);
		BindComponent<Health>(ComponentIds.Health, MAX_ENTITIES);
		BindComponent<Mana>(ComponentIds.Mana, MAX_ENTITIES);
		BindComponent<Attack>(ComponentIds.Attack, MAX_ENTITIES);
		BindComponent<Resistances>(ComponentIds.Resistances, MAX_ENTITIES);
		BindComponent<MovementStats>(ComponentIds.MovementStats, MAX_ENTITIES);
		BindComponent<UnitOwnerPlayer>(ComponentIds.UnitOwnerPlayer, MAX_ENTITIES);
		BindComponent<Level>(ComponentIds.Level, MAX_ENTITIES);
		BindComponent<Experience>(ComponentIds.Experience, MAX_ENTITIES);
		BindComponent<ModelScale>(ComponentIds.ModelScale, MAX_ENTITIES);
		BindComponent<RotationY>(ComponentIds.RotationY, MAX_ENTITIES);
		BindComponent<PreviousRotationY>(ComponentIds.PreviousRotationY, MAX_ENTITIES);
		BindComponent<PlayerResources>(ComponentIds.PlayerResources, MAX_PLAYERS + 1);
		BindComponent<ScriptPlayer>(ComponentIds.ScriptPlayer, MAX_PLAYERS);
		BindComponent<PlayerPopulation>(ComponentIds.PlayerPopulation, MAX_PLAYERS + 1);

		const int effectivenessOffset = EcsSharedMemory.PLAYER_DAMAGE_EFFECTIVENESS_OFFSET;
		tableDir[ComponentIds.PlayerDamageEffectiveness] = baseAddr + effectivenessOffset;
		stridesDir[ComponentIds.PlayerDamageEffectiveness] = sizeof(PlayerDamageEffectiveness);
		BindExternalComponentMemory<PlayerDamageEffectiveness>(basePtr + effectivenessOffset, (MAX_PLAYERS + 1) * sizeof(PlayerDamageEffectiveness), MAX_PLAYERS + 1);
	}

	/// <summary>The alive flag of every entity, as a span over the arrays the world writes.</summary>
	public Span<byte> GetAliveSpan() => _alive.AsSpan();
	/// <summary>The component mask of every entity, as a span over the arrays the world writes.</summary>
	public Span<ComponentMask> GetEntityMasksSpan() => _entityMasks.AsSpan();
}
