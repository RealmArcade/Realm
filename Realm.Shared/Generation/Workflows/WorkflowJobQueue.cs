namespace Realm.Shared.Generation.Workflows;

public enum WorkflowJobPriority
{
	Foreground = 0,
	Background = 1
}

public enum WorkflowJobState
{
	Queued,
	Running,
	Succeeded,
	Failed,
	Cancelled
}

public static class AssetWorkflowQueue
{
	public const int ChunkSize = 10;

	private class WorkflowBatch
	{
		public string ModelKey { get; init; } = string.Empty;
		public WorkflowJobPriority Priority { get; init; }
		public List<string> ItemIds { get; init; } = new();
	}

	private static readonly object SyncRoot = new();
	private static readonly Dictionary<string, CancellationTokenSource> ItemCancellationSources = new(StringComparer.Ordinal);
	private static readonly HashSet<string> CancelledItemIds = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, List<Action<GenerationResult>>> StepCompletionCallbacks = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, Func<AssetWorkflowItem, AssetWorkflowStep, Action<string>, GenerationResult>> StepExecutors = new(StringComparer.Ordinal);
	private static Thread? _workerThread;
	private static bool _paused = true;
	private static volatile bool _shuttingDown;
	private static int _unreadAlerts;
	[ThreadStatic]
	private static string? _currentItemId;

	static AssetWorkflowQueue()
	{
		AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
	}

	public static string? CurrentItemId => _currentItemId;

	public static bool UnreadAlerts
	{
		get => Volatile.Read(ref _unreadAlerts) != 0;
		set => Volatile.Write(ref _unreadAlerts, value ? 1 : 0);
	}

	public static bool IsPaused
	{
		get
		{
			lock (SyncRoot)
			{
				return _paused;
			}
		}
	}

	public static bool HasActiveJobs
	{
		get
		{
			IReadOnlyList<AssetWorkflowItem> items = AssetWorkflowQueueStore.ListItems(includeHidden: true);
			foreach (AssetWorkflowItem item in items)
			{
				if (item.HasActiveOrPendingSteps()) return true;
			}

			return false;
		}
	}

	public static void RegisterStepExecutor(string stage, Func<AssetWorkflowItem, AssetWorkflowStep, Action<string>, GenerationResult> executor)
	{
		if (string.IsNullOrWhiteSpace(stage) || executor == null) return;
		lock (SyncRoot)
		{
			StepExecutors[stage] = executor;
		}
	}

	public static bool HasStepExecutor(string stage)
	{
		if (string.IsNullOrWhiteSpace(stage)) return false;
		lock (SyncRoot)
		{
			return StepExecutors.ContainsKey(stage);
		}
	}

	public static void RegisterStepCompletionCallback(string stepId, Action<GenerationResult> callback)
	{
		if (string.IsNullOrWhiteSpace(stepId) || callback == null) return;
		lock (SyncRoot)
		{
			if (!StepCompletionCallbacks.TryGetValue(stepId, out List<Action<GenerationResult>>? callbacks))
			{
				callbacks = new List<Action<GenerationResult>>();
				StepCompletionCallbacks[stepId] = callbacks;
			}

			callbacks.Add(callback);
		}
	}

	public static void InitializeAndResume()
	{
		bool workerAlive;
		lock (SyncRoot)
		{
			workerAlive = _workerThread != null && _workerThread.IsAlive;
		}
		if (!workerAlive) AssetWorkflowQueueStore.ResetInterruptedSteps();
		EnsureWorkerStarted();
		SetPaused(false);
		Wake();
	}

	public static void Wake()
	{
		lock (SyncRoot)
		{
			if (_shuttingDown) return;
			EnsureWorkerStarted();
			Monitor.PulseAll(SyncRoot);
		}
	}

	public static string EnqueueItem(AssetWorkflowItem item)
	{
		if (item == null || item.Steps.Count == 0) return string.Empty;
		AssetWorkflowItem created = AssetWorkflowQueueStore.CreateItem(item);
		Wake();
		return created.ItemId;
	}

	public static AssetWorkflowItem? GetItem(string? itemId)
	{
		return AssetWorkflowQueueStore.GetItem(itemId);
	}

	public static IReadOnlyList<AssetWorkflowItem> GetItems(bool includeHidden = false)
	{
		return AssetWorkflowQueueStore.ListItems(includeHidden);
	}

