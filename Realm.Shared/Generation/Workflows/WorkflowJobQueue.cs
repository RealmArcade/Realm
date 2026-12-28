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

public class WorkflowJobSnapshot
{
	public string JobId { get; init; } = string.Empty;
	public string Title { get; init; } = string.Empty;
	public string SessionId { get; init; } = string.Empty;
	public string Stage { get; init; } = string.Empty;
	public WorkflowJobPriority Priority { get; init; }
	public WorkflowJobState State { get; init; }
	public string? Error { get; init; }
	public string? StatusText { get; init; }
}

public class WorkflowJobRequest
{
	public string Title { get; init; } = string.Empty;
	public string SessionId { get; init; } = string.Empty;
	public string Stage { get; init; } = string.Empty;
	public WorkflowJobPriority Priority { get; init; }
	public Func<Action<string>, GenerationResult> Work { get; init; } = null!;
	public Action<GenerationResult>? OnCompleted { get; init; }
}

public static class AssetWorkflowQueue
{
	private const int MaximumFinishedJobCount = 200;

	private class QueueEntry
	{
		public string JobId { get; init; } = string.Empty;
		public string Title { get; init; } = string.Empty;
		public string SessionId { get; init; } = string.Empty;
		public string Stage { get; init; } = string.Empty;
		public WorkflowJobPriority Priority { get; init; }
		public long Sequence { get; set; }
		public long QueueOrder { get; set; }
		public long QueuedTimestamp { get; init; }
		public Func<Action<string>, GenerationResult> Work { get; init; } = null!;
		public Action<GenerationResult>? OnCompleted { get; init; }
		public WorkflowJobState State { get; set; }
		public string? Error { get; set; }
		public string? StatusText { get; set; }
		public bool Cancelled { get; set; }
	}

	private static readonly object SyncRoot = new();
	private static readonly List<QueueEntry> Entries = new();
	private static readonly HashSet<string> CancelledSessions = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, CancellationTokenSource> SessionCancellationSources = new(StringComparer.Ordinal);
	private static long _nextSequence;
	private static long _nextFrontOrder;
	private static Thread? _workerThread;
	private static bool _paused = true;
	private static volatile bool _shuttingDown;
	private static int _unreadAlerts;
	[ThreadStatic]
	private static string? _currentSessionId;

	static AssetWorkflowQueue()
	{
		AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
	}

	public static string? CurrentSessionId => _currentSessionId;

	public static bool UnreadAlerts
	{
		get => Volatile.Read(ref _unreadAlerts) != 0;
		set => Volatile.Write(ref _unreadAlerts, value ? 1 : 0);
	}

	public static bool IsSessionCancelled(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return false;
		lock (SyncRoot)
		{
			return CancelledSessions.Contains(sessionId);
		}
	}

	public static void ThrowIfCurrentSessionCancelled()
	{
		if (_shuttingDown)
		{
			throw new OperationCanceledException("The application is shutting down.");
		}
		string? sessionId = _currentSessionId;
		if (sessionId != null && IsSessionCancelled(sessionId))
		{
			throw new OperationCanceledException("The generation session was deleted.");
		}
	}

	public static CancellationToken GetSessionCancellationToken(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return CancellationToken.None;
		lock (SyncRoot)
		{
			if (CancelledSessions.Contains(sessionId)) return new CancellationToken(canceled: true);
			if (!SessionCancellationSources.TryGetValue(sessionId, out CancellationTokenSource? source))
			{
				source = new CancellationTokenSource();
				SessionCancellationSources[sessionId] = source;
			}
			return source.Token;
		}
	}

