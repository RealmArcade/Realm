namespace Realm.Client.Services;

public enum CopiedObjectKind
{
	None,
	Unit,
	Prop,
	Decal
}

public struct CopiedObjectTemplate
{
	public CopiedObjectKind Type;
	public string Id;
	public float Rotation;
	public float Scale;
	public int Player;
}