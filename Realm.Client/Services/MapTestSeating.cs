using System;
using System.Collections.Generic;
using Realm.Shared.Metadata;

namespace Realm.Client.Services;

public readonly struct MapTestSeatingPlan
{
	public MapTestSeatingPlan(int humanSlot, int[] computerSlots, bool humanSlotIsCertain)
	{
		HumanSlot = humanSlot;
		ComputerSlots = computerSlots;
		HumanSlotIsCertain = humanSlotIsCertain;
	}

	public int HumanSlot { get; }

	public int[] ComputerSlots { get; }

	public bool HumanSlotIsCertain { get; }
}

public static class MapTestSeating
{
	public static MapTestSeatingPlan Plan(MapInfoMetadata? mapProperties, int playablePlayerSlots)
	{
		int slotCount = Math.Clamp(playablePlayerSlots, MapInfoMetadata.MinPlayablePlayerSlots, MapInfoMetadata.MaxPlayablePlayerSlots);
		int requestedComputerCount = Math.Max(0, mapProperties?.TestAiPlayerCount ?? 1);
		int computerCount = Math.Min(requestedComputerCount, Math.Max(0, slotCount - 1));

		int? testSeed = mapProperties?.TestRandomSeed;
		bool rollSlots = mapProperties?.TestRandomizeSlots ?? false;

		if (!rollSlots)
		{
			var orderedSlots = new int[computerCount];
			for (int index = 0; index < computerCount; index++) orderedSlots[index] = 2 + index;
			return new MapTestSeatingPlan(1, orderedSlots, humanSlotIsCertain: true);
		}

		bool hasAuthoredSeed = testSeed.HasValue && testSeed.Value != 0;

		var random = hasAuthoredSeed ? new Random(testSeed!.Value) : new Random();
		List<int> availableSlots = ShuffledSlots(slotCount, random);

		var computerSlots = new int[computerCount];
		for (int index = 0; index < computerCount; index++) computerSlots[index] = availableSlots[1 + index];

		return new MapTestSeatingPlan(availableSlots[0], computerSlots, humanSlotIsCertain: hasAuthoredSeed);
	}

	public static bool CouldSeatLocalPlayer(int playerIndex, in MapTestSeatingPlan plan, int playablePlayerSlots)
	{
		if (plan.HumanSlotIsCertain) return playerIndex == plan.HumanSlot;

		int slotCount = Math.Clamp(playablePlayerSlots, MapInfoMetadata.MinPlayablePlayerSlots, MapInfoMetadata.MaxPlayablePlayerSlots);
		return playerIndex >= 1 && playerIndex <= slotCount;
	}

	private static List<int> ShuffledSlots(int slotCount, Random random)
	{
		var slots = new List<int>(slotCount);
		for (int slot = 1; slot <= slotCount; slot++) slots.Add(slot);

		int remaining = slots.Count;
		while (remaining > 1)
		{
			remaining--;
			int swapIndex = random.Next(remaining + 1);
			(slots[swapIndex], slots[remaining]) = (slots[remaining], slots[swapIndex]);
		}

		return slots;
	}
}
