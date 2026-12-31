namespace Realm.EditorAPI;

/// <summary>
/// One clip in an audio set archive, with its stable identifier and metadata.
/// </summary>
public class AudioSetClipInfo
{
	/// <summary>Stable identifier of the clip inside its set.</summary>
	public string ClipId { get; set; } = string.Empty;

	/// <summary>Entry name of the clip inside the .raud archive.</summary>
	public string Entry { get; set; } = string.Empty;

	/// <summary>Display name shown by editor dialogs.</summary>
	public string DisplayName { get; set; } = string.Empty;

	/// <summary>Transcript or spoken line of the clip.</summary>
	public string Transcript { get; set; } = string.Empty;

	/// <summary>Sound event tags that let automatic playback select this clip.</summary>
	public string[] EventTags { get; set; } = Array.Empty<string>();

	/// <summary>Where the clip came from, such as generated, imported, supplied or reference.</summary>
	public string Source { get; set; } = string.Empty;
}

/// <summary>
/// Snapshot of one audio set archive: its kind, voice profile and clips.
/// </summary>
public class AudioSetInfo
{
	/// <summary>Absolute path of the .raud archive.</summary>
	public string Path { get; set; } = string.Empty;

	/// <summary>Content revision of the archive at the time it was read.</summary>
	public string Revision { get; set; } = string.Empty;

	/// <summary>Archive kind: SingleClip, SoundSet or VoiceSet.</summary>
	public string ArchiveKind { get; set; } = string.Empty;

	/// <summary>Voice profile identifier, or an empty string when the set has no profile.</summary>
	public string ProfileId { get; set; } = string.Empty;

	/// <summary>Model identifier saved with the voice profile.</summary>
	public string ModelId { get; set; } = string.Empty;

	/// <summary>Model kind saved with the voice profile, such as Base.</summary>
	public string ModelKind { get; set; } = string.Empty;

	/// <summary>Voice design instruction saved with the voice profile.</summary>
	public string Instruction { get; set; } = string.Empty;

	/// <summary>Transcript of the reference clip saved with the voice profile.</summary>
	public string ReferenceText { get; set; } = string.Empty;

	/// <summary>Entry name of the reference clip inside the archive.</summary>
	public string ReferenceEntry { get; set; } = string.Empty;

	/// <summary>Clip identifier of the reference clip.</summary>
	public string ReferenceClipId { get; set; } = string.Empty;

	/// <summary>Language saved with the voice profile.</summary>
	public string Language { get; set; } = string.Empty;

	/// <summary>Clips held by the archive.</summary>
	public AudioSetClipInfo[] Clips { get; set; } = Array.Empty<AudioSetClipInfo>();
}

public partial interface IEditorAPI
{
	/// <summary>
	/// Creates a voice set archive in the open map workspace from a supplied reference voice clip. The reference clip is
	/// saved inside the archive together with its voice profile, so later lines can reuse the same voice.
	/// </summary>
	/// <param name="setName">File name of the new set without extension; it is created under Assets/audio/sfx.</param>
	/// <param name="referenceClipPath">Audio file used as the reference voice, such as WAV or OGG.</param>
	/// <param name="voiceInstruction">Voice design instruction stored with the profile.</param>
	/// <param name="referenceText">Transcript spoken in the reference clip, or an empty string.</param>
	/// <param name="language">Language of the voice.</param>
	/// <param name="modelId">Model identifier stored with the profile; empty uses the local Qwen3 TTS identifier.</param>
	/// <param name="displayName">Display name of the reference clip; empty uses a default name.</param>
	/// <returns>The result of creating the archive.</returns>
	EditorOperationResult CreateVoiceSet(string setName, string referenceClipPath, string voiceInstruction = "", string referenceText = "", string language = "English", string modelId = "", string displayName = "");

	/// <summary>
	/// Creates a sound set archive in the open map workspace from one or more audio clips. Sound sets use the same
	/// archive format as voice sets but have no voice profile, and their event tags are optional.
	/// </summary>
	/// <param name="setName">File name of the new set without extension.</param>
	/// <param name="clipPaths">Audio files to place inside the set.</param>
	/// <param name="eventTags">Optional sound event tags applied to every clip.</param>
	/// <returns>The result of creating the archive.</returns>
	EditorOperationResult CreateSoundSet(string setName, string[] clipPaths, string[]? eventTags = null);