	public static bool CancelItem(string itemId)
	{
		if (string.IsNullOrWhiteSpace(itemId)) return false;
		string trimmedItemId = itemId.Trim();
		AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(trimmedItemId);
		if (existingItem == null) return false;
		CancellationTokenSource? cancellationSource = null;
		bool updated = AssetWorkflowQueueStore.UpdateItem(trimmedItemId, item =>
		{
			if (item.IsCancelled) return false;
			item.IsCancelled = true;
			foreach (AssetWorkflowStep step in item.Steps)
			{
				if (step.State == AssetWorkflowStepState.Pending
					|| step.State == AssetWorkflowStepState.Queued
					|| step.State == AssetWorkflowStepState.Running)
				{
					step.State = AssetWorkflowStepState.Cancelled;
					step.Error = null;
					step.StatusText = "Cancelled";
				}
			}

			return true;
		});
		if (!updated) return false;
		lock (SyncRoot)
		{
			CancelledItemIds.Add(trimmedItemId);
			if (ItemCancellationSources.Remove(trimmedItemId, out cancellationSource))
			{
				cancellationSource.Cancel();
			}

			Monitor.PulseAll(SyncRoot);
		}

		GenerationProcess.KillItemProcesses(trimmedItemId);
		return true;
	}

	public static bool RemoveItem(string itemId)
	{
		if (string.IsNullOrWhiteSpace(itemId)) return false;
		string trimmedItemId = itemId.Trim();
		AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(trimmedItemId);
		if (existingItem == null) return false;
		CancelItem(trimmedItemId);
		AssetWorkflowQueueStore.RemoveItem(trimmedItemId);
		lock (SyncRoot)
		{
			CancelledItemIds.Add(trimmedItemId);
			if (ItemCancellationSources.Remove(trimmedItemId, out CancellationTokenSource? cancellationSource))
			{
				cancellationSource.Cancel();
				cancellationSource.Dispose();
			}

			foreach (AssetWorkflowStep step in existingItem.Steps)
			{
				StepCompletionCallbacks.Remove(step.StepId);
			}

			Monitor.PulseAll(SyncRoot);
		}

		GenerationProcess.KillItemProcesses(trimmedItemId);
		return true;
	}

	public static int ClearSuccessfulItems()
	{
		int removedCount = 0;
		IReadOnlyList<AssetWorkflowItem> items = AssetWorkflowQueueStore.ListItems();
		foreach (AssetWorkflowItem item in items)
		{
			if (!item.HasCompletedSuccessfully()) continue;
			if (RemoveItem(item.ItemId)) removedCount++;
		}

		return removedCount;
	}

	public static int ClearFailedItems()
	{
		int removedCount = 0;
		IReadOnlyList<AssetWorkflowItem> items = AssetWorkflowQueueStore.ListItems();
		foreach (AssetWorkflowItem item in items)
		{
			if (!item.HasFinishedWithFailure()) continue;
			if (RemoveItem(item.ItemId)) removedCount++;
		}

		return removedCount;
	}

	public static bool IsItemCancelled(string itemId)
	{
		if (string.IsNullOrWhiteSpace(itemId)) return false;
		lock (SyncRoot)
		{
			return CancelledItemIds.Contains(itemId);
		}
	}

	public static void ThrowIfCurrentItemCancelled()
	{
		if (_shuttingDown)
		{
			throw new OperationCanceledException("The application is shutting down.");
		}

		string? itemId = _currentItemId;
		if (itemId != null && IsItemCancelled(itemId))
		{
			throw new OperationCanceledException("The queued item was cancelled.");
		}
	}

	public static CancellationToken GetItemCancellationToken(string itemId)
	{
		if (string.IsNullOrWhiteSpace(itemId)) return CancellationToken.None;
		lock (SyncRoot)
		{
			if (CancelledItemIds.Contains(itemId)) return new CancellationToken(canceled: true);
			if (!ItemCancellationSources.TryGetValue(itemId, out CancellationTokenSource? source))
			{
				source = new CancellationTokenSource();
				ItemCancellationSources[itemId] = source;
			}

			return source.Token;
		}
	}

	public static void SetPaused(bool paused)
	{
		lock (SyncRoot)
		{
			if (_shuttingDown) paused = true;
			if (_paused == paused) return;
			_paused = paused;
			Monitor.PulseAll(SyncRoot);
		}
	}

