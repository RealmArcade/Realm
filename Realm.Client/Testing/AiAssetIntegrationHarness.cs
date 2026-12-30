using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Animation;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Animation;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.ModelOptimization;
using GAnimation = Godot.Animation;

namespace Realm.Client.Testing;

[GlobalClass]
public partial class AiAssetIntegrationHarness : Node
{
	private readonly object _logLock = new();
	private readonly List<string> _reportLines = new();
	private readonly Dictionary<string, AssetWorkflowStepState> _lastStates = new();
	private string _mapDir = string.Empty;
	private string _outDir = string.Empty;
	private string _rigPrompt = "a red dragon standing upright on two legs, full body, side view";
	private string _rigName = "dragon_integration";
	private string _animPrompt = "The red dragon roars and stomps its feet twice";
	private string _animName = "dragon_roar";
	private string _reuseRmesh = string.Empty;

	public override void _Ready()
	{
		_ = RunAsync();
	}

	private async Task RunAsync()
	{
		int exitCode = 1;
		try
		{
			ParseArguments();
			Directory.CreateDirectory(_outDir);
			ModelStore.ModelDownloadRequested += request =>
			{
				Log($"[download] confirming package={request.PackageId} name={request.DisplayName} size={request.FormattedEstimatedSize}");
				request.Confirm();
			};
			Log($"[start] map={_mapDir} out={_outDir} rigPrompt='{_rigPrompt}' rigName={_rigName} animPrompt='{_animPrompt}' animName={_animName} reuseRmesh='{_reuseRmesh}'");
			await StartEditorAsync();
			Log("[editor] ready");

			string rmeshPath = _reuseRmesh;
			if (string.IsNullOrWhiteSpace(rmeshPath))
			{
				rmeshPath = await RunReference3DAsync();
				Log($"[rig3d] mesh ready: {rmeshPath}");
			}

			await VerifyRmeshAsync(rmeshPath);

			string ranimPath = await RunAnimationAsync(rmeshPath);
			Log($"[anim] ranim ready: {ranimPath}");

			bool verified = await VerifyAsync(rmeshPath, ranimPath);
			Log($"[verify] result={(verified ? "PASS" : "FAIL")}");
			exitCode = verified ? 0 : 2;
		}
		catch (Exception exception)
		{
			Log($"[exception] {exception}");
			exitCode = 1;
		}
		finally
		{
			WriteReport(exitCode);
			AssetWorkflowQueue.Shutdown();
			GetTree().Quit(exitCode);
		}
	}

	private void ParseArguments()
	{
		foreach (string argument in OS.GetCmdlineUserArgs())
		{
			int separatorIndex = argument.IndexOf('=');
			if (separatorIndex <= 0) continue;
			string key = argument.Substring(0, separatorIndex);
			string value = argument.Substring(separatorIndex + 1);
			switch (key)
			{
				case "--map":
					_mapDir = value;
					break;
				case "--out":
					_outDir = value;
					break;
				case "--rig-prompt":
					_rigPrompt = value;
					break;
				case "--rig-name":
					_rigName = value;
					break;
				case "--anim-prompt":
					_animPrompt = value;
					break;
				case "--anim-name":
					_animName = value;
					break;
				case "--reuse-rmesh":
					_reuseRmesh = value;
					break;
			}
		}
	}

	private void Log(string message)
	{
		string line = $"{DateTime.Now:HH:mm:ss} {message}";
		lock (_logLock)
		{
			if (!string.IsNullOrEmpty(_outDir))
			{
				Directory.CreateDirectory(_outDir);
				File.AppendAllText(Path.Combine(_outDir, "harness.log"), line + System.Environment.NewLine);
			}
		}

		GD.Print("[AI_INTEGRATION] " + line);
	}

	private void AddReport(string line)
	{
		lock (_logLock)
		{
			_reportLines.Add(line);
		}

		Log(line);
	}

	private void WriteReport(int exitCode)
	{
		if (string.IsNullOrEmpty(_outDir)) return;
		lock (_logLock)
		{
			Directory.CreateDirectory(_outDir);
			var builder = new StringBuilder();
			builder.AppendLine($"exitCode={exitCode}");
			foreach (string line in _reportLines) builder.AppendLine(line);
			File.WriteAllText(Path.Combine(_outDir, "report.txt"), builder.ToString());
		}
	}

