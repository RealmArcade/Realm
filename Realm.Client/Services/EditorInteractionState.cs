using System;
using Godot;

namespace Realm.Client.Services;

public sealed class EditorInteractionState
{
	private Vector2I? _selectionStart;
	private Vector2I? _selectionEnd;
	private bool _isSelectingArea;

	private Vector2I? _objectMarqueeStart;
	private Vector2I? _objectMarqueeEnd;
	private bool _isObjectMarqueeSelecting;

	private float _cachedRandomRotation;
	private float _cachedRandomScale = 1.0f;
	private bool _hasCachedRandom;
	private bool _isPastingObject;
	private ulong _placementRandomState = (ulong)Random.Shared.NextInt64();

	public bool IsPastingObject => _isPastingObject;
	public bool HasCachedRandom => _hasCachedRandom;
	public float CachedRandomRotation => _cachedRandomRotation;
	public float CachedRandomScale => _cachedRandomScale;
	public ulong PlacementRandomState => _placementRandomState;

	public void RestorePlacementRandomState(ulong placementRandomState, float cachedRandomRotation, float cachedRandomScale, bool hasCachedRandom)
	{
		_placementRandomState = placementRandomState;
		_cachedRandomRotation = cachedRandomRotation;
		_cachedRandomScale = cachedRandomScale;
		_hasCachedRandom = hasCachedRandom;
	}

	public float NextPlacementRandomFloat()
	{
		_placementRandomState += 0x9E3779B97F4A7C15UL;
		ulong value = _placementRandomState;
		value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
		value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
		value ^= value >> 31;
		return (value >> 40) / 16777216.0f;
	}
	public Vector2I? SelectionStart => _selectionStart;
	public Vector2I? SelectionEnd => _selectionEnd;
	public bool IsSelectingArea => _isSelectingArea;

	public Vector2I? ObjectMarqueeStart => _objectMarqueeStart;
	public Vector2I? ObjectMarqueeEnd => _objectMarqueeEnd;
	public bool IsObjectMarqueeSelecting => _isObjectMarqueeSelecting;

	public void ClearSelection()
	{
		_selectionStart = null;
		_selectionEnd = null;
	}

	public void SetIsPastingObject(bool value)
	{
		_isPastingObject = value;
	}

	public void SetSelectionStart(Vector2I? value)
	{
		_selectionStart = value;
	}

	public void SetSelectionEnd(Vector2I? value)
	{
		_selectionEnd = value;
	}

	public void SetIsSelectingArea(bool value)
	{
		_isSelectingArea = value;
	}

	public void SetObjectMarquee(Vector2I? start, Vector2I? end, bool selecting)
	{
		_objectMarqueeStart = start;
		_objectMarqueeEnd = end;
		_isObjectMarqueeSelecting = selecting;
	}

	public void ClearObjectMarquee()
	{
		_objectMarqueeStart = null;
		_objectMarqueeEnd = null;
		_isObjectMarqueeSelecting = false;
	}

	public void GenerateNewRandomPlacementRotationAndScale()
	{
		_cachedRandomRotation = NextPlacementRandomFloat() * 360.0f;
		_cachedRandomScale = 0.2f + NextPlacementRandomFloat() * 2.8f;
		_hasCachedRandom = true;
	}

	public void InvalidateCachedRandom()
	{
		_hasCachedRandom = false;
	}

	public (int minX, int minZ, int maxX, int maxZ) GetSelectionBounds()
	{
		if (SelectionStart == null || SelectionEnd == null) return (0, 0, 0, 0);
		int minX = Mathf.Min(SelectionStart.Value.X, SelectionEnd.Value.X);
		int minZ = Mathf.Min(SelectionStart.Value.Y, SelectionEnd.Value.Y);
		int maxX = Mathf.Max(SelectionStart.Value.X, SelectionEnd.Value.X);
		int maxZ = Mathf.Max(SelectionStart.Value.Y, SelectionEnd.Value.Y);
		return (minX, minZ, maxX, maxZ);
	}
}
