using System;
using System.Collections.Generic;
using System.IO;
using Realm.Ecs;
using Godot;
using Realm.Client.Core;
using Realm.Client.UI;
using Realm.Client.VFX;
using Realm.Shared.Metadata;
using Realm.Shared.Textures;
using Realm.Shared.Abilities;

namespace Realm.Client.Services;

public class FXService
{
	private readonly Stack<AnimatedSprite3D> _spritePool = new();
	private readonly FxAssetCache _assets = new();
	private readonly FloatingCombatText _floatingText = new();
	private int _activeSpritesCount = 0;
	private const int MaxActiveSprites = 64;

	private static SphereMesh? _sharedHealSphereMesh;
	private static StandardMaterial3D? _sharedHealOrbMaterial;
	private readonly Stack<MeshInstance3D> _healOrbPool = new();

	private static TorusMesh? _sharedTargetIndicatorMesh;

	public static void ClearCache()
	{
		_sharedHealSphereMesh = null;
		_sharedHealOrbMaterial = null;
		_sharedTargetIndicatorMesh = null;
	}

	private readonly Stack<(MeshInstance3D Mesh, StandardMaterial3D Material)> _targetIndicatorPool = new();
	private int _activeTargetIndicatorsCount = 0;
	private const int MaxActiveTargetIndicators = 24;

	public bool EnableProjectileLights { get; set; } = true;
	public int MaxActiveProjectileLights { get; set; } = 16;
	private int _activeProjectileLightsCount = 0;

	private ImmediateMesh? _batchedAddImmediateMesh;
	private MeshInstance3D? _batchedAddMeshInstance;
	private StandardMaterial3D? _batchedAddMaterial;

	private ImmediateMesh? _batchedMixImmediateMesh;
	private MeshInstance3D? _batchedMixMeshInstance;
	private StandardMaterial3D? _batchedMixMaterial;

	private bool _hasDrawnAddRibbons;
	private bool _hasDrawnMixRibbons;

	public bool TryAcquireProjectileLight()
	{
		if (!EnableProjectileLights) return false;
		if (_activeProjectileLightsCount >= MaxActiveProjectileLights) return false;

		_activeProjectileLightsCount++;
		return true;
	}

	public void ReleaseProjectileLight()
	{
		_activeProjectileLightsCount = Math.Max(0, _activeProjectileLightsCount - 1);
	}

	private readonly List<VfxSequenceInstance3D> _activeVfxSequences = new();

	public List<MinimapPing> ActivePings { get; set; } = new();

	public void ClearActivePings()
	{
		ActivePings.Clear();
	}