	private async Task StartEditorAsync()
	{
		GameContext.Steam.ContinueWithoutSteam();
		PackedScene hostScene = GD.Load<PackedScene>("res://GameHost.tscn");
		Node editorHost = hostScene.Instantiate();
		editorHost.Name = "Main";
		GetTree().Root.AddChild(editorHost);
		bool hostReady = await WaitUntilAsync(() => GameContext.Host != null && GameContext.UserInterface is { HasVisibleScreen: true }, 60.0);
		if (!hostReady) throw new InvalidOperationException("The editor world and UI did not start.");

		GameContext.SessionState.SuppressStartupMapOnEditorOpen = true;
		GameContext.UserInterface!.TransitionTo(GameScreen.MapEditorHUD);
		bool hudReady = await WaitUntilAsync(() => GameContext.MapEditorHud != null, 20.0);
		if (!hudReady) throw new InvalidOperationException("The map editor HUD did not open.");

		MapEditorHUD hud = GameContext.MapEditorHud!;
		GameContext.SessionState.PendingNewMapOnEditorOpen = false;
		GameContext.SessionState.SuppressStartupMapOnEditorOpen = false;
		await AcceptCreatorAgreementAsync(hud);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (!hud.LoadMapFolder(_mapDir))
		{
			throw new InvalidOperationException($"The editor could not load the map at '{_mapDir}'.");
		}

		await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
		AssetWorkflowService.EnsureStepExecutorsRegistered();
	}

