namespace Realm.Shared.Generation.Workflows;

public static class AssetWorkflowService
{
	public const string Reference3DWorkflowKind = "reference_3d";
	public const string ReferenceImageStage = "reference_image";
	public const string MeshStage = "mesh";
	public const string DelightStage = "delight";
	public const string TexturedMeshStage = "textured_mesh";
	public const string PromptEnhanceStage = "prompt_enhance";

	private const string ReferenceNegativePrompt = "text, watermark, border, frame, multiple objects, blurry, low quality, cast shadow, scenery";

	public static AssetWorkflowSession StartOrResume(string workflowKind = Reference3DWorkflowKind)
	{
		return AssetWorkflowSessionStore.GetOrCreateLatest(workflowKind);
	}

	public static AssetWorkflowSession StartNew(string workflowKind = Reference3DWorkflowKind)
	{
		return AssetWorkflowSessionStore.Create(workflowKind);
	}

	public static void QueueReferenceImageBatch(string sessionId, IReadOnlyList<string> prompts, WorkflowJobPriority priority, int width, int height)
	{
		var requests = new List<WorkflowJobRequest>();
		foreach (string prompt in prompts)
		{
			if (string.IsNullOrWhiteSpace(prompt)) continue;
			requests.Add(CreateReferenceImageRequest(sessionId, prompt, priority, width, height));
		}

		AssetWorkflowQueue.EnqueueBatch(requests, insertAtFront: true);
	}

	public static string QueueReferenceImage(string sessionId, string prompt, WorkflowJobPriority priority, int width, int height)
	{
		return AssetWorkflowQueue.EnqueueBatch(
			[CreateReferenceImageRequest(sessionId, prompt, priority, width, height)],
			insertAtFront: true)[0];
	}