	public static void Shutdown()
	{
		lock (SyncRoot)
		{
			if (_shuttingDown) return;
			_shuttingDown = true;
			_paused = true;
			foreach (CancellationTokenSource source in ItemCancellationSources.Values)
			{
				try
				{
					source.Cancel();
				}
				catch
				{
				}
			}

			Monitor.PulseAll(SyncRoot);
		}

		ComfyUiRuntime.StopServer();
		GenerationProcess.KillAllProcesses();
	}

	public static void WaitWhilePaused()
	{
		string? itemId = _currentItemId;
		lock (SyncRoot)
		{
			if (_shuttingDown)
			{
				throw new OperationCanceledException("The application is shutting down.");
			}

			if (itemId != null && CancelledItemIds.Contains(itemId))
			{
				throw new OperationCanceledException("The queued item was cancelled.");
			}

			while (_paused)
			{
				Monitor.Wait(SyncRoot);
				if (_shuttingDown)
				{
					throw new OperationCanceledException("The application is shutting down.");
				}

				if (itemId != null && CancelledItemIds.Contains(itemId))
				{
					throw new OperationCanceledException("The queued item was cancelled.");
				}
			}
		}
	}

	private static void EnsureWorkerStarted()
	{
		if (_workerThread != null && _workerThread.IsAlive) return;
		_workerThread = new Thread(WorkerLoop)
		{
			Name = "RealmAssetWorkflowWorker",
			IsBackground = true
		};
		_workerThread.Start();
	}

	private static void WorkerLoop()
	{
		while (true)
		{
			WaitForWork();
			if (_shuttingDown) return;
			WorkflowBatch? batch = SelectNextBatch();
			if (batch == null || batch.ItemIds.Count == 0)
			{
				lock (SyncRoot)
				{
					if (_shuttingDown) return;
					Monitor.Wait(SyncRoot, 150);
				}

				continue;
			}

			RunBatch(batch);
		}
	}

	private static void WaitForWork()
	{
		lock (SyncRoot)
		{
			while (!_shuttingDown && _paused)
			{
				Monitor.Wait(SyncRoot);
			}
		}
	}

	private static WorkflowBatch? SelectNextBatch()
	{
		IReadOnlyList<AssetWorkflowItem> items = AssetWorkflowQueueStore.ListItems(includeHidden: true);
		AssetWorkflowItem? anchorItem = null;
		AssetWorkflowStep? anchorStep = null;
		foreach (AssetWorkflowItem item in items)
		{
			if (item.IsCancelled) continue;
			AssetWorkflowStep? nextStep = item.GetNextPendingStep();
			if (nextStep == null || nextStep.State != AssetWorkflowStepState.Pending) continue;
			anchorItem = item;
			anchorStep = nextStep;
			break;
		}

		if (anchorItem == null || anchorStep == null) return null;
		var batch = new WorkflowBatch
		{
			ModelKey = anchorStep.ModelKey,
			Priority = anchorItem.Priority
		};

		foreach (AssetWorkflowItem item in items)
		{
			if (batch.ItemIds.Count >= ChunkSize) break;
			if (item.IsCancelled || item.Priority != anchorItem.Priority) continue;
			AssetWorkflowStep? nextStep = item.GetNextPendingStep();
			if (nextStep == null || nextStep.State != AssetWorkflowStepState.Pending) continue;
			if (!string.Equals(nextStep.ModelKey, anchorStep.ModelKey, StringComparison.Ordinal)) continue;
			batch.ItemIds.Add(item.ItemId);
		}

		return batch;
	}

	private static void RunBatch(WorkflowBatch batch)
	{
		var attemptedItemIds = new HashSet<string>(StringComparer.Ordinal);
		var batchItemIds = new List<string>(batch.ItemIds);
		int processedCount = 0;

		while (processedCount < ChunkSize && !_shuttingDown)
		{
			WaitForWork();
			if (_shuttingDown) return;

			string? itemId = FindNextBatchItem(batch, batchItemIds, attemptedItemIds);
			if (itemId == null && processedCount < ChunkSize)
			{
				RefillBatch(batch, batchItemIds, attemptedItemIds, processedCount);
				itemId = FindNextBatchItem(batch, batchItemIds, attemptedItemIds);
			}

			if (itemId == null) break;
			AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
			if (item == null || item.IsCancelled)
			{
				attemptedItemIds.Add(itemId);
				continue;
			}

			AssetWorkflowStep? step = item.GetNextPendingStep();
			if (step == null || step.State != AssetWorkflowStepState.Pending || !string.Equals(step.ModelKey, batch.ModelKey, StringComparison.Ordinal))
			{
				attemptedItemIds.Add(itemId);
				continue;
			}

			ExecuteItemStep(item, step);
			processedCount++;
			attemptedItemIds.Add(itemId);
		}
	}

