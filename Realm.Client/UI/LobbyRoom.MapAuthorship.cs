using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using NSec.Cryptography;
using Realm.Client.Network;
using Realm.Shared;
using Realm.Shared.Network;
using static Godot.Control;
using static Godot.CanvasItem;
using Realm.Client.Utils;
using Realm.Client.UI.InGame;
using Realm.Client.Services;
using Realm.Shared.Services;

namespace Realm.Client.UI;

public partial class LobbyRoom
{
	private async void VerifyMapAuthorship(string mapName)
	{
		_authorshipWarningLabel.Visible = false;
		_primaryAuthorLabel.Visible = false;
		_primaryAuthorLabel.Text = Tr("Author: Unknown");
		_otherAuthorsList.Clear();

		string? mapJsonPath = TryGetMapJsonPath(mapName);
		_authorshipMapJsonPath = mapJsonPath;
		if (mapJsonPath == null) return;

		try
		{
			ExtractAuthorsFromJson(mapJsonPath);
			await VerifyAuthorSignatureAsync(mapJsonPath);
		}
		catch
		{
			if (IsCurrentAuthorshipMap(mapJsonPath)) _authorshipWarningLabel.Visible = true;
		}
	}

	private bool IsCurrentAuthorshipMap(string mapJsonPath)
	{
		return string.Equals(_authorshipMapJsonPath, mapJsonPath, StringComparison.OrdinalIgnoreCase);
	}

	private string? TryGetMapJsonPath(string mapName)
	{
		string? manifestPath = MapAssetManager.FindManifestPath(mapName);
		string mapDir = manifestPath != null ? Path.GetDirectoryName(manifestPath)! : ProjectSettings.GlobalizePath("user://maps/" + mapName);
		string mapJsonPath = Path.Combine(mapDir, "metadata.json");
		if (File.Exists(mapJsonPath)) return mapJsonPath;

		mapJsonPath = Path.Combine(mapDir, "manifest.json");
		return File.Exists(mapJsonPath) ? mapJsonPath : null;
	}

	private void ExtractAuthorsFromJson(string mapJsonPath)
	{
		if (IsManifestMapFilePath(mapJsonPath))
		{
			ShowStatedAuthor(ReadManifestAuthor(mapJsonPath));
			return;
		}

		MapMetadata metadata = MapFileService.LoadMetadata(mapJsonPath);
		foreach (string contributor in metadata.Contributors ?? new List<string>())
		{
			if (string.IsNullOrWhiteSpace(contributor)) continue;
			_otherAuthorsList.Add(contributor);
		}

		ShowStatedAuthor(ReadStatedAuthor(metadata, mapJsonPath));
	}

	private static bool IsManifestMapFilePath(string mapJsonPath)
	{
		return string.Equals(Path.GetFileName(mapJsonPath), "manifest.json", StringComparison.OrdinalIgnoreCase);
	}

	private static string? ReadManifestAuthor(string manifestJsonPath)
	{
		try
		{
			string author = MapFileService.LoadManifest(manifestJsonPath).Author;
			return string.IsNullOrWhiteSpace(author) ? null : author;
		}
		catch (Exception exception) when (exception is IOException or JsonException)
		{
			return null;
		}
	}

	private void ShowStatedAuthor(string? author)
	{
		if (string.IsNullOrWhiteSpace(author)) return;

		_primaryAuthorLabel.Text = Tr("Author:") + " " + author.Trim();
		_primaryAuthorLabel.Visible = true;
	}

	/// <summary>
	///     The author a map folder states about itself. A metadata file keeps its display properties under MapProperties,
	///     while the manifest beside it is the file the lobby browser and the archive headers read the author from, so the
	///     folder is asked in the order its own files describe it.
	/// </summary>
	private static string? ReadStatedAuthor(MapMetadata metadata, string mapJsonPath)
	{
		string? statedAuthor = metadata.MapProperties?.Author;
		if (!string.IsNullOrWhiteSpace(statedAuthor)) return statedAuthor;

		string manifestJsonPath = Path.Combine(Path.GetDirectoryName(mapJsonPath) ?? string.Empty, "manifest.json");
		if (!File.Exists(manifestJsonPath)) return null;

		return ReadManifestAuthor(manifestJsonPath);
	}

