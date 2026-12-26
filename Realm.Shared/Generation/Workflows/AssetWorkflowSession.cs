using System.Text.Json;

namespace Realm.Shared.Generation.Workflows;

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

public class AssetWorkflowSession
{
	public string SessionId { get; set; } = string.Empty;
	public string WorkflowKind { get; set; } = string.Empty;
	public string CreatedUtc { get; set; } = string.Empty;
	public string UpdatedUtc { get; set; } = string.Empty;
	public List<WorkflowVersion> Versions { get; set; } = new();
}

public static class AssetWorkflowSessionStore
{
	private static readonly object SyncRoot = new();
	private static readonly Dictionary<string, AssetWorkflowSession> PendingSessions = new(StringComparer.Ordinal);
	private static readonly HashSet<string> DeletedSessions = new(StringComparer.Ordinal);
	private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
	private static readonly string DefaultAppDataRoot = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Realm.Tools.Cli");

	public static string WorkflowsRoot
	{
		get
		{
			string? overrideDirectory = Environment.GetEnvironmentVariable("REALM_WORKFLOW_DIR");
			return string.IsNullOrWhiteSpace(overrideDirectory) ? Path.Combine(DefaultAppDataRoot, "Workflows") : overrideDirectory;
		}
	}

	public static string SessionDirectory(string sessionId) => Path.Combine(WorkflowsRoot, sessionId);

	public static string SessionFilePath(string sessionId) => Path.Combine(SessionDirectory(sessionId), "session.json");

	public static string CreateStageOutputPath(string sessionId, string stage, string extension)
	{
		string stageDirectory = Path.Combine(SessionDirectory(sessionId), stage);
		Directory.CreateDirectory(stageDirectory);
		string fileName = $"{stage}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}{extension}";
		return Path.Combine(stageDirectory, fileName);
	}

