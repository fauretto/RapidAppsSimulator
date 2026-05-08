namespace RapidAppsSimulator.Core.Repositories;

public interface IPdfRepository
{
    /// <summary>
    /// Open the PDF and return the per-page geometric data the analysis service needs:
    /// page rectangles, text content, and the bounding boxes of vector paths.
    /// </summary>
    PdfDocumentSnapshot Read(string pdfPath);
}

public sealed record PdfDocumentSnapshot(
    string Path,
    IReadOnlyList<PdfPageSnapshot> Pages);

public sealed record PdfPageSnapshot(
    int PageNumber,
    double Width,
    double Height,
    string Text,
    IReadOnlyList<PdfShape> Shapes);

/// <summary>A single drawn shape, reduced to its bounding box and a coarse classification.</summary>
public sealed record PdfShape(
    double XCenter,
    double YCenter,
    double Width,
    double Height,
    ShapeKind Kind);

public enum ShapeKind
{
    Other,
    /// <summary>Closed roughly circular shape (square-ish bbox containing curves).</summary>
    Circle,
    /// <summary>Roughly square or rectangular outline (no curves) — body outline candidate.</summary>
    Rectangle,
}