	private async Task AcceptCreatorAgreementAsync(MapEditorHUD hud)
	{
		Control? overlay = null;
		for (int attempt = 0; attempt < 60 && overlay == null; attempt++)
		{
			overlay = FindNamedDescendant<Control>(hud, "AgreementOverlay");
			if (overlay == null)
			{
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			}
		}

		if (overlay == null) return;

		Button? acceptButton = FindNamedDescendant<Button>(overlay, "BtnAccept_Button");
		if (acceptButton == null) throw new InvalidOperationException("Agreement accept button not found.");

		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		acceptButton.EmitSignal(BaseButton.SignalName.Pressed);
		for (int attempt = 0; attempt < 60 && GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree(); attempt++)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private static T? FindNamedDescendant<T>(Node root, string name) where T : Node
	{
		if (root.Name == name && root is T typed) return typed;
		foreach (Node child in root.GetChildren())
		{
			T? found = FindNamedDescendant<T>(child, name);
			if (found != null) return found;
		}

		return null;
	}

	private async Task<string> RunReference3DAsync()
	{
		string mapName = AssetWorkflowService.ResolveMapName(_mapDir);
		string itemId = AssetWorkflowService.QueueReference3DWorkflow(
			_mapDir,
			mapName,
			ReferenceAssetKind.Character,
			sourceImagePath: null,
			initialPrompt: _rigPrompt,
			riggedHumanoid: false,
			applyPlayerColor: false,
			maskColor: "#000000",
			assetName: _rigName,
			onImported: null,
			width: 1024,
			height: 1024,
			priority: WorkflowJobPriority.Foreground,
			promptOptionSelections: null,
			rigMode: "Creature");
		if (string.IsNullOrEmpty(itemId)) throw new InvalidOperationException("QueueReference3DWorkflow returned an empty item id.");
		Log($"[rig3d] queued item {itemId}");

		AssetWorkflowItem finalItem = await WaitForWorkflowAsync(itemId, TimeSpan.FromHours(6));
		Log("[rig3d] workflow finished");
		foreach (WorkflowVersion version in finalItem.Versions)
		{
			Log($"[rig3d] version stage={version.Stage} path={version.OutputPath} exists={File.Exists(version.OutputPath)} meta={string.Join(",", version.Metadata.Select(pair => $"{pair.Key}={pair.Value}"))}");
		}

		string? finalRmesh = finalItem.Versions
			.Where(v => v.OutputPath.EndsWith(".rmesh", StringComparison.OrdinalIgnoreCase) && File.Exists(v.OutputPath))
			.OrderByDescending(v => v.CreatedUtc, StringComparer.Ordinal)
			.Select(v => v.OutputPath)
			.FirstOrDefault();
		finalRmesh ??= FindLatestFile(Path.Combine(_mapDir, "Assets"), _rigName + ".rmesh");
		if (string.IsNullOrEmpty(finalRmesh)) throw new InvalidOperationException("No finalized .rmesh was produced.");
		Log($"[rig3d] final rmesh: {finalRmesh} ({new FileInfo(finalRmesh).Length} bytes)");
		return finalRmesh;
	}

	private async Task VerifyRmeshAsync(string rmeshPath)
	{
		byte[]? glbBytes = RmeshFile.GetGlbBytesFromFile(rmeshPath);
		bool hasSkeleton = false;
		if (glbBytes != null)
		{
			(JsonNode? json, _, _) = GlbManifestUtils.ParseGlb(glbBytes);
			if (json?["skins"] is JsonArray skins)
			{
				hasSkeleton = skins.Any(skin => skin?["joints"] is JsonArray joints && joints.Count > 0);
			}
		}

		AddReport($"rmesh_load: {(glbBytes != null ? "PASS" : "FAIL")} path={rmeshPath} glbBytes={glbBytes?.Length ?? 0}");
		AddReport($"rmesh_skeleton: {(hasSkeleton ? "PASS" : "FAIL")} hasSkeleton={hasSkeleton}");
		await Task.CompletedTask;
	}

	private async Task<string> RunAnimationAsync(string rmeshPath)
	{
		string mapName = AssetWorkflowService.ResolveMapName(_mapDir);
		string itemId = AssetWorkflowService.QueueAnimationWorkflow(
			_mapDir,
			mapName,
			rmeshPath,
			_animPrompt,
			_animName,
			onImported: null,
			priority: WorkflowJobPriority.Foreground);
		if (string.IsNullOrEmpty(itemId)) throw new InvalidOperationException("QueueAnimationWorkflow returned an empty item id.");
		Log($"[anim] queued item {itemId}");

		AssetWorkflowItem finalItem = await WaitForWorkflowAsync(itemId, TimeSpan.FromHours(2));
		Log("[anim] workflow finished");
		foreach (WorkflowVersion version in finalItem.Versions)
		{
			Log($"[anim] version stage={version.Stage} path={version.OutputPath} exists={File.Exists(version.OutputPath)} meta={string.Join(",", version.Metadata.Select(pair => $"{pair.Key}={pair.Value}"))}");
		}

		string? finalRanim = finalItem.Versions
			.Where(v => v.OutputPath.EndsWith(".ranim", StringComparison.OrdinalIgnoreCase) && File.Exists(v.OutputPath))
			.OrderByDescending(v => v.CreatedUtc, StringComparer.Ordinal)
			.Select(v => v.OutputPath)
			.FirstOrDefault();
		finalRanim ??= FindLatestFile(Path.Combine(_mapDir, "Assets"), _animName + ".ranim");
		if (string.IsNullOrEmpty(finalRanim)) throw new InvalidOperationException("No finalized .ranim was produced.");
		Log($"[anim] final ranim: {finalRanim} ({new FileInfo(finalRanim).Length} bytes)");
		return finalRanim;
	}

	private async Task<AssetWorkflowItem> WaitForWorkflowAsync(string itemId, TimeSpan timeout)
	{
		DateTime deadline = DateTime.UtcNow + timeout;
		string lastFingerprint = string.Empty;
		while (true)
		{
			AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
			if (item == null) throw new InvalidOperationException($"Queued item '{itemId}' disappeared.");
			foreach (AssetWorkflowStep step in item.Steps)
			{
				if (!_lastStates.TryGetValue(step.StepId, out AssetWorkflowStepState oldState) || oldState != step.State)
				{
					_lastStates[step.StepId] = step.State;
					Log($"[step] item={itemId} stage={step.Stage} name='{step.DisplayName}' state={step.State} error={step.Error} status={step.StatusText}");
				}
			}

			AssetWorkflowStep? failed = item.Steps.FirstOrDefault(s => s.State is AssetWorkflowStepState.Failed or AssetWorkflowStepState.Cancelled);
			if (failed != null)
			{
				throw new InvalidOperationException($"Workflow step '{failed.Stage}' ended with state {failed.State}: {failed.Error}");
			}

			if (item.Steps.All(s => s.State == AssetWorkflowStepState.Succeeded))
			{
				return item;
			}

			AssetWorkflowStep? current = item.Steps.FirstOrDefault(s => s.State == AssetWorkflowStepState.Running) ?? item.Steps.FirstOrDefault(s => s.State is AssetWorkflowStepState.Queued or AssetWorkflowStepState.Pending);
			string fingerprint = $"{current?.Stage}|{current?.StatusText}";
			if (fingerprint != lastFingerprint)
			{
				lastFingerprint = fingerprint;
				Log($"[wait] item={itemId} current={current?.Stage} status={current?.StatusText}");
			}

			if (DateTime.UtcNow >= deadline) throw new TimeoutException($"Timed out waiting for workflow item '{itemId}'.");
			await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
		}
	}

	private static string? FindLatestFile(string directory, string fileName)
	{
		if (!Directory.Exists(directory)) return null;
		return Directory.EnumerateFiles(directory, fileName, SearchOption.AllDirectories)
			.OrderByDescending(File.GetLastWriteTimeUtc)
			.FirstOrDefault();
	}

	private async Task<bool> VerifyAsync(string rmeshPath, string ranimPath)
	{
		bool allPassed = true;
		void Check(string name, bool condition, string detail)
		{
			AddReport($"{name}: {(condition ? "PASS" : "FAIL")} {detail}");
			if (!condition) allPassed = false;
		}

		RealmAnimationData? data = AnimationRetargetingService.GetOrLoadRanimData(ranimPath);
		Check("ranim_load", data != null, $"path={ranimPath}");
		if (data == null) return false;

		int totalRotationKeys = data.Tracks.Sum(t => t.RotationKeys.Length);
		int movingTracks = data.Tracks.Count(t => t.RotationKeys.Distinct().Count() > 1);
		AddReport($"ranim_info: formatVersion={data.FormatVersion} rigKind={data.RigKind} rootBone={data.RootBoneName} duration={data.Duration:F3} fps={data.FrameRate:F1} tracks={data.Tracks.Length} restPoses={data.BoneRestPoses.Length} rotationKeys={totalRotationKeys} movingTracks={movingTracks} signature={data.SkeletonSignature}");
		Check("ranim_tracks", data.Tracks.Length > 0 && totalRotationKeys > 0, $"tracks={data.Tracks.Length} keys={totalRotationKeys}");
		Check("ranim_duration", data.Duration > 0.1f, $"duration={data.Duration:F3}");
		Check("ranim_motion", movingTracks > 0, $"movingTracks={movingTracks}");
		Check("ranim_creature_rig", data.RigKind == RealmAnimationRigKind.Creature, $"rigKind={data.RigKind}");

		Node? model = ModelCache.GetModel(rmeshPath);
		Check("model_load", model != null, $"path={rmeshPath}");
		if (model == null) return false;

		var viewport = new SubViewport
		{
			Size = new Vector2I(768, 768),
			OwnWorld3D = true,
			RenderTargetUpdateMode = SubViewport.UpdateMode.Always
		};
		AddChild(viewport);
		var holder = new Node3D { Name = "VerificationHolder" };
		viewport.AddChild(holder);
		holder.AddChild(model);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		var validation = SkeletonValidator.ValidateAny(model);
		Check("skeleton_found", validation.IsValid && validation.Skeleton != null, validation.ErrorMessage ?? string.Empty);
		if (!validation.IsValid || validation.Skeleton == null) return false;
		Skeleton3D skeleton = validation.Skeleton;
		string modelSignature = RealmAnimationRigBuilder.ComputeSignature(skeleton);
		bool compatible = AnimationRetargetingService.IsCompatibleRig(data, skeleton);
		AddReport($"skeleton_info: bones={skeleton.GetBoneCount()} signatureMatch={RealmSkeletonSignature.Matches(data.SkeletonSignature, modelSignature)} animSignature={data.SkeletonSignature} modelSignature={modelSignature}");
		Check("rig_compatible", compatible, $"IsCompatibleRig={compatible}");

		bool retargeted = AnimationRetargetingService.RetargetAndBind(data, model, "IntegrationTest", out string retargetError);
		Check("retarget_bind", retargeted, retargetError);
		if (!retargeted) return false;

		AnimationPlayer? player = AnimationRetargetingService.FindOrCreateAnimationPlayer(model);
		if (player == null)
		{
			Check("animation_player", false, "AnimationPlayer not found");
			return false;
		}

		Check("godot_animation", player.HasAnimation("IntegrationTest"), $"hasAnimation={player.HasAnimation("IntegrationTest")}");
		GAnimation? godotAnim = player.GetAnimation("IntegrationTest");
		Check("godot_animation_tracks", godotAnim != null && godotAnim.GetTrackCount() > 0, $"tracks={godotAnim?.GetTrackCount() ?? 0} length={godotAnim?.Length ?? 0f:F3}");

		float duration = data.Duration > 0.1f ? data.Duration : 1f;
		var baseline = CaptureGlobalPoses(skeleton);
		int bestMovedBones = 0;
		float bestMaxRotationDelta = 0f;
		float bestMaxPositionDelta = 0f;
		float[] probeTimes = { 0.15f, 0.35f, 0.5f, 0.7f, 0.9f };
		player.Play("IntegrationTest");
		foreach (float fraction in probeTimes)
		{
			float time = duration * fraction;
			player.Seek(time, update: true);
			Transform3D[] current = CaptureGlobalPoses(skeleton);
			int moved = 0;
			float maxRot = 0f;
			float maxPos = 0f;
			for (int i = 0; i < baseline.Length && i < current.Length; i++)
			{
				Quaternion q0 = baseline[i].Basis.GetRotationQuaternion();
				Quaternion q1 = current[i].Basis.GetRotationQuaternion();
				float angle = q0.AngleTo(q1);
				float pos = baseline[i].Origin.DistanceTo(current[i].Origin);
				if (angle > 0.001f || pos > 0.0001f) moved++;
				if (angle > maxRot) maxRot = angle;
				if (pos > maxPos) maxPos = pos;
			}

			if (moved > bestMovedBones) bestMovedBones = moved;
			if (maxRot > bestMaxRotationDelta) bestMaxRotationDelta = maxRot;
			if (maxPos > bestMaxPositionDelta) bestMaxPositionDelta = maxPos;
		}

		AddReport($"pose_motion: movedBones={bestMovedBones}/{skeleton.GetBoneCount()} maxRotationDeltaDeg={Mathf.RadToDeg(bestMaxRotationDelta):F2} maxPositionDelta={bestMaxPositionDelta:F4}");
		Check("pose_motion", bestMovedBones > 0 && bestMaxRotationDelta > 0.01f, $"movedBones={bestMovedBones} maxRotationDeg={Mathf.RadToDeg(bestMaxRotationDelta):F2}");

		var renderResult = await RenderPreviewAsync(viewport, holder, model, player, duration);
		Check("render_animation", renderResult.Success, renderResult.Detail);
		AddReport($"render_files: rest={renderResult.RestPng} anim={renderResult.AnimPng} changedPixels={renderResult.ChangedPixels} totalPixels={renderResult.TotalPixels}");
		return allPassed;
	}

	private static Transform3D[] CaptureGlobalPoses(Skeleton3D skeleton)
	{
		int count = skeleton.GetBoneCount();
		var poses = new Transform3D[count];
		for (int i = 0; i < count; i++)
		{
			poses[i] = skeleton.GetBoneGlobalPose(i);
		}

		return poses;
	}

	private async Task<(bool Success, string Detail, string RestPng, string AnimPng, int ChangedPixels, int TotalPixels)> RenderPreviewAsync(
		SubViewport viewport,
		Node3D holder,
		Node model,
		AnimationPlayer player,
		float duration)
	{
		player.Stop();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		Vector3 center = Vector3.Zero;
		float radius = 1.0f;
		bool hasBounds = false;
		Vector3 boundsMin = Vector3.Zero;
		Vector3 boundsMax = Vector3.Zero;
		AccumulateAabb(model, Transform3D.Identity, ref hasBounds, ref boundsMin, ref boundsMax);
		if (hasBounds)
		{
			center = (boundsMin + boundsMax) * 0.5f;
			radius = Math.Max(0.05f, (boundsMax - boundsMin).Length() * 0.5f);
		}

		AddReport($"model_bounds: hasBounds={hasBounds} min={boundsMin} max={boundsMax} center={center} radius={radius:F3}");

		var environment = new Godot.Environment
		{
			BackgroundMode = Godot.Environment.BGMode.Color,
			BackgroundColor = new Color(0.16f, 0.17f, 0.2f),
			AmbientLightSource = Godot.Environment.AmbientSource.Color,
			AmbientLightColor = new Color(0.7f, 0.7f, 0.75f),
			AmbientLightEnergy = 0.55f
		};
		var worldEnvironment = new WorldEnvironment { Environment = environment };
		viewport.AddChild(worldEnvironment);

		var light = new DirectionalLight3D
		{
			LightEnergy = 1.6f,
			RotationDegrees = new Vector3(-40f, -35f, 0f),
			ShadowEnabled = true
		};
		viewport.AddChild(light);

		var camera = new Camera3D
		{
			Fov = 45f,
			Near = Math.Max(0.01f, radius * 0.01f),
			Far = radius * 40f + 100f
		};
		Vector3 cameraOffset = new Vector3(1.25f, 0.45f, 1.9f).Normalized() * radius * 2.15f;
		viewport.AddChild(camera);
		camera.LookAtFromPosition(center + cameraOffset, center, Vector3.Up);
		camera.Current = true;

		for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		string restPng = Path.Combine(_outDir, "render_rest.png");
		string animPng = Path.Combine(_outDir, "render_anim.png");
		Image restImage = viewport.GetTexture().GetImage();
		restImage.SavePng(restPng);

		float midTime = duration * 0.4f;
		player.Play("IntegrationTest");
		player.Seek(midTime, update: true);
		player.Pause();
		for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		Image animImage = viewport.GetTexture().GetImage();
		animImage.SavePng(animPng);
		foreach ((string name, float fraction) in new[] { ("render_anim_20.png", 0.2f), ("render_anim_70.png", 0.7f) })
		{
			player.Seek(duration * fraction, update: true);
			for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			viewport.GetTexture().GetImage().SavePng(Path.Combine(_outDir, name));
		}

		int changed = 0;
		int total = restImage.GetWidth() * restImage.GetHeight();
		for (int y = 0; y < restImage.GetHeight(); y++)
		{
			for (int x = 0; x < restImage.GetWidth(); x++)
			{
				Color a = restImage.GetPixel(x, y);
				Color b = animImage.GetPixel(x, y);
				if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 0.03f) changed++;
			}
		}

		float changedRatio = total > 0 ? changed / (float)total : 0f;
		bool success = changed > 50 && changedRatio > 0.0005f;
		string detail = $"changedPixels={changed}/{total} ratio={changedRatio:P2}";
		return (success, detail, restPng, animPng, changed, total);
	}

