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
	LeaderboardVisible,
	LeaderboardValue,
	LeaderboardCleared,
	LeaderboardBoard,
	LeaderboardBoardCleared,
	LeaderboardBoardGroup,
	LeaderboardBoardRow,
	LeaderboardRow,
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

	/// <summary>
	///     Asks the screen of one player to unlock a Steam achievement the map named. The identifier is the map's own,
	///     and the screen namespaces it before Steam sees it.
	/// </summary>
	SteamAchievementUnlocked,

	/// <summary>Asks the screen of one player to show how far they are toward an achievement Steam tracks as progress.</summary>
	SteamAchievementProgress,

	/// <summary>Asks the screen of one player to store an integer Steam stat.</summary>
	SteamStatIntSet,

	/// <summary>Asks the screen of one player to add to an integer Steam stat and store the result.</summary>
	SteamStatIntAdd,

	/// <summary>Asks the screen of one player to store a floating point Steam stat.</summary>
	SteamStatFloatSet,

	/// <summary>
	///     Asks the screen of one player to upload the cloud files this map keeps for them, which it answers with a
	///     <see cref="NetworkFrameKind.SteamCloudUpload" /> frame carrying the request's handle.
	/// </summary>
	SteamCloudFilesRequested,

	/// <summary>Asks the screen of one player to write a cloud file for this map.</summary>
	SteamCloudFileWritten,

	/// <summary>Asks the screen of one player to delete a cloud file for this map.</summary>
	SteamCloudFileDeleted,

	/// <summary>
	///     States whether the player's own camera input is held or released, which is how a map keeps control of the camera
	///     for a cutscene without moving it yet.
	/// </summary>
	CameraScriptLockChanged,

	/// <summary>
	///     States a camera shot: where the camera goes, what it looks at, and how long the move takes. A duration of zero is
	///     a cut.
	/// </summary>
	CameraScriptMoveTo,

	/// <summary>States that the camera follows a unit from a stated distance and height, looking at it as it moves.</summary>
	CameraScriptFollowUnit,

	/// <summary>States that the camera stops following its unit and holds where it stands.</summary>
	CameraScriptFollowStopped,

	/// <summary>States that the camera returns to the player's own control, keeping the reading it was left at.</summary>
	CameraScriptReleased,

	/// <summary>States whether the cinematic bars are drawn over the screen.</summary>
	CinematicBarsVisibility,

	/// <summary>States one line of cinematic dialogue: who says it, what it says, and how long it stays on screen.</summary>
	CinematicSubtitle,

	/// <summary>States a full-screen fade: how opaque it is and how long it takes to get there.</summary>
	ScreenFadeSet,

	/// <summary>
	///     States that one key on one player's screen casts an ability on a unit while it is held, and another ability when
	///     it is let go, which is a control the map binds for itself rather than one the engine assumes about the map.
	/// </summary>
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
	GroundDecal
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
