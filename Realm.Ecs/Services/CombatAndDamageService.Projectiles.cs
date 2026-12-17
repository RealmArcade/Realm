using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;

namespace Realm.Ecs.Services
{
	/// <summary>weapon projectiles that fly to their target and land their hit on collision.</summary>
	public partial class CombatAndDamageService
	{
		private const float DefaultWeaponProjectileSpeed = 25f;

		private struct PendingWeaponProjectile
		{
			public Entity Attacker;
			public Entity Target;
			public string? WeaponId;
			public ProjectileTargetMode TargetMode;
			public Vector3 Position;
			public Vector3 StartPosition;
			public Vector3 Destination;
			public float Speed;
			public float MaxLifetime;
			public float FailsafeRange;
			public float Elapsed;
			public float BaseDamage;
			public float FinalDamage;
			public Attack Attack;
			public Owner AttackerOwner;
		}

		private readonly List<PendingWeaponProjectile> _pendingWeaponProjectiles = new();

		private bool TryLaunchWeaponProjectile(Entity entity, Entity target, ref Attack atk, float baseDamage, float finalDamage, Vector3 currentPos, Vector3 targetPos, Owner owner)
		{
			if (atk.Range <= MeleeRangeThreshold) return false;

			string? weaponId = ResolveAttackWeaponId(entity);
			ProjectileTargetMode targetMode = weaponId != null
				? WeaponTargetModeProvider?.Invoke(weaponId) ?? ProjectileTargetMode.Homing
				: ProjectileTargetMode.Homing;
			if (targetMode == ProjectileTargetMode.Instant) return false;

			bool isSkillShot = targetMode == ProjectileTargetMode.SkillShot;
			OnWeaponProjectileRequested?.Invoke(currentPos, targetPos, weaponId, target, GetPlayerIndexForEntity(entity), entity, isSkillShot);

			float speed = weaponId != null ? WeaponProjectileSpeedProvider?.Invoke(weaponId) ?? 0f : 0f;
			if (speed <= 0f) speed = DefaultWeaponProjectileSpeed;

			Vector3 delta = targetPos - currentPos;
			if (delta.LengthSquared() <= 0.0001f) return false;

			_pendingWeaponProjectiles.Add(new PendingWeaponProjectile
			{
				Attacker = entity,
				Target = target,
				WeaponId = weaponId,
				TargetMode = targetMode,
				Position = currentPos,
				StartPosition = currentPos,
				Destination = targetPos,
				Speed = speed,
				MaxLifetime = weaponId != null ? WeaponProjectileMaxLifetimeProvider?.Invoke(weaponId) ?? 0f : 0f,
				FailsafeRange = weaponId != null ? WeaponProjectileFailsafeRangeProvider?.Invoke(weaponId) ?? 0f : 0f,
				BaseDamage = baseDamage,
				FinalDamage = finalDamage,
				Attack = atk,
				AttackerOwner = owner
			});
			return true;
		}

		private string? ResolveAttackWeaponId(Entity entity)
		{
			string? weaponId = null;
			if (_context.World.Has<Inventory>(entity))
			{
				var inv = _context.World.Get<Inventory>(entity);
				for (int itemIndex = 0; itemIndex < inv.Count; itemIndex++)
				{
					string? item = inv.GetItemId(itemIndex);
					if (item == null) continue;
					string[]? grantedWeapons = ItemGrantedWeaponsProvider?.Invoke(item);
					if (grantedWeapons != null && grantedWeapons.Length > 0)
					{
						weaponId = grantedWeapons[0];
						break;
					}
				}
			}

			if (weaponId == null && _context.World.Has<DefinitionId>(entity))
			{
				var defId = _context.World.Get<DefinitionId>(entity).Value;
				var weapons = UnitWeaponsProvider?.Invoke(defId);
				weaponId = (weapons != null && weapons.Length > 0) ? weapons[0] : defId;
			}

			return weaponId;
		}