	public void SpawnAbilityEffect(Node3D parent, AbilityDefinition def, Vector3 position, float scale = 1.0f)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent) || def == null) return;

		Color indicatorColor = def.Healing > 0f ? new Color(0.2f, 0.9f, 0.3f) : new Color(0.9f, 0.3f, 0.1f);

		// A sprite drawn six metres across for a spell that covers two buries the fight in light: additive overdraw is
		// the cost that dominates effects, and a wall of it is what makes a busy fight unreadable. The sprite is sized by
		// the ground the spell actually covers instead, between a couple of metres and three and a half.
		float spriteMetres = def.AreaOfEffectRadius > 0.1f ? def.AreaOfEffectRadius * 1.4f : 2.2f;
		spriteMetres = Mathf.Clamp(spriteMetres * Mathf.Clamp(scale, 0.6f, 1.6f), 1.6f, 3.6f);

		if (!string.IsNullOrEmpty(def.VisualEffect))
		{
			string visual = def.VisualEffect;
			if (visual.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
			    visual.EndsWith(".rtex", StringComparison.OrdinalIgnoreCase) ||
			    visual.Contains('/'))
			{
				SpawnSpritesheetEffect(parent, visual, position + new Vector3(0, 0.5f, 0), 4, 4, 0.04f, spriteMetres);
			}
			else
			{
				SpawnSpritesheetEffect(parent, $"Assets/vfx/{visual}_sheet.png", position + new Vector3(0, 0.5f, 0), 4, 4, 0.04f, spriteMetres);
			}
		}

		SpawnTargetIndicator(parent, position, indicatorColor);
	}

	public (SpriteFrames Frames, int FrameWidth)? TryGetSpritesheetFrames(string texturePath, int columns, int rows, float framesPerSecond, bool loop) =>
		_assets.TryGetSpritesheetFrames(texturePath, columns, rows, framesPerSecond, loop);

	public VfxSequenceInstance3D? SpawnVfxSequence(VfxAttachmentConfig? sequenceConfig, Node parent, Vector3 worldPosition, float scaleMultiplier, int targetEntityId = -1, Node3D? anchor = null)
	{
		if (sequenceConfig?.Stages == null || sequenceConfig.Stages.Count == 0) return null;
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return null;

		var sequence = new VfxSequenceInstance3D();
		sequence.Name = "VfxSequence_VfxSequenceInstance3D";
		sequence.Initialize(sequenceConfig, worldPosition, scaleMultiplier, targetEntityId, anchor);
		parent.AddChild(sequence);
		_activeVfxSequences.Add(sequence);
		return sequence;
	}

	public void UpdateVfxSequences(float deltaSeconds)
	{
		for (int index = _activeVfxSequences.Count - 1; index >= 0; index--)
		{
			var sequence = _activeVfxSequences[index];
			if (sequence == null || !GodotObject.IsInstanceValid(sequence))
			{
				_activeVfxSequences.RemoveAt(index);
				continue;
			}

			sequence.Advance(deltaSeconds);
			if (!sequence.IsFinished) continue;

			_activeVfxSequences.RemoveAt(index);
			sequence.QueueFree();
		}
	}

	public void NotifyVfxTargetDied(int entityId)
	{
		if (entityId == -1) return;

		foreach (var sequence in _activeVfxSequences)
		{
			if (sequence == null || !GodotObject.IsInstanceValid(sequence)) continue;
			if (sequence.TargetEntityId != entityId) continue;
			sequence.NotifyTargetDeath();
		}
	}

	public float SpawnVfxStage(Node parent, VfxStageMetadata stage, Vector3 worldPosition, float scaleMultiplier)
	{
		if (stage == null) return 0f;
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return 0f;

		if (!TrySpawnVfxStageContent(parent, stage, worldPosition, scaleMultiplier, out float naturalLifetimeSeconds)) return 0f;
		if (stage.DurationSeconds > 0f) return stage.DurationSeconds;

		return naturalLifetimeSeconds;
	}

	private bool TrySpawnVfxStageContent(Node parent, VfxStageMetadata stage, Vector3 worldPosition, float scaleMultiplier, out float naturalLifetimeSeconds)
	{
		naturalLifetimeSeconds = 0f;

		if (stage.ParticleConfig != null)
		{
			naturalLifetimeSeconds = SpawnOneShotParticleImpact(parent, stage.ParticleConfig, worldPosition, scaleMultiplier);
			return naturalLifetimeSeconds > 0f;
		}

		if (stage.SingleInstance)
		{
			var singleInstanceConfig = TryResolveParticleConfig(stage.EffectId);
			if (singleInstanceConfig == null)
			{
				SkipVfxStage(stage, "no particle effect is registered for that id");
				return false;
			}

			naturalLifetimeSeconds = SpawnOneShotParticleImpact(parent, singleInstanceConfig, worldPosition, scaleMultiplier);
			return naturalLifetimeSeconds > 0f;
		}

		var stageConfig = ResolveVfxConfig(stage.EffectId);
		if (stageConfig != null)
		{
			var instance = new ProceduralVfxInstance3D(stageConfig);
			instance.Name = $"VfxStage_{stage.EffectId.Replace('/', '_')}";
			parent.AddChild(instance);
			instance.GlobalPosition = worldPosition;
			instance.Scale = Vector3.One * Math.Max(0.01f, scaleMultiplier);
			return true;
		}

		var particleConfig = TryResolveParticleConfig(stage.EffectId);
		if (particleConfig == null)
		{
			SkipVfxStage(stage, "no VFX template or particle preset matches that id");
			return false;
		}

		naturalLifetimeSeconds = SpawnOneShotParticleImpact(parent, particleConfig, worldPosition, scaleMultiplier);
		return naturalLifetimeSeconds > 0f;
	}

	public float SpawnSingleParticleImpact(Node parent, string effectId, Vector3 worldPosition, float scaleMultiplier)
	{
		var particleConfig = TryResolveParticleConfig(effectId);
		if (particleConfig == null)
		{
			GD.PushWarning($"[FXService] Skipping one-shot particle impact: no particle effect is registered for '{effectId}'.");
			return 0f;
		}

		return SpawnOneShotParticleImpact(parent, particleConfig, worldPosition, scaleMultiplier);
	}

	public float SpawnOneShotParticleImpact(Node parent, SpellParticleConfig? particleConfig, Vector3 worldPosition, float scaleMultiplier)
	{
		if (particleConfig == null) return 0f;
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return 0f;

		SpellParticleConfig config = particleConfig.Clone();
		var instance = new SpellParticleInstance3D(config);
		instance.Name = "ParticleImpact";
		parent.AddChild(instance);
		instance.GlobalPosition = worldPosition;
		instance.Scale = Vector3.One * Math.Max(0.01f, scaleMultiplier);
		instance.PlayOneShot();

		float releaseDelaySeconds = Math.Max(0.25f, config.Lifetime + 0.5f);

		var tree = parent.GetTree();
		if (tree == null) return releaseDelaySeconds;

		var releaseTimer = tree.CreateTimer(releaseDelaySeconds);
		releaseTimer.Timeout += () =>
		{
			if (GodotObject.IsInstanceValid(instance)) instance.QueueFree();
		};

		return releaseDelaySeconds;
	}

	private static void SkipVfxStage(VfxStageMetadata stage, string reason)
	{
		GD.PushWarning($"[FXService] Skipping VFX stage '{stage.EffectId}' with trigger '{stage.Trigger}': {reason}.");
	}

	private static SpellParticleConfig? TryResolveParticleConfig(string effectId)
	{
		if (string.IsNullOrWhiteSpace(effectId)) return null;

		var stageConfig = ResolveVfxConfig(effectId);
		if (stageConfig?.ParticleConfig != null) return stageConfig.ParticleConfig.Clone();

		return SpellParticleConfig.TryCreatePreset(effectId);
	}

	private static VfxAttachmentConfig? ResolveVfxConfig(string effectId)
	{
		if (string.IsNullOrWhiteSpace(effectId)) return null;

		var registry = GameContext.RegistryService?.VfxRegistry;
		if (registry == null) return null;
		return registry.TryGetValue(effectId, out var config) && config != null ? config.Clone() : null;
	}

	public void SpawnSpritesheetEffect(Node parent, string texturePath, Vector3 worldPosition, int columns, int rows, float secondsPerFrame, float sizeInWorldUnits)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
		if (_activeSpritesCount >= MaxActiveSprites) return;

		float framesPerSecond = secondsPerFrame > 0.0001f ? 1.0f / secondsPerFrame : 12.0f;
		var cachedFrames = TryGetSpritesheetFrames(texturePath, columns, rows, framesPerSecond, loop: false);
		if (cachedFrames == null) return;

		var sprite = RentAnimatedSprite(parent);
		SpriteFrames frames = cachedFrames.Value.Frames;
		sprite.SpriteFrames = frames;
		sprite.Animation = "play";
		sprite.Frame = 0;
		sprite.Position = worldPosition;
		sprite.PixelSize = sizeInWorldUnits / cachedFrames.Value.FrameWidth;
		sprite.Play("play");
	}

	private AnimatedSprite3D RentAnimatedSprite(Node parent)
	{
		AnimatedSprite3D? sprite = null;
		while (_spritePool.Count > 0)
		{
			var cand = _spritePool.Pop();
			if (cand != null && GodotObject.IsInstanceValid(cand))
			{
				sprite = cand;
				break;
			}
		}

		if (sprite == null)
		{
			sprite = new AnimatedSprite3D
			{
				Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
				Transparent = true,
				AlphaCut = SpriteBase3D.AlphaCutMode.Disabled
			};
			var capturedSprite = sprite;
			sprite.AnimationFinished += () => ReturnAnimatedSprite(capturedSprite);
		}

		_activeSpritesCount++;
		sprite.Visible = true;
		if (sprite.GetParent() != parent)
		{
			if (sprite.GetParent() != null)
			{
				sprite.GetParent().RemoveChild(sprite);
			}
			parent.AddChild(sprite);
		}

		return sprite;
	}

	private void ReturnAnimatedSprite(AnimatedSprite3D sprite)
	{
		_activeSpritesCount = Math.Max(0, _activeSpritesCount - 1);
		if (sprite == null || !GodotObject.IsInstanceValid(sprite)) return;
		sprite.Stop();
		sprite.Visible = false;
		_spritePool.Push(sprite);
	}






	public void FlashDamageUnit(Unit3D unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || !unit.Visible || unit.IsFlashingScale) return;
		unit.IsFlashingScale = true;
		var tween = unit.CreateTween();
		unit.Scale = new Vector3(0.8f, 1.3f, 0.8f);
		tween.TweenProperty(unit, "scale", new Vector3(1.0f, 1.0f, 1.0f), 0.25f);
		tween.Chain().TweenCallback(Callable.From(() =>
		{
			if (GodotObject.IsInstanceValid(unit)) unit.IsFlashingScale = false;
		}));
	}

	public void SpawnHealVisualEffect(Node3D parent, Vector3 start, Vector3 target)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;

		_sharedHealSphereMesh ??= new SphereMesh { Radius = 0.15f, Height = 0.3f };
		_sharedHealOrbMaterial ??= new StandardMaterial3D
		{
			AlbedoColor = new Color(0.2f, 0.9f, 0.3f),
			EmissionEnabled = true,
			Emission = new Color(0.1f, 0.8f, 0.2f)
		};

		MeshInstance3D? orb = null;
		while (_healOrbPool.Count > 0)
		{
			var cand = _healOrbPool.Pop();
			if (cand != null && GodotObject.IsInstanceValid(cand))
			{
				orb = cand;
				break;
			}
		}

		if (orb == null)
		{
			orb = new MeshInstance3D
			{
				Mesh = _sharedHealSphereMesh,
				MaterialOverride = _sharedHealOrbMaterial,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				GIMode = GeometryInstance3D.GIModeEnum.Disabled
			};
		}

		if (orb.GetParent() != parent)
		{
			if (orb.GetParent() != null) orb.GetParent().RemoveChild(orb);
			parent.AddChild(orb);
		}

		orb.Visible = true;
		orb.Position = start + new Vector3(0, 1.5f, 0);

		Vector3 targetPos = target + new Vector3(0, 1.2f, 0);

		var capturedOrb = orb;
		var tween = parent.CreateTween();
		float travelTime = Mathf.Clamp(start.DistanceTo(target) / 25f, 0.2f, 0.8f);
		tween.TweenProperty(capturedOrb, "global_position", targetPos, travelTime);
		tween.Chain().TweenCallback(Callable.From(() =>
		{
			if (GodotObject.IsInstanceValid(capturedOrb))
			{
				capturedOrb.Visible = false;
				_healOrbPool.Push(capturedOrb);
			}
		}));
	}

	public void FlashHealUnit(Unit3D unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || !unit.Visible || unit.IsFlashingScale) return;
		unit.IsFlashingScale = true;
		var tween = unit.CreateTween();
		unit.Scale = new Vector3(0.9f, 1.25f, 0.9f);
		tween.TweenProperty(unit, "scale", new Vector3(1.0f, 1.0f, 1.0f), 0.25f);
		tween.Chain().TweenCallback(Callable.From(() =>
		{
			if (GodotObject.IsInstanceValid(unit)) unit.IsFlashingScale = false;
		}));
	}

	private readonly Stack<(MeshInstance3D Mesh, StandardMaterial3D Material)> _impactSparkPool = new();
	private int _activeImpactSparksCount = 0;
	private const int MaxActiveImpactSparks = 24;

	private static SphereMesh? _sharedImpactSparkMesh;

	/// <summary>
	///     Puts a short burst of light where a hit landed. The sparks are pooled and capped so a fight between several
	///     units cannot turn into a wall of light, and every spark owns its material so fading one does not fade the rest.
	/// </summary>
	/// <param name="parent">The node the spark is drawn under.</param>
	/// <param name="position">The point that was struck, in world space.</param>
	/// <param name="tier">How hard the hit was: zero is a light hit, two is a heavy one.</param>
	public void SpawnImpactSpark(Node3D parent, Vector3 position, int tier)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
		if (_activeImpactSparksCount >= MaxActiveImpactSparks) return;

		_sharedImpactSparkMesh ??= new SphereMesh { Radius = 0.16f, Height = 0.32f };

		MeshInstance3D? meshInstance = null;
		StandardMaterial3D? material = null;
		while (_impactSparkPool.Count > 0)
		{
			var candidate = _impactSparkPool.Pop();
			if (candidate.Mesh != null && GodotObject.IsInstanceValid(candidate.Mesh) && candidate.Material != null && GodotObject.IsInstanceValid(candidate.Material))
			{
				meshInstance = candidate.Mesh;
				material = candidate.Material;
				break;
			}
		}

		if (meshInstance == null || material == null)
		{
			material = new StandardMaterial3D
			{
				EmissionEnabled = true,
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				DisableReceiveShadows = true
			};
			meshInstance = new MeshInstance3D
			{
				Name = "ImpactSpark_MeshInstance3D",
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				GIMode = GeometryInstance3D.GIModeEnum.Disabled,
				Mesh = _sharedImpactSparkMesh,
				MaterialOverride = material
			};
		}

		Color sparkColor = tier >= 2 ? new Color(1f, 0.55f, 0.2f) : tier == 1 ? new Color(1f, 0.72f, 0.35f) : new Color(1f, 0.86f, 0.6f);
		float startScale = tier >= 2 ? 1.5f : tier == 1 ? 1.1f : 0.8f;

		_activeImpactSparksCount++;
		material.AlbedoColor = sparkColor;
		material.Emission = sparkColor;
		meshInstance.Scale = Vector3.One * startScale;
		meshInstance.Position = position;
		meshInstance.Visible = true;

		if (meshInstance.GetParent() != parent)
		{
			if (meshInstance.GetParent() != null) meshInstance.GetParent().RemoveChild(meshInstance);
			parent.AddChild(meshInstance);
		}

		var capturedMesh = meshInstance;
		var capturedMaterial = material;
		var tween = parent.CreateTween();
		tween.SetParallel(true);
		tween.TweenProperty(capturedMesh, "scale", Vector3.One * (startScale * 2.1f), 0.18f);
		tween.TweenProperty(capturedMaterial, "albedo_color:a", 0f, 0.18f);
		tween.TweenProperty(capturedMaterial, "emission:a", 0f, 0.18f);
		tween.Chain().TweenCallback(Callable.From(() =>
		{
			_activeImpactSparksCount = Math.Max(0, _activeImpactSparksCount - 1);
			if (GodotObject.IsInstanceValid(capturedMesh))
			{
				capturedMesh.Visible = false;
				_impactSparkPool.Push((capturedMesh, capturedMaterial));
			}
		}));
	}

	private readonly Dictionary<int, WorldVfx3D> _worldVfxByHandle = new();
	private const int MaximumMirroredWorldVfx = 96;

	/// <summary>
	///     Draws an effect that stands in the world, keyed by the handle the authority knows it by. An effect already drawn
	///     under the same handle is replaced, so a screen told twice about the same wall still draws one wall.
	/// </summary>
	/// <param name="parent">The node the effect is drawn under.</param>
	/// <param name="handle">The handle the authority knows the effect by.</param>
	/// <param name="position">The centre of the effect, in world space.</param>
	/// <param name="size">The effect's extents in metres, before rotation.</param>
	/// <param name="rotationDegrees">How far the effect is turned around the vertical axis.</param>
	/// <param name="durationSeconds">How long the effect stands, in seconds.</param>
	public void SpawnWorldVfx3D(Node3D parent, int handle, Vector3 position, Vector3 size, float rotationDegrees, float durationSeconds) =>
		SpawnWorldVfx3D(parent, handle, position, size, rotationDegrees, durationSeconds, null);

	/// <summary>
	///     Draws a world effect the map named, dressed by the visual effect the map registered under that id. An id this
	///     build knows nothing about is drawn with the default look, so a map that registers no effect is unchanged.
	/// </summary>
	/// <param name="parent">The node the effect is drawn under.</param>
	/// <param name="handle">The handle the authority knows the effect by.</param>
	/// <param name="vfxId">The effect the map named when it placed it.</param>
	/// <param name="position">The centre of the effect, in world space.</param>
	/// <param name="size">The effect's extents in metres, before rotation.</param>
	/// <param name="rotationDegrees">How far the effect is turned around the vertical axis.</param>
	/// <param name="durationSeconds">How long the effect stands, in seconds.</param>
	public void SpawnWorldVfx3D(Node3D parent, int handle, string vfxId, Vector3 position, Vector3 size, float rotationDegrees, float durationSeconds)
	{
		VfxAttachmentConfig? appearance = null;
		var registry = GameContext.RegistryService?.VfxRegistry;
		if (registry != null && !string.IsNullOrWhiteSpace(vfxId)) registry.TryGetValue(vfxId, out appearance);

		SpawnWorldVfx3D(parent, handle, position, size, rotationDegrees, durationSeconds, appearance);
	}

	private void SpawnWorldVfx3D(Node3D parent, int handle, Vector3 position, Vector3 size, float rotationDegrees, float durationSeconds, VfxAttachmentConfig? appearance)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
		if (handle <= 0) return;

		if (_worldVfxByHandle.TryGetValue(handle, out WorldVfx3D? existing))
		{
			if (GodotObject.IsInstanceValid(existing)) existing.QueueFree();
			_worldVfxByHandle.Remove(handle);
		}

		if (_worldVfxByHandle.Count >= MaximumMirroredWorldVfx) return;

		WorldVfx3D vfx = WorldVfx3D.Create(parent, handle, position, size, rotationDegrees, durationSeconds, appearance);
		vfx.Finished = ForgetWorldVfx;
		_worldVfxByHandle[handle] = vfx;
	}

	/// <summary>Takes down the effect drawn under a handle, fading it out.</summary>
	/// <param name="handle">The handle the authority knows the effect by.</param>
	public void DestroyWorldVfx3D(int handle)
	{
		if (handle <= 0) return;
		if (!_worldVfxByHandle.Remove(handle, out WorldVfx3D? vfx)) return;
		if (GodotObject.IsInstanceValid(vfx)) vfx.Leave();
	}

	private void ForgetWorldVfx(int handle) => _worldVfxByHandle.Remove(handle);

	private readonly Dictionary<int, WorldVfx3D> _groundDecals = new();
	private readonly Queue<int> _groundDecalOrder = new();
	private const int MaximumGroundDecals = 24;
	private int _nextGroundDecalHandle = -1;

	/// <summary>
	///     Draws a short-lived mark on the ground, such as the scorch a hit leaves. The mark is drawn from this screen's own
	///     copy of the effect and is never kept as world state, so a trail cannot use up the effects the authority holds for
	///     walls and other things that block movement. The oldest mark is dropped when the screen holds too many.
	/// </summary>
	/// <param name="parent">The node the mark is drawn under.</param>
	/// <param name="vfxId">The effect the map named.</param>
	/// <param name="position">The centre of the mark, in world space.</param>
	/// <param name="size">The mark's extents in metres, before the rotation.</param>
	/// <param name="rotationDegrees">How far the mark is turned around the vertical axis.</param>
	/// <param name="durationSeconds">How long the mark stays on the ground, in seconds.</param>
	public void SpawnGroundDecal(Node3D parent, string vfxId, Vector3 position, Vector3 size, float rotationDegrees, float durationSeconds)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
		if (string.IsNullOrWhiteSpace(vfxId)) return;
		if (durationSeconds <= 0f) return;

		VfxAttachmentConfig? appearance = null;
		var registry = GameContext.RegistryService?.VfxRegistry;
		if (registry != null) registry.TryGetValue(vfxId, out appearance);

		if (_groundDecals.Count >= MaximumGroundDecals) DropOldestGroundDecal();

		int handle = _nextGroundDecalHandle--;
		if (_nextGroundDecalHandle >= 0) _nextGroundDecalHandle = -1;

		WorldVfx3D decal = WorldVfx3D.Create(parent, handle, position, size, rotationDegrees, durationSeconds, appearance);
		decal.Finished = ForgetGroundDecal;
		_groundDecals[handle] = decal;
		_groundDecalOrder.Enqueue(handle);
	}

	private void DropOldestGroundDecal()
	{
		while (_groundDecalOrder.Count > 0)
		{
			int oldest = _groundDecalOrder.Dequeue();
			if (!_groundDecals.Remove(oldest, out WorldVfx3D? decal)) continue;
			if (GodotObject.IsInstanceValid(decal)) decal.QueueFree();
			return;
		}
	}

	private void ForgetGroundDecal(int handle) => _groundDecals.Remove(handle);

	private int _activeCastTelegraphsCount;
	private const int MaxActiveCastTelegraphs = 16;

	/// <summary>
	///     Draws the area a cast is about to land on. Telegraphs are capped so a map that telegraphs every tick cannot bury
	///     the arena in overlapping bands; the newest ones simply win once the cap is reached.
	/// </summary>
	/// <param name="parent">The node the area is drawn under.</param>
	/// <param name="shape">Zero for a band from the caster, one for a circle on the aim point.</param>
	/// <param name="origin">Where the cast comes from, in world space.</param>
	/// <param name="target">The point aimed at, in world space.</param>
	/// <param name="width">The band's width in metres, or the circle's radius.</param>
	/// <param name="durationSeconds">How long the area is shown, in seconds.</param>
	/// <param name="color">The colour the area is drawn in.</param>
	public void SpawnCastTelegraph(Node3D parent, int shape, Vector3 origin, Vector3 target, float width, float durationSeconds, Color color)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
		if (_activeCastTelegraphsCount >= MaxActiveCastTelegraphs) return;

		_activeCastTelegraphsCount++;
		CastTelegraph3D telegraph = CastTelegraph3D.Create(parent, shape, origin, target, width, durationSeconds, color);
		telegraph.TreeExiting += () => _activeCastTelegraphsCount = Math.Max(0, _activeCastTelegraphsCount - 1);
	}

	public void SpawnPing3DEffect(Node3D parent, Vector3 position)
	{
		var meshInstance = new MeshInstance3D();
		meshInstance.Name = "MeshInstance_MeshInstance3D";
		meshInstance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		meshInstance.GIMode = GeometryInstance3D.GIModeEnum.Disabled;
		var torusMesh = new TorusMesh();
		torusMesh.InnerRadius = 2.0f;
		torusMesh.OuterRadius = 2.4f;
		meshInstance.Mesh = torusMesh;
		meshInstance.Position = position + new Vector3(0, 0.1f, 0);

		var material = new StandardMaterial3D();
		material.AlbedoColor = new Color(1.0f, 0.1f, 0.1f, 0.8f);
		material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
		material.DisableReceiveShadows = true;
		material.EmissionEnabled = true;
		material.Emission = new Color(1.0f, 0.1f, 0.1f);
		material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
		meshInstance.MaterialOverride = material;

		parent.AddChild(meshInstance);

		var tween = parent.CreateTween();
		tween.SetParallel(true);
		tween.TweenProperty(meshInstance, "scale", new Vector3(4f, 0.1f, 4f), 0.8f);
		tween.TweenProperty(material, "albedo_color:a", 0.0f, 0.8f);
		tween.TweenProperty(material, "emission:a", 0.0f, 0.8f);
		tween.Chain().TweenCallback(Callable.From(meshInstance.QueueFree));
	}

	public void SpawnWeaponProjectile(Node3D parent, Vector3 start, Vector3 target, string? weaponId = null, Entity targetEntity = default, int ownerPlayerIndex = 0, bool honourDestination = false, Entity shooterEntity = default, bool isSkillShot = false)
	{
		var projectile = VisualProjectilePool.Rent(parent);

		Vector3 spawnPos = ResolveWeaponSpawnPosition(start, shooterEntity);
		Vector3 targetPos = target + new Vector3(0, 1.2f, 0);

		if (!string.IsNullOrEmpty(weaponId) && GameHost.WeaponRegistry.TryGetValue(weaponId, out var registeredWeapon))
		{
			projectile.Initialize(registeredWeapon, spawnPos, targetPos, isSkillShot ? default : targetEntity, p => VisualProjectilePool.Return(p), ownerPlayerIndex, honourDestination);

			if (!GameContext.SessionState.IsMapEditorMode && !string.IsNullOrEmpty(registeredWeapon.AttackSound))
			{
				GameContext.AudioService?.PlaySound3D(registeredWeapon.AttackSound, spawnPos);
			}
		}
		else if (GameHost.WeaponRegistry.TryGetValue("arrow", out var defaultArrow))
		{
			projectile.Initialize(defaultArrow, spawnPos, targetPos, isSkillShot ? default : targetEntity, p => VisualProjectilePool.Return(p), ownerPlayerIndex, honourDestination);
		}
		else
		{
			projectile.Initialize("arrow", spawnPos, targetPos, isSkillShot ? default : targetEntity, p => VisualProjectilePool.Return(p), ownerPlayerIndex, honourDestination);
		}
	}

	private static Vector3 ResolveWeaponSpawnPosition(Vector3 fallback, Entity shooterEntity)
	{
		Vector3 lifted = fallback + new Vector3(0, 1.2f, 0);
		if (shooterEntity == Entity.Null || !GameHost.TryGetUnit3D(shooterEntity, out var shooter) || shooter == null) return lifted;

		string? socketId = GameContext.RegistryService?.Placeables.Find(shooter.UnitId)?.WeaponSocket;
		return shooter.GetWeaponSocketWorldPosition(socketId);
	}

	public void SpawnArrowProjectile(Node3D parent, Vector3 start, Vector3 target, int ownerPlayerIndex = 0)
	{
		SpawnWeaponProjectile(parent, start, target, "arrow", default, ownerPlayerIndex);
	}





	public void UpdateFloatingLabels(float fDelta) => _floatingText.Update(fDelta);

	public void SpawnDamageNumber(Node3D parent, Vector3 worldPosition, float amount, bool isCritical = false) =>
		_floatingText.SpawnDamage(parent, worldPosition, amount, isCritical);

	public void SpawnHealNumber(Node3D parent, Vector3 worldPosition, float amount) =>
		_floatingText.SpawnHeal(parent, worldPosition, amount);

	public void SpawnTargetIndicator(Node3D parent, Vector3 position, Color color)
	{
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
		if (_activeTargetIndicatorsCount >= MaxActiveTargetIndicators) return;

		_sharedTargetIndicatorMesh ??= new TorusMesh { InnerRadius = 0.8f, OuterRadius = 1.0f };

		MeshInstance3D? meshInstance = null;
		StandardMaterial3D? material = null;
		while (_targetIndicatorPool.Count > 0)
		{
			var cand = _targetIndicatorPool.Pop();
			if (cand.Mesh != null && GodotObject.IsInstanceValid(cand.Mesh) && cand.Material != null && GodotObject.IsInstanceValid(cand.Material))
			{
				meshInstance = cand.Mesh;
				material = cand.Material;
				break;
			}
		}

		if (meshInstance == null || material == null)
		{
			material = new StandardMaterial3D
			{
				EmissionEnabled = true,
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				DisableReceiveShadows = true
			};
			meshInstance = new MeshInstance3D
			{
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				GIMode = GeometryInstance3D.GIModeEnum.Disabled,
				Mesh = _sharedTargetIndicatorMesh,
				MaterialOverride = material
			};
		}

		color = new Color(Mathf.Clamp(color.R, 0f, 1f), Mathf.Clamp(color.G, 0f, 1f), Mathf.Clamp(color.B, 0f, 1f), Mathf.Clamp(color.A, 0f, 1f));

		_activeTargetIndicatorsCount++;
		material.AlbedoColor = color;
		material.Emission = color;
		meshInstance.Scale = Vector3.One;
		meshInstance.Position = position + new Vector3(0, 0.05f, 0);
		meshInstance.Visible = true;

		if (meshInstance.GetParent() != parent)
		{
			if (meshInstance.GetParent() != null) meshInstance.GetParent().RemoveChild(meshInstance);
			parent.AddChild(meshInstance);
		}

		var capturedMesh = meshInstance;
		var capturedMat = material;
		var tween = parent.CreateTween();
		tween.SetParallel(true);
		tween.TweenProperty(capturedMesh, "scale", new Vector3(1.6f, 0.1f, 1.6f), 0.35f);
		tween.TweenProperty(capturedMat, "albedo_color:a", 0.0f, 0.35f);
		tween.TweenProperty(capturedMat, "emission:a", 0.0f, 0.35f);
		tween.Chain().TweenCallback(Callable.From(() =>
		{
			_activeTargetIndicatorsCount = Math.Max(0, _activeTargetIndicatorsCount - 1);
			if (GodotObject.IsInstanceValid(capturedMesh))
			{
				capturedMesh.Visible = false;
				_targetIndicatorPool.Push((capturedMesh, capturedMat));
			}
		}));
	}

	public void AddMinimapPing(Node3D parent, List<MinimapPing> activePings, Vector3 position)
	{
		activePings.Add(new MinimapPing
		{
			WorldPos = position,
			LifeTime = 0f,
			MaxLifeTime = 3.0f
		});

		SpawnPing3DEffect(parent, position);

		if (GameContext.InGameHud != null)
		{
			GameContext.UserInterface?.PlayClickSound();
		}
	}

	private void EnsureBatchedRibbonNodes(Node parent)
	{
		if (_batchedAddMeshInstance == null || !GodotObject.IsInstanceValid(_batchedAddMeshInstance))
		{
			_batchedAddImmediateMesh = new ImmediateMesh();
			_batchedAddMaterial = new StandardMaterial3D
			{
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BlendMode = BaseMaterial3D.BlendModeEnum.Add,
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				CullMode = BaseMaterial3D.CullModeEnum.Disabled,
				TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
				VertexColorUseAsAlbedo = true
			};
			_batchedAddMeshInstance = new MeshInstance3D
			{
				Name = "BatchedAddRibbonMesh",
				Mesh = _batchedAddImmediateMesh,
				MaterialOverride = _batchedAddMaterial,
				TopLevel = true,
				Position = Vector3.Zero,
				Rotation = Vector3.Zero
			};
		}

		if (_batchedAddMeshInstance.GetParent() != parent)
		{
			if (_batchedAddMeshInstance.GetParent() != null) _batchedAddMeshInstance.GetParent().RemoveChild(_batchedAddMeshInstance);
			parent.AddChild(_batchedAddMeshInstance);
		}

		if (_batchedMixMeshInstance == null || !GodotObject.IsInstanceValid(_batchedMixMeshInstance))
		{
			_batchedMixImmediateMesh = new ImmediateMesh();
			_batchedMixMaterial = new StandardMaterial3D
			{
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
				BlendMode = BaseMaterial3D.BlendModeEnum.Mix,
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				CullMode = BaseMaterial3D.CullModeEnum.Disabled,
				TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
				VertexColorUseAsAlbedo = true
			};
			_batchedMixMeshInstance = new MeshInstance3D
			{
				Name = "BatchedMixRibbonMesh",
				Mesh = _batchedMixImmediateMesh,
				MaterialOverride = _batchedMixMaterial,
				TopLevel = true,
				Position = Vector3.Zero,
				Rotation = Vector3.Zero
			};
		}

		if (_batchedMixMeshInstance.GetParent() != parent)
		{
			if (_batchedMixMeshInstance.GetParent() != null) _batchedMixMeshInstance.GetParent().RemoveChild(_batchedMixMeshInstance);
			parent.AddChild(_batchedMixMeshInstance);
		}
	}

	public void ClearProjectileTrails()
	{
		VisualProjectilePool.DeactivateAll();

		if (_batchedAddImmediateMesh != null && GodotObject.IsInstanceValid(_batchedAddImmediateMesh))
		{
			_batchedAddImmediateMesh.ClearSurfaces();
		}

		if (_batchedMixImmediateMesh != null && GodotObject.IsInstanceValid(_batchedMixImmediateMesh))
		{
			_batchedMixImmediateMesh.ClearSurfaces();
		}

		_hasDrawnAddRibbons = false;
		_hasDrawnMixRibbons = false;
	}

	public void RenderBatchedRibbonTrails(Camera3D camera)
	{
		Node? parent = GameContext.Host as Node ?? camera.GetViewport();
		if (parent == null || !GodotObject.IsInstanceValid(parent)) return;

		EnsureBatchedRibbonNodes(parent);

		if (_batchedAddImmediateMesh == null || _batchedMixImmediateMesh == null || _batchedAddMaterial == null || _batchedMixMaterial == null) return;

		var projectiles = VisualProjectilePool.ActiveProjectiles;
		if (projectiles == null || projectiles.Count == 0)
		{
			if (_hasDrawnAddRibbons)
			{
				_batchedAddImmediateMesh.ClearSurfaces();
				_hasDrawnAddRibbons = false;
			}

			if (_hasDrawnMixRibbons)
			{
				_batchedMixImmediateMesh.ClearSurfaces();
				_hasDrawnMixRibbons = false;
			}

			return;
		}

		Vector3 camPos = camera != null && GodotObject.IsInstanceValid(camera)
			? camera.GlobalPosition
			: new Vector3(0, 10, 10);

		bool addSurfaceStarted = false;
		bool mixSurfaceStarted = false;

		for (int pIdx = 0; pIdx < projectiles.Count; pIdx++)
		{
			var proj = projectiles[pIdx];
			if (proj == null || !GodotObject.IsInstanceValid(proj) || !proj.IsActive || !proj.HasRibbonTrail || proj.TrailPointCount < 2)
				continue;

			bool isAdditive = proj.Weapon.RibbonAdditive;
			if (isAdditive)
			{
				if (!addSurfaceStarted)
				{
					_batchedAddImmediateMesh.ClearSurfaces();
					_batchedAddImmediateMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, _batchedAddMaterial);
					addSurfaceStarted = true;
				}
			}
			else
			{
				if (!mixSurfaceStarted)
				{
					_batchedMixImmediateMesh.ClearSurfaces();
					_batchedMixImmediateMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, _batchedMixMaterial);
					mixSurfaceStarted = true;
				}
			}

			var mesh = isAdditive ? _batchedAddImmediateMesh : _batchedMixImmediateMesh;

			var points = proj.TrailPoints;
			int count = proj.TrailPointCount;
			float lifetime = proj.Weapon.RibbonLifetime > 0 ? proj.Weapon.RibbonLifetime : 0.5f;
			float baseWidth = proj.Weapon.RibbonWidth > 0 ? proj.Weapon.RibbonWidth : 0.4f;
			Color baseCol = proj.ParsedRibbonColor;
			if (isAdditive)
			{
				baseCol = new Color(baseCol.R * 2.2f, baseCol.G * 2.2f, baseCol.B * 2.2f, baseCol.A);
			}

			float scrollSpeed = proj.Weapon.RibbonScrollSpeed;
			bool taper = proj.Weapon.RibbonTaper;
			float elapsedTime = proj.ElapsedFlightTime;

			for (int i = 0; i < count - 1; i++)
			{
				Vector3 p0 = points[i].Position;
				Vector3 p1 = points[i + 1].Position;

				float t0 = Mathf.Clamp(points[i].Age / lifetime, 0.0f, 1.0f);
				float t1 = Mathf.Clamp(points[i + 1].Age / lifetime, 0.0f, 1.0f);

				Vector3 fwd0 = proj.CalculateRibbonForwardIndex(i);
				Vector3 fwd1 = proj.CalculateRibbonForwardIndex(i + 1);

				Vector3 side0 = proj.CalculateRibbonSideDirection(fwd0, p0, camPos);
				Vector3 side1 = proj.CalculateRibbonSideDirection(fwd1, p1, camPos);

				float w0 = baseWidth * (taper ? (1.0f - t0) : 1.0f);
				float w1 = baseWidth * (taper ? (1.0f - t1) : 1.0f);

				Vector3 halfSide0 = side0 * (w0 * 0.5f);
				Vector3 halfSide1 = side1 * (w1 * 0.5f);

				float u0 = t0 + (scrollSpeed * elapsedTime);
				float u1 = t1 + (scrollSpeed * elapsedTime);

				Color col0 = new Color(baseCol.R, baseCol.G, baseCol.B, baseCol.A * (1.0f - t0));
				Color col1 = new Color(baseCol.R, baseCol.G, baseCol.B, baseCol.A * (1.0f - t1));

				Vector3 v0_left = p0 - halfSide0;
				Vector3 v0_right = p0 + halfSide0;
				Vector3 v1_left = p1 - halfSide1;
				Vector3 v1_right = p1 + halfSide1;

				mesh.SurfaceSetColor(col0); mesh.SurfaceSetUV(new Vector2(u0, 0f)); mesh.SurfaceAddVertex(v0_left);
				mesh.SurfaceSetColor(col0); mesh.SurfaceSetUV(new Vector2(u0, 1f)); mesh.SurfaceAddVertex(v0_right);
				mesh.SurfaceSetColor(col1); mesh.SurfaceSetUV(new Vector2(u1, 0f)); mesh.SurfaceAddVertex(v1_left);

				mesh.SurfaceSetColor(col0); mesh.SurfaceSetUV(new Vector2(u0, 1f)); mesh.SurfaceAddVertex(v0_right);
				mesh.SurfaceSetColor(col1); mesh.SurfaceSetUV(new Vector2(u1, 1f)); mesh.SurfaceAddVertex(v1_right);
				mesh.SurfaceSetColor(col1); mesh.SurfaceSetUV(new Vector2(u1, 0f)); mesh.SurfaceAddVertex(v1_left);
			}
		}

		if (addSurfaceStarted)
		{
			_batchedAddImmediateMesh.SurfaceEnd();
			_hasDrawnAddRibbons = true;
		}
		else if (_hasDrawnAddRibbons)
		{
			_batchedAddImmediateMesh.ClearSurfaces();
			_hasDrawnAddRibbons = false;
		}

		if (mixSurfaceStarted)
		{
			_batchedMixImmediateMesh.SurfaceEnd();
			_hasDrawnMixRibbons = true;
		}
		else if (_hasDrawnMixRibbons)
		{
			_batchedMixImmediateMesh.ClearSurfaces();
			_hasDrawnMixRibbons = false;
		}
	}
}