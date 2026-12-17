using System.Collections.Generic;
using Godot;
using Realm.Client.Services;

namespace Realm.Client.UI.InGame;

public class SummaryTablePanel
{
	private VBoxContainer _rowsContainer;

	private HBoxContainer? _headerRow;
	private readonly List<RichTextLabel> _headerLabels = new();
	private readonly List<string> _headerTexts = new();
	private HSeparator? _separator;
	private readonly List<HBoxContainer> _dataRows = new();
	private readonly List<RichTextLabel> _dataRowNameCells = new();
	private readonly List<string> _dataRowNameTexts = new();
	private readonly List<List<RichTextLabel>> _dataRowLabels = new();
	private readonly List<List<string>> _dataRowLabelTexts = new();
	private string? _lastTitle;

	public SummaryTablePanel(VBoxContainer rowsContainer)
	{
		_rowsContainer = rowsContainer;
	}

	public void Update(InGameHUDViewModel viewModel)
	{
		string title = viewModel.SummaryTableTitle ?? string.Empty;
		if (_lastTitle != title)
		{
			_lastTitle = title;
		}

		string[] headers = GetHeaders(viewModel);
		UpdateHeaderRow(headers);
		EnsureSeparator();

		int expectedMetrics = headers.Length > 0 ? headers.Length - 1 : 0;
		UpdateDataRows(viewModel, expectedMetrics);
	}

	private string[] GetHeaders(InGameHUDViewModel viewModel)
	{
		string[] headers = viewModel.SummaryTableHeaders;
		if (headers == null || headers.Length == 0)
		{
			headers = new[]
			{
				TranslationServer.Translate("PLAYER").ToString(),
				TranslationServer.Translate("DAMAGE").ToString(),
				TranslationServer.Translate("INCOME").ToString(),
				TranslationServer.Translate("SCORE").ToString()
			};
		}

		return headers;
	}

	private void UpdateHeaderRow(string[] headers)
	{
		if (_headerRow == null || !GodotObject.IsInstanceValid(_headerRow))
		{
			_headerRow = new HBoxContainer();
			_headerRow.Name = "HeaderRow_HBoxContainer";
			_headerRow.AddThemeConstantOverride("separation", 15);
			_rowsContainer.AddChild(_headerRow);
			_headerLabels.Clear();
			_headerTexts.Clear();
		}

		while (_headerLabels.Count < headers.Length)
		{
			int colIdx = _headerLabels.Count;
			var colLabel = RichTooltip.CreateContentLabel("ColLabel_Label", 12, UIStyle.ColorGold);
			colLabel.CustomMinimumSize = new Vector2(colIdx == 0 ? 100 : 80, 0);
			_headerRow.AddChild(colLabel);
			_headerLabels.Add(colLabel);
			_headerTexts.Add(string.Empty);
		}

		for (int i = 0; i < _headerLabels.Count; i++)
		{
			var lbl = _headerLabels[i];
			bool colVisible = i < headers.Length;
			if (lbl.Visible != colVisible)
			{
				lbl.Visible = colVisible;
			}
			if (colVisible)
			{
				string text = headers[i] ?? string.Empty;
				if (_headerTexts[i] != text)
				{
					_headerTexts[i] = text;
					RichTooltip.ApplyContent(lbl, i == 0 ? text : $"[right]{text}[/right]");
				}
			}
		}
	}

	private static RichTextLabel CreatePlayerNameCell()
	{
		var nameCell = RichTooltip.CreateContentLabel("CellName_RichTextLabel", 12, Colors.White);
		nameCell.CustomMinimumSize = new Vector2(100, 0);
		return nameCell;
	}

	private void EnsureSeparator()
	{
		if (_separator == null || !GodotObject.IsInstanceValid(_separator))
		{
			_separator = new HSeparator();
			_separator.Name = "Separator_HSeparator";
			_separator.AddThemeColorOverride("separator_color", UIStyle.ColorBronze);
			_rowsContainer.AddChild(_separator);
		}
	}

	private void UpdateDataRows(InGameHUDViewModel viewModel, int expectedMetrics)
	{
		int rowIdx = 0;

		foreach (var kvp in viewModel.SummaryTableRows)
		{
			if (rowIdx >= _dataRows.Count)
			{
				var newRow = new HBoxContainer();
				newRow.Name = "NewRow_HBoxContainer";
				newRow.AddThemeConstantOverride("separation", 15);
				_rowsContainer.AddChild(newRow);

				var nameCell = CreatePlayerNameCell();
				newRow.AddChild(nameCell);
				_dataRows.Add(newRow);
				_dataRowNameCells.Add(nameCell);
				_dataRowNameTexts.Add(string.Empty);
				_dataRowLabels.Add(new List<RichTextLabel>());
				_dataRowLabelTexts.Add(new List<string>());
			}

			var row = _dataRows[rowIdx];
			var labels = _dataRowLabels[rowIdx];
			var labelTexts = _dataRowLabelTexts[rowIdx];
			if (!row.Visible)
			{
				row.Visible = true;
			}

			string playerText = kvp.Key ?? string.Empty;
			if (_dataRowNameTexts[rowIdx] != playerText)
			{
				RichTooltip.ApplyContent(_dataRowNameCells[rowIdx], playerText);
				_dataRowNameTexts[rowIdx] = playerText;
			}

			while (labels.Count < expectedMetrics)
			{
				var cellLbl = RichTooltip.CreateContentLabel("CellLbl_Label", 12, UIStyle.ColorGoldDull);
				cellLbl.CustomMinimumSize = new Vector2(80, 0);
				row.AddChild(cellLbl);
				labels.Add(cellLbl);
				labelTexts.Add(string.Empty);
			}

			for (int metricIdx = 0; metricIdx < labels.Count; metricIdx++)
			{
				var cellLbl = labels[metricIdx];
				bool colVisible = metricIdx < expectedMetrics;
				if (cellLbl.Visible != colVisible)
				{
					cellLbl.Visible = colVisible;
				}
				if (!colVisible) continue;

				string[] values = kvp.Value;
				string cellText = (values != null && metricIdx < values.Length) ? (values[metricIdx] ?? string.Empty) : string.Empty;
				if (labelTexts[metricIdx] != cellText)
				{
					labelTexts[metricIdx] = cellText;
					RichTooltip.ApplyContent(cellLbl, $"[right]{cellText}[/right]");
				}
				Color desiredColor = (metricIdx == expectedMetrics - 1) ? Colors.White : UIStyle.ColorGoldDull;
				cellLbl.AddThemeColorOverride("default_color", desiredColor);
			}

			rowIdx++;
		}

		for (int i = rowIdx; i < _dataRows.Count; i++)
		{
			if (_dataRows[i].Visible)
			{
				_dataRows[i].Visible = false;
			}
		}
	}
}
