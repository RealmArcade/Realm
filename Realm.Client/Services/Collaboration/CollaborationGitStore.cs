using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LibGit2Sharp;

namespace Realm.Client.Services.Collaboration;

public class CollaborationGitException : Exception
{
	public CollaborationGitException(string message) : base(message)
	{
	}
}

public readonly record struct CollaborationRemoteHead(string Branch, string CommitSha);

public class CollaborationGitStore
{
	public CollaborationGitStore(string repositoryDirectory)
	{
		RepositoryDirectory = Path.GetFullPath(repositoryDirectory);
	}

	public string RepositoryDirectory { get; }

	public async Task<string> EnsureRepositoryAsync(string remoteUrl, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(remoteUrl)) return "A remote repository URL is required.";
		if (remoteUrl.StartsWith('-')) return "The remote repository URL is not valid.";

		Directory.CreateDirectory(RepositoryDirectory);
		string availabilityError = await CollaborationGitCli.EnsureAvailableAsync(RepositoryDirectory, cancellationToken).ConfigureAwait(false);
		if (availabilityError.Length > 0) return availabilityError;

		if (!Repository.IsValid(RepositoryDirectory))
		{
			Repository.Init(RepositoryDirectory, true);
		}

		await CollaborationGitCli.RunAsync(RepositoryDirectory, new[] { "remote", "remove", "origin" }, cancellationToken).ConfigureAwait(false);
		CollaborationGitCommandResult addResult = await CollaborationGitCli.RunAsync(
			RepositoryDirectory,
			new[] { "remote", "add", "origin", remoteUrl },
			cancellationToken).ConfigureAwait(false);
		if (!addResult.Success)
		{
			return "The collaboration remote could not be configured: " + addResult.CombinedOutput;
		}