	private static void AccumulateAabb(Node node, Transform3D parentTransform, ref bool hasBounds, ref Vector3 boundsMin, ref Vector3 boundsMax)
	{
		Transform3D transform = parentTransform;
		if (node is Node3D node3D) transform = parentTransform * node3D.Transform;
		if (node is MeshInstance3D meshInstance && meshInstance.Mesh != null)
		{
			Aabb aabb = meshInstance.Mesh.GetAabb();
			for (int i = 0; i < 8; i++)
			{
				Vector3 corner = transform * aabb.GetEndpoint(i);
				if (!hasBounds)
				{
					boundsMin = corner;
					boundsMax = corner;
					hasBounds = true;
				}
				else
				{
					boundsMin = new Vector3(Math.Min(boundsMin.X, corner.X), Math.Min(boundsMin.Y, corner.Y), Math.Min(boundsMin.Z, corner.Z));
					boundsMax = new Vector3(Math.Max(boundsMax.X, corner.X), Math.Max(boundsMax.Y, corner.Y), Math.Max(boundsMax.Z, corner.Z));
				}
			}
		}

		foreach (Node child in node.GetChildren())
		{
			AccumulateAabb(child, transform, ref hasBounds, ref boundsMin, ref boundsMax);
		}
	}

	private async Task<bool> WaitUntilAsync(Func<bool> condition, double timeoutSeconds)
	{
		double elapsed = 0.0;
		const double step = 0.1;
		while (!condition())
		{
			if (elapsed >= timeoutSeconds) return false;
			await ToSignal(GetTree().CreateTimer(step), SceneTreeTimer.SignalName.Timeout);
			elapsed += step;
		}

		return true;
	}
}
