using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Godot;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.VFX;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Replication;
using Realm.Ecs.Services;
using Realm.Shared.Metadata;
using Realm.Shared.Network;

namespace Realm.Client.Core;


public partial class GameHost
{
	private readonly Dictionary<(System.Numerics.Vector2 Min, System.Numerics.Vector2 Max), GroundArea3D> _groundAreas = new();

	private bool TryPresentUnit(int serverUnitId, [NotNullWhen(true)] out Unit3D? unit3D)
	{
		unit3D = null;
		if (serverUnitId <= 0) return false;
		if (!TryGetLocalEntity(serverUnitId, out Entity entity)) return false;
		if (GameContext.World == null || !GameContext.World.IsAlive(entity)) return false;
		if (!TryGetUnit3D(entity, out Unit3D? found) || !GodotObject.IsInstanceValid(found)) return false;

		unit3D = found;
		return true;
	}

	private void PresentFloatingText(PresentationMessage message, System.Numerics.Vector3 position, System.Numerics.Vector3 color)
	{
		if (string.IsNullOrEmpty(message.Text)) return;

		CreateFloatingTextInternal(
			message.Text,
			new Vector3(position.X, position.Y, position.Z),
			new Color(color.X, color.Y, color.Z),
			message.Duration > 0f ? message.Duration : 1.5f);
	}

	/// <summary>
	///     Draws a hit on the unit that took it. Everything is taken from the node this screen is drawing rather than from
	///     the point in the message, because the message describes the authority's moment and the node is where the unit is
	///     actually seen; a unit this screen is not drawing yet is simply not drawn, never drawn at a wrong place.
	/// </summary>
	/// <param name="message">The authority's statement of the hit.</param>
	private void PresentCombatHit(PresentationMessage message)
	{
		if (!TryPresentUnit(message.Handle, out Unit3D? unit3D)) return;
		if (!GodotObject.IsInstanceValid(unit3D)) return;

		int tier = Math.Clamp((int)message.Radius, 0, 2);
		float damage = message.Value;

		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(unit3D)) return;

			unit3D.PlayHitFlash();
			GameContext.FXService.SpawnImpactSpark(this, unit3D.GlobalPosition + new Vector3(0f, 1.1f, 0f), tier);

