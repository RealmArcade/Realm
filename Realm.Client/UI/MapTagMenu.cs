using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Realm.Client.UI;

public partial class MapTagMenu : MenuButton
{
	private readonly List<string> _options = new();
	private readonly List<string> _selected = new();
	private Action? _onChanged;
	private bool _wired;

	public IReadOnlyList<string> SelectedTags => MapTagCatalog.SortTags(_selected);

	public void Configure(IReadOnlyList<string> options, IEnumerable<string>? selected, Action onChanged, bool lobbyStyle)
	{
		_options.Clear();
		_options.AddRange(MapTagCatalog.SortTags(options));

		_selected.Clear();
		SetSelected(selected);
		_onChanged = onChanged;

		ClipText = true;
		FocusMode = FocusModeEnum.None;
		SizeFlagsHorizontal = SizeFlags.ExpandFill;
		if (lobbyStyle) UIStyle.ApplyCustomLobbyDropdown(this);
		else UIStyle.ApplyDropdownButton(this);

		if (!_wired)
		{
			_wired = true;
			PopupMenu popup = GetPopup();
			popup.HideOnCheckableItemSelection = false;
			popup.IdPressed += OnPopupIdPressed;
		}

		RebuildPopup();
	}

	public void SetSelected(IEnumerable<string>? selected)
	{
		_selected.Clear();
		if (selected != null)
		{
			foreach (string tag in selected) AddSelected(tag);
		}

		RebuildPopup();
	}

	public bool IsSelected(string tag)
	{
		return _selected.Any(existing => MapTagCatalog.TagsEqual(existing, tag));
	}

	private void AddSelected(string? tag)
	{
		string normalized = MapTagCatalog.NormalizeTag(tag);
		if (normalized.Length == 0) return;
		if (_selected.Any(existing => MapTagCatalog.TagsEqual(existing, normalized))) return;
		_selected.Add(normalized);
	}

	private void OnPopupIdPressed(long id)
	{
		if (id < 0 || id >= _options.Count) return;

		string tag = _options[(int)id];
		if (IsSelected(tag)) _selected.RemoveAll(existing => MapTagCatalog.TagsEqual(existing, tag));
		else AddSelected(tag);

		GetPopup().SetItemChecked((int)id, IsSelected(tag));
		UpdateButtonText();
		_onChanged?.Invoke();
	}

	private void RebuildPopup()
	{
		PopupMenu popup = GetPopup();
		popup.Clear();
		for (int index = 0; index < _options.Count; index++)
		{
			string tag = _options[index];
			popup.AddCheckItem(MapTagCatalog.GetDisplayName(tag), index);
			popup.SetItemChecked(index, IsSelected(tag));
		}

		UpdateButtonText();
	}

	private void UpdateButtonText()
	{
		string csv = MapTagCatalog.FormatCsv(_selected);
		string emptyLabel = TranslationServer.Translate("Select tags...");
		Text = csv.Length > 0 ? csv : emptyLabel;
		TooltipText = csv.Length > 0 ? csv : emptyLabel;
	}
}
