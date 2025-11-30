
using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using Godot.Collections;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Client.Services.MapHistory;
using Realm.Client.UI.MapEditor;
using Realm.Ecs.Services;
using Realm.EditorAPI;
using Realm.Shared;
using Realm.Shared.Distribution;
using Realm.Shared.Services;
using Environment = System.Environment;
using Key = NSec.Cryptography.Key;
using MirrorMode = Realm.Ecs.Components.Core.MirrorMode;
using WaterType = Realm.Ecs.Components.Terrain.WaterType;
using static Godot.Control;
using Realm.Client.Utils;


namespace Realm.Client.UI
{
	public partial class MapEditorHUD
	{
		private const string LeftColumnPath = "LeftSlidePanel/LeftScroll/LeftVBox";
		private const string RightColumnPath = "RightSlidePanel/RightScroll/AccordionContainer";
		private const string LeftScrollerPath = "LeftSlidePanel/LeftScroll";
		private const string RightScrollerPath = "RightSlidePanel/RightScroll";
		private const float LeftPanelDesignWidth = 325f;
		private const float RightPanelDesignWidth = 300f;
		private const float WidthChangeTolerance = 0.5f;

		private float _leftPanelWidth { get; set; } = LeftPanelDesignWidth;
		private float _rightPanelWidth { get; set; } = RightPanelDesignWidth;
		private bool _sidebarWidthsHooked { get; set; }

		private void ApplyThemeStyles()
		{
			ApplyPanelStyles();
			ApplyAccordionStyles();
			ApplyContentBoxStyles();
			ApplyScrollContainerStyles();
			ApplyActionButtonsStyles();
			ApplyCheckBoxStyles();
			ApplySubContainerStyles();
			ApplyTopBarStyles();
			ApplyStatusLabelStyles();
		}

		private MapEditorCard[] Cards() => new[]
		{
			new MapEditorCard(_accordionFile, _filePanel.Content, 300f),
			new MapEditorCard(_viewportPanel.Accordion, _viewportPanel.Content, 0f, false),
			new MapEditorCard(_toolPanel.Accordion, _toolPanel.Content, 320f, true, false),
			new MapEditorCard(_brushPanel?.Accordion, _brushPanel?.Content, 300f, true, false),
			new MapEditorCard(_waterPanel?.Accordion, _waterPanel?.Content, 200f, true, false),
			new MapEditorCard(_accordionToolSettings, _contentToolSettings, 320f, true, false),
			new MapEditorCard(_placementPanel.Accordion, _placementPanel.Content, 320f, true, false),
			new MapEditorCard(_accordionInspector, _contentInspector, 300f, true, false),
		};

		private void ApplyAccordionStyles()
		{
			foreach (var card in Cards()) MapEditorCardTheme.StyleAccordion(card.Accordion);
		}

		private void ApplyContentBoxStyles()
		{
			foreach (var card in Cards()) MapEditorCardTheme.StyleContent(card.Content);
		}

		private void ApplyScrollContainerStyles()
		{
			foreach (var card in Cards()) MapEditorCardTheme.SetupScroll(card.Content, card.ScrollMaxHeight, card.AllowExpand, card.Scrollable);
		}

		private void ApplyActionButtonsStyles()
		{
			if (_topToolbar.TestMapButton != null) StyleRowButton(_topToolbar.TestMapButton);
			StyleRowButton(_btnRandomGen);
		}

		private void ApplyCheckBoxStyles()
		{
			StyleCheckBoxRow(_chkShallowWater);
			StyleCheckBoxRow(_chkDeepWater);
			StyleCheckBoxRow(_chkFlying);
			StyleCheckBoxRow(_chkGround);
			StyleCheckBoxRow(_chkBuildable);
		}

		private void ApplySubContainerStyles()
		{
			StyleSubContainer(_containerTextureSettings, "Texture Paint Palette");
			StyleSubContainer(_containerPathingSettings, "Pathing Masks");
			StyleSubContainer(_containerPlacementSettings, "Placement Controls");
			StyleSubContainer(_containerEyedropperSettings, "Eyedropper Sample Filter");
			StyleSubContainer(_containerCategorySelector, "Entity Categories");
		}

		private void ApplyPanelStyles()
		{
			MapEditorChromeTheme.SidebarColumns(this, _panelLeft, _panelRight);
			HookSidebarWidthChanges();
			FitSidebarWidths();
		}

		private void HookSidebarWidthChanges()
		{
			if (_sidebarWidthsHooked) return;
			_sidebarWidthsHooked = true;

			var leftColumn = GetNodeOrNull<Control>(LeftColumnPath);
			if (leftColumn != null) leftColumn.MinimumSizeChanged += FitSidebarWidths;

			var rightColumn = GetNodeOrNull<Control>(RightColumnPath);
			if (rightColumn != null) rightColumn.MinimumSizeChanged += FitSidebarWidths;

			GetViewport()?.SizeChanged += FitSidebarWidths;
		}

		private void FitSidebarWidths()
		{
			float viewportWidth = GetViewportRect().Size.X;

			float leftWidth = MapEditorChromeTheme.MeasureColumnWidth(
				GetNodeOrNull<Control>(LeftColumnPath), GetNodeOrNull<ScrollContainer>(LeftScrollerPath),
				LeftPanelDesignWidth, viewportWidth);

			float rightWidth = MapEditorChromeTheme.MeasureColumnWidth(
				GetNodeOrNull<Control>(RightColumnPath), GetNodeOrNull<ScrollContainer>(RightScrollerPath),
				RightPanelDesignWidth, viewportWidth);

			if (Mathf.Abs(leftWidth - _leftPanelWidth) > WidthChangeTolerance)
			{
				_leftPanelWidth = leftWidth;
				MapEditorChromeTheme.ApplyColumnWidth(_panelLeft, anchoredRight: false, _leftPanelExpanded, leftWidth);
			}

			if (Mathf.Abs(rightWidth - _rightPanelWidth) > WidthChangeTolerance)
			{
				_rightPanelWidth = rightWidth;
				MapEditorChromeTheme.ApplyColumnWidth(_panelRight, anchoredRight: true, _rightPanelExpanded, rightWidth);
			}
		}

		private void ApplyTopBarStyles()
		{
			MapEditorChromeTheme.TopBar(this, _topBar, _viewportPanel.MeasurementPanel);
		}

		private void ApplyStatusLabelStyles()
		{
			MapEditorChromeTheme.StatusLabels(_topToolbar.StatusLabel, _viewportPanel.MeasurementLabel,
				_topToolbar.FeedbackLabel, GetFontAwesomeFont());
		}
	}
}