			if (damage >= 1f) GameContext.FXService.SpawnDamageNumber(this, unit3D.GlobalPosition, damage, tier == 2);
		}).CallDeferred();
	}

	/// <summary>
	///     Draws an effect the authority says is standing in the world. It is drawn where the authority says it is, not
	///     under any unit, because the point of it is that it is a thing in the arena rather than a moment on a body.
	/// </summary>
	/// <param name="message">The authority's statement of the effect.</param>
	private void PresentWorldVfxSpawned(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;

		int handle = message.Handle;
		var position = new Vector3(message.Position.X, message.Position.Y, message.Position.Z);
		var size = new Vector3(message.Secondary.X, message.Secondary.Y, message.Secondary.Z);
		float rotation = message.Value;
		float duration = message.Duration;

		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(this)) return;
			GameContext.FXService.SpawnWorldVfx3D(this, handle, message.Key, position, size, rotation, duration);
		}).CallDeferred();
	}

	/// <summary>
	///     Draws a short-lived mark the map placed on the ground. It is drawn from this screen's own copy of the effect, so
	///     it never uses one of the world effects the authority keeps for things that block movement.
	/// </summary>
	/// <param name="message">The authority's statement.</param>
	private void PresentGroundDecal(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;

		var position = new Vector3(message.Position.X, message.Position.Y, message.Position.Z);
		var size = new Vector3(message.Secondary.X, message.Secondary.Y, message.Secondary.Z);
		float rotation = message.Value;
		float duration = message.Duration;

		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(this)) return;
			GameContext.FXService.SpawnGroundDecal(this, message.Key, position, size, rotation, duration);
		}).CallDeferred();
	}

	/// <summary>Takes down an effect the authority says has ended.</summary>
	/// <param name="message">The authority's statement.</param>
	private void PresentWorldVfxDestroyed(PresentationMessage message)
	{
		int handle = message.Handle;

		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(this)) return;
			GameContext.FXService.DestroyWorldVfx3D(handle);
		}).CallDeferred();
	}

	/// <summary>
	///     Draws the area a cast is about to land on, so the player can see it before it lands rather than only once it
	///     has. The area is drawn where the authority says the cast is aimed, not under the cursor.
	/// </summary>
	/// <param name="message">The authority's statement of the cast.</param>
	private void PresentCastTelegraph(PresentationMessage message)
	{
		int shape = message.Count;
		var origin = new Vector3(message.Position.X, message.Position.Y, message.Position.Z);
		var target = new Vector3(message.Secondary.X, message.Secondary.Y, message.Secondary.Z);
		float width = message.Value > 0f ? message.Value : 1f;
		float duration = message.Duration > 0f ? message.Duration : 0.6f;
		var color = new Color(message.Color.X, message.Color.Y, message.Color.Z);
		if (color.R + color.G + color.B <= 0.01f) color = new Color(1f, 0.35f, 0.2f);

		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(this)) return;
			GameContext.FXService.SpawnCastTelegraph(this, shape, origin, target, width, duration, color);
		}).CallDeferred();
	}

	private void PresentTargetIndicator(System.Numerics.Vector3 position, System.Numerics.Vector3 color)
	{
		SpawnTargetIndicator(new Vector3(position.X, position.Y, position.Z), new Color(color.X, color.Y, color.Z));
	}

	private void PresentBarrageVolley(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;

		string effectTypeId = message.Key;
		var center = new Vector3(message.Position.X, message.Position.Y, message.Position.Z);
		int impacts = Math.Clamp(message.Count, 1, 64);
		float spacing = MathF.Max(0.01f, message.Duration);
		float spread = MathF.Max(0f, message.Radius);

		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(this)) return;

			for (int index = 0; index < impacts; index++)
			{
				SceneTreeTimer timer = GetTree().CreateTimer(index * spacing);
				timer.Timeout += () =>
				{
					if (!GodotObject.IsInstanceValid(this)) return;

					float angle = GD.Randf() * MathF.Tau;
					float distance = GD.Randf() * spread;
					var impact = center + new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
					SpawnVisualEffectViewLogic(effectTypeId, new System.Numerics.Vector3(impact.X, impact.Y, impact.Z), 1f);
				};
			}
		}).CallDeferred();
	}

	private void PresentShockwave(PresentationMessage message, System.Numerics.Vector3 position, ShockwaveType type)
	{
		var center = new Vector3(position.X, position.Y, position.Z);
		float maxRadius = message.Radius > 0f ? message.Radius : 8f;
		float speed = message.Value > 0f ? message.Value : 12f;
		float duration = message.Duration > 0f ? message.Duration : 1f;
		var waveColor = new Color(message.Color.X, message.Color.Y, message.Color.Z);

		// A wave that carries a direction travels forwards along it instead of spreading from a point, which is what tells
		// a player where a slam is going and lets them step out of it.
		var direction = new Vector3(message.Secondary.X, message.Secondary.Y, message.Secondary.Z);
		bool hasDirection = direction.LengthSquared() > 0.0001f;
		if (hasDirection && type == ShockwaveType.ExpandingGroundRing) type = ShockwaveType.PlanarWave;

		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(this)) return;

			GroundShockwave3D wave = GroundShockwave3D.Create(this, center, type, maxRadius, speed, duration, waveColor);
			if (hasDirection) wave.Direction = direction.Normalized();
		}).CallDeferred();
	}

	private void PresentTerrainLine(PresentationMessage message)
	{
		var start = new System.Numerics.Vector2(message.Position.X, message.Position.Z);
		var end = new System.Numerics.Vector2(message.Secondary.X, message.Secondary.Z);
		var lineColor = new Color(message.Color.X, message.Color.Y, message.Color.Z);
		float duration = message.Duration > 0f ? message.Duration : 1f;
		float width = message.Value > 0f ? message.Value : 0.2f;

		Callable.From(() => TerrainLine3D.Create(this, start, end, lineColor, duration, width)).CallDeferred();
	}

	private void PresentGroundArea(PresentationMessage message)
	{
		var boundsMin = new System.Numerics.Vector2(message.Position.X, message.Position.Z);
		var boundsMax = new System.Numerics.Vector2(message.Secondary.X, message.Secondary.Z);
		float innerRadius = message.Value;
		float outerRadius = message.Radius;
		var fillColor = new Color(message.Color.X, message.Color.Y, message.Color.Z);
		float duration = message.Duration > 0f ? message.Duration : 1f;

		Callable.From(() => ApplyGroundArea(boundsMin, boundsMax, innerRadius, outerRadius, fillColor, duration)).CallDeferred();
	}

	/// <summary>
	///     Draws the fill for a rectangle, taking the place of the one already drawn for the same rectangle. A map that
	///     keeps a closing area current redraws it as it changes; replacing it keeps the two fills from stacking their
	///     transparency on the same ground, which is what made the area pulse.
	/// </summary>
	private void ApplyGroundArea(
		System.Numerics.Vector2 boundsMin,
		System.Numerics.Vector2 boundsMax,
		float innerRadius,
		float outerRadius,
		Color fillColor,
		float duration)
	{
		if (!GodotObject.IsInstanceValid(this)) return;

		foreach ((System.Numerics.Vector2 Min, System.Numerics.Vector2 Max) key in _groundAreas.Keys.ToArray())
		{
			if (GodotObject.IsInstanceValid(_groundAreas[key])) continue;
			_groundAreas.Remove(key);
		}

		var bounds = (Min: boundsMin, Max: boundsMax);
		if (_groundAreas.TryGetValue(bounds, out GroundArea3D? previous))
		{
			if (GodotObject.IsInstanceValid(previous)) previous.Dismiss();
			_groundAreas.Remove(bounds);
		}

		_groundAreas[bounds] = GroundArea3D.Create(this, boundsMin, boundsMax, innerRadius, outerRadius, fillColor, duration);
	}

	private void PresentPersistentAura(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;
		if (!TryPresentUnit(message.Handle, out Unit3D? unit3D)) return;

		string auraVfxId = message.Key;
		float scale = message.Value > 0f ? message.Value : 1f;

		Callable.From(() => unit3D.ApplyAuraStatement(auraVfxId, scale)).CallDeferred();
	}

	private void PresentProjectile(PresentationMessage message)
	{
		var start = new Vector3(message.Position.X, message.Position.Y, message.Position.Z);
		var target = new Vector3(message.Secondary.X, message.Secondary.Y, message.Secondary.Z);
		Entity shooter = TryPresentUnit(message.Handle, out Unit3D? shooterUnit) ? shooterUnit.Entity : Entity.Null;
		Entity targetEntity = TryPresentUnit(message.Count, out Unit3D? targetUnit) ? targetUnit.Entity : Entity.Null;

		bool honourDestination = !message.Flag;
		Callable.From(() => GameContext.FXService.SpawnWeaponProjectile(this, start, target, message.Key, targetEntity, message.PlayerIndex, honourDestination, shooter)).CallDeferred();
	}

	private void PresentStaticText(PresentationMessage message)
	{
		bool destroyed = (PresentationKind)message.Kind == PresentationKind.StaticTextDestroyed;

		ApplyStaticTextDelta(new StaticTextDelta
		{
			Handle = message.Handle,
			Text = message.Text,
			PositionX = message.Position.X,
			PositionY = message.Position.Y,
			PositionZ = message.Position.Z,
			ColorX = message.Color.X,
			ColorY = message.Color.Y,
			ColorZ = message.Color.Z,
			FontSize = message.Count > 0 ? message.Count : 48,
			Visible = message.Flag ? (byte)1 : (byte)0,
			Destroyed = destroyed ? (byte)1 : (byte)0
		});
	}

	private void PresentUnitColor(PresentationMessage message)
	{
		if (!TryPresentUnit(message.Handle, out Unit3D? unit3D)) return;

		var tint = new Color(message.Color.X, message.Color.Y, message.Color.Z);
		Callable.From(() => unit3D.ApplyModelTint(tint)).CallDeferred();
	}

	private void PresentUnitAnimation(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;
		if (!TryPresentUnit(message.Handle, out Unit3D? unit3D)) return;

		string animationName = message.Key;
		float holdSeconds = message.Duration;
		Callable.From(() => unit3D.PlayScriptAnimation(animationName, holdSeconds)).CallDeferred();
	}

	private void PresentUnitHandAttachment(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;
		if (!TryPresentUnit(message.Handle, out Unit3D? unit3D)) return;

		HumanoidBone hand = ResolveHandBone(message.Key);
		string? attachmentId = string.IsNullOrWhiteSpace(message.Text) ? null : message.Text;
		Callable.From(() => unit3D.SetHandAttachment(hand, attachmentId)).CallDeferred();
	}

	private static HumanoidBone ResolveHandBone(string hand)
	{
		if (hand.Equals("LeftHand", StringComparison.OrdinalIgnoreCase)
		    || hand.Equals("left", StringComparison.OrdinalIgnoreCase)
		    || hand.Equals("hand_l", StringComparison.OrdinalIgnoreCase))
		{
			return HumanoidBone.LeftHand;
		}

		return HumanoidBone.RightHand;
	}

	private void PresentUnitImpulse(PresentationMessage message)
	{
		if (!TryPresentUnit(message.Handle, out Unit3D? unit3D)) return;

		float strength = message.Value > 0f ? message.Value : 1f;
		float duration = message.Duration > 0f ? message.Duration : 0.5f;
		float frequency = message.SecondCount > 0 ? message.SecondCount : 12f;

		Callable.From(() => unit3D.TriggerImpulse(strength, duration, frequency)).CallDeferred();
	}

	private void PresentResourceNodeDepleted(PresentationMessage message)
	{
		if (!TryFindResourceNodeNear(message.Position.ToNumerics(), out Entity node)) return;
		if (!World.TryGet(node, out PropIdentity identity)) return;

		RemoveResourceNodeFromBoard(node, identity.PropId);
	}

	private void PresentResourceNodeAmount(PresentationMessage message)
	{
		if (!TryFindResourceNodeNear(message.Position.ToNumerics(), out Entity node)) return;

		float amount = MathF.Max(0f, message.Value);

		if (World.TryGet(node, out Health health))
		{
			health.Current = MathF.Min(amount, health.Max);
			World.Set(node, health);
		}

		if (World.TryGet(node, out ResourceNode resourceNode))
		{
			resourceNode.Amount = amount;
			World.Set(node, resourceNode);
		}

		if (SelectedResourceNodeEntity == node) GameContext.InGameHud?.RefreshUI(SelectedUnits);
	}

	private bool TryFindResourceNodeNear(System.Numerics.Vector3 point, out Entity node)
	{
		Entity found = Entity.Null;
		float closestDistance = 2.5f;

		var query = QueryCache.AllPositionAndResourceNodeAndPropIdentityQuery;
		World.Query(in query, (Entity entity, ref Realm.Ecs.Components.Core.Position position, ref PropIdentity identity) =>
		{
			float distance = System.Numerics.Vector3.Distance(position.Value, point);
			if (distance >= closestDistance) return;

			closestDistance = distance;
			found = entity;
		});

		node = found;
		return node != Entity.Null;
	}

	private void RemoveResourceNodeFromBoard(Entity node, string propId)
	{
		if (GameContext.World == null || !World.IsAlive(node)) return;

		World.SetOrAdd(node, new Dead());

		if (SelectedResourceNodeEntity == node)
		{
			ClearSelection();
		}

		if (EntityToProp3D.TryGetValue(node, out Prop3D? prop) && prop != null)
		{
			EntityToProp3D.Remove(node);
			AllProps.Remove(prop);
			if (SelectedProp == prop) SelectedProp = null;
			prop.QueueFree();
		}

		GameContext.PropMultiMesh?.MarkDirty(propId);
		GameContext.InGameHud?.RefreshUI(SelectedUnits);
	}

	private void PresentResourceImpulse(PresentationMessage message)
	{
		if (message.Handle <= 0) return;
		if (!TryGetResourceProp((ResourceNodeId)message.Handle, out Prop3D? prop) || prop == null) return;

		float strength = message.Value > 0f ? message.Value : 1f;
		float duration = message.Duration > 0f ? message.Duration : 0.5f;
		float frequency = message.SecondCount > 0 ? message.SecondCount : 12f;

		Callable.From(() => prop.TriggerImpulse(strength, duration, frequency)).CallDeferred();
	}

	private void PresentAbilityDetail(PresentationMessage message, Action apply)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;

		apply();
		GameContext.InGameHud?.RefreshUI(SelectedUnits);
	}

	private static void PresentItemTooltip(PresentationMessage message)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;

		var registry = GameContext.RegistryService;
		if (registry == null) return;

		var itemId = new StringName(message.Key);
		if (registry.ItemRegistry.TryGetValue(itemId, out ItemMetadata? item)) item.Description = message.Text;
	}

	private void PresentCastSound(PresentationMessage message, System.Numerics.Vector3 position)
	{
		if (string.IsNullOrWhiteSpace(message.Key)) return;

		var place = new Vector3(position.X, position.Y, position.Z);
		string soundPath = message.Key;
		GameContext.AudioService?.PlaySound3D(soundPath, place);
	}

}