	public static AssetWorkflowSession Create(string workflowKind, bool persist = true)
	{
		string now = DateTime.UtcNow.ToString("O");
		var session = new AssetWorkflowSession
		{
			SessionId = $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..8]}",
			WorkflowKind = workflowKind,
			CreatedUtc = now,
			UpdatedUtc = now
		};

		lock (SyncRoot)
		{
			if (persist)
			{
				SaveUnlocked(session);
			}
			else
			{
				PendingSessions[session.SessionId] = session;
			}
		}

		return session;
	}

	public static bool EnsurePersisted(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return false;
		string trimmedSessionId = sessionId.Trim();
		lock (SyncRoot)
		{
			if (DeletedSessions.Contains(trimmedSessionId)) return false;
			if (File.Exists(SessionFilePath(trimmedSessionId)))
			{
				PendingSessions.Remove(trimmedSessionId);
				return true;
			}
			if (!PendingSessions.TryGetValue(trimmedSessionId, out AssetWorkflowSession? pendingSession)) return false;
			SaveUnlocked(pendingSession);
			return true;
		}
	}

	public static bool IsDeleted(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return false;
		string trimmedSessionId = sessionId.Trim();
		lock (SyncRoot)
		{
			return DeletedSessions.Contains(trimmedSessionId);
		}
	}

	public static AssetWorkflowSession? Load(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return null;
		string trimmedSessionId = sessionId.Trim();
		lock (SyncRoot)
		{
			if (DeletedSessions.Contains(trimmedSessionId)) return null;
			if (PendingSessions.TryGetValue(trimmedSessionId, out AssetWorkflowSession? pendingSession)) return pendingSession;
			return LoadUnlocked(trimmedSessionId);
		}
	}

	public static IReadOnlyList<AssetWorkflowSession> List(string? workflowKind = null)
	{
		var sessions = new List<AssetWorkflowSession>();
		var listedSessionIds = new HashSet<string>(StringComparer.Ordinal);
		string[] directoryPaths = Array.Empty<string>();
		if (Directory.Exists(WorkflowsRoot))
		{
			try
			{
				directoryPaths = Directory.GetDirectories(WorkflowsRoot);
			}
			catch
			{
				directoryPaths = Array.Empty<string>();
			}
		}

		lock (SyncRoot)
		{
			foreach (string directoryPath in directoryPaths)
			{
				string sessionFilePath = Path.Combine(directoryPath, "session.json");
				if (!File.Exists(sessionFilePath)) continue;
				try
				{
					AssetWorkflowSession? session = JsonSerializer.Deserialize<AssetWorkflowSession>(File.ReadAllText(sessionFilePath), SerializerOptions);
					if (session == null) continue;
					if (DeletedSessions.Contains(session.SessionId)) continue;
					if (!string.IsNullOrWhiteSpace(workflowKind) && !string.Equals(session.WorkflowKind, workflowKind, StringComparison.Ordinal)) continue;
					if (!listedSessionIds.Add(session.SessionId)) continue;
					sessions.Add(session);
				}
				catch
				{
				}
			}

			foreach (AssetWorkflowSession pendingSession in PendingSessions.Values)
			{
				if (DeletedSessions.Contains(pendingSession.SessionId)) continue;
				if (!string.IsNullOrWhiteSpace(workflowKind) && !string.Equals(pendingSession.WorkflowKind, workflowKind, StringComparison.Ordinal)) continue;
				if (!listedSessionIds.Add(pendingSession.SessionId)) continue;
				sessions.Add(pendingSession);
			}
		}

		return sessions.OrderByDescending(session => session.UpdatedUtc, StringComparer.Ordinal).ToList();
	}

	public static AssetWorkflowSession GetOrCreateLatest(string workflowKind)
	{
		return List(workflowKind).FirstOrDefault() ?? Create(workflowKind, persist: false);
	}

	public static bool Delete(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return false;
		string trimmedSessionId = sessionId.Trim();
		if (trimmedSessionId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
			|| trimmedSessionId.Contains('/')
			|| trimmedSessionId.Contains('\\')
			|| trimmedSessionId is "." or "..")
		{
			return false;
		}

		lock (SyncRoot)
		{
			bool removedPending = PendingSessions.Remove(trimmedSessionId);
			DeletedSessions.Add(trimmedSessionId);
			string directoryPath = SessionDirectory(trimmedSessionId);
			if (!Directory.Exists(directoryPath)) return removedPending;
			for (int attempt = 0; attempt < 5; attempt++)
			{
				try
				{
					Directory.Delete(directoryPath, true);
					return true;
				}
				catch
				{
					Thread.Sleep(100);
				}
			}
			return false;
		}
	}

	public static bool Update(string sessionId, Func<AssetWorkflowSession, bool> update)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return false;
		string trimmedSessionId = sessionId.Trim();
		lock (SyncRoot)
		{
			if (DeletedSessions.Contains(trimmedSessionId)) return false;
			AssetWorkflowSession? session = PendingSessions.TryGetValue(trimmedSessionId, out AssetWorkflowSession? pendingSession)
				? pendingSession
				: LoadUnlocked(trimmedSessionId);
			if (session == null) return false;
			int previousVersionCount = session.Versions.Count;
			if (!update(session)) return false;
			session.UpdatedUtc = DateTime.UtcNow.ToString("O");
			SaveUnlocked(session);
			if (session.Versions.Count > previousVersionCount)
			{
				AssetWorkflowQueue.UnreadAlerts = true;
			}
			return true;
		}
	}

	public static void Save(AssetWorkflowSession session)
	{
		lock (SyncRoot)
		{
			if (DeletedSessions.Contains(session.SessionId)) return;
			session.UpdatedUtc = DateTime.UtcNow.ToString("O");
			SaveUnlocked(session);
		}
	}

	private static AssetWorkflowSession? LoadUnlocked(string sessionId)
	{
		string sessionFilePath = SessionFilePath(sessionId);
		if (!File.Exists(sessionFilePath)) return null;
		try
		{
			return JsonSerializer.Deserialize<AssetWorkflowSession>(File.ReadAllText(sessionFilePath), SerializerOptions);
		}
		catch
		{
			return null;
		}
	}

	private static void SaveUnlocked(AssetWorkflowSession session)
	{
		string directory = SessionDirectory(session.SessionId);
		Directory.CreateDirectory(directory);
		string sessionFilePath = Path.Combine(directory, "session.json");
		string temporaryPath = sessionFilePath + ".tmp";
		File.WriteAllText(temporaryPath, JsonSerializer.Serialize(session, SerializerOptions));
		File.Move(temporaryPath, sessionFilePath, true);
		PendingSessions.Remove(session.SessionId);
	}
}
