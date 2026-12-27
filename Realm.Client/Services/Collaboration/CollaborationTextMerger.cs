using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Realm.Client.Services.Collaboration;

public class CollaborationTextMergeResult
{
	public bool Success { get; init; }

	public bool HasConflicts { get; init; }

	public byte[] MergedBytes { get; init; } = Array.Empty<byte>();

	public string ErrorMessage { get; init; } = string.Empty;
}

public static class CollaborationTextMerger
{
	public static async Task<CollaborationTextMergeResult> MergeAsync(byte[]? baseContent, byte[] oursContent, byte[] theirsContent, string temporaryDirectory, CancellationToken cancellationToken)
	{
		Directory.CreateDirectory(temporaryDirectory);
		string issueDirectory = Path.Combine(temporaryDirectory, Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(issueDirectory);
		string basePath = Path.Combine(issueDirectory, "base");
		string oursPath = Path.Combine(issueDirectory, "ours");
		string theirsPath = Path.Combine(issueDirectory, "theirs");

		try
		{
			await File.WriteAllBytesAsync(basePath, baseContent ?? Array.Empty<byte>(), cancellationToken).ConfigureAwait(false);
			await File.WriteAllBytesAsync(oursPath, oursContent, cancellationToken).ConfigureAwait(false);
			await File.WriteAllBytesAsync(theirsPath, theirsContent, cancellationToken).ConfigureAwait(false);

			string[] arguments = { "merge-file", "-p", "--diff3", "ours", "base", "theirs" };
			CollaborationGitCommandResult result = await CollaborationGitCli.RunAsync(issueDirectory, arguments, cancellationToken).ConfigureAwait(false);
			if (result.TimedOut)
			{
				return new CollaborationTextMergeResult { ErrorMessage = "The text merge timed out." };
			}

			if (result.ExitCode == 0)
			{
				return new CollaborationTextMergeResult
				{
					Success = true,
					HasConflicts = false,
					MergedBytes = new UTF8Encoding(false).GetBytes(result.StandardOutput)
				};
			}

			if (result.ExitCode > 0 && result.ExitCode <= 127)
			{
				return new CollaborationTextMergeResult
				{
					Success = true,
					HasConflicts = true
				};
			}

			string failure = result.CombinedOutput;
			return new CollaborationTextMergeResult
			{
				ErrorMessage = failure.Length == 0 ? $"Git merge-file exited with code {result.ExitCode}." : failure
			};
		}
		finally
		{
			try
			{
				if (Directory.Exists(issueDirectory))
				{
					Directory.Delete(issueDirectory, true);
				}
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
	}
}
