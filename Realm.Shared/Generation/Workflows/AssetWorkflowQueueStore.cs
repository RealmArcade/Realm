using System.Text.Json;
using System.Text.Json.Serialization;

namespace Realm.Shared.Generation.Workflows;

public enum AssetWorkflowStepState
{
	Pending,
	Queued,
	Running,
	Succeeded,
	Failed,
	Cancelled
}

public class WorkflowVersion
{
	public string VersionId { get; set; } = string.Empty;
	public string Stage { get; set; } = string.Empty;
	public string? ParentVersionId { get; set; }
	public string OutputPath { get; set; } = string.Empty;
	public string? Prompt { get; set; }
	public string? Tags { get; set; }
	public long Seed { get; set; }
	public string CreatedUtc { get; set; } = string.Empty;
	public Dictionary<string, string> Metadata { get; set; } = new();
}

public class AssetWorkflowStep
{
	public string StepId { get; set; } = string.Empty;
	public string Stage { get; set; } = string.Empty;
	public string ModelKey { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public AssetWorkflowStepState State { get; set; } = AssetWorkflowStepState.Pending;
	public string StartedUtc { get; set; } = string.Empty;
	public string FinishedUtc { get; set; } = string.Empty;
	public string? Error { get; set; }
	public string? StatusText { get; set; }
	public string? OutputVersionId { get; set; }
	public Dictionary<string, string> Parameters { get; set; } = new();
}

public class AssetWorkflowItem
{
	public string ItemId { get; set; } = string.Empty;
	public long Sequence { get; set; }
	public string WorkflowKind { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public string MapName { get; set; } = string.Empty;
	public string WorkspacePath { get; set; } = string.Empty;
	public string CreatedUtc { get; set; } = string.Empty;
	public string UpdatedUtc { get; set; } = string.Empty;
	public WorkflowJobPriority Priority { get; set; } = WorkflowJobPriority.Foreground;
	public bool IsCancelled { get; set; }
	public List<AssetWorkflowStep> Steps { get; set; } = new();
	public List<WorkflowVersion> Versions { get; set; } = new();
	public Dictionary<string, string> Options { get; set; } = new();

	[JsonIgnore]
	public bool PersistToDisk { get; set; } = true;

	[JsonIgnore]
	public bool IsHidden { get; set; }

	public AssetWorkflowStep? GetNextPendingStep()
	{
		foreach (AssetWorkflowStep step in Steps)
		{
			if (step.State == AssetWorkflowStepState.Succeeded) continue;
			if (step.State == AssetWorkflowStepState.Pending) return step;
			return null;
		}

		return null;
	}

	public bool HasActiveOrPendingSteps()
	{
		if (IsCancelled) return false;
		foreach (AssetWorkflowStep step in Steps)
		{
			if (step.State == AssetWorkflowStepState.Succeeded) continue;
			return step.State is AssetWorkflowStepState.Pending or AssetWorkflowStepState.Queued or AssetWorkflowStepState.Running;
		}

		return false;
	}

	public bool HasCompletedSuccessfully()
	{
		if (IsCancelled) return false;
		foreach (AssetWorkflowStep step in Steps)
		{
			if (step.State != AssetWorkflowStepState.Succeeded) return false;
		}

		return true;
	}

	public bool HasFinishedWithFailure()
	{
		if (HasActiveOrPendingSteps()) return false;
		return !HasCompletedSuccessfully();
	}
}

public static class AssetWorkflowQueueStore
{
	private class QueueSnapshot
	{
		public long NextSequence { get; set; }
		public List<AssetWorkflowItem> Items { get; set; } = new();
	}

	private static readonly object SyncRoot = new();
	private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
	private static readonly string DefaultAppDataRoot = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli");
	private static readonly List<AssetWorkflowItem> Items = new();
	private static bool _loaded;
	private static long _nextSequence;

	public static string WorkflowsRoot
	{
		get
		{
			string? overrideDirectory = Environment.GetEnvironmentVariable("REALM_WORKFLOW_DIR");
			return string.IsNullOrWhiteSpace(overrideDirectory) ? Path.Combine(DefaultAppDataRoot, "Workflows") : overrideDirectory;
		}
	}

	public static string QueueFilePath => Path.Combine(WorkflowsRoot, "queue.json");

	public static string ItemDirectory(string itemId) => Path.Combine(WorkflowsRoot, "items", itemId);

	public static string CreateStageOutputPath(string itemId, string stage, string extension)
	{
		if (!WorkflowIntermediateStore.IsSupportedOutputExtension(extension))
		{
			throw new ArgumentException("Workflow output files must use a supported format (.png, .glb, .wav, .rtex, .rmesh, .raud, .ranim).", nameof(extension));
		}

		string stageDirectory = Path.Combine(ItemDirectory(itemId), stage);
		Directory.CreateDirectory(stageDirectory);
		string fileName = $"{stage}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}{extension}";
		return Path.Combine(stageDirectory, fileName);
	}

