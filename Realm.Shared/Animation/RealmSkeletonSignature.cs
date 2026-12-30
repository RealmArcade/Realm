using System.Security.Cryptography;
using System.Text;

namespace Realm.Shared.Animation;

public static class RealmSkeletonSignature
{
	public static string Compute(IReadOnlyList<string> boneNames, IReadOnlyList<int> boneParents)
	{
		if (boneNames == null || boneParents == null || boneNames.Count != boneParents.Count) return string.Empty;
		if (boneNames.Count == 0) return string.Empty;

		var builder = new StringBuilder(boneNames.Count * 16);
		for (int i = 0; i < boneNames.Count; i++)
		{
			string parentName = boneParents[i] >= 0 && boneParents[i] < boneNames.Count
				? boneNames[boneParents[i]]
				: string.Empty;
			builder.Append(boneNames[i]).Append('|').Append(parentName).Append(';');
		}

		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
		return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
	}

	public static string Compute(IReadOnlyList<RealmAnimationBoneRestPose>? restPoses)
	{
		if (restPoses == null || restPoses.Count == 0) return string.Empty;

		var names = new List<string>(restPoses.Count);
		var parents = new List<int>(restPoses.Count);
		for (int i = 0; i < restPoses.Count; i++)
		{
			names.Add(restPoses[i].BoneName);
			string parentName = restPoses[i].ParentBoneName;
			parents.Add(string.IsNullOrEmpty(parentName) ? -1 : IndexOfBone(restPoses, parentName));
		}

		return Compute(names, parents);
	}

	public static bool Matches(string? signatureA, string? signatureB)
	{
		if (string.IsNullOrEmpty(signatureA) || string.IsNullOrEmpty(signatureB)) return true;
		return string.Equals(signatureA, signatureB, StringComparison.OrdinalIgnoreCase);
	}

	private static int IndexOfBone(IReadOnlyList<RealmAnimationBoneRestPose> restPoses, string boneName)
	{
		for (int i = 0; i < restPoses.Count; i++)
		{
			if (string.Equals(restPoses[i].BoneName, boneName, StringComparison.OrdinalIgnoreCase)) return i;
		}

		return -1;
	}
}