	/// <summary>
	/// Reads one audio set archive and returns its profile and clips. Returns null when the set does not exist or cannot be read.
	/// </summary>
	/// <param name="setPath">Archive path, relative to the map workspace or absolute, or a set name under Assets/audio/sfx.</param>
	/// <returns>The set snapshot, or null when it cannot be read.</returns>
	AudioSetInfo? GetAudioSetInfo(string setPath);

	/// <summary>
	/// Adds audio clips to an existing voice set, keeping the saved voice profile and existing clips. The commit is atomic:
	/// when the archive changed since the expected revision, the operation fails and leaves the old archive intact.
	/// </summary>
	/// <param name="setPath">Archive path or set name of the voice set.</param>
	/// <param name="clipPaths">Audio files to add as clips.</param>
	/// <param name="clipEventTags">Event tags per clip, comma separated, for example "Select,Death"; empty leaves the clip untagged.</param>
	/// <param name="clipDisplayNames">Optional display names per clip; null or an empty item uses the file name.</param>
	/// <param name="expectedRevision">Revision read before generation, or empty to use the current revision.</param>
	/// <returns>The result of the atomic update.</returns>
	EditorOperationResult AddVoiceSetLines(string setPath, string[] clipPaths, string[] clipEventTags, string[]? clipDisplayNames = null, string expectedRevision = "");

	/// <summary>
	/// Changes the display name, transcript or event tags of one clip in an audio set without changing its stable clip identifier.
	/// </summary>
	/// <param name="setPath">Archive path or set name.</param>
	/// <param name="clipId">Stable clip identifier.</param>
	/// <param name="displayName">New display name, or null to keep it.</param>
	/// <param name="transcript">New transcript, or null to keep it.</param>
	/// <param name="eventTags">New event tags, or null to keep them.</param>
	/// <returns>The result of the atomic update.</returns>
	EditorOperationResult UpdateAudioSetClip(string setPath, string clipId, string? displayName = null, string? transcript = null, string[]? eventTags = null);

	/// <summary>
	/// Removes one clip from an audio set. The voice profile reference clip cannot be removed.
	/// </summary>
	/// <param name="setPath">Archive path or set name.</param>
	/// <param name="clipId">Stable clip identifier.</param>
	/// <param name="expectedRevision">Revision read before the edit, or empty to use the current revision.</param>
	/// <returns>The result of the atomic update.</returns>
	EditorOperationResult RemoveAudioSetClip(string setPath, string clipId, string expectedRevision = "");

	/// <summary>
	/// Exports one clip from an audio set as a single-clip .raud archive that keeps the clip metadata and the voice profile.
	/// </summary>
	/// <param name="setPath">Archive path or set name.</param>
	/// <param name="clipId">Stable clip identifier to export.</param>
	/// <param name="outputRaudPath">Destination .raud path, relative to the map workspace or absolute.</param>
	/// <returns>The result of the export.</returns>
	EditorOperationResult ExportAudioSetClip(string setPath, string clipId, string outputRaudPath);

	/// <summary>
	/// Queues the two-step voice set workflow. With no existing set it creates the voice profile and archive, using a
	/// supplied reference clip or a generated one; with an existing set it loads the saved profile and generates new
	/// lines with that same voice without replacing the profile.
	/// </summary>
	/// <param name="subject">Description of the voice or character.</param>
	/// <param name="existingSetPath">Existing voice set path or name to add lines to, or empty to create a new set.</param>
	/// <param name="referenceClipPath">Optional supplied reference voice clip for a new set.</param>
	/// <param name="assetName">File name for a new set; empty derives it from the subject.</param>
	/// <param name="sessionId">Existing voice_set workflow session id, or empty to start a new session.</param>
	/// <param name="eventTags">Optional comma-separated event tags stored on generated candidate clips.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetVoiceSet(string subject, string existingSetPath = "", string referenceClipPath = "", string assetName = "", string sessionId = "", string eventTags = "");

	/// <summary>
	/// Commits selected generated lines from a voice_set workflow session into an existing voice set, atomically and with
	/// event tags. The commit uses the revision captured when generation started, so an archive changed meanwhile is not overwritten.
	/// </summary>
	/// <param name="sessionId">Identifier of the voice_set workflow session.</param>
	/// <param name="setPath">Voice set archive path or name; empty uses the set recorded by the session.</param>
	/// <param name="versionIds">Generated version identifiers to add; empty adds every generated line of the session.</param>
	/// <param name="clipEventTags">Event tags per selected line, comma separated; null uses the tags saved on each generated line.</param>
	/// <returns>The result of the atomic update.</returns>
	EditorOperationResult CommitAiVoiceSetLines(string sessionId, string setPath = "", string[]? versionIds = null, string[]? clipEventTags = null);
}
