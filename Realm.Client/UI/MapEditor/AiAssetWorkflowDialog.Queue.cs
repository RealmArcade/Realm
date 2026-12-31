using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;

namespace Realm.Client.UI.MapEditor;

public partial class AiAssetWorkflowDialog
{
	private const string ReferenceImageDisplayNamePrefix = "Reference image: ";
	private readonly List<QueueCardEntry> _queueCards = new();
	private readonly Dictionary<string, Label> _queueDetailStepDurationLabels = new(StringComparer.Ordinal);
	private string _lastQueuePendingRemainingText = string.Empty;
	private int _queuePendingCount;
	private int _queueRemainingSeconds;

	private class QueueCardEntry
	{
		public string ItemId = string.Empty;
		public PanelContainer Card = null!;
		public Button CancelButton = null!;
		public ProgressBar ProgressBar = null!;
		public Label StatusIcon = null!;
		public Label StatusLabel = null!;
		public Label PercentLabel = null!;
		public Color FillColor;
		public bool IsSelected;
		public string StatusTooltip = string.Empty;
	}

	private void RefreshQueuePanel(IReadOnlyList<AssetWorkflowItem> allItems, AssetWorkflowItem? selectedItem)
	{
		List<string> mapNames = allItems
			.Select(item => item.MapName ?? string.Empty)
			.Where(name => name.Length > 0)
			.Distinct(StringComparer.Ordinal)
			.OrderBy(name => name, StringComparer.Ordinal)
			.ToList();
		bool filterOptionsChanged = _queueMapFilterValues.Count != mapNames.Count + 1;
		if (!filterOptionsChanged)
		{
			for (int index = 0; index < mapNames.Count; index++)
			{
				if (!string.Equals(_queueMapFilterValues[index + 1], mapNames[index], StringComparison.Ordinal))
				{
					filterOptionsChanged = true;
					break;
				}
			}
		}
		if (filterOptionsChanged)
		{
			_updatingQueueMapFilter = true;
			_optQueueMapFilter.Clear();
			_queueMapFilterValues.Clear();
			_queueMapFilterValues.Add(string.Empty);
			_optQueueMapFilter.AddItem(TranslationServer.Translate("All maps"), 0);
			for (int index = 0; index < mapNames.Count; index++)
			{
				_queueMapFilterValues.Add(mapNames[index]);
				_optQueueMapFilter.AddItem(mapNames[index], index + 1);
			}
			int selectedFilterIndex = _queueMapFilterValues.FindIndex(value => string.Equals(value, _selectedQueueMapFilter, StringComparison.Ordinal));
			if (selectedFilterIndex < 0)
			{
				_selectedQueueMapFilter = string.Empty;
				selectedFilterIndex = 0;
			}
			_optQueueMapFilter.Selected = selectedFilterIndex;
			_updatingQueueMapFilter = false;
		}

		bool paused = AssetWorkflowQueue.IsPaused;
		_btnQueuePause.Text = paused ? TranslationServer.Translate("Resume") : TranslationServer.Translate("Pause");
		ApplyPauseButtonStyle(paused);
		int activeCount = allItems.Count(item => !item.IsCancelled && item.HasActiveOrPendingSteps());
		int waitingCount = allItems.Count(item => !item.IsCancelled && item.GetNextPendingStep() != null);
		_btnQueueClearFinished.Disabled = !allItems.Any(item => item.HasCompletedSuccessfully());
		_btnQueueClearFailures.Disabled = !allItems.Any(item => item.HasFinishedWithFailure());
		AssetWorkflowItem? runningItem = allItems.FirstOrDefault(item => item.Steps.Any(step => step.State == AssetWorkflowStepState.Running));
		Color summaryColor;
		if (paused)
		{
			summaryColor = ColorWarning;
			_lblQueueSummary.Text = string.Format(TranslationServer.Translate("Paused · {0} active"), activeCount);
		}
		else if (runningItem != null)
		{
			summaryColor = ColorSuccess;
			_lblQueueSummary.Text = string.Format(TranslationServer.Translate("Running · {0} · {1} active"), runningItem.DisplayName, activeCount);
		}
		else if (waitingCount > 0)
		{
			summaryColor = ColorAccent;
			_lblQueueSummary.Text = string.Format(TranslationServer.Translate("Waiting · {0} queued"), waitingCount);
		}
		else
		{
			summaryColor = ColorTextMuted;
			_lblQueueSummary.Text = TranslationServer.Translate("Idle");
		}
		_queueSummaryDot.AddThemeStyleboxOverride("panel", CreatePlate(summaryColor, summaryColor, 0, 4));
		UpdateQueuePendingRemainingLabel(allItems);

		List<AssetWorkflowItem> filteredItems = string.IsNullOrEmpty(_selectedQueueMapFilter)
			? allItems.ToList()
			: allItems.Where(item => string.Equals(item.MapName, _selectedQueueMapFilter, StringComparison.OrdinalIgnoreCase)).ToList();
		string listSignature = string.Join("||", filteredItems.Select(item =>
		{
			string stepSignature = string.Join(",", item.Steps.Select(step => $"{step.StepId}:{step.DisplayName}:{step.State}:{step.Error}"));
			return $"{item.ItemId}:{item.DisplayName}:{item.WorkflowKind}:{item.MapName}:{item.IsCancelled}:{item.Versions.Count}:{stepSignature}";
		}))
			+ $"##{_selectedQueueMapFilter}";
		if (!string.Equals(listSignature, _lastQueueListSignature, StringComparison.Ordinal))
		{
			_lastQueueListSignature = listSignature;
			RebuildQueueList(filteredItems);
		}
		UpdateQueueCardStates(filteredItems, selectedItem);
		RefreshQueueDetail(selectedItem);
	}

