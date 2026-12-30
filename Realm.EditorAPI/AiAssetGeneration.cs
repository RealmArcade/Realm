namespace Realm.EditorAPI;

/// <summary>
/// The immediate outcome of queueing a local AI asset generation step.
/// </summary>
/// <param name="Success">True when the generation job was queued; otherwise false.</param>
/// <param name="Error">Why the job was not queued, or an empty string when it was.</param>
/// <param name="SessionId">Identifier of the workflow session the job belongs to.</param>
/// <param name="JobId">Identifier of the queued workflow job, or an empty string for synchronous generation.</param>
/// <param name="Prompts">Prompts that were built and queued for generation.</param>
public readonly record struct AiAssetGenerationLaunchResult(bool Success, string Error, string SessionId, string JobId, string[] Prompts);

/// <summary>
/// Snapshot of one queued or finished local AI generation job.
/// </summary>
/// <param name="JobId">Identifier of the workflow job.</param>
/// <param name="Title">Human-readable job title.</param>
/// <param name="Stage">Workflow stage the job belongs to.</param>
/// <param name="State">Current job state: Queued, Running, Succeeded or Failed.</param>
/// <param name="Error">Error text when the job failed, or an empty string.</param>
/// <param name="StatusText">Latest progress text reported by the job.</param>
public readonly record struct AiAssetGenerationJobInfo(string JobId, string Title, string Stage, string State, string Error, string StatusText);

/// <summary>
/// Snapshot of one generated workflow version on disk.
/// </summary>
/// <param name="VersionId">Identifier of the generated version.</param>
/// <param name="Stage">Workflow stage that produced the version.</param>
/// <param name="ParentVersionId">Identifier of the parent version, or an empty string.</param>
/// <param name="OutputPath">Absolute path of the generated file.</param>
/// <param name="Prompt">Prompt used to generate the file, or an empty string.</param>
/// <param name="Tags">Tags assigned to the generated reference image, or an empty string.</param>
/// <param name="CreatedUtc">UTC timestamp when the version was created.</param>
/// <param name="RigMode">Rig mode recorded on a finalized 3D model version (None, Humanoid or Creature), or an empty string for other versions.</param>
public readonly record struct AiAssetGenerationVersionInfo(string VersionId, string Stage, string ParentVersionId, string OutputPath, string Prompt, string Tags, string CreatedUtc, string RigMode);

/// <summary>
/// Current state of a local AI asset generation session, including its jobs and generated files.
/// </summary>
/// <param name="SessionId">Identifier of the workflow session.</param>
/// <param name="State">Aggregate state: Idle, Running, Succeeded, Failed or NotFound.</param>
/// <param name="Error">Aggregate error text when a job failed, or an empty string.</param>
/// <param name="Jobs">Jobs belonging to the session in queue order.</param>
/// <param name="ReferenceImages">Generated reference image versions in creation order.</param>
/// <param name="TexturedModels">Generated textured 3D model versions in creation order.</param>
/// <param name="FinalizedModels">Finalized .rmesh asset versions imported into map workspaces in creation order; RigMode reports the rig preset used for each model.</param>
/// <param name="WorkflowKind">Workflow kind the session belongs to, for example reference_3d or animation.</param>
/// <param name="GeneratedOutputs">Generated output versions for the session's workflow in creation order. For animation sessions these are the raw animation .glb clips.</param>
/// <param name="FinalizedAssets">Finalized asset versions imported into map workspaces for any workflow in creation order. For animation sessions these are the imported .ranim clips.</param>
public readonly record struct AiAssetGenerationStatus(
	string SessionId,
	string State,
	string Error,
	AiAssetGenerationJobInfo[] Jobs,
	AiAssetGenerationVersionInfo[] ReferenceImages,
	AiAssetGenerationVersionInfo[] TexturedModels,
	AiAssetGenerationVersionInfo[] FinalizedModels,
	string WorkflowKind,
	AiAssetGenerationVersionInfo[] GeneratedOutputs,
	AiAssetGenerationVersionInfo[] FinalizedAssets);