		private void ProcessWeaponProjectiles(float delta)
		{
			if (_pendingWeaponProjectiles.Count == 0) return;

			for (int index = _pendingWeaponProjectiles.Count - 1; index >= 0; index--)
			{
				PendingWeaponProjectile projectile = _pendingWeaponProjectiles[index];

				if (projectile.TargetMode == ProjectileTargetMode.Homing && IsTargetDeadOrGone(projectile.Target))
				{
					_pendingWeaponProjectiles.RemoveAt(index);
					continue;
				}

				if (projectile.MaxLifetime > 0f && projectile.Elapsed >= projectile.MaxLifetime)
				{
					_pendingWeaponProjectiles.RemoveAt(index);
					continue;
				}

				if (projectile.FailsafeRange > 0f && Vector3.Distance(projectile.Position, projectile.StartPosition) >= projectile.FailsafeRange)
				{
					_pendingWeaponProjectiles.RemoveAt(index);
					continue;
				}

				float step = projectile.Speed * delta;
				if (projectile.TargetMode == ProjectileTargetMode.SkillShot)
				{
					Vector3 toDestination = projectile.Destination - projectile.Position;
					float distance = toDestination.Length();
					float impactDistance = MathF.Max(0.05f, step);
					if (distance <= impactDistance)
					{
						_pendingWeaponProjectiles.RemoveAt(index);
						if (IsSkillShotTargetStillThere(projectile)) ApplyProjectileImpact(projectile);
						continue;
					}

					projectile.Position += toDestination / distance * MathF.Min(step, distance);
				}
				else
				{
					if (!_context.World.IsAlive(projectile.Target) || !_context.World.Has<Position>(projectile.Target))
					{
						_pendingWeaponProjectiles.RemoveAt(index);
						continue;
					}

					Vector3 targetPos = _context.World.Get<Position>(projectile.Target).Value;
					Vector3 toTarget = targetPos - projectile.Position;
					float distance = toTarget.Length();
					float impactDistance = MathF.Max(0.5f, step * 1.5f);
					if (distance <= impactDistance)
					{
						_pendingWeaponProjectiles.RemoveAt(index);
						ApplyProjectileImpact(projectile);
						continue;
					}

					projectile.Position += toTarget / distance * step;
				}

				projectile.Elapsed += delta;
				_pendingWeaponProjectiles[index] = projectile;
			}
		}

		private bool IsSkillShotTargetStillThere(in PendingWeaponProjectile projectile)
		{
			if (IsTargetDeadOrGone(projectile.Target)) return false;
			if (!_context.World.Has<Position>(projectile.Target)) return false;

			Vector3 targetPos = _context.World.Get<Position>(projectile.Target).Value;
			float hitRadius = MathF.Max(0.25f, GetTargetCollisionRadius(projectile.Target));
			return Vector3.Distance(targetPos, projectile.Destination) <= hitRadius;
		}

		private bool IsTargetDeadOrGone(Entity target)
		{
			if (!_context.World.IsAlive(target) || _context.World.Has<Dead>(target)) return true;
			if (_context.World.Has<Health>(target) && _context.World.Get<Health>(target).Current <= 0f) return true;
			return false;
		}

		private void ApplyProjectileImpact(in PendingWeaponProjectile projectile)
		{
			if (IsTargetDeadOrGone(projectile.Target)) return;
			if (_context.World.Has<Dormant>(projectile.Target)) return;
			if (!_context.World.Has<Health>(projectile.Target)) return;

			Vector3 targetPos = _context.World.Has<Position>(projectile.Target)
				? _context.World.Get<Position>(projectile.Target).Value
				: projectile.Destination;
			Attack attack = projectile.Attack;
			ApplyDamageAndEffects(projectile.Attacker, projectile.Target, projectile.FinalDamage, projectile.BaseDamage, ref attack, targetPos, projectile.AttackerOwner);
		}
	}
}
