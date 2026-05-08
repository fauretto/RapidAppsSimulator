namespace RapidAppsSimulator.Core.Models;

/// <summary>Result of analyzing a single PDF: the extracted package data plus a renderable grid.</summary>
public sealed class AnalysisResult
{
    public required PackageModel Package { get; init; }

    public required GridLayout Layout { get; init; }

    public string SourcePdfPath { get; init; } = "";

    public IReadOnlyList<string> Diagnostics { get; init; } = Array.Empty<string>();
}

/// <summary>Per-cell layout information for visualization.</summary>
public sealed class GridLayout
{
    public required int Rows { get; init; }
    public required int Columns { get; init; }
    public required IReadOnlyList<GridCell> Cells { get; init; }

    /// <summary>True when the layout uses row-parity staggering (hex / staggered hex pattern).</summary>
    public bool IsStaggered { get; init; }
}

public sealed class GridCell
{
    /// <summary>0-based row index. Row 0 = top of bottom-view rendering.</summary>
    public required int RowIndex { get; init; }

    /// <summary>0-based column index. Column 0 = leftmost.</summary>
    public required int ColumnIndex { get; init; }

    /// <summary>e.g. "A1", "AV38", "M9".</summary>
    public required string Label { get; init; }

    public required CellState State { get; init; }
}

public enum CellState
{
    Populated,
    Missing,
}