	private static string? FindNextBatchItem(WorkflowBatch batch, List<string> batchItemIds, HashSet<string> attemptedItemIds)
	{
		foreach (string itemId in batchItemIds)
		{
			if (attemptedItemIds.Contains(itemId)) continue;
			AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
			if (item == null || item.IsCancelled)
			{
				attemptedItemIds.Add(itemId);
				continue;
			}

			AssetWorkflowStep? nextStep = item.GetNextPendingStep();
			if (nextStep == null || nextStep.State != AssetWorkflowStepState.Pending || !string.Equals(nextStep.ModelKey, batch.ModelKey, StringComparison.Ordinal))
			{
				attemptedItemIds.Add(itemId);
				continue;
			}

			return itemId;
		}

		return null;
	}

	private static void RefillBatch(WorkflowBatch batch, List<string> batchItemIds, HashSet<string> attemptedItemIds, int processedCount)
	{
		int remainingSlots = ChunkSize - processedCount;
		if (remainingSlots <= 0) return;
		IReadOnlyList<AssetWorkflowItem> items = AssetWorkflowQueueStore.ListItems(includeHidden: true);
		int added = 0;
		foreach (AssetWorkflowItem item in items)
		{
			if (added >= remainingSlots) break;
			if (attemptedItemIds.Contains(item.ItemId) || batchItemIds.Contains(item.ItemId)) continue;
			if (item.IsCancelled || item.Priority != batch.Priority) continue;
			AssetWorkflowStep? nextStep = item.GetNextPendingStep();
			if (nextStep == null || nextStep.State != AssetWorkflowStepState.Pending) continue;
			if (!string.Equals(nextStep.ModelKey, batch.ModelKey, StringComparison.Ordinal)) continue;
			batchItemIds.Add(item.ItemId);
			added++;
		}
	}

