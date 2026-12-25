using MemoryPack;

namespace Realm.Shared.Network;

public enum PresentationKind : byte
{
	PlayerMessage,
	BroadcastMessage,
	PlayerFeedbackText,
	FeedbackText,
	FloatingText,
	MinimapPing,
	TargetIndicator,
	PlayerDefeated,
	PlayerVictory,
	VisualEffect,
	BarrageVolley,
	GroundRing,
	BurstSphere,
	TerrainLine,
	PersistentAura,
	Projectile,
	StaticTextCreated,
	StaticTextUpdated,
	StaticTextColor,
	StaticTextVisible,
	StaticTextDestroyed,
	LeaderboardBoard,
	LeaderboardBoardCleared,
	LeaderboardBoardGroup,
	LeaderboardBoardRow,
	SummaryTableVisible,
	SummaryTableHeaders,
	SummaryTableRow,
	SummaryTableCleared,
	CountdownStarted,
	CountdownStopped,
	CountdownLabel,
	CameraPanned,
	CameraShaken,
	CameraBoundsSet,
	CameraBoundsReset,
	CameraFollowUnitSet,
	CameraViewSet,
	CameraReset,
	HudElementVisible,
	SelectionChanged,
	WarningSound,
	ClickSound,
	BuildingPlacementStarted,
	TimeOfDaySet,
	DayNightCycleSet,
	EnvironmentPresetSet,
	EnvironmentPresetTransitioned,
	WeatherSet,
	UnitColored,
	UnitAnimationSet,
	UnitHandAttachmentSet,
	UnitMeshImpulse,
	ResourceMeshImpulse,
	AbilityRegistered,
	PlayerAbilityRegistered,
	AbilityInstantSet,
	AbilityIconSet,
	AbilityTooltipSet,
	AbilityHotkeySet,
	AbilityGridPositionSet,
	ItemTooltipSet,
	TooltipNumberSet,
	TooltipTextSet,

	PlayerKicked,

	TechLevelSet,

	CastSound,

	InstructionsSectionAdded,
	ResourceNodeDepleted,
	ResourceNodeAmountChanged,
	UnitAnimationPulse,

	SteamAchievementUnlocked,

	SteamAchievementProgress,

	SteamStatIntSet,

	SteamStatIntAdd,

	SteamStatFloatSet,

	SteamCloudFilesRequested,

	SteamCloudFileWritten,

	SteamCloudFileDeleted,

	CameraScriptLockChanged,

	CameraScriptMoveTo,

	CameraScriptFollowUnit,

	CameraScriptFollowStopped,

	CameraScriptReleased,

	CinematicBarsVisibility,

	CinematicSubtitle,

	ScreenFadeSet,

	PlayerKeyBindingSet,

	/// <summary>States that the keys a map bound for one player's screen are no longer bound.</summary>
	PlayerKeyBindingsCleared,

	/// <summary>
	///     States that a unit took damage, so the screen seated in that match can flash the unit, spark at the point it was
	///     struck and show the number. The authority owns this moment because a screen does not run combat: without it a
	///     hit from a map script or from the simulation itself reached the player as nothing at all.
	/// </summary>
	CombatHit,

	/// <summary>
	///     States that a persistent world effect the map named began at a point, with its rotation, scale and lifetime. It
	///     is state rather than a moment: a wall that blocks movement has to be drawn for as long as it stands.
	/// </summary>
	WorldVfxSpawned,

	/// <summary>States that a world effect the map spawned is over, so its screen can stop drawing it.</summary>
	WorldVfxDestroyed,

	/// <summary>
	///     States the shape, reach and duration of a cast that is about to land. It travels on the stream that cannot lose
	///     it, because a telegraph a screen is allowed to miss is a cast nobody can dodge.
	/// </summary>
	CastTelegraph,

	/// <summary>
	///     States a short-lived mark a map placed on the ground, such as the scorch a hit leaves. It is a moment rather than
	///     state: the screen draws it from its own copy of the effect and drops the oldest mark when it holds too many, so a
	///     trail never uses up the world effects the authority keeps for things that block movement.
	/// </summary>
	GroundDecal,

	/// <summary>
	///     States that a rectangle of the ground is filled between two radii around its centre, such as the ground a
	///     closing ring burns. It carries the rectangle in Position and Secondary and the radii in Value and Radius. A new
	///     fill for the same rectangle replaces the one being drawn, so a map that keeps the area current never stacks two
	///     fills on the same ground.
	/// </summary>
	GroundArea
}

[MemoryPackable]
public partial struct PresentationMessage
{
	public int Sequence;

	public const int StateDescriptionSequence = -1;

	public byte Kind;

	public int PlayerIndex;

	public int Handle;

	public string Key;

	public string Text;
	public string Text2;
	public string Text3;

	public string[]? Values;

	public NetworkVector3 Position;
	public NetworkVector3 Secondary;
	public NetworkVector3 Color;
	public int Count;
	public int SecondCount;
	public float Value;
	public float Radius;
	public float Duration;
	public bool Flag;
}
