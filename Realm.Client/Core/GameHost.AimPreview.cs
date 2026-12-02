using Godot;
using Realm.Client.VFX;
using Realm.Shared.Abilities;

namespace Realm.Client.Core;

public partial class GameHost
{
	private const float AimPreviewRebuildPixels = 8f;
	private const float AimPreviewCasterMoveMetres = 0.25f;

	private AimPreview3D? _aimPreview;
	private string? _aimPreviewSpell;
	private Vector2 _aimPreviewScreenPosition = new(-10000f, -10000f);
	private Vector3 _aimPreviewAimPoint;
	private Vector3 _aimPreviewCasterPosition;
	private bool _aimPreviewHasAimPoint;

	/// <summary>
	///     Keeps the aim preview in step with what the player is aiming. The cursor is raycast again only when it moved
	///     to a different cell, so aiming costs a raycast and a couple of mesh sizes rather than a rebuild every frame.
	///     The caster is part of what the preview states and not only the cursor: a spell that puts its footprint down
	///     along the aim direction is drawn from where the caster stands, so a hero walking with the cursor held still
	///     has to carry the preview with him, or the ground it shows is the ground he already left. The preview is the
	///     reach and footprint the map states for the spell, which answers the question a new player asks before their
	///     first cast: how far does this go, and what ground does it cover. That reach is a statement for the player's
	///     eyes alone; the range the authority refuses a cast beyond is its own field.
	/// </summary>
	public void AdvanceAimPreview()
	{
		string? spellId = ActiveSpellTargeting;

		if (spellId == null)
		{
			if (_aimPreview != null && GodotObject.IsInstanceValid(_aimPreview)) _aimPreview.HidePreview();
			_aimPreviewSpell = null;
			_aimPreviewHasAimPoint = false;
			return;
		}

		Vector2 mouse = GetViewport().GetMousePosition();
		bool spellChanged = !string.Equals(_aimPreviewSpell, spellId);
		bool cursorMoved = mouse.DistanceSquaredTo(_aimPreviewScreenPosition) >= AimPreviewRebuildPixels * AimPreviewRebuildPixels;

		Unit3D? caster = GetFocusedSelectedUnit();
		bool hasCaster = caster != null && GodotObject.IsInstanceValid(caster);
		Vector3 casterPosition = Vector3.Zero;
		if (hasCaster) casterPosition = caster!.GlobalPosition;
		bool casterMoved = hasCaster
			&& casterPosition.DistanceSquaredTo(_aimPreviewCasterPosition) >= AimPreviewCasterMoveMetres * AimPreviewCasterMoveMetres;

		if (!spellChanged && !cursorMoved && !casterMoved) return;

		// A cursor over ground the raycast cannot meet keeps the last point it did name, so a hero walking under it
		// still moves the preview instead of freezing both of them.
		if (cursorMoved || spellChanged || !_aimPreviewHasAimPoint)
		{
			if (!TryRaycastTerrainFromMousePosition(mouse, out Vector3 raycastAimPoint)) return;

			_aimPreviewAimPoint = raycastAimPoint;
			_aimPreviewScreenPosition = mouse;
			_aimPreviewHasAimPoint = true;
		}

		if (_aimPreview == null || !GodotObject.IsInstanceValid(_aimPreview)) _aimPreview = AimPreview3D.Create(this);

		AbilityDefinition? definition = GetAbilityDefinition(spellId);

		_aimPreviewSpell = spellId;
		_aimPreviewCasterPosition = hasCaster ? casterPosition : _aimPreviewAimPoint;
		_aimPreview.Show(hasCaster ? casterPosition : _aimPreviewAimPoint, _aimPreviewAimPoint, definition);
	}
}