	private void UpdateQueuePendingRemainingLabel(IReadOnlyList<AssetWorkflowItem> allItems)
	{
		if (_lblQueuePendingRemaining == null) return;
		GpuFlopsBenchmarkResult? benchmark = GpuFlopsBenchmarkService.GetCachedResult();
		double benchmarkTeraflops = benchmark != null && benchmark.Teraflops > 0.0 ? benchmark.Teraflops : 0.0;
		int gpuVramMegabytes = benchmark != null && benchmark.VramMegabytes > 0
			? benchmark.VramMegabytes
			: GpuMemoryDetector.TryGetTotalVramMegabytes() ?? 0;
		int pendingCount = 0;
		double remainingSeconds = 0.0;
		foreach (AssetWorkflowItem item in allItems)
		{
			if (GetItemProgressPercent(item) < 100) pendingCount++;
			if (!item.HasActiveOrPendingSteps()) continue;
			IReadOnlyList<WorkflowEstimateStep> defaultSteps = AssetWorkflowEstimates.GetStepsForItem(item);
			foreach (AssetWorkflowStep step in item.Steps)
			{
				if (step.State is not (AssetWorkflowStepState.Pending or AssetWorkflowStepState.Queued or AssetWorkflowStepState.Running)) continue;
				remainingSeconds += AssetWorkflowEstimates.EstimateSessionStepSeconds(item.WorkflowKind, step, defaultSteps, benchmarkTeraflops, gpuVramMegabytes);
			}
		}
		int roundedSeconds = Math.Max(0, (int)Math.Round(remainingSeconds));
		string timeText = string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", roundedSeconds / 60, roundedSeconds % 60);
		string text = string.Format(TranslationServer.Translate("Pending: {0} ~ Remaining: {1} min"), pendingCount, timeText);
		if (string.Equals(text, _lastQueuePendingRemainingText, StringComparison.Ordinal)) return;
		_lastQueuePendingRemainingText = text;
		_queuePendingCount = pendingCount;
		_queueRemainingSeconds = roundedSeconds;
		LocalizedText.Bind(_lblQueuePendingRemaining, RenderQueuePendingRemainingText);
	}

	private string RenderQueuePendingRemainingText()
	{
		string timeText = string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", _queueRemainingSeconds / 60, _queueRemainingSeconds % 60);
		return string.Format(TranslationServer.Translate("Pending: {0} ~ Remaining: {1} min"), _queuePendingCount, timeText);
	}

	private void RebuildQueueList(List<AssetWorkflowItem> filteredItems)
	{
		ClearChildren(_queueList);
		_queueCards.Clear();
		if (filteredItems.Count == 0)
		{
			Label empty = MakeWrappedLabel(TranslationServer.Translate("No queued workflows."), 11, ColorTextMuted, 0);
			empty.Name = "QueueEmpty_Label";
			empty.HorizontalAlignment = HorizontalAlignment.Center;
			empty.VerticalAlignment = VerticalAlignment.Center;
			empty.CustomMinimumSize = new Vector2(0, 60);
			_queueList.AddChild(empty);
			return;
		}
		for (int index = filteredItems.Count - 1; index >= 0; index--)
		{
			AddQueueItemCard(filteredItems[index]);
		}
	}