		return string.Empty;
	}

	public async Task<List<CollaborationRemoteHead>> ListRemoteHeadsAsync(string branchPrefix, CancellationToken cancellationToken)
	{
		CollaborationGitCommandResult result = await CollaborationGitCli.RunAsync(
			RepositoryDirectory,
			new[] { "ls-remote", "--heads", "origin", $"refs/heads/{branchPrefix}*" },
			cancellationToken).ConfigureAwait(false);
		if (!result.Success)
		{
			throw new CollaborationGitException("The collaboration remote could not be read: " + result.CombinedOutput);
		}

		var heads = new List<CollaborationRemoteHead>();
		string[] lines = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		for (int index = 0; index < lines.Length; index++)
		{
			string line = lines[index].Trim();
			if (line.Length == 0) continue;
			int separatorIndex = line.IndexOf('\t');
			if (separatorIndex <= 0) continue;

			string commitSha = line.Substring(0, separatorIndex).Trim();
			string referenceName = line.Substring(separatorIndex + 1).Trim();
			const string headsPrefix = "refs/heads/";
			if (!referenceName.StartsWith(headsPrefix, StringComparison.Ordinal)) continue;

			string branch = referenceName.Substring(headsPrefix.Length);
			if (!branch.StartsWith(branchPrefix, StringComparison.Ordinal)) continue;
			heads.Add(new CollaborationRemoteHead(branch, commitSha));
		}

		return heads;
	}

	public async Task FetchBranchesAsync(IEnumerable<string> remoteBranches, CancellationToken cancellationToken)
	{
		var arguments = new List<string> { "fetch", "--no-tags", "origin" };
		var seen = new HashSet<string>(StringComparer.Ordinal);
		foreach (string branch in remoteBranches)
		{
			if (string.IsNullOrWhiteSpace(branch) || !seen.Add(branch)) continue;
			arguments.Add($"+refs/heads/{branch}:refs/remotes/origin/{branch}");
		}

		if (arguments.Count == 3) return;

		CollaborationGitCommandResult result = await CollaborationGitCli.RunAsync(RepositoryDirectory, arguments, cancellationToken).ConfigureAwait(false);
		if (!result.Success)
		{
			throw new CollaborationGitException("The collaboration remote could not be fetched: " + result.CombinedOutput);
		}
	}

	public async Task PushBranchAsync(string localReferenceName, string remoteBranch, CancellationToken cancellationToken)
	{
		CollaborationGitCommandResult result = await CollaborationGitCli.RunAsync(
			RepositoryDirectory,
			new[] { "push", "--porcelain", "origin", $"{localReferenceName}:refs/heads/{remoteBranch}" },
			cancellationToken).ConfigureAwait(false);
		if (!result.Success)
		{
			throw new CollaborationGitException("The collaboration branch could not be pushed: " + result.CombinedOutput);
		}
	}

	public string? GetReferenceTip(string referenceName)
	{
		using Repository repository = OpenRepository();
		return ReadReferenceTarget(repository, referenceName);
	}

	public void SetReferenceTip(string referenceName, string commitSha)
	{
		using Repository repository = OpenRepository();
		if (repository.Refs[referenceName] is DirectReference existingReference)
		{
			repository.Refs.UpdateTarget(existingReference, new ObjectId(commitSha));
			return;
		}

		repository.Refs.Add(referenceName, new ObjectId(commitSha));
	}

	public void RemoveReference(string referenceName)
	{
		using Repository repository = OpenRepository();
		if (repository.Refs[referenceName] is DirectReference existingReference)
		{
			repository.Refs.Remove(existingReference);
		}
	}

	public Dictionary<string, string> ReadTreeFiles(string commitSha)
	{
		var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		using Repository repository = OpenRepository();
		Commit? commit = LookupCommit(repository, commitSha);
		if (commit == null) return files;
		CollectTreeFiles(commit.Tree, string.Empty, files);
		return files;
	}

	public bool CommitExists(string commitSha)
	{
		if (string.IsNullOrWhiteSpace(commitSha)) return false;
		using Repository repository = OpenRepository();
		return LookupCommit(repository, commitSha) != null;
	}

	public string? FindMergeBase(string firstCommitSha, string secondCommitSha)
	{
		if (string.IsNullOrWhiteSpace(firstCommitSha) || string.IsNullOrWhiteSpace(secondCommitSha)) return null;

		using Repository repository = OpenRepository();
		Commit? first = LookupCommit(repository, firstCommitSha);
		Commit? second = LookupCommit(repository, secondCommitSha);
		if (first == null || second == null) return null;

		var firstAncestors = new HashSet<string>(StringComparer.Ordinal);
		var stack = new Stack<Commit>();
		stack.Push(first);
		while (stack.Count > 0)
		{
			Commit current = stack.Pop();
			if (!firstAncestors.Add(current.Sha)) continue;
			foreach (Commit parent in current.Parents) stack.Push(parent);
		}

		var queue = new Queue<Commit>();
		queue.Enqueue(second);
		var visited = new HashSet<string>(StringComparer.Ordinal);
		while (queue.Count > 0)
		{
			Commit current = queue.Dequeue();
			if (!visited.Add(current.Sha)) continue;
			if (firstAncestors.Contains(current.Sha)) return current.Sha;
			foreach (Commit parent in current.Parents) queue.Enqueue(parent);
		}

		return null;
	}

	public bool IsAncestor(string ancestorCommitSha, string descendantCommitSha)
	{
		if (string.IsNullOrWhiteSpace(ancestorCommitSha) || string.IsNullOrWhiteSpace(descendantCommitSha)) return false;
		if (string.Equals(ancestorCommitSha, descendantCommitSha, StringComparison.OrdinalIgnoreCase)) return true;

		using Repository repository = OpenRepository();
		Commit? ancestor = LookupCommit(repository, ancestorCommitSha);
		Commit? descendant = LookupCommit(repository, descendantCommitSha);
		if (ancestor == null || descendant == null) return false;

		var queue = new Queue<Commit>();
		queue.Enqueue(descendant);
		var visited = new HashSet<string>(StringComparer.Ordinal);
		while (queue.Count > 0)
		{
			Commit current = queue.Dequeue();
			if (!visited.Add(current.Sha)) continue;
			if (string.Equals(current.Sha, ancestor.Sha, StringComparison.OrdinalIgnoreCase)) return true;
			foreach (Commit parent in current.Parents) queue.Enqueue(parent);
		}

		return false;
	}

	public string WriteBlobBytes(byte[] content)
	{
		string blobId = ComputeBlobId(content);
		using Repository repository = OpenRepository();
		if (repository.ObjectDatabase.Contains(new ObjectId(blobId))) return blobId;

		using var stream = new MemoryStream(content, false);
		Blob blob = repository.ObjectDatabase.CreateBlob(stream);
		return blob.Sha;
	}

	public string WriteBlobFromStream(Stream content)
	{
		using Repository repository = OpenRepository();
		Blob blob = repository.ObjectDatabase.CreateBlob(content);
		return blob.Sha;
	}

	public byte[] ReadBlobBytes(string blobSha)
	{
		using Repository repository = OpenRepository();
		Blob? blob = repository.Lookup<Blob>(new ObjectId(blobSha));
		if (blob == null) throw new CollaborationGitException($"The stored file version {blobSha} could not be read.");
		using Stream content = blob.GetContentStream();
		using var buffer = new MemoryStream();
		content.CopyTo(buffer);
		return buffer.ToArray();
	}

	public void WriteBlobToFile(string blobSha, string targetPath)
	{
		string? directory = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

		using Repository repository = OpenRepository();
		Blob? blob = repository.Lookup<Blob>(new ObjectId(blobSha));
		if (blob == null) throw new CollaborationGitException($"The stored file version {blobSha} could not be read.");
		using Stream content = blob.GetContentStream();
		using var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
		content.CopyTo(output);
	}

	public string CreateCommit(IReadOnlyDictionary<string, string> filesByPath, IReadOnlyList<string> parentCommitShas, string message)
	{
		using Repository repository = OpenRepository();
		var treeDefinition = new TreeDefinition();
		foreach (KeyValuePair<string, string> pair in filesByPath)
		{
			if (!CollaborationPaths.IsSafeRelativePath(pair.Key)) throw new CollaborationGitException($"The snapshot path '{pair.Key}' is not safe.");
			if (string.IsNullOrWhiteSpace(pair.Value)) continue;
			treeDefinition.Add(pair.Key.Replace('\\', '/'), new ObjectId(pair.Value), Mode.NonExecutableFile);
		}

		Tree tree = repository.ObjectDatabase.CreateTree(treeDefinition);
		var parents = new List<Commit>();
		for (int index = 0; index < parentCommitShas.Count; index++)
		{
			Commit? parent = LookupCommit(repository, parentCommitShas[index]);
			if (parent == null) throw new CollaborationGitException($"The parent commit {parentCommitShas[index]} could not be read.");
			parents.Add(parent);
		}

		Signature signature = new(CollaborationPaths.AuthorName, CollaborationPaths.AuthorEmail, DateTimeOffset.UtcNow);
		string normalizedMessage = message.EndsWith('\n') ? message : message + "\n";
		Commit commit = repository.ObjectDatabase.CreateCommit(signature, signature, normalizedMessage, tree, parents, false);
		return commit.Sha;
	}

	public bool AreCommitTreesEqual(string firstCommitSha, string secondCommitSha)
	{
		if (string.Equals(firstCommitSha, secondCommitSha, StringComparison.OrdinalIgnoreCase)) return true;
		using Repository repository = OpenRepository();
		Commit? first = LookupCommit(repository, firstCommitSha);
		Commit? second = LookupCommit(repository, secondCommitSha);
		if (first == null || second == null) return false;
		return string.Equals(first.Tree.Sha, second.Tree.Sha, StringComparison.OrdinalIgnoreCase);
	}

	public static string ComputeBlobId(ReadOnlySpan<byte> content)
	{
		byte[] header = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
		using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
		hasher.AppendData(header);
		hasher.AppendData(content);
		return Convert.ToHexStringLower(hasher.GetHashAndReset());
	}

	private Repository OpenRepository()
	{
		return new Repository(RepositoryDirectory);
	}

	private static string? ReadReferenceTarget(Repository repository, string referenceName)
	{
		return repository.Refs[referenceName] is DirectReference directReference ? directReference.TargetIdentifier : null;
	}

	private static Commit? LookupCommit(Repository repository, string commitSha)
	{
		if (string.IsNullOrWhiteSpace(commitSha)) return null;
		try
		{
			return repository.Lookup<Commit>(new ObjectId(commitSha));
		}
		catch (Exception exception) when (exception is LibGit2SharpException or ArgumentException or FormatException)
		{
			return null;
		}
	}

	private static void CollectTreeFiles(Tree tree, string prefix, Dictionary<string, string> files)
	{
		foreach (TreeEntry entry in tree)
		{
			if (entry.TargetType == TreeEntryTargetType.Tree && entry.Target is Tree childTree)
			{
				CollectTreeFiles(childTree, prefix + entry.Name + "/", files);
			}
			else if (entry.TargetType == TreeEntryTargetType.Blob && entry.Target is Blob blob)
			{
				files[prefix + entry.Name] = blob.Sha;
			}
		}
	}
}
