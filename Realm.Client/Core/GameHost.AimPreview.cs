using Godot;
using Realm.Client.VFX;
using Realm.Shared.Abilities;

namespace Realm.Client.Core;

public partial class GameHost
{
	private const float AimPreviewRebuildPixels = 8f;

	private AimPreview3D? _aimPreview;
	private string? _aimPreviewSpell;
	private Vector2 _aimPreviewScreenPosition = new(-10000f, -10000f);

	/// <summary>
	///     Keeps the aim preview in step with what the player is aiming. It is redrawn only when the cursor moves to a
	///     different cell or the spell changes, so aiming costs a raycast and a couple of mesh sizes, not a rebuild every
	///     frame. The preview is the real reach of the spell, so it answers the question a new player asks before their
	///     first cast: how far does this go, and how much ground does it cover.
	/// </summary>
	public void AdvanceAimPreview()
	{
		string? spellId = ActiveSpellTargeting;

		if (spellId == null)
		{
			if (_aimPreview != null && GodotObject.IsInstanceValid(_aimPreview)) _aimPreview.HidePreview();
			_aimPreviewSpell = null;
			return;
		}

		Vector2 mouse = GetViewport().GetMousePosition();
		if (string.Equals(_aimPreviewSpell, spellId) && mouse.DistanceSquaredTo(_aimPreviewScreenPosition) < AimPreviewRebuildPixels * AimPreviewRebuildPixels) return;
		if (!TryRaycastTerrainFromMousePosition(mouse, out Vector3 aimPoint)) return;

		if (_aimPreview == null || !GodotObject.IsInstanceValid(_aimPreview)) _aimPreview = AimPreview3D.Create(this);

		AbilityDefinition? definition = GetAbilityDefinition(spellId);
		float range = definition?.TargetRange ?? 0f;
		float areaRadius = definition?.AreaOfEffectRadius ?? 0f;

		Unit3D? caster = GetFocusedSelectedUnit();
		Vector3 casterPosition = caster != null && GodotObject.IsInstanceValid(caster) ? caster.GlobalPosition : aimPoint;

		_aimPreviewSpell = spellId;
		_aimPreviewScreenPosition = mouse;
		_aimPreview.Show(casterPosition, range, aimPoint, areaRadius);
	}
}
