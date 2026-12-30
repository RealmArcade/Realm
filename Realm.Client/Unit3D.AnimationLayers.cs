using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Animation;
using Realm.Client.Core;
using Realm.Client.Services;

namespace Realm.Client;

public partial class Unit3D
{
	private class AnimationLayerEntry
	{
		public string LayerName = string.Empty;
		public string AnimationName = string.Empty;
		public float Weight;
		public string BlendNodeName = string.Empty;
	}

	private AnimationTree? _animationLayerTree;
	private readonly Dictionary<string, AnimationLayerEntry> _animationLayers = new(StringComparer.OrdinalIgnoreCase);

	public void SetScriptAnimationLayer(string layerName, string animationName, float weight)
	{
		if (string.IsNullOrWhiteSpace(layerName)) return;

		string cleanLayer = layerName.Trim();
		if (string.IsNullOrWhiteSpace(animationName))
		{
			ClearScriptAnimationLayer(cleanLayer);
			return;
		}

		string cleanAnimation = animationName.Trim();
		if (!EnsureAnimationLayerAvailable(cleanAnimation))
		{
			GameLog.LogToConsole($"[Unit3D] Animation layer '{cleanLayer}' skipped, animation '{cleanAnimation}' is not available for unit '{UnitId}'.");
			return;
		}

		if (!_animationLayers.TryGetValue(cleanLayer, out var entry))
		{
			entry = new AnimationLayerEntry { LayerName = cleanLayer };
			_animationLayers[cleanLayer] = entry;
		}

		entry.AnimationName = cleanAnimation;
		entry.Weight = Mathf.Clamp(weight, 0f, 1f);
		RebuildAnimationLayerTree();
	}

	public void ClearScriptAnimationLayer(string layerName)
	{
		if (string.IsNullOrWhiteSpace(layerName)) return;
		if (!_animationLayers.Remove(layerName.Trim())) return;

		if (_animationLayers.Count == 0)
		{
			TeardownAnimationLayerTree();
			return;
		}

		RebuildAnimationLayerTree();
	}

	public void ClearScriptAnimationLayers()
	{
		if (_animationLayers.Count == 0 && _animationLayerTree == null) return;
		_animationLayers.Clear();
		TeardownAnimationLayerTree();
	}

	private bool EnsureAnimationLayerAvailable(string animationName)
	{
		if (_animationPlayer == null || !GodotObject.IsInstanceValid(_animationPlayer))
		{
			var modelNode = (_modelNode != null && GodotObject.IsInstanceValid(_modelNode)) ? _modelNode : (Node3D)this;
			_animationPlayer = AnimationRetargetingService.FindOrCreateAnimationPlayer(modelNode);
		}

		if (_animationPlayer == null) return false;
		var animId = new StringName(animationName);
		if (_animationPlayer.HasAnimation(animId)) return true;

		string? filePath = AnimationRetargetingService.ResolveAnimationFilePath(animationName, UnitId);
		if (string.IsNullOrEmpty(filePath)) return false;

		var animData = AnimationRetargetingService.GetOrLoadRanimData(filePath);
		if (animData == null) return false;

		Node targetRoot = (_modelNode != null && GodotObject.IsInstanceValid(_modelNode)) ? _modelNode : (Node)this;
		return AnimationRetargetingService.RetargetAndBind(animData, targetRoot, animationName, out _);
	}

	private void SyncAnimationLayerBase(string animationName)
	{
		if (_animationLayerTree == null || !GodotObject.IsInstanceValid(_animationLayerTree)) return;
		if (_animationLayers.Count == 0) return;
		_animationLayerTree.Set("parameters/base/animation", animationName);
	}

	private void RebuildAnimationLayerTree()
	{
		if (_animationPlayer == null || !GodotObject.IsInstanceValid(_animationPlayer)) return;
		if (_animationLayers.Count == 0)
		{
			TeardownAnimationLayerTree();
			return;
		}

		var modelNode = (_modelNode != null && GodotObject.IsInstanceValid(_modelNode)) ? _modelNode : (Node3D)this;
		if (_animationLayerTree == null || !GodotObject.IsInstanceValid(_animationLayerTree))
		{
			_animationLayerTree = new AnimationTree
			{
				Name = "AnimationLayers",
				RootNode = _animationPlayer.RootNode,
				Active = false
			};
			modelNode.AddChild(_animationLayerTree);
			_animationLayerTree.AnimPlayer = _animationLayerTree.GetPathTo(_animationPlayer);
		}

		_animationLayerTree.Active = false;

		string baseAnim = _currentAnimation;
		if (string.IsNullOrEmpty(baseAnim) || !_animationPlayer.HasAnimation(new StringName(baseAnim)))
		{
			var animList = _animationPlayer.GetAnimationList();
			baseAnim = animList.Length > 0 ? animList[0].ToString() : string.Empty;
		}

		var blendTree = new AnimationNodeBlendTree();
		var baseNode = new AnimationNodeAnimation();
		if (!string.IsNullOrEmpty(baseAnim)) baseNode.Animation = baseAnim;
		blendTree.AddNode("base", baseNode);

		string previousNode = "base";
		int index = 0;
		foreach (var entry in _animationLayers.Values)
		{
			string animNodeName = $"layer_anim_{index}";
			blendTree.AddNode(animNodeName, new AnimationNodeAnimation { Animation = entry.AnimationName });

			string blendNodeName = $"layer_blend_{index}";
			blendTree.AddNode(blendNodeName, new AnimationNodeBlend2());
			blendTree.ConnectNode(blendNodeName, 0, previousNode);
			blendTree.ConnectNode(blendNodeName, 1, animNodeName);

			entry.BlendNodeName = blendNodeName;
			previousNode = blendNodeName;
			index++;
		}

		blendTree.ConnectNode("output", 0, previousNode);
		_animationLayerTree.TreeRoot = blendTree;

		foreach (var entry in _animationLayers.Values)
		{
			_animationLayerTree.Set($"parameters/{entry.BlendNodeName}/blend_amount", entry.Weight);
		}

		_animationLayerTree.ProcessMode = (AnimationsFrozen || _isCulled) ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
		_animationLayerTree.Active = !AnimationsFrozen;
		_animationPlayer.Active = false;
	}

	private bool IsAnimationLayerTreeActive()
	{
		return _animationLayerTree != null && GodotObject.IsInstanceValid(_animationLayerTree) && _animationLayers.Count > 0;
	}

	private void TeardownAnimationLayerTree()
	{
		if (_animationLayerTree != null && GodotObject.IsInstanceValid(_animationLayerTree))
		{
			_animationLayerTree.Active = false;
			_animationLayerTree.QueueFree();
		}

		_animationLayerTree = null;

		if (_animationPlayer != null && GodotObject.IsInstanceValid(_animationPlayer))
		{
			_animationPlayer.Active = true;
			if (AnimationsFrozen)
			{
				_animationPlayer.Pause();
			}
			else if (!string.IsNullOrEmpty(_currentAnimation) && _animationPlayer.HasAnimation(new StringName(_currentAnimation)))
			{
				_animationPlayer.Play(_currentAnimation);
			}
		}
	}
}