	/// <summary>
	///     Checks the signature the map states about itself against the key it states beside it. The map file is the whole
	///     record here: there is no server holding a second copy of who published it, so the claim is either signed by the
	///     key it names or it is not a claim this screen can show as verified.
	/// </summary>
	/// <param name="mapJsonPath">The map's metadata file.</param>
	private Task VerifyAuthorSignatureAsync(string mapJsonPath)
	{
		if (IsManifestMapFilePath(mapJsonPath))
		{
			if (IsCurrentAuthorshipMap(mapJsonPath)) ShowStatedAuthor(ReadManifestAuthor(mapJsonPath));
			return Task.CompletedTask;
		}

		MapMetadata metadata = MapFileService.LoadMetadata(mapJsonPath);
		bool claimsAuthorship = metadata.Signature != null || metadata.AuthorKey != null;

		string? author = ReadStatedAuthor(metadata, mapJsonPath);
		string? signatureBase64 = metadata.Signature;
		string? publicKeyBase64 = metadata.AuthorKey;

		if (string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyBase64))
		{
			if (claimsAuthorship && IsCurrentAuthorshipMap(mapJsonPath)) _authorshipWarningLabel.Visible = true;
			return Task.CompletedTask;
		}

		bool isValid;
		try
		{
			byte[] unsignedBytes = Encoding.UTF8.GetBytes(MapFileService.SaveUnsignedMetadataToJson(metadata));
			string mapBlake3 = RealmMetadataHelper.ComputeBlake3(unsignedBytes, ".json");

			byte[] signatureBytes = Convert.FromBase64String(signatureBase64);
			byte[] publicKeyBytes = Convert.FromBase64String(publicKeyBase64);
			byte[] hashBytes = Encoding.UTF8.GetBytes($"{mapBlake3}.json");

			var publicKey = PublicKey.Import(SignatureAlgorithm.Ed25519, publicKeyBytes, KeyBlobFormat.RawPublicKey);
			isValid = SignatureAlgorithm.Ed25519.Verify(publicKey, hashBytes, signatureBytes);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"The authorship claim on '{mapJsonPath}' could not be checked: {exception.GetType().Name}: {exception.Message}");
			if (IsCurrentAuthorshipMap(mapJsonPath)) _authorshipWarningLabel.Visible = true;
			return Task.CompletedTask;
		}

		if (!IsCurrentAuthorshipMap(mapJsonPath)) return Task.CompletedTask;

		if (isValid)
		{
			_authorshipWarningLabel.Visible = false;
			ShowStatedAuthor(string.IsNullOrWhiteSpace(author) ? null : author);
			CollectStatedContributors(mapJsonPath);
		}
		else
		{
			_authorshipWarningLabel.Visible = true;
		}

		return Task.CompletedTask;
	}

	/// <summary>
	///     Reads the people the map's own metadata credits beside its author, which the attribution popover lists. The map
	///     states them when it was signed, and nothing else has to be asked for them.
	/// </summary>
	/// <param name="mapJsonPath">The map's metadata file.</param>
	private void CollectStatedContributors(string mapJsonPath)
	{
		try
		{
			MapMetadata metadata = GameContext.MetadataService.LoadMetadata(mapJsonPath);
			foreach (string contributor in metadata.Attributions ?? new List<string>())
			{
				if (string.IsNullOrWhiteSpace(contributor)) continue;
				if (_otherAuthorsList.Contains(contributor)) continue;
				_otherAuthorsList.Add(contributor);
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"The contributors stated by '{mapJsonPath}' could not be read: {exception.Message}");
		}
	}

	private void SetupAttributionButton()
	{
		_attributionButton = new Button();
		_attributionButton.Name = "AttributionButton_Button";
		_attributionButton.Text = LocalizationManager.Translate("ATTRIBUTION");
		_attributionButton.Set("icon_max_width", 0);
		_attributionButton.CustomMinimumSize = new Vector2(160, 28);
		_attributionButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		_attributionButton.FocusMode = FocusModeEnum.None;
		_attributionButton.TooltipText = LocalizationManager.Translate("Show the content this map imported and the contributors it lists");
		_attributionButton.AddThemeFontSizeOverride("font_size", 11);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(_attributionButton);
		_attributionButton.Pressed += OnAttributionPressed;
		GetNode<VBoxContainer>("BriefingPanel/VBoxContainer").AddChild(_attributionButton);
	}

	private void OnAttributionPressed()
	{
		GameContext.UserInterface?.PlayClickSound();

		if (_attributionPopover == null || !GodotObject.IsInstanceValid(_attributionPopover))
		{
			_attributionPopover = new AttributionPopover();
			AddChild(_attributionPopover);
			_attributionPopover.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		}

		int selectedIndex = GetSelectedMapIndex();
		IReadOnlyList<string> sourceMapNames = selectedIndex >= 0
			? MapAttributionLookup.Resolve(_lobbyRoomMaps[selectedIndex].Attribution_SourceMap, _lobbyRoomMaps[selectedIndex].PathName, _lobbyRoomMaps[selectedIndex].Version)
			: Array.Empty<string>();

		_attributionPopover.ShowFor(_attributionButton, new[]
		{
			new AttributionSection(
				LocalizationManager.Translate("This map contains content imported from:"),
				LocalizationManager.Translate("No imported content has been attributed to this map."),
				sourceMapNames),
			new AttributionSection(
				LocalizationManager.Translate("This map lists these additional contributors:"),
				LocalizationManager.Translate("No other contributors listed."),
				_otherAuthorsList)
		});
	}

	private int GetSelectedMapIndex()
	{
		string currentMap = Lobby.ActiveMapName ?? "melee";
		int selectedIndex = _lobbyRoomMaps.FindIndex(m => m.PathName == currentMap);
		if (selectedIndex >= 0) return selectedIndex;

		selectedIndex = _lobbyRoomMaps.FindIndex(m => m.PathName.ToLower().Contains(currentMap.ToLower()));
		if (selectedIndex >= 0) return selectedIndex;

		return _lobbyRoomMaps.Count > 0 ? 0 : -1;
	}

	private void UpdateSelectedMapUI()
	{
		int selectedIndex = GetSelectedMapIndex();
		if (selectedIndex >= 0)
		{
			MapBriefingDetails selectedMap = _lobbyRoomMaps[selectedIndex];
			_mapNameLabel.Text = selectedMap.DisplayName.ToUpper();
			_briefingLabel.Text = BuildBriefingText(selectedMap);
			_briefingLabel.ScrollToLine(0);
			VerifyMapAuthorship(selectedMap.PathName);
		}

		_attributionPopover?.Close();
	}

	/// <summary>
	///     Composes the briefing this screen shows from the selected map's own metadata, so a map describes itself and the
	///     lobby never states something the map did not say.
	/// </summary>
	private static string BuildBriefingText(MapBriefingDetails selectedMap)
	{
		var builder = new StringBuilder();
		AppendBriefingParagraph(builder, selectedMap.Description);
		AppendBriefingSection(builder, TranslationServer.Translate("OBJECTIVE").ToString(), selectedMap.HowToPlayObjective);
		AppendBriefingSection(builder, TranslationServer.Translate("PLAYERS").ToString(), selectedMap.SuggestedPlayers);
		AppendBriefingSection(builder, TranslationServer.Translate("TAGS").ToString(), selectedMap.Tags is { Count: > 0 } ? string.Join(" · ", selectedMap.Tags) : string.Empty);

		return builder.Length > 0 ? builder.ToString() : TranslationServer.Translate("This map has not described itself yet.").ToString();
	}

	private static void AppendBriefingParagraph(StringBuilder builder, string? text)
	{
		if (string.IsNullOrWhiteSpace(text)) return;

		if (builder.Length > 0) builder.Append("\n\n");
		builder.Append(text.Trim());
	}

	private static void AppendBriefingSection(StringBuilder builder, string label, string? text)
	{
		if (string.IsNullOrWhiteSpace(text)) return;

		if (builder.Length > 0) builder.Append("\n\n");
		builder.Append($"[b][color={UIStyle.ColorGold.ToHtml(false)}]{label}[/color][/b]\n{text.Trim()}");
	}
}