	public static string CreateBackupDirectory(string itemId, string label)
	{
		string backupDirectory = Path.Combine(ItemDirectory(itemId), "backups", label);
		Directory.CreateDirectory(backupDirectory);
		return backupDirectory;
	}

	public static AssetWorkflowItem CreateItem(AssetWorkflowItem item)
	{
		string now = DateTime.UtcNow.ToString("O");
		if (string.IsNullOrWhiteSpace(item.ItemId))
		{
			item.ItemId = $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..8]}";
		}

		if (string.IsNullOrEmpty(item.CreatedUtc)) item.CreatedUtc = now;
		item.UpdatedUtc = now;

		lock (SyncRoot)
		{
			EnsureLoadedUnlocked();
			if (item.Sequence <= 0) item.Sequence = ++_nextSequence;
			else _nextSequence = Math.Max(_nextSequence, item.Sequence);
			Items.Add(item);
			if (item.PersistToDisk) SaveUnlocked();
			return CloneItem(item);
		}
	}

	public static IReadOnlyList<AssetWorkflowItem> ListItems(bool includeHidden = false)
	{
		lock (SyncRoot)
		{
			EnsureLoadedUnlocked();
			return Items
				.Where(item => includeHidden || !item.IsHidden)
				.OrderBy(item => (int)item.Priority)
				.ThenBy(item => item.Sequence)
				.Select(CloneItem)
				.ToList();
		}
	}

	public static IReadOnlyList<AssetWorkflowItem> ListAllItems(bool includeHidden = true)
	{
		return ListItems(includeHidden);
	}

	public static AssetWorkflowItem? GetItem(string? itemId)
	{
		if (string.IsNullOrWhiteSpace(itemId)) return null;
		string trimmedItemId = itemId.Trim();
		lock (SyncRoot)
		{
			EnsureLoadedUnlocked();
			AssetWorkflowItem? item = Items.FirstOrDefault(candidate => string.Equals(candidate.ItemId, trimmedItemId, StringComparison.Ordinal));
			return item == null ? null : CloneItem(item);
		}
	}

	public static bool UpdateItem(string itemId, Func<AssetWorkflowItem, bool> update, bool persist = true)
	{
		if (string.IsNullOrWhiteSpace(itemId)) return false;
		string trimmedItemId = itemId.Trim();
		lock (SyncRoot)
		{
			EnsureLoadedUnlocked();
			AssetWorkflowItem? item = Items.FirstOrDefault(candidate => string.Equals(candidate.ItemId, trimmedItemId, StringComparison.Ordinal));
			if (item == null) return false;
			int previousVersionCount = item.Versions.Count;
			if (!update(item)) return false;
			item.UpdatedUtc = DateTime.UtcNow.ToString("O");
			if (persist && item.PersistToDisk) SaveUnlocked();
			if (item.Versions.Count > previousVersionCount)
			{
				AssetWorkflowQueue.UnreadAlerts = true;
			}

			return true;
		}
	}

	public static bool UpdateStep(string itemId, string stepId, Action<AssetWorkflowStep> update, bool persist = true)
	{
		return UpdateItem(itemId, item =>
		{
			AssetWorkflowStep? step = item.Steps.FirstOrDefault(candidate => string.Equals(candidate.StepId, stepId, StringComparison.Ordinal));
			if (step == null) return false;
			update(step);
			return true;
		}, persist);
	}

	public static bool AppendStep(string itemId, AssetWorkflowStep step, bool resetCancellation = false)
	{
		if (!UpdateItem(itemId, item =>
		{
			item.Steps.Add(step);
			if (resetCancellation)
			{
				item.IsCancelled = false;
			}
			return true;
		}))
		{
			return false;
		}

		AssetWorkflowQueue.Wake();
		return true;
	}

	public static bool RemoveItem(string itemId)
	{
		if (string.IsNullOrWhiteSpace(itemId)) return false;
		string trimmedItemId = itemId.Trim();
		lock (SyncRoot)
		{
			EnsureLoadedUnlocked();
			AssetWorkflowItem? item = Items.FirstOrDefault(candidate => string.Equals(candidate.ItemId, trimmedItemId, StringComparison.Ordinal));
			if (item == null) return false;
			Items.Remove(item);
			if (item.PersistToDisk) SaveUnlocked();
		}

		string directoryPath = ItemDirectory(trimmedItemId);
		if (Directory.Exists(directoryPath))
		{
			for (int attempt = 0; attempt < 5; attempt++)
			{
				try
				{
					Directory.Delete(directoryPath, true);
					break;
				}
				catch
				{
					Thread.Sleep(100);
				}
			}
		}

		return true;
	}

