using MemoryPack;

namespace Realm.Shared.Animation;

[MemoryPackable]
public partial class RealmAnimationBoneRestPose
{
	public string BoneName { get; set; } = string.Empty;
	public string ParentBoneName { get; set; } = string.Empty;
	public float PositionX { get; set; }
	public float PositionY { get; set; }
	public float PositionZ { get; set; }
	public float RotationX { get; set; }
	public float RotationY { get; set; }
	public float RotationZ { get; set; }
	public float RotationW { get; set; } = 1f;
	public float ScaleX { get; set; } = 1f;
	public float ScaleY { get; set; } = 1f;
	public float ScaleZ { get; set; } = 1f;
}