	public static void CancelSession(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return;
		CancellationTokenSource? cancellationSource = null;
		lock (SyncRoot)
		{
			CancelledSessions.Add(sessionId);
			Entries.RemoveAll(entry => string.Equals(entry.SessionId, sessionId, StringComparison.Ordinal) && entry.State == WorkflowJobState.Queued);
			foreach (QueueEntry entry in Entries)
			{
				if (string.Equals(entry.SessionId, sessionId, StringComparison.Ordinal))
				{
					entry.Cancelled = true;
				}
			}
			if (SessionCancellationSources.Remove(sessionId, out cancellationSource))
			{
				cancellationSource.Cancel();
			}
			Monitor.PulseAll(SyncRoot);
		}

		GenerationProcess.KillSessionProcesses(sessionId);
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

	public static bool HasActiveJobs
	{
		get
		{
			lock (SyncRoot)
			{
				for (int index = 0; index < Entries.Count; index++)
				{
					WorkflowJobState state = Entries[index].State;
					if (state == WorkflowJobState.Queued || state == WorkflowJobState.Running) return true;
				}

				return false;
			}
		}
	}

	public static void Shutdown()
	{
		lock (SyncRoot)
		{
			if (_shuttingDown) return;
			_shuttingDown = true;
			_paused = true;
			foreach (QueueEntry entry in Entries)
			{
				if (entry.State == WorkflowJobState.Running || entry.State == WorkflowJobState.Queued)
				{
					entry.Cancelled = true;
				}
			}
			Monitor.PulseAll(SyncRoot);
		}

		ComfyUiRuntime.StopServer();
		GenerationProcess.KillAllProcesses();
	}

	public static void WaitWhilePaused()
	{
		string? sessionId = _currentSessionId;
		lock (SyncRoot)
		{
			if (_shuttingDown)
			{
				throw new OperationCanceledException("The application is shutting down.");
			}
			if (sessionId != null && CancelledSessions.Contains(sessionId))
			{
				throw new OperationCanceledException("The generation session was deleted.");
			}
			while (_paused)
			{
				Monitor.Wait(SyncRoot);
				if (_shuttingDown)
				{
					throw new OperationCanceledException("The application is shutting down.");
				}
				if (sessionId != null && CancelledSessions.Contains(sessionId))
				{
					throw new OperationCanceledException("The generation session was deleted.");
				}
			}
		}
	}

	public static string Enqueue(
		string title,
		WorkflowJobPriority priority,
		string sessionId,
		string stage,
		Func<Action<string>, GenerationResult> work,
		Action<GenerationResult>? onCompleted = null,
		bool insertAtFront = false)
	{
		IReadOnlyList<string> jobIds = EnqueueBatch(
			[
				new WorkflowJobRequest
				{
					Title = title,
					Priority = priority,
					SessionId = sessionId,
					Stage = stage,
					Work = work,
					OnCompleted = onCompleted
				}
			],
			insertAtFront);
		return jobIds.Count > 0 ? jobIds[0] : string.Empty;
	}

	public static IReadOnlyList<string> EnqueueBatch(IReadOnlyList<WorkflowJobRequest> requests, bool insertAtFront = false)
	{
		if (requests.Count == 0) return Array.Empty<string>();

		var jobIds = new List<string>(requests.Count);
		lock (SyncRoot)
		{
			if (_shuttingDown) return Array.Empty<string>();
			List<WorkflowJobRequest> activeRequests = requests
				.Where(request => !CancelledSessions.Contains(request.SessionId) && !AssetWorkflowSessionStore.IsDeleted(request.SessionId))
				.ToList();
			if (activeRequests.Count == 0) return Array.Empty<string>();

			var entries = new List<QueueEntry>(activeRequests.Count);
			long frontStart = 0;
			if (insertAtFront)
			{
				_nextFrontOrder -= activeRequests.Count;
				frontStart = _nextFrontOrder;
			}

			for (int index = 0; index < activeRequests.Count; index++)
			{
				WorkflowJobRequest request = activeRequests[index];
				var entry = new QueueEntry
				{
					JobId = Guid.NewGuid().ToString("N"),
					Title = request.Title,
					Priority = request.Priority,
					SessionId = request.SessionId,
					Stage = request.Stage,
					Work = request.Work,
					OnCompleted = request.OnCompleted,
					Sequence = _nextSequence++,
					QueuedTimestamp = WorkflowTiming.Start()
				};
				entry.QueueOrder = insertAtFront ? frontStart + index : entry.Sequence;
				entries.Add(entry);
				jobIds.Add(entry.JobId);
			}

			Entries.AddRange(entries);
			EnsureWorkerStarted();
			Monitor.PulseAll(SyncRoot);
		}

		return jobIds;
	}

	public static IReadOnlyList<WorkflowJobSnapshot> GetJobs(string? sessionId = null)
	{
		lock (SyncRoot)
		{
			IEnumerable<QueueEntry> query = Entries;
			if (!string.IsNullOrWhiteSpace(sessionId)) query = query.Where(entry => string.Equals(entry.SessionId, sessionId, StringComparison.Ordinal));
			return query
				.OrderBy(entry => entry.Sequence)
				.Select(entry => new WorkflowJobSnapshot
				{
					JobId = entry.JobId,
					Title = entry.Title,
					SessionId = entry.SessionId,
					Stage = entry.Stage,
					Priority = entry.Priority,
					State = entry.State,
					Error = entry.Error,
					StatusText = entry.StatusText
				})
				.ToList();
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
			QueueEntry? entry = null;
			lock (SyncRoot)
			{
				while (entry == null)
				{
					if (_shuttingDown) return;
					if (!_paused)
					{
						entry = Entries
							.Where(candidate => candidate.State == WorkflowJobState.Queued)
							.OrderBy(candidate => (int)candidate.Priority)
							.ThenBy(candidate => candidate.QueueOrder)
							.FirstOrDefault();
					}
					if (entry == null) Monitor.Wait(SyncRoot);
				}

				entry.State = WorkflowJobState.Running;
				entry.StatusText = "Starting";
			}

			GenerationResult result;
			bool cancelled;
			bool exceptionOccurred = false;
			long runStartTimestamp = WorkflowTiming.Start();
			WorkflowTiming.Record("job.queue_wait", entry.QueuedTimestamp, $"stage={entry.Stage} title={entry.Title}", entry.SessionId);
			_currentSessionId = entry.SessionId;
			try
			{
				if (entry.Cancelled || IsSessionCancelled(entry.SessionId) || AssetWorkflowSessionStore.IsDeleted(entry.SessionId))
				{
					result = new GenerationResult(false, Error: "The generation session was deleted.");
				}
				else
				{
					result = entry.Work(message => UpdateStatus(entry.JobId, message));
				}
			}
			catch (Exception ex)
			{
				exceptionOccurred = true;
				result = new GenerationResult(false, Error: ex.Message);
			}
			finally
			{
				WorkflowTiming.Record("job.run", runStartTimestamp, $"stage={entry.Stage} title={entry.Title}", entry.SessionId);
				_currentSessionId = null;
			}

			lock (SyncRoot)
			{
				cancelled = entry.Cancelled
					|| entry.State == WorkflowJobState.Cancelled
					|| CancelledSessions.Contains(entry.SessionId)
					|| AssetWorkflowSessionStore.IsDeleted(entry.SessionId);
				if (cancelled)
				{
					entry.Cancelled = true;
					entry.Error = null;
					entry.State = WorkflowJobState.Cancelled;
					entry.StatusText = "Cancelled";
				}
				else
				{
					entry.Error = result.Success ? null : result.Error;
					entry.State = result.Success ? WorkflowJobState.Succeeded : WorkflowJobState.Failed;
					entry.StatusText = result.Success ? "Done" : "Failed";
				}
				TrimFinishedEntries();
			}

			if (exceptionOccurred && !cancelled)
			{
				UnreadAlerts = true;
			}

			if (!cancelled && entry.OnCompleted != null)
			{
				try
				{
					if (!IsSessionCancelled(entry.SessionId) && !AssetWorkflowSessionStore.IsDeleted(entry.SessionId))
					{
						entry.OnCompleted(result);
					}
				}
				catch
				{
					UnreadAlerts = true;
				}
			}
		}
	}

	private static void UpdateStatus(string jobId, string message)
	{
		string trimmed = message.Trim();
		if (string.IsNullOrEmpty(trimmed)) return;
		int carriageReturnIndex = trimmed.LastIndexOf('\r');
		if (carriageReturnIndex >= 0) trimmed = trimmed[(carriageReturnIndex + 1)..].Trim();
		if (trimmed.Length > 160) trimmed = trimmed[^160..];

		lock (SyncRoot)
		{
			QueueEntry? entry = Entries.FirstOrDefault(candidate => candidate.JobId == jobId);
			if (entry != null && entry.State == WorkflowJobState.Running)
			{
				entry.StatusText = trimmed;
			}
		}
	}

	private static void TrimFinishedEntries()
	{
		List<QueueEntry> finished = Entries
			.Where(entry => entry.State == WorkflowJobState.Succeeded || entry.State == WorkflowJobState.Failed || entry.State == WorkflowJobState.Cancelled)
			.OrderBy(entry => entry.Sequence)
			.ToList();
		int removeCount = finished.Count - MaximumFinishedJobCount;
		for (int index = 0; index < removeCount; index++)
		{
			Entries.Remove(finished[index]);
		}
	}
}
