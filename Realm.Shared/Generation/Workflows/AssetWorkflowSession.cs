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

	public static AssetWorkflowSession Create(string workflowKind)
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
			SaveUnlocked(session);
		}

		return session;
	}

	public static AssetWorkflowSession? Load(string sessionId)
	{
		if (string.IsNullOrWhiteSpace(sessionId)) return null;
		lock (SyncRoot)
		{
			return LoadUnlocked(sessionId);
		}
	}

	public static IReadOnlyList<AssetWorkflowSession> List(string? workflowKind = null)
	{
		var sessions = new List<AssetWorkflowSession>();
		if (!Directory.Exists(WorkflowsRoot)) return sessions;

		string[] directoryPaths;
		try
		{
			directoryPaths = Directory.GetDirectories(WorkflowsRoot);
		}
		catch
		{
			return sessions;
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
					if (!string.IsNullOrWhiteSpace(workflowKind) && !string.Equals(session.WorkflowKind, workflowKind, StringComparison.Ordinal)) continue;
					sessions.Add(session);
				}
				catch
				{
				}
			}
		}

		return sessions.OrderByDescending(session => session.UpdatedUtc, StringComparer.Ordinal).ToList();
	}

	public static AssetWorkflowSession GetOrCreateLatest(string workflowKind)
	{
		return List(workflowKind).FirstOrDefault() ?? Create(workflowKind);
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
			string directoryPath = SessionDirectory(trimmedSessionId);
			if (!Directory.Exists(directoryPath)) return false;
			try
			{
				Directory.Delete(directoryPath, true);
				return true;
			}
			catch
			{
				return false;
			}
		}
	}

	public static bool Update(string sessionId, Func<AssetWorkflowSession, bool> update)
	{
		lock (SyncRoot)
		{
			AssetWorkflowSession? session = LoadUnlocked(sessionId);
			if (session == null) return false;
			if (!update(session)) return false;
			session.UpdatedUtc = DateTime.UtcNow.ToString("O");
			SaveUnlocked(session);
			return true;
		}
	}

	public static void Save(AssetWorkflowSession session)
	{
		lock (SyncRoot)
		{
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
	}
}
