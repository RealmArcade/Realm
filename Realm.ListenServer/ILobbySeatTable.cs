using Realm.Ecs;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public interface ILobbySeatTable
{
	int OpenSlotCount { get; }

	bool IsSlotOpen(int slot);

	bool TryGetSeatBySlot(int slot, out LobbySeat seat);

	void BroadcastState();

	bool ApplyRosterFaction(int slot, string faction);

	bool ApplyRosterTeam(int slot, int team);

	bool ApplyRosterColor(int slot, uint colorRgba);

	uint ColorOverrideOf(int slot);

	uint MinimapColorOf(int slot, MinimapColorMode mode);

	bool ApplyRosterMinimapColor(int slot, MinimapColorMode mode, uint colorRgba);

	bool ApplyRosterProxyOwner(int slot, int ownerSlot);

	int ProxyOwnerOf(int slot);

	bool TrySetPlayerSlotLimit(int maximumPlayers);

	bool TrySetSlotOpen(int slot, bool open);

	bool TrySetOpenSlotCount(int count);

	void SetSpectatorDelayDefault(bool enabled);

	void DeclareMatchSetting(int settingId, LobbySettingControl control, string label, string tooltip, int defaultValue);

	void DeclareMatchSettingOption(int settingId, string optionLabel);

	void DeclareMatchSettingRange(int settingId, int minimum, int maximum);

	int GetMatchSettingValue(int settingId);
}