	private static void ExecuteItemStep(AssetWorkflowItem item, AssetWorkflowStep step)
	{
		string itemId = item.ItemId;
		string stepId = step.StepId;
		long runStartTimestamp = WorkflowTiming.Start();
		_currentItemId = itemId;
		AssetWorkflowQueueStore.UpdateStep(itemId, stepId, currentStep =>
		{
			currentStep.State = AssetWorkflowStepState.Running;
			currentStep.StartedUtc = DateTime.UtcNow.ToString("O");
			currentStep.FinishedUtc = string.Empty;
			currentStep.StatusText = "Starting";
			currentStep.Error = null;
		}, persist: true);

		GenerationResult result;
		bool exceptionOccurred = false;
		double stepWallSeconds = 0.0;
		try
		{
			if (_shuttingDown)
			{
				result = new GenerationResult(false, Error: "The application is shutting down.");
			}
			else if (item.IsCancelled || IsItemCancelled(itemId))
			{
				result = new GenerationResult(false, Error: "The queued item was cancelled.");
			}
			else
			{
				result = ExecuteStep(item, step, message => UpdateStepStatus(itemId, stepId, message));
			}
		}
		catch (OperationCanceledException)
		{
			result = new GenerationResult(false, Error: "Cancelled.");
		}
		catch (Exception exception)
		{
			exceptionOccurred = true;
			result = new GenerationResult(false, Error: exception.Message);
		}
		finally
		{
			stepWallSeconds = WorkflowTiming.ElapsedMilliseconds(runStartTimestamp) / 1000.0;
			WorkflowTiming.Record("item.step", runStartTimestamp, $"stage={step.Stage} model={step.ModelKey} item={item.DisplayName}", itemId);
			_currentItemId = null;
		}

		AssetWorkflowItem? currentItem = AssetWorkflowQueueStore.GetItem(itemId);
		if (currentItem == null)
		{
			return;
		}

		if (_shuttingDown)
		{
			AssetWorkflowQueueStore.UpdateStep(itemId, stepId, currentStep =>
			{
				currentStep.State = AssetWorkflowStepState.Pending;
				currentStep.StartedUtc = string.Empty;
				currentStep.FinishedUtc = string.Empty;
				currentStep.StatusText = null;
				currentStep.Error = null;
			}, persist: true);
			return;
		}

		bool cancelled = currentItem.IsCancelled || IsItemCancelled(itemId);
		bool succeeded = !cancelled && result.Success;
		if (succeeded)
		{
			AssetWorkflowStepTimings.RecordCompletedStep(currentItem, step, stepWallSeconds);
		}
		string finishedUtc = DateTime.UtcNow.ToString("O");
		AssetWorkflowQueueStore.UpdateStep(itemId, stepId, currentStep =>
		{
			currentStep.FinishedUtc = finishedUtc;
			if (cancelled)
			{
				currentStep.State = AssetWorkflowStepState.Cancelled;
				currentStep.Error = null;
				currentStep.StatusText = "Cancelled";
			}
			else if (succeeded)
			{
				currentStep.State = AssetWorkflowStepState.Succeeded;
				currentStep.Error = null;
				currentStep.StatusText = "Done";
			}
			else
			{
				currentStep.State = AssetWorkflowStepState.Failed;
				currentStep.Error = result.Error ?? "Generation failed.";
				currentStep.StatusText = "Failed";
			}
		}, persist: true);

		if (cancelled)
		{
			AssetWorkflowQueueStore.UpdateItem(itemId, storedItem =>
			{
				bool changed = false;
				foreach (AssetWorkflowStep otherStep in storedItem.Steps)
				{
					if (otherStep.State == AssetWorkflowStepState.Pending || otherStep.State == AssetWorkflowStepState.Queued)
					{
						otherStep.State = AssetWorkflowStepState.Cancelled;
						otherStep.StatusText = "Cancelled";
						changed = true;
					}
				}

				return changed;
			}, persist: true);
			return;
		}

		if (exceptionOccurred || !succeeded)
		{
			UnreadAlerts = true;
		}

		InvokeStepCompletionCallbacks(stepId, result);
		AssetWorkflowItem? updatedItem = AssetWorkflowQueueStore.GetItem(itemId);
		if (updatedItem != null && updatedItem.IsHidden && updatedItem.Steps.All(currentStep => currentStep.State is AssetWorkflowStepState.Succeeded or AssetWorkflowStepState.Failed or AssetWorkflowStepState.Cancelled))
		{
			AssetWorkflowQueueStore.RemoveItem(itemId);
		}
	}

	private static GenerationResult ExecuteStep(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		Func<AssetWorkflowItem, AssetWorkflowStep, Action<string>, GenerationResult>? executor;
		lock (SyncRoot)
		{
			StepExecutors.TryGetValue(step.Stage, out executor);
		}

		if (executor == null)
		{
			return new GenerationResult(false, Error: $"No queue step executor registered for stage '{step.Stage}'.");
		}

		return executor(item, step, log);
	}

	private static void UpdateStepStatus(string itemId, string stepId, string message)
	{
		string trimmed = message.Trim();
		if (string.IsNullOrEmpty(trimmed)) return;
		int carriageReturnIndex = trimmed.LastIndexOf('\r');
		if (carriageReturnIndex >= 0) trimmed = trimmed[(carriageReturnIndex + 1)..].Trim();
		if (trimmed.Length > 160) trimmed = trimmed[^160..];
		AssetWorkflowQueueStore.UpdateStep(itemId, stepId, currentStep =>
		{
			if (currentStep.State != AssetWorkflowStepState.Running) return;
			currentStep.StatusText = trimmed;
		}, persist: false);
	}

	private static void InvokeStepCompletionCallbacks(string stepId, GenerationResult result)
	{
		List<Action<GenerationResult>>? callbacks = null;
		lock (SyncRoot)
		{
			if (StepCompletionCallbacks.Remove(stepId, out List<Action<GenerationResult>>? storedCallbacks))
			{
				callbacks = storedCallbacks;
			}
		}

		if (callbacks == null) return;
		foreach (Action<GenerationResult> callback in callbacks)
		{
			try
			{
				callback(result);
			}
			catch
			{
				UnreadAlerts = true;
			}
		}
	}
}