	private static WorkflowJobRequest CreateReferenceImageRequest(string sessionId, string prompt, WorkflowJobPriority priority, int width, int height)
	{
		string trimmedPrompt = prompt.Trim();
		string versionId = NewVersionId();
		string rawPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, "reference_raw", ".png");
		string cutoutPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, ReferenceImageStage, ".png");
		long seed = RandomSeed();

		return new WorkflowJobRequest
		{
			Title = $"Reference image: {Truncate(trimmedPrompt, 48)}",
			Priority = priority,
			SessionId = sessionId,
			Stage = ReferenceImageStage,
			Work = log =>
			{
				GenerationResult imageResult = Flux2KleinImageModel.Generate(
					new ImageGenerationRequest(
						Prompt: trimmedPrompt,
						OutputPath: rawPath,
						NegativePrompt: ReferenceNegativePrompt,
						Width: width,
						Height: height,
						Steps: 4,
						CfgScale: 1.0,
						Seed: seed),
					log);
				if (!imageResult.Success) return imageResult;

				AssetWorkflowQueue.WaitWhilePaused();
				GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(rawPath, cutoutPath), log);
				if (!cutoutResult.Success) return cutoutResult;

				var version = new WorkflowVersion
				{
					VersionId = versionId,
					Stage = ReferenceImageStage,
					OutputPath = cutoutPath,
					Prompt = trimmedPrompt,
					Seed = seed,
					CreatedUtc = DateTime.UtcNow.ToString("O"),
					Metadata = new Dictionary<string, string>
					{
						["RawImagePath"] = rawPath,
						["Width"] = width.ToString(),
						["Height"] = height.ToString()
					}
				};
				AssetWorkflowSessionStore.Update(sessionId, session =>
				{
					session.Versions.Add(version);
					return true;
				});
				return new GenerationResult(true, cutoutPath);
			},
			OnCompleted = result =>
			{
				if (result.Success && !string.IsNullOrEmpty(result.OutputPath))
				{
					QueueReferenceTagging(sessionId, versionId, result.OutputPath);
				}
			}
		};
	}

	public static bool QueueMeshPipeline(string sessionId, string referenceVersionId, WorkflowJobPriority priority)
	{
		AssetWorkflowSession? session = AssetWorkflowSessionStore.Load(sessionId);
		WorkflowVersion? reference = session?.Versions.FirstOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal));
		if (reference == null || !File.Exists(reference.OutputPath)) return false;

		string referencePath = reference.OutputPath;

		string delightVersionId = NewVersionId();
		string delightRawPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, "delight_raw", ".png");
		string delightCutoutPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, DelightStage, ".png");
		long delightSeed = RandomSeed();

		string meshVersionId = NewVersionId();
		string meshPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, MeshStage, ".glb");
		long meshSeed = RandomSeed();

		string texturedVersionId = NewVersionId();
		string texturedPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, TexturedMeshStage, ".glb");
		long textureSeed = RandomSeed();

		AssetWorkflowQueue.EnqueueBatch(
			[
				new WorkflowJobRequest
				{
					Title = "Relighting reference (Qwen-Image-2.1)",
					Priority = priority,
					SessionId = sessionId,
					Stage = DelightStage,
					Work = log =>
					{
						GenerationResult delightResult = QwenImageDelightModel.Relight(new ImageDelightRequest(referencePath, delightRawPath, delightSeed), log);
						if (!delightResult.Success) return delightResult;

						AssetWorkflowQueue.WaitWhilePaused();
						GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(delightRawPath, delightCutoutPath), log);
						if (!cutoutResult.Success) return cutoutResult;

						var version = new WorkflowVersion
						{
							VersionId = delightVersionId,
							Stage = DelightStage,
							ParentVersionId = referenceVersionId,
							OutputPath = delightCutoutPath,
							Prompt = "Neutral relight reference",
							Seed = delightSeed,
							CreatedUtc = DateTime.UtcNow.ToString("O"),
							Metadata = new Dictionary<string, string>
							{
								["RawImagePath"] = delightRawPath,
								["ReferenceVersionId"] = referenceVersionId
							}
						};
						AssetWorkflowSessionStore.Update(sessionId, currentSession =>
						{
							currentSession.Versions.Add(version);
							return true;
						});
						return new GenerationResult(true, delightCutoutPath);
					}
				},
				new WorkflowJobRequest
				{
					Title = "Generating mesh (Hunyuan3D-2mini Turbo)",
					Priority = priority,
					SessionId = sessionId,
					Stage = MeshStage,
					Work = log =>
					{
						GenerationResult meshResult = Hunyuan3DMeshModel.GenerateMesh(new MeshGenerationRequest(referencePath, meshPath, meshSeed), log);
						if (!meshResult.Success) return meshResult;

						var version = new WorkflowVersion
						{
							VersionId = meshVersionId,
							Stage = MeshStage,
							ParentVersionId = referenceVersionId,
							OutputPath = meshPath,
							Seed = meshSeed,
							CreatedUtc = DateTime.UtcNow.ToString("O"),
							Metadata = new Dictionary<string, string>
							{
								["ReferenceVersionId"] = referenceVersionId
							}
						};
						AssetWorkflowSessionStore.Update(sessionId, currentSession =>
						{
							currentSession.Versions.Add(version);
							return true;
						});
						return new GenerationResult(true, meshPath);
					}
				},
				new WorkflowJobRequest
				{
					Title = "Painting texture (UltraTex)",
					Priority = priority,
					SessionId = sessionId,
					Stage = TexturedMeshStage,
					Work = log =>
					{
						if (!File.Exists(meshPath) || !File.Exists(delightCutoutPath))
						{
							return new GenerationResult(false, Error: "Skipped texture painting because an earlier step failed.");
						}

						GenerationResult textureResult = UltraTexTextureModel.PaintTexture(new MeshTexturingRequest(meshPath, delightCutoutPath, texturedPath, textureSeed), log);
						if (!textureResult.Success) return textureResult;

						var version = new WorkflowVersion
						{
							VersionId = texturedVersionId,
							Stage = TexturedMeshStage,
							ParentVersionId = meshVersionId,
							OutputPath = texturedPath,
							Seed = textureSeed,
							CreatedUtc = DateTime.UtcNow.ToString("O"),
							Metadata = new Dictionary<string, string>
							{
								["ReferenceVersionId"] = referenceVersionId,
								["DelightVersionId"] = delightVersionId,
								["MeshVersionId"] = meshVersionId
							}
						};
						AssetWorkflowSessionStore.Update(sessionId, currentSession =>
						{
							currentSession.Versions.Add(version);
							return true;
						});
						return new GenerationResult(true, texturedPath);
					}
				}
			],
			insertAtFront: true);

		return true;
	}

	public static string QueuePromptEnhancement(string sessionId, IReadOnlyList<string> prompts, WorkflowJobPriority priority, Action<IReadOnlyList<string>?> onCompleted)
	{
		List<string> cleanedPrompts = prompts.Select(prompt => prompt.Trim()).Where(prompt => prompt.Length > 0).ToList();
		List<string>? enhancedPrompts = null;
		return AssetWorkflowQueue.Enqueue(
			"Adding creativity to prompts (Gemma)",
			priority,
			sessionId,
			PromptEnhanceStage,
			log =>
			{
				var results = new List<string>();
				foreach (string prompt in cleanedPrompts)
				{
					AssetWorkflowQueue.WaitWhilePaused();
					TextModelResult result = GemmaModel.Generate(new TextModelRequest(ReferencePromptBuilder.BuildEnhancementRequest(prompt)), log);
					if (!result.Success) return new GenerationResult(false, Error: result.Error ?? "Gemma failed.");
					string enhancedPrompt = result.Text.Trim();
					results.Add(enhancedPrompt.Length > 0 ? enhancedPrompt : prompt);
				}
				enhancedPrompts = results;
				return new GenerationResult(true);
			},
			result => onCompleted(result.Success ? enhancedPrompts : null),
			insertAtFront: true);
	}

	private static void QueueReferenceTagging(string sessionId, string versionId, string imagePath)
	{
		AssetWorkflowQueue.Enqueue(
			"Auto-tag reference image (Gemma)",
			WorkflowJobPriority.Background,
			sessionId,
			ReferenceImageStage,
			log =>
			{
				TextModelResult taggingResult = GemmaModel.Generate(new TextModelRequest(ReferencePromptBuilder.TaggingInstruction, imagePath), log);
				if (!taggingResult.Success) return new GenerationResult(false, Error: taggingResult.Error);
				string normalizedTags = ReferencePromptBuilder.NormalizeTags(taggingResult.Text);
				if (string.IsNullOrWhiteSpace(normalizedTags)) return new GenerationResult(false, Error: "Gemma returned no tags.");

				AssetWorkflowSessionStore.Update(sessionId, session =>
				{
					WorkflowVersion? version = session.Versions.FirstOrDefault(candidate => string.Equals(candidate.VersionId, versionId, StringComparison.Ordinal));
					if (version == null) return false;
					version.Tags = normalizedTags;
					return true;
				});
				return new GenerationResult(true, imagePath);
			});
	}

	private static string NewVersionId() => Guid.NewGuid().ToString("N");

	private static long RandomSeed() => Random.Shared.NextInt64(0, long.MaxValue);

	private static string Truncate(string value, int maximumLength)
	{
		return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
	}
}
