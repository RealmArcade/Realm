
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services.Steam;
using Realm.Shared;
using Steamworks;
using Timer = Godot.Timer;
using static Godot.Control;
using static Godot.CanvasItem;
using Realm.Client.Utils;
using Realm.Client.Services;


namespace Realm.Client.UI;

public partial class LobbyBrowser
{
	private void FetchLobbiesFromRegistry()
	{
		_ = FetchLobbiesFromSteamAsync();
	}

	private async Task FetchLobbiesFromSteamAsync()
	{
		if (!SteamLobbyDirectory.IsAvailable)
		{
			OnLobbiesUnavailable();
			return;
		}

		try
		{
			IReadOnlyList<ulong> lobbyIds = await SteamLobbyDirectory.BrowseAsync();
			if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;

			var lobbyList = new List<LobbyData>(lobbyIds.Count);
			foreach (ulong lobbyId in lobbyIds) lobbyList.Add(ReadLobby(lobbyId));

			OnLobbiesFetched(lobbyList);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[LobbyBrowser] Steam's lobby list could not be read: {exception.Message}");
			if (GodotObject.IsInstanceValid(this) && IsInsideTree()) OnLobbiesUnavailable();
		}
	}

	private static LobbyData ReadLobby(ulong lobbyId)
	{
		string map = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.MapKey);
		string mapVersion = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.MapVersionKey);
		string mapHash = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.MapHashKey).Trim().ToLowerInvariant();
		ulong.TryParse(SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.MapWorkshopIdKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong mapWorkshopId);
		int seats = ParseSeatCount(SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.SeatsKey));
		int members = SteamLobbyDirectory.GetMemberCount(lobbyId);
		ulong owner = SteamLobbyDirectory.GetOwnerSteamId(lobbyId);

		(string reason, bool compatible) = DescribeCompatibility(map, SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.EngineGenerationKey));

		return new LobbyData
		{
			LobbyId = lobbyId.ToString(),
			Map = string.IsNullOrEmpty(map) ? "melee" : map,
			MapVersion = string.IsNullOrEmpty(mapVersion) ? "1.0.0" : mapVersion,
			MapHash = mapHash,
			MapWorkshopId = mapWorkshopId,
			Mode = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.ModeKey),
			HostName = DescribeHost(owner),
			HostSteamId = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.HostSteamIdKey),
			Players = $"{members}/{seats}",
			GameVersion = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.GameBuildKey),
			RequiresCode = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.RequiresCodeKey) == "1",
			IsCompatible = compatible,
			IncompatibleReason = reason,
			Trust = ReadTrust(lobbyId)
		};
	}

	private static MapTrustState ReadTrust(ulong lobbyId)
	{
		bool trusted = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.MapTrustKey) == "1";
		if (trusted) return MapTrustState.Trusted;

		string reasonText = SteamLobbyDirectory.GetData(lobbyId, SteamLobbyDirectory.MapTrustReasonKey);
		MapTrustReason reason = int.TryParse(reasonText, out int parsed) && Enum.IsDefined(typeof(MapTrustReason), parsed)
			? (MapTrustReason)parsed
			: MapTrustReason.NotPublished;

		return MapTrustState.Untrusted(reason);
	}

	private static int ParseSeatCount(string seats)
	{
		return int.TryParse(seats, out int parsed) && parsed > 0 ? parsed : 8;
	}

	private static string DescribeHost(ulong ownerSteamId)
	{
		if (ownerSteamId == 0) return string.Empty;

		try
		{
			return SteamFriends.GetFriendPersonaName(new CSteamID(ownerSteamId));
		}
		catch (Exception)
		{
			return string.Empty;
		}
	}

	private static (string Reason, bool Compatible) DescribeCompatibility(string map, string generationText)
	{
		if (string.IsNullOrEmpty(map)) return (string.Empty, true);
		if (!int.TryParse(generationText, out int generation)) return (string.Empty, true);
		if (generation <= RealmVersion.EngineGeneration) return (string.Empty, true);

		return (TranslationServer.Translate("This map was made for a newer version of Realm."), false);
	}


	private void OnLobbiesFetched(List<LobbyData> list)
	{
		_connectionFailed = false;
		_allLobbies.Clear();
		if (list != null)
		{
			_allLobbies.AddRange(list);
		}

		ApplyFilters();
	}

	private void OnLobbiesUnavailable()
	{
		_connectionFailed = true;
		_allLobbies.Clear();
		ApplyFilters();
	}

	private string GetMapDisplayName(LobbyData data)
	{
		string badge = MapTrustPolicy.DescribeBadge(data.Trust);
		string mapName = badge.Length > 0 ? $"{data.Map} [{badge}]" : data.Map;
		if (string.IsNullOrEmpty(data.HostName)) return mapName;

		return $"{mapName} - {data.HostName}";
	}

	private void ApplyFilters()
	{
		_filteredLobbies = _allLobbies.ToList();
		_hiddenUnreachableCount = 0;

		string query = _searchBar.Text.Trim().ToLower();
		if (!string.IsNullOrEmpty(query))
		{
			_filteredLobbies = _filteredLobbies.Where(x => x.Map.ToLower().Contains(query)).ToList();
		}

		var activeModes = GetActiveModes();
		if (activeModes.Count > 0)
		{
			_filteredLobbies = _filteredLobbies.Where(x => activeModes.Contains(x.Mode.ToLower())).ToList();
		}

		if (_trustedOnlyCheck.ButtonPressed)
		{
			_filteredLobbies = _filteredLobbies.Where(x => x.Trust.IsTrusted).ToList();
		}

		_filteredLobbies.Sort((left, right) => string.Compare(left.Map, right.Map, StringComparison.OrdinalIgnoreCase));

		RefreshLobbyDisplay();
	}

	private HashSet<string> GetActiveModes()
	{
		var modes = new HashSet<string>();
		foreach (var (tag, checkBox) in _tagFilters)
		{
			if (checkBox.ButtonPressed) modes.Add(tag.ToLowerInvariant());
		}

		return modes;
	}

	private void RefreshLobbyDisplay()
	{
		foreach (Node child in _lobbyListContainer.GetChildren())
		{
			child.QueueFree();
		}

		if (_connectionFailed)
		{
			var lbl = new Label();
			lbl.Name = "SteamUnavailable_Label";
			lbl.Text = TranslationServer.Translate("Steam did not answer with a lobby list. Check that the Steam client is running and try again.\n\nSingle player against AI bots is always available from the main menu.");
			lbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			lbl.CustomMinimumSize = new Vector2(760, 0);
			lbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			lbl.HorizontalAlignment = HorizontalAlignment.Center;
			lbl.VerticalAlignment = VerticalAlignment.Center;
			lbl.AddThemeColorOverride("font_color", new Color(0.9f, 0.3f, 0.3f));
			lbl.AddThemeFontSizeOverride("font_size", 15);
			_lobbyListContainer.AddChild(lbl);
		}
		else if (_filteredLobbies.Count == 0)
		{
			bool noLobbiesOnline = _allLobbies.Count == 0;
			var lbl = new Label();
			lbl.Name = noLobbiesOnline ? "NoLobbiesOnline_Label" : "NoLobbiesMatched_Label";
			lbl.Text = noLobbiesOnline
				? TranslationServer.Translate("No lobbies are open right now. Realm is new, so the player base is still growing.\n\nStart a lobby and invite friends, or play single player against AI bots.")
				: TranslationServer.Translate("No lobbies match your search or filters.");
			lbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			lbl.CustomMinimumSize = new Vector2(760, 0);
			lbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			lbl.HorizontalAlignment = HorizontalAlignment.Center;
			lbl.VerticalAlignment = VerticalAlignment.Center;
			lbl.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.8f));
			lbl.AddThemeFontSizeOverride("font_size", 15);

			if (noLobbiesOnline)
			{
				var spacer = new Control();
				spacer.Name = "NoLobbiesOnline_Spacer";
				spacer.CustomMinimumSize = new Vector2(0, 50);
				_lobbyListContainer.AddChild(spacer);
			}

			_lobbyListContainer.AddChild(lbl);
		}
		else
		{
			foreach (var lobby in _filteredLobbies)
			{
				var row = CreateLobbyRow(lobby);
				_lobbyListContainer.AddChild(row);
			}
		}
	}

	private PanelContainer CreateLobbyRow(LobbyData data)
	{
		var panel = new PanelContainer();
		panel.Name = "Panel_PanelContainer";
		panel.CustomMinimumSize = new Vector2(0, 48);

		var rowStyle = UIStyle.CreateLobbyBrowserRowPlate(false);
		var hoverStyle = UIStyle.CreateLobbyBrowserRowPlate(true);

		panel.AddThemeStyleboxOverride("panel", rowStyle);

		var hBox = new HBoxContainer();
		hBox.Name = "HBox_HBoxContainer";
		panel.AddChild(hBox);

		var lblMap = new Label();
		lblMap.Name = "LblMap_Label";
		lblMap.Text = $"  {GetMapDisplayName(data)}";
		lblMap.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		lblMap.AddThemeColorOverride("font_color", data.IsCompatible ? new Color(0.9f, 0.85f, 0.7f) : new Color(0.85f, 0.45f, 0.35f));
		lblMap.AddThemeFontSizeOverride("font_size", 16);
		lblMap.VerticalAlignment = VerticalAlignment.Center;
		if (!data.IsCompatible) lblMap.TooltipText = data.IncompatibleReason;
		hBox.AddChild(lblMap);

		if (data.RequiresCode)
		{
			var lblCode = new Label();
			lblCode.Name = "LblJoinCode_Label";
			lblCode.Text = TranslationServer.Translate("CODE");
			lblCode.TooltipText = TranslationServer.Translate("This lobby asks for a join code before it seats you.");
			lblCode.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			lblCode.AddThemeColorOverride("font_color", new Color(0.85f, 0.75f, 0.4f));
			lblCode.AddThemeFontSizeOverride("font_size", 14);
			lblCode.VerticalAlignment = VerticalAlignment.Center;
			hBox.AddChild(lblCode);
		}

		var lblMode = new Label();
		lblMode.Name = "LblMode_Label";
		lblMode.Text = string.IsNullOrEmpty(data.Mode) ? "Melee" : data.Mode;
		lblMode.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		lblMode.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.8f));
		lblMode.AddThemeFontSizeOverride("font_size", 15);
		lblMode.VerticalAlignment = VerticalAlignment.Center;
		hBox.AddChild(lblMode);

		var lblPlayers = new Label();
		lblPlayers.Name = "LblPlayers_Label";
		lblPlayers.Text = data.Players;
		lblPlayers.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		lblPlayers.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.8f));
		lblPlayers.AddThemeFontSizeOverride("font_size", 15);
		lblPlayers.VerticalAlignment = VerticalAlignment.Center;
		hBox.AddChild(lblPlayers);

		var lblVersion = new Label();
		lblVersion.Name = "LblVersion_Label";
		lblVersion.Text = $"{data.GameVersion}  ";
		lblVersion.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		lblVersion.HorizontalAlignment = HorizontalAlignment.Right;
		lblVersion.AddThemeColorOverride("font_color", new Color(0.3f, 0.8f, 0.4f));
		lblVersion.AddThemeFontSizeOverride("font_size", 15);
		lblVersion.VerticalAlignment = VerticalAlignment.Center;
		hBox.AddChild(lblVersion);

		panel.MouseEntered += () =>
		{
			GameContext.UserInterface?.PlayHoverSound();
			panel.AddThemeStyleboxOverride("panel", hoverStyle);
		};
		panel.MouseExited += () => panel.AddThemeStyleboxOverride("panel", rowStyle);

		panel.GuiInput += async (@event) =>
		{
			if (@event is InputEventMouseButton mouseBtn && mouseBtn.Pressed && mouseBtn.ButtonIndex == MouseButton.Left)
			{
				GameContext.UserInterface?.PlayClickSound();

				if (!string.IsNullOrEmpty(data.GameVersion) && data.GameVersion != RealmVersion.GameBuildNumber)
				{
					ShowDifferentBuildNotice(data.GameVersion, RealmVersion.GameBuildNumber);
					return;
				}

				if (!data.IsCompatible)
				{
					GameContext.UserInterface?.PlayWarningSound();
					GameContext.UserInterface?.ShowPopupMessage(TranslationServer.Translate("MAP NOT COMPATIBLE"), data.IncompatibleReason);
					return;
				}

				bool hasLocalCopy = LobbyMapCompatibilityService.HasLocalMapCopy(data.Map, data.MapVersion, data.MapWorkshopId, data.MapHash);
				if (hasLocalCopy)
				{
					string? localDirectory = ResolveLocalMapDirectory(data);
					if (MapPackageVerifier.IsHackedMap(localDirectory))
					{
						GameContext.UserInterface?.PlayWarningSound();
						GameContext.UserInterface?.ShowPopupMessage(TranslationServer.Translate("HACKED MAP"), TranslationServer.Translate(MapPackageVerifier.HackedMessageKey));
						return;
					}

					_ = JoinLobbyRowAsync(panel, data);
					return;
				}

				if (!data.Trust.IsTrusted)
				{
					GameContext.UserInterface?.PlayWarningSound();
					AddChild(new UntrustedMapConfirmDialog(() => ShowMapDownloadConfirmDialog(panel, data)));
					return;
				}

				ShowMapDownloadConfirmDialog(panel, data);
			}
		};

		return panel;
	}

	private static string? ResolveLocalMapDirectory(LobbyData data)
	{
		if (data.MapWorkshopId != 0) return SteamWorkshopService.GetInstalledFolder(data.MapWorkshopId);
		return GameHost.ResolveMapDirectory(data.Map, data.MapVersion);
	}

	private void ShowMapDownloadConfirmDialog(PanelContainer panel, LobbyData data)
	{
		AddChild(new MapDownloadConfirmDialog(data.Map, data.MapVersion, data.MapHash, () =>
		{
			if (GodotObject.IsInstanceValid(panel)) _ = JoinLobbyRowAsync(panel, data);
		}));
	}

	private async Task JoinLobbyRowAsync(PanelContainer panel, LobbyData data)
	{
		panel.MouseFilter = MouseFilterEnum.Ignore;
		Control? connectingOverlay = ShowConnectingPopup();

		if (GameContext.Lobby is not { } lobby) return;

		await CompleteLobbyJoinAsync(lobby, panel, data);

		if (connectingOverlay != null && GodotObject.IsInstanceValid(connectingOverlay))
		{
			connectingOverlay.QueueFree();
		}
	}

	private async Task CompleteLobbyJoinAsync(LobbyManager lobby, PanelContainer panel, LobbyData data)
	{
		lobby.ActiveMapName = data.Map;
		bool success = await lobby.JoinLobbyAsync(data.LobbyId);

		if (success)
		{
			GameContext.UserInterface?.TransitionTo(GameScreen.LobbyRoom);
			return;
		}

		GameContext.UserInterface?.PlayWarningSound();
		if (GodotObject.IsInstanceValid(panel)) panel.MouseFilter = MouseFilterEnum.Stop;

		string errMsg = !string.IsNullOrEmpty(lobby.LobbyJoinError)
			? lobby.LobbyJoinError
			: TranslationServer.Translate("Steam could not connect to the host.");
		lobby.LobbyJoinError = null;
		ShowLobbyJoinErrorPopup(errMsg);
	}

}