	private void AddQueueItemCard(AssetWorkflowItem item)
	{
		string itemId = item.ItemId;
		PanelContainer card = CreatePanel($"QueueItem_{itemId}_PanelContainer", CreateQueueItemStyle(false, false));
		card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		card.MouseFilter = MouseFilterEnum.Stop;
		card.MouseDefaultCursorShape = CursorShape.PointingHand;
		card.GuiInput += @event =>
		{
			if (@event is InputEventMouseButton mouseButton && mouseButton.Pressed && mouseButton.ButtonIndex == MouseButton.Left)
			{
				OnQueueItemSelected(itemId);
			}
		};
		_queueList.AddChild(card);
		var margin = new MarginContainer { Name = $"QueueItem_{itemId}_Margin_MarginContainer", MouseFilter = MouseFilterEnum.Ignore };
		margin.AddThemeConstantOverride("margin_left", 8);
		margin.AddThemeConstantOverride("margin_right", 6);
		margin.AddThemeConstantOverride("margin_top", 7);
		margin.AddThemeConstantOverride("margin_bottom", 7);
		card.AddChild(margin);
		var column = new VBoxContainer { Name = $"QueueItem_{itemId}_Column_VBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
		column.AddThemeConstantOverride("separation", 4);
		margin.AddChild(column);

		var topRow = new HBoxContainer { Name = $"QueueItem_{itemId}_TopRow_HBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
		topRow.AddThemeConstantOverride("separation", 6);
		column.AddChild(topRow);
		string displayName = StripReferenceImageDisplayNamePrefix(item.DisplayName);
		Label nameLabel = MakeLabel(displayName, 12, ColorText, $"QueueItem_{itemId}_Name_Label");
		nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		nameLabel.ClipText = true;
		nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		nameLabel.VerticalAlignment = VerticalAlignment.Center;
		nameLabel.TooltipText = displayName;
		topRow.AddChild(nameLabel);
		PanelContainer chip = CreateChip($"QueueItem_{itemId}_WorkflowChip_PanelContainer", GetWorkflowDisplayName(item.WorkflowKind), ColorAccentText, ColorAccentTinted, ColorAccentTinted, out _);
		chip.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		chip.MouseFilter = MouseFilterEnum.Ignore;
		topRow.AddChild(chip);
		Button cancelButton = CreateIconButton($"QueueCancel_{itemId}_Button", UnicodeIcons.SQUARE, ColorTextSecondary, TranslationServer.Translate("Cancel this queued item"));
		cancelButton.Pressed += () => OnQueueCancelPressed(itemId);
		topRow.AddChild(cancelButton);
		Button removeButton = CreateIconButton($"QueueRemove_{itemId}_Button", UnicodeIcons.TRASH, ColorError, TranslationServer.Translate("Remove this item from the queue and delete its files"));
		removeButton.Pressed += () => OnQueueRemovePressed(itemId);
		topRow.AddChild(removeButton);

		string mapLabel = string.IsNullOrWhiteSpace(item.MapName) ? TranslationServer.Translate("Unknown map") : item.MapName;
		Label mapText = MakeLabel(string.Format(TranslationServer.Translate("Map: {0}"), mapLabel), 9, ColorTextMuted, $"QueueItem_{itemId}_Map_Label");
		mapText.ClipText = true;
		column.AddChild(mapText);

		var progressBar = new ProgressBar
		{
			Name = $"QueueItem_{itemId}_Progress_ProgressBar",
			ShowPercentage = false,
			MinValue = 0,
			MaxValue = 100,
			CustomMinimumSize = new Vector2(0, 6),
			MouseFilter = MouseFilterEnum.Ignore
		};
		progressBar.AddThemeStyleboxOverride("background", CreatePlate(ColorFieldBackground, ColorFieldBackground, 0, 3));
		column.AddChild(progressBar);

		var statusRow = new HBoxContainer { Name = $"QueueItem_{itemId}_StatusRow_HBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
		statusRow.AddThemeConstantOverride("separation", 5);
		column.AddChild(statusRow);
		Label statusIcon = MakeIconLabel(UnicodeIcons.CIRCLE, 10, ColorTextSecondary, $"QueueItem_{itemId}_StatusIcon_Label");
		statusIcon.VerticalAlignment = VerticalAlignment.Center;
		statusRow.AddChild(statusIcon);
		Label statusLabel = MakeLabel(string.Empty, 10, ColorTextSecondary, $"QueueItem_{itemId}_Status_Label");
		statusLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		statusLabel.ClipText = true;
		statusLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		statusLabel.VerticalAlignment = VerticalAlignment.Center;
		statusRow.AddChild(statusLabel);
		Label percentLabel = MakeLabel(string.Empty, 10, ColorTextSecondary, $"QueueItem_{itemId}_Percent_Label");
		percentLabel.VerticalAlignment = VerticalAlignment.Center;
		statusRow.AddChild(percentLabel);

		var entry = new QueueCardEntry
		{
			ItemId = itemId,
			Card = card,
			CancelButton = cancelButton,
			ProgressBar = progressBar,
			StatusIcon = statusIcon,
			StatusLabel = statusLabel,
			PercentLabel = percentLabel,
			FillColor = new Color(0, 0, 0, 0)
		};
		_queueCards.Add(entry);
		card.MouseEntered += () =>
		{
			if (GodotObject.IsInstanceValid(card)) card.AddThemeStyleboxOverride("panel", CreateQueueItemStyle(entry.IsSelected, true));
		};
		card.MouseExited += () =>
		{
			if (GodotObject.IsInstanceValid(card)) card.AddThemeStyleboxOverride("panel", CreateQueueItemStyle(entry.IsSelected, false));
		};
		UpdateQueueCard(entry, item, false);
	}

	private void UpdateQueueCardStates(List<AssetWorkflowItem> filteredItems, AssetWorkflowItem? selectedItem)
	{
		if (_queueCards.Count == 0) return;
		var itemsById = new Dictionary<string, AssetWorkflowItem>(StringComparer.Ordinal);
		foreach (AssetWorkflowItem item in filteredItems)
		{
			itemsById[item.ItemId] = item;
		}
		foreach (QueueCardEntry entry in _queueCards)
		{
			if (!itemsById.TryGetValue(entry.ItemId, out AssetWorkflowItem? item)) continue;
			bool isSelected = selectedItem != null && string.Equals(selectedItem.ItemId, entry.ItemId, StringComparison.Ordinal);
			UpdateQueueCard(entry, item, isSelected);
		}
	}

	private void UpdateQueueCard(QueueCardEntry entry, AssetWorkflowItem item, bool isSelected)
	{
		if (!GodotObject.IsInstanceValid(entry.Card)) return;
		if (entry.IsSelected != isSelected)
		{
			entry.IsSelected = isSelected;
			entry.Card.AddThemeStyleboxOverride("panel", CreateQueueItemStyle(isSelected, false));
		}
		int percent = GetItemProgressPercent(item);
		if (!Mathf.IsEqualApprox((float)entry.ProgressBar.Value, percent))
		{
			entry.ProgressBar.Value = percent;
		}
		Color fillColor = GetQueueProgressColor(item);
		if (entry.FillColor != fillColor)
		{
			entry.FillColor = fillColor;
			entry.ProgressBar.AddThemeStyleboxOverride("fill", CreatePlate(fillColor, fillColor, 0, 3));
		}
		(string statusGlyph, Color statusColor) = GetItemStatusVisual(item);
		if (!string.Equals(entry.StatusIcon.Text, statusGlyph, StringComparison.Ordinal)) entry.StatusIcon.Text = statusGlyph;
		entry.StatusIcon.AddThemeColorOverride("font_color", statusColor);
		string statusText = GetItemStatusText(item);
		if (!string.Equals(entry.StatusLabel.Text, statusText, StringComparison.Ordinal)) entry.StatusLabel.Text = statusText;
		entry.StatusLabel.AddThemeColorOverride("font_color", statusColor);
		string statusTooltip = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Running && !string.IsNullOrWhiteSpace(step.StatusText))?.StatusText ?? string.Empty;
		if (!string.Equals(entry.StatusTooltip, statusTooltip, StringComparison.Ordinal))
		{
			entry.StatusTooltip = statusTooltip;
			entry.StatusLabel.TooltipText = statusTooltip;
		}
		string percentText = $"{percent}%";
		if (!string.Equals(entry.PercentLabel.Text, percentText, StringComparison.Ordinal)) entry.PercentLabel.Text = percentText;
		bool canCancel = !item.IsCancelled && item.Steps.Any(step => step.State is AssetWorkflowStepState.Pending or AssetWorkflowStepState.Queued or AssetWorkflowStepState.Running);
		if (entry.CancelButton.Disabled == canCancel) entry.CancelButton.Disabled = !canCancel;
		entry.CancelButton.TooltipText = canCancel
			? TranslationServer.Translate("Cancel this queued item")
			: TranslationServer.Translate("Nothing left to cancel.");
	}

	private static string StripReferenceImageDisplayNamePrefix(string displayName)
	{
		if (string.IsNullOrEmpty(displayName) || !displayName.StartsWith(ReferenceImageDisplayNamePrefix, StringComparison.OrdinalIgnoreCase))
		{
			return displayName;
		}
		string stripped = displayName[ReferenceImageDisplayNamePrefix.Length..];
		return stripped.Length > 0 ? stripped : displayName;
	}

	private static (string Glyph, Color Color) GetItemStatusVisual(AssetWorkflowItem item)
	{
		AssetWorkflowStep? runningStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Running);
		if (runningStep != null) return (UnicodeIcons.HOURGLASS_HALF, ColorAccentText);
		AssetWorkflowStep? queuedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Queued);
		if (queuedStep != null) return (UnicodeIcons.HOURGLASS_HALF, ColorWarning);
		AssetWorkflowStep? failedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Failed);
		if (failedStep != null) return (UnicodeIcons.CIRCLE_EXCLAMATION, ColorError);
		if (item.IsCancelled) return (UnicodeIcons.BAN, ColorTextMuted);
		if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Pending)) return (UnicodeIcons.HOURGLASS_HALF, ColorTextSecondary);
		return (UnicodeIcons.CHECK_CIRCLE, ColorSuccess);
	}

	private static (string Glyph, Color Color) GetStepVisual(AssetWorkflowStepState state)
	{
		return state switch
		{
			AssetWorkflowStepState.Running => (UnicodeIcons.HOURGLASS_HALF, ColorAccentText),
			AssetWorkflowStepState.Queued => (UnicodeIcons.HOURGLASS_HALF, ColorWarning),
			AssetWorkflowStepState.Failed => (UnicodeIcons.CIRCLE_EXCLAMATION, ColorError),
			AssetWorkflowStepState.Succeeded => (UnicodeIcons.CHECK_CIRCLE, ColorSuccess),
			AssetWorkflowStepState.Cancelled => (UnicodeIcons.BAN, ColorTextMuted),
			AssetWorkflowStepState.Pending => (UnicodeIcons.HOURGLASS_HALF, ColorTextMuted),
			_ => (UnicodeIcons.CIRCLE, ColorTextMuted)
		};
	}

	private static Color GetQueueProgressColor(AssetWorkflowItem item)
	{
		if (item.IsCancelled) return ColorTextMuted;
		if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Failed)) return ColorError;
		if (item.Steps.Count > 0 && item.Steps.All(step => step.State == AssetWorkflowStepState.Succeeded)) return ColorSuccess;
		if (AssetWorkflowQueue.IsPaused) return ColorWarning;
		if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Running)) return ColorAccent;
		return ColorDropZoneBorder;
	}

	private static int GetItemProgressPercent(AssetWorkflowItem item)
	{
		int total = Math.Max(1, item.Steps.Count);
		int completed = item.Steps.Count(step => step.State == AssetWorkflowStepState.Succeeded);
		if (item.IsCancelled) return (int)Math.Round(100.0 * completed / total);
		if (item.Steps.Count > 0 && item.Steps.All(step => step.State == AssetWorkflowStepState.Succeeded)) return 100;
		AssetWorkflowStep? runningStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Running);
		if (runningStep != null)
		{
			int stepPercent = ParsePercentFromStatusText(runningStep.StatusText);
			double fraction = completed + (stepPercent >= 0 ? Math.Clamp(stepPercent, 0, 100) / 100.0 : 0.0);
			return Math.Clamp((int)Math.Round(100.0 * fraction / total), 0, 99);
		}
		return Math.Clamp((int)Math.Round(100.0 * completed / total), 0, 100);
	}

	private static int ParsePercentFromStatusText(string? statusText)
	{
		if (string.IsNullOrWhiteSpace(statusText)) return -1;
		int percentIndex = statusText.LastIndexOf('%');
		if (percentIndex <= 0) return -1;
		int start = percentIndex - 1;
		while (start >= 0 && char.IsDigit(statusText[start])) start--;
		string digits = statusText.Substring(start + 1, percentIndex - start - 1);
		return int.TryParse(digits, out int percent) ? percent : -1;
	}

	private static string GetItemStatusText(AssetWorkflowItem item)
	{
		AssetWorkflowStep? runningStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Running);
		if (runningStep != null) return string.Format(TranslationServer.Translate("Running: {0}"), runningStep.DisplayName);
		AssetWorkflowStep? queuedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Queued);
		if (queuedStep != null) return string.Format(TranslationServer.Translate("Queued: {0}"), queuedStep.DisplayName);
		AssetWorkflowStep? failedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Failed);
		if (failedStep != null) return string.Format(TranslationServer.Translate("Failed: {0}"), failedStep.DisplayName);
		if (item.IsCancelled) return TranslationServer.Translate("Cancelled");
		if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Pending)) return TranslationServer.Translate("Waiting");
		return TranslationServer.Translate("Complete");
	}

	private static string GetStepStateText(AssetWorkflowStepState state)
	{
		return state switch
		{
			AssetWorkflowStepState.Pending => TranslationServer.Translate("Waiting"),
			AssetWorkflowStepState.Queued => TranslationServer.Translate("Queued"),
			AssetWorkflowStepState.Running => TranslationServer.Translate("Running"),
			AssetWorkflowStepState.Succeeded => TranslationServer.Translate("Done"),
			AssetWorkflowStepState.Failed => TranslationServer.Translate("Failed"),
			AssetWorkflowStepState.Cancelled => TranslationServer.Translate("Cancelled"),
			_ => state.ToString()
		};
	}

	private static string GetVersionStageDisplayName(string stage)
	{
		return stage switch
		{
			AssetWorkflowService.ReferenceSourceStage => TranslationServer.Translate("Source Image"),
			AssetWorkflowService.ReferenceRawStage => TranslationServer.Translate("Raw Image"),
			AssetWorkflowService.ReferenceReposedStage => TranslationServer.Translate("Re-posed Image"),
			AssetWorkflowService.ReferenceImageStage => TranslationServer.Translate("Background Removal"),
			AssetWorkflowService.RemoveTextStage => TranslationServer.Translate("Text-Removed Image"),
			AssetWorkflowService.SeamlessStage => TranslationServer.Translate("Seamless Image"),
			AssetWorkflowService.PbrAlbedoStage => TranslationServer.Translate("Downscaled Reference"),
			AssetWorkflowService.PhotorealReferenceStage => TranslationServer.Translate("Photoreal Reference"),
			AssetWorkflowService.PbrReferenceStage => TranslationServer.Translate("PBR Reference"),
			AssetWorkflowService.MeshStage => TranslationServer.Translate("Mesh"),
			AssetWorkflowService.TexturedMeshStage => TranslationServer.Translate("Textured Mesh"),
			AssetWorkflowService.RiggedMeshStage => TranslationServer.Translate("Rig Bones"),
			AssetWorkflowService.LodMeshStage => TranslationServer.Translate("LOD (decimate & mip-map)"),
			AssetWorkflowService.FinalizeStage => TranslationServer.Translate("Finalized Asset"),
			_ => stage
		};
	}

	private void RefreshQueueDetail(AssetWorkflowItem? item)
	{
		if (item == null)
		{
			_queueDetailPlaceholder.Visible = true;
			_queueDetailVBox.Visible = false;
			_lastQueueDetailSignature = string.Empty;
			_queueDetailStepDurationLabels.Clear();
			return;
		}
		_queueDetailPlaceholder.Visible = false;
		_queueDetailVBox.Visible = true;
		string mapLabel = string.IsNullOrWhiteSpace(item.MapName) ? TranslationServer.Translate("Unknown map") : item.MapName;
		if (!string.Equals(_lblQueueDetailTitle.Text, item.DisplayName, StringComparison.Ordinal))
		{
			_lblQueueDetailTitle.Text = item.DisplayName;
			_lblQueueDetailTitle.TooltipText = item.DisplayName;
		}
		_lblQueueDetailWorkflowChip.Text = GetWorkflowDisplayName(item.WorkflowKind);
		_lblQueueDetailMap.Text = string.Format(TranslationServer.Translate("Map: {0}"), mapLabel);
		_lblQueueDetailProgress.Text = BuildQueueItemProgressText(item);

		string assetSignature = string.Join("|", item.Versions.Select(version => $"{version.VersionId}:{version.Stage}:{version.OutputPath}"));
		item.Options.TryGetValue("InputMode", out string? storedInputMode);
		bool usedSourceImage = string.Equals(storedInputMode, "source", StringComparison.Ordinal)
			|| item.Versions.Any(version => string.Equals(version.Stage, AssetWorkflowService.ReferenceSourceStage, StringComparison.Ordinal));
		string originalPrompt = string.Empty;
		if (!usedSourceImage)
		{
			if (!item.Options.TryGetValue("Prompt", out string? storedPrompt) || string.IsNullOrWhiteSpace(storedPrompt))
			{
				item.Options.TryGetValue("Subject", out storedPrompt);
			}
			originalPrompt = storedPrompt ?? string.Empty;
		}
		assetSignature += $"#{originalPrompt}";
		string stepSignature = string.Join("|", item.Steps.Where(step => step.State != AssetWorkflowStepState.Succeeded).Select(step => $"{step.StepId}:{step.DisplayName}:{step.State}:{step.Error}:{step.StatusText}:{step.StartedUtc}:{step.FinishedUtc}"));
		string detailSignature = $"{item.ItemId}##{item.IsCancelled}##{assetSignature}##{stepSignature}";
		if (string.Equals(detailSignature, _lastQueueDetailSignature, StringComparison.Ordinal))
		{
			UpdateQueueDetailStepDurations(item);
			return;
		}
		_lastQueueDetailSignature = detailSignature;

		ClearChildren(_queueDetailAssets);
		bool hasOriginalPrompt = !string.IsNullOrWhiteSpace(originalPrompt);
		if (item.Versions.Count == 0 && !hasOriginalPrompt)
		{
			Label noneLabel = MakeLabel(TranslationServer.Translate("No assets generated yet."), 10, ColorTextMuted, "QueueDetailAssetsEmpty_Label");
			_queueDetailAssets.AddChild(noneLabel);
		}
		else
		{
			if (hasOriginalPrompt)
			{
				PanelContainer promptRow = CreatePanel("QueueOriginalPrompt_Row_PanelContainer", CreatePlate(ColorOptionsBackground, ColorSubtleBorder, 1, 4, 6, 4));
				promptRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
				_queueDetailAssets.AddChild(promptRow);
				var promptRowBox = new HBoxContainer { Name = "QueueOriginalPrompt_HBoxContainer" };
				promptRowBox.AddThemeConstantOverride("separation", 6);
				promptRow.AddChild(promptRowBox);
				Label promptIcon = MakeIconLabel(UnicodeIcons.EDIT, 10, ColorAccentText, "QueueOriginalPrompt_Icon_Label");
				promptIcon.VerticalAlignment = VerticalAlignment.Center;
				promptRowBox.AddChild(promptIcon);
				Label promptLabel = MakeWrappedLabel(string.Format(TranslationServer.Translate("Original Prompt: {0}"), originalPrompt), 10, ColorText, 0);
				promptLabel.Name = "QueueOriginalPrompt_Label";
				promptLabel.TooltipText = originalPrompt;
				promptRowBox.AddChild(promptLabel);
			}
			foreach (WorkflowVersion version in item.Versions)
			{
				string versionPath = version.OutputPath;
				string stageLabel = GetVersionStageDisplayName(version.Stage);
				PanelContainer row = CreatePanel($"QueueAsset_{version.VersionId}_Row_PanelContainer", CreatePlate(ColorOptionsBackground, ColorSubtleBorder, 1, 4, 6, 4));
				row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
				_queueDetailAssets.AddChild(row);
				var rowBox = new HBoxContainer { Name = $"QueueAsset_{version.VersionId}_HBoxContainer" };
				rowBox.AddThemeConstantOverride("separation", 6);
				row.AddChild(rowBox);
				Label icon = MakeIconLabel(UnicodeIcons.CHECK, 10, ColorSuccess, $"QueueAsset_{version.VersionId}_Icon_Label");
				icon.VerticalAlignment = VerticalAlignment.Center;
				rowBox.AddChild(icon);
				Label label = MakeLabel(string.Format(TranslationServer.Translate("{0}: {1}"), stageLabel, Path.GetFileName(versionPath)), 10, ColorText, $"QueueAsset_{version.VersionId}_Label");
				label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
				label.ClipText = true;
				label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
				label.VerticalAlignment = VerticalAlignment.Center;
				label.TooltipText = versionPath;
				rowBox.AddChild(label);
			}
		}

		ClearChildren(_queueDetailSteps);
		_queueDetailStepDurationLabels.Clear();
		List<AssetWorkflowStep> remainingSteps = item.Steps.Where(step => step.State != AssetWorkflowStepState.Succeeded).ToList();
		if (remainingSteps.Count == 0)
		{
			Label completeLabel = MakeWrappedLabel(TranslationServer.Translate("Nothing left. All steps finished."), 10, ColorSuccess, 0);
			completeLabel.Name = "QueueDetailStepsComplete_Label";
			_queueDetailSteps.AddChild(completeLabel);
			return;
		}
		DateTime utcNow = DateTime.UtcNow;
		foreach (AssetWorkflowStep step in remainingSteps)
		{
			(string glyph, Color color) = GetStepVisual(step.State);
			PanelContainer row = CreatePanel($"QueueDetailStep_{step.StepId}_PanelContainer", CreatePlate(ColorOptionsBackground, ColorSubtleBorder, 1, 4, 6, 5));
			row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			_queueDetailSteps.AddChild(row);
			var rowBox = new HBoxContainer { Name = $"QueueDetailStep_{step.StepId}_HBoxContainer" };
			rowBox.AddThemeConstantOverride("separation", 6);
			row.AddChild(rowBox);
			Label icon = MakeIconLabel(glyph, 10, color, $"QueueDetailStep_{step.StepId}_Icon_Label");
			icon.VerticalAlignment = VerticalAlignment.Center;
			rowBox.AddChild(icon);
			var textColumn = new VBoxContainer { Name = $"QueueDetailStep_{step.StepId}_Text_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
			textColumn.AddThemeConstantOverride("separation", 1);
			rowBox.AddChild(textColumn);
			Label nameLabel = MakeLabel(step.DisplayName, 11, ColorText, $"QueueDetailStep_{step.StepId}_Name_Label");
			nameLabel.ClipText = true;
			nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
			nameLabel.TooltipText = step.DisplayName;
			textColumn.AddChild(nameLabel);
			string extra = step.State == AssetWorkflowStepState.Failed && !string.IsNullOrWhiteSpace(step.Error)
				? step.Error
				: step.State == AssetWorkflowStepState.Running && !string.IsNullOrWhiteSpace(step.StatusText)
					? step.StatusText
					: string.Empty;
			if (extra.Length > 0)
			{
				Label detailLabel = MakeWrappedLabel(extra, 9, step.State == AssetWorkflowStepState.Failed ? ColorError : ColorTextSecondary, 0);
				detailLabel.Name = $"QueueDetailStep_{step.StepId}_Detail_Label";
				textColumn.AddChild(detailLabel);
			}
			Label durationLabel = MakeLabel(FormatStepWallTime(step, utcNow), 10, ColorTextSecondary, $"QueueDetailStep_{step.StepId}_Duration_Label");
			durationLabel.CustomMinimumSize = new Vector2(68, 0);
			durationLabel.HorizontalAlignment = HorizontalAlignment.Right;
			durationLabel.VerticalAlignment = VerticalAlignment.Center;
			rowBox.AddChild(durationLabel);
			_queueDetailStepDurationLabels[step.StepId] = durationLabel;
			PanelContainer stateChip = CreateChip($"QueueDetailStep_{step.StepId}_StateChip_PanelContainer", GetStepStateText(step.State), color, new Color(color.R, color.G, color.B, 0.16f), new Color(color.R, color.G, color.B, 0.45f), out _);
			stateChip.SizeFlagsVertical = SizeFlags.ShrinkCenter;
			rowBox.AddChild(stateChip);
		}
	}

	private void UpdateQueueDetailStepDurations(AssetWorkflowItem item)
	{
		if (_queueDetailStepDurationLabels.Count == 0) return;
		DateTime utcNow = DateTime.UtcNow;
		foreach (KeyValuePair<string, Label> entry in _queueDetailStepDurationLabels)
		{
			if (!GodotObject.IsInstanceValid(entry.Value)) continue;
			AssetWorkflowStep? step = item.Steps.FirstOrDefault(candidate => string.Equals(candidate.StepId, entry.Key, StringComparison.Ordinal));
			if (step == null) continue;
			string durationText = FormatStepWallTime(step, utcNow);
			if (!string.Equals(entry.Value.Text, durationText, StringComparison.Ordinal)) entry.Value.Text = durationText;
		}
	}

	private static string FormatStepWallTime(AssetWorkflowStep step, DateTime utcNow)
	{
		if (!DateTime.TryParse(step.StartedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime startedUtc))
		{
			return "0:00 min";
		}
		DateTime finishedUtc = utcNow;
		if (!string.IsNullOrWhiteSpace(step.FinishedUtc)
			&& DateTime.TryParse(step.FinishedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsedFinishedUtc))
		{
			finishedUtc = parsedFinishedUtc;
		}
		TimeSpan elapsed = finishedUtc.ToUniversalTime() - startedUtc.ToUniversalTime();
		if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
		long totalSeconds = (long)Math.Floor(elapsed.TotalSeconds);
		long minutes = totalSeconds / 60;
		long seconds = totalSeconds % 60;
		return FormattableString.Invariant($"{minutes}:{seconds:00} min");
	}

	private static string BuildQueueItemProgressText(AssetWorkflowItem item)
	{
		AssetWorkflowStep? runningStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Running);
		if (runningStep != null)
		{
			return string.IsNullOrWhiteSpace(runningStep.StatusText)
				? string.Format(TranslationServer.Translate("Running: {0}"), runningStep.DisplayName)
				: string.Format(TranslationServer.Translate("Running: {0} — {1}"), runningStep.DisplayName, runningStep.StatusText);
		}
		AssetWorkflowStep? failedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Failed);
		if (failedStep != null)
		{
			return string.IsNullOrWhiteSpace(failedStep.Error)
				? string.Format(TranslationServer.Translate("Failed: {0}"), failedStep.DisplayName)
				: string.Format(TranslationServer.Translate("Failed: {0} — {1}"), failedStep.DisplayName, failedStep.Error);
		}
		if (item.IsCancelled) return TranslationServer.Translate("Cancelled");
		AssetWorkflowStep? pendingStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Pending);
		if (pendingStep != null) return string.Format(TranslationServer.Translate("Waiting: {0}"), pendingStep.DisplayName);
		if (item.Steps.Count > 0 && item.Steps.All(step => step.State == AssetWorkflowStepState.Succeeded)) return TranslationServer.Translate("All steps complete.");
		return TranslationServer.Translate("Idle");
	}

	private void OnQueueItemSelected(string itemId)
	{
		if (string.Equals(_selectedQueueItemId, itemId, StringComparison.Ordinal)) return;
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
		if (item == null) return;
		bool switchingWorkflow = !string.Equals(_selectedWorkflowKind, item.WorkflowKind, StringComparison.Ordinal)
			&& AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out _);
		_selectedQueueItemId = itemId;
		if (switchingWorkflow)
		{
			SwitchWorkflow(item.WorkflowKind, preserveQueueSelection: true);
			return;
		}
		ResetItemViewState();
		if (!string.Equals(_selectedWorkflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal))
		{
			_selectedReferenceVersionId = item.Versions.LastOrDefault(version => version.Stage == AssetWorkflowService.ReferenceImageStage)?.VersionId;
		}
		_lastQueueDetailSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueueMapFilterSelected(long index)
	{
		if (_updatingQueueMapFilter) return;
		if (index < 0 || index >= _queueMapFilterValues.Count) return;
		_selectedQueueMapFilter = _queueMapFilterValues[(int)index];
		_lastQueueListSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueuePausePressed()
	{
		AssetWorkflowQueue.SetPaused(!AssetWorkflowQueue.IsPaused);
		RefreshRuntimeState();
	}

	private void OnQueueCancelPressed(string itemId)
	{
		AssetWorkflowQueue.CancelItem(itemId);
		_lastQueueDetailSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueueClearFinishedPressed()
	{
		AssetWorkflowQueue.ClearSuccessfulItems();
		RefreshAfterQueueCleared();
	}

	private void OnQueueClearFailuresPressed()
	{
		AssetWorkflowQueue.ClearFailedItems();
		RefreshAfterQueueCleared();
	}

	private void RefreshAfterQueueCleared()
	{
		if (!string.IsNullOrEmpty(_selectedQueueItemId) && AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) == null)
		{
			_selectedQueueItemId = null;
			ResetItemViewState();
		}
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueueRemovePressed(string itemId)
	{
		string capturedItemId = itemId;
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
		int fileCount = item?.Versions.Count ?? 0;
		string message = fileCount > 0
			? string.Format(TranslationServer.Translate("Remove this item from the queue and delete its {0} generated files? This cannot be undone."), fileCount)
			: TranslationServer.Translate("Remove this item from the queue? This cannot be undone.");
		Hud?.ShowConfirmationDialog(
			message,
			() => RemoveQueueItem(capturedItemId),
			confirmText: TranslationServer.Translate("REMOVE"),
			cancelText: TranslationServer.Translate("CANCEL"));
	}

	private void RemoveQueueItem(string itemId)
	{
		AssetWorkflowQueue.RemoveItem(itemId);
		if (string.Equals(_selectedQueueItemId, itemId, StringComparison.Ordinal))
		{
			_selectedQueueItemId = null;
			ResetItemViewState();
		}
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueueResizeHandleGuiInput(InputEvent @event)
	{
		if (@event is InputEventMouseButton mouseButton && mouseButton.ButtonIndex == MouseButton.Left)
		{
			_queueResizeDragging = mouseButton.Pressed;
			if (mouseButton.Pressed)
			{
				_queueResizeStartMouseX = GetViewport().GetMousePosition().X;
				_queueResizeStartWidth = _queuePanel.Size.X > 0 ? _queuePanel.Size.X : _queuePanel.CustomMinimumSize.X;
				_queueResizeHandle.AcceptEvent();
			}
		}
		else if (@event is InputEventMouseMotion && _queueResizeDragging)
		{
			float deltaX = GetViewport().GetMousePosition().X - _queueResizeStartMouseX;
			float width = Mathf.Clamp(_queueResizeStartWidth - deltaX, QueueMinWidth, QueueMaxWidth);
			_queuePanel.CustomMinimumSize = new Vector2(width, 0);
			_queuePanel.Size = new Vector2(width, _queuePanel.Size.Y);
		}
	}
}