	public static bool HasUnfinishedPersistedItems()
	{
		lock (SyncRoot)
		{
			EnsureLoadedUnlocked();
			return Items.Any(item => item.PersistToDisk && !item.IsCancelled && item.HasActiveOrPendingSteps());
		}
	}

	public static void ResetInterruptedSteps()
	{
		lock (SyncRoot)
		{
			EnsureLoadedUnlocked();
			bool changed = false;
			foreach (AssetWorkflowItem item in Items)
			{
				if (!item.PersistToDisk) continue;
				foreach (AssetWorkflowStep step in item.Steps)
				{
					if (step.State != AssetWorkflowStepState.Running && step.State != AssetWorkflowStepState.Queued) continue;
					step.State = item.IsCancelled ? AssetWorkflowStepState.Cancelled : AssetWorkflowStepState.Pending;
					step.StartedUtc = string.Empty;
					step.FinishedUtc = string.Empty;
					step.StatusText = null;
					step.Error = null;
					changed = true;
				}
			}

			if (changed) SaveUnlocked();
		}
	}

	private static void EnsureLoadedUnlocked()
	{
		if (_loaded) return;
		_loaded = true;
		string queueFilePath = QueueFilePath;
		if (!File.Exists(queueFilePath)) return;
		try
		{
			QueueSnapshot? snapshot = JsonSerializer.Deserialize<QueueSnapshot>(File.ReadAllText(queueFilePath), SerializerOptions);
			if (snapshot == null) return;
			_nextSequence = snapshot.NextSequence;
			foreach (AssetWorkflowItem item in snapshot.Items)
			{
				if (string.IsNullOrWhiteSpace(item.ItemId)) continue;
				item.PersistToDisk = true;
				Items.Add(item);
				_nextSequence = Math.Max(_nextSequence, item.Sequence);
				foreach (AssetWorkflowStep step in item.Steps)
				{
					if (step.State != AssetWorkflowStepState.Running && step.State != AssetWorkflowStepState.Queued) continue;
					step.State = item.IsCancelled ? AssetWorkflowStepState.Cancelled : AssetWorkflowStepState.Pending;
					step.StartedUtc = string.Empty;
					step.FinishedUtc = string.Empty;
					step.StatusText = null;
					step.Error = null;
				}
			}
		}
		catch
		{
		}
	}

	private static void SaveUnlocked()
	{
		Directory.CreateDirectory(WorkflowsRoot);
		var snapshot = new QueueSnapshot
		{
			NextSequence = _nextSequence,
			Items = Items.Where(item => item.PersistToDisk).ToList()
		};
		string temporaryPath = QueueFilePath + ".tmp";
		File.WriteAllText(temporaryPath, JsonSerializer.Serialize(snapshot, SerializerOptions));
		File.Move(temporaryPath, QueueFilePath, true);
	}

	private static AssetWorkflowItem CloneItem(AssetWorkflowItem item)
	{
		return new AssetWorkflowItem
		{
			ItemId = item.ItemId,
			Sequence = item.Sequence,
			WorkflowKind = item.WorkflowKind,
			DisplayName = item.DisplayName,
			MapName = item.MapName,
			WorkspacePath = item.WorkspacePath,
			CreatedUtc = item.CreatedUtc,
			UpdatedUtc = item.UpdatedUtc,
			Priority = item.Priority,
			IsCancelled = item.IsCancelled,
			PersistToDisk = item.PersistToDisk,
			IsHidden = item.IsHidden,
			Steps = item.Steps.Select(CloneStep).ToList(),
			Versions = item.Versions.Select(CloneVersion).ToList(),
			Options = new Dictionary<string, string>(item.Options, StringComparer.Ordinal)
		};
	}

	private static AssetWorkflowStep CloneStep(AssetWorkflowStep step)
	{
		return new AssetWorkflowStep
		{
			StepId = step.StepId,
			Stage = step.Stage,
			ModelKey = step.ModelKey,
			DisplayName = step.DisplayName,
			State = step.State,
			StartedUtc = step.StartedUtc,
			FinishedUtc = step.FinishedUtc,
			Error = step.Error,
			StatusText = step.StatusText,
			OutputVersionId = step.OutputVersionId,
			Parameters = new Dictionary<string, string>(step.Parameters, StringComparer.Ordinal)
		};
	}

	private static WorkflowVersion CloneVersion(WorkflowVersion version)
	{
		return new WorkflowVersion
		{
			VersionId = version.VersionId,
			Stage = version.Stage,
			ParentVersionId = version.ParentVersionId,
			OutputPath = version.OutputPath,
			Prompt = version.Prompt,
			Tags = version.Tags,
			Seed = version.Seed,
			CreatedUtc = version.CreatedUtc,
			Metadata = new Dictionary<string, string>(version.Metadata, StringComparer.Ordinal)
		};
	}
}
