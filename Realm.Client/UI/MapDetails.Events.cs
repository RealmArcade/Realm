
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Network;
using Realm.Shared.Distribution;
using FileAccess = Godot.FileAccess;
using static Godot.Control;
using static Godot.CanvasItem;
using Realm.Client.Utils;
using Realm.Client.Services;


namespace Realm.Client.UI;

public partial class MapDetails
{
	private void RegisterEvents()
	{
		RegisterCarouselEvents();
		RegisterDownloadEvents();
		RegisterAllScrollEvents();
		RegisterHoverEvents();
	}

	private void RegisterCarouselEvents()
	{
		_btnLeftArrow.Pressed += () =>
		{
			if (_mapData?.PreviewImages == null || _mapData.PreviewImages.Length == 0) return;
			_carouselIndex = (_carouselIndex - 1 + _mapData.PreviewImages.Length) % _mapData.PreviewImages.Length;
			_carouselSlider.Value = _carouselIndex;
			UpdateCarousel();
			GameContext.UserInterface?.PlayClickSound();
		};

		_btnRightArrow.Pressed += () =>
		{
			if (_mapData?.PreviewImages == null || _mapData.PreviewImages.Length == 0) return;
			_carouselIndex = (_carouselIndex + 1) % _mapData.PreviewImages.Length;
			_carouselSlider.Value = _carouselIndex;
			UpdateCarousel();
			GameContext.UserInterface?.PlayClickSound();
		};

		_carouselSlider.ValueChanged += (value) =>
		{
			_carouselIndex = (int)value;
			UpdateCarousel();
		};
	}

	private void RegisterDownloadEvents()
	{
		_versionDropdown.ItemSelected += (index) =>
		{
			GameContext.UserInterface?.PlayClickSound();
			OnVersionSelected((int)index);
		};

		_playMapButton.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			OnPlayMapPressed();
		};

		_downloadButton.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			StartMapDownloadAsync();
		};
	}

	private void OnPlayMapPressed()
	{
		if (_mapData == null) return;

		GameContext.SessionState.IsMapEditorMode = false;
		GameContext.SessionState.IsTestMode = false;

		bool canHostCustomMatch = GameContext.Steam.IsAvailable;
		GameContext.SessionState.IsSinglePlayerLobbyMode = !canHostCustomMatch;
		if (GameContext.Lobby != null) GameContext.Lobby.IsSinglePlayer = !canHostCustomMatch;

		GameContext.UserInterface?.TransitionToLobbyCreate(_mapData.Title, _mapData.Version);
	}

	private void RegisterAllScrollEvents()
	{
		if (_statsScrollContainer != null)
		{
			_targetScrollVertical = _statsScrollContainer.ScrollVertical;
			_statsScrollContainer.GuiInput += (@event) => HandleScrollInput(@event, _statsScrollContainer, ref _targetScrollVertical, 70f);
		}

		if (_descScrollContainer != null)
		{
			_targetDescScrollVertical = _descScrollContainer.ScrollVertical;
			_descScrollContainer.GuiInput += (@event) => HandleScrollInput(@event, _descScrollContainer, ref _targetDescScrollVertical, 50f);
		}

		if (_featuresScrollContainer != null)
		{
			_targetFeaturesScrollVertical = _featuresScrollContainer.ScrollVertical;
			_featuresScrollContainer.GuiInput += (@event) => HandleScrollInput(@event, _featuresScrollContainer, ref _targetFeaturesScrollVertical, 50f);
		}
	}

	private void HandleScrollInput(InputEvent @event, ScrollContainer container, ref float targetScroll, float step)
	{
		if (@event is InputEventMouseButton mb && mb.Pressed)
		{
			var vScroll = container.GetVScrollBar();
			float maxScroll = vScroll != null ? (float)Mathf.Max(0, vScroll.MaxValue - vScroll.Page) : 1000f;

			if (mb.ButtonIndex == MouseButton.WheelUp)
			{
				targetScroll = Mathf.Max(0, targetScroll - step);
				GetViewport().SetInputAsHandled();
			}
			else if (mb.ButtonIndex == MouseButton.WheelDown)
			{
				targetScroll = Mathf.Min(maxScroll, targetScroll + step);
				GetViewport().SetInputAsHandled();
			}
		}
	}

	private void RegisterHoverEvents()
	{
		_texCenter.MouseDefaultCursorShape = CursorShape.PointingHand;
		_texLeftPeek.MouseDefaultCursorShape = CursorShape.PointingHand;
		_texRightPeek.MouseDefaultCursorShape = CursorShape.PointingHand;

		AttachHoverAnimation(_texCenter, 1.03f);
		AttachHoverAnimation(_texLeftPeek, 1.04f);
		AttachHoverAnimation(_texRightPeek, 1.04f);

		_texLeftPeek.GuiInput += (@event) =>
		{
			if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
			{
				_btnLeftArrow.EmitSignal("pressed");
			}
		};

		_texRightPeek.GuiInput += (@event) =>
		{
			if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
			{
				_btnRightArrow.EmitSignal("pressed");
			}
		};
	}

}