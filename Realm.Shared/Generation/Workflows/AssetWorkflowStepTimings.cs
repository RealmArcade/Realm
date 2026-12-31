namespace Realm.Shared.Generation.Workflows;

public static class AssetWorkflowStepTimings
{
	private static readonly object SyncRoot = new();
	private static readonly Dictionary<string, List<double>> CompletedWallSecondsByStepKey = new(StringComparer.Ordinal);
	private static int _revision;

	public static int Revision
	{
		get
		{
			lock (SyncRoot)
			{
				return _revision;
			}
		}
	}

	public static string BuildStepKey(string workflowKind, string stage, string modelKey) =>
		$"{workflowKind}|{stage}|{modelKey}";

	public static string ResolveStepKey(AssetWorkflowItem item, AssetWorkflowStep step) =>
		BuildStepKey(item.WorkflowKind, step.Stage, step.ModelKey);

	public static void RecordCompletedStep(AssetWorkflowItem item, AssetWorkflowStep step, double wallSeconds)
	{
		if (double.IsNaN(wallSeconds) || double.IsInfinity(wallSeconds) || wallSeconds < 0.0) return;
		string stepKey = ResolveStepKey(item, step);
		lock (SyncRoot)
		{
			if (!CompletedWallSecondsByStepKey.TryGetValue(stepKey, out List<double>? samples))
			{
				samples = new List<double>();
				CompletedWallSecondsByStepKey[stepKey] = samples;
			}

			samples.Add(wallSeconds);
			_revision++;
		}
	}

	public static bool TryGetAverageSeconds(string stepKey, out double averageSeconds)
	{
		lock (SyncRoot)
		{
			if (CompletedWallSecondsByStepKey.TryGetValue(stepKey, out List<double>? samples) && samples.Count > 0)
			{
				double totalSeconds = 0.0;
				for (int index = 0; index < samples.Count; index++)
				{
					totalSeconds += samples[index];
				}

				averageSeconds = totalSeconds / samples.Count;
				return true;
			}
		}

		averageSeconds = 0.0;
		return false;
	}
}
