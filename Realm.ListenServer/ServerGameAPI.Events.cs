using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	public event Action<UnitId>? OnUnitCreated;

	public event Action<UnitId, UnitId>? OnUnitDied;

	public event Action<UnitId, UnitId, float>? OnUnitDamaged;

	public event Action<UnitId, UnitId, float>? OnUnitDamagedBeforeMitigation;

	public event Action<UnitId, string, Vector3, UnitId>? OnSpellCast;

	public event Action<UnitId, float, float, int>? OnMoveOrderSettled;

	public event Action<UnitId, string, Vector3, int>? OnSpellImpact;

	public event Action<string, int>? OnPlayerChatMessage;

	public event Action<UnitId>? OnUnitSelected;

	public event Action<UnitId, string>? OnConsumableChanged;

	public event Action<UnitId, UnitId>? OnUnitAttacked;

	public event Action<LootItemId, UnitId>? OnLootItemCollected;

	public event Action<int>? OnTimerExpired;

#pragma warning disable CS0067
	public event Action<UnitId, int>? OnUnitEnterZone;

	public event Action<UnitId, string>? OnItemSold;
#pragma warning restore CS0067

	public event Action<int>? OnPlayerLeft;

	public event Action<UnitId>? OnConstructionFinished;

	public event Action<UnitId, string, Vector3>? OnUnitOrdered;

	public event Action<int, string, string, Vector3, string>? OnBotCustomActionExecuted;
}
