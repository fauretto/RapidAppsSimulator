using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;

namespace RapidAppsSimulator.Core.Repositories;

public sealed class PdfRepository : IPdfRepository
{
    public PdfDocumentSnapshot Read(string pdfPath)
    {
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException($"PDF not found: {pdfPath}", pdfPath);

        using var doc = PdfDocument.Open(pdfPath);
        var pages = new List<PdfPageSnapshot>(doc.NumberOfPages);
        for (int i = 1; i <= doc.NumberOfPages; i++)
        {
            var page = doc.GetPage(i);
            pages.Add(BuildSnapshot(page));
        }
        return new PdfDocumentSnapshot(pdfPath, pages);
    }

    private static PdfPageSnapshot BuildSnapshot(Page page)
    {
        var shapes = ExtractShapes(page);
        return new PdfPageSnapshot(
            PageNumber: page.Number,
            Width: page.Width,
            Height: page.Height,
            Text: page.Text ?? "",
            Shapes: shapes);
    }

    private static List<PdfShape> ExtractShapes(Page page)
    {
        // Reduce each PdfPath to its bounding box and a coarse Kind.
        var paths = page.Paths;
        var shapes = new List<PdfShape>();
        foreach (var path in paths)
        {
            var bbox = path.GetBoundingRectangle();
            if (!bbox.HasValue) continue;
            var rect = bbox.Value;
            var w = rect.Width;
            var h = rect.Height;
            if (w <= 0 || h <= 0) continue;

            // PdfPig's coordinates have y growing UP from the page bottom (PDF convention).
            // We flip to a top-origin coordinate system so analysis aligns with display.
            var yTop = page.Height - rect.TopLeft.Y;
            var yCenter = yTop + h / 2;
            var xCenter = rect.TopLeft.X + w / 2;

            var kind = ClassifyShape(path, w, h);
            shapes.Add(new PdfShape(xCenter, yCenter, w, h, kind));
        }
        return shapes;
    }

    private static ShapeKind ClassifyShape(PdfPath path, double w, double h)
    {
        // Square-ish bbox in the plausible ball-size range (~2-30 pt across our examples)
        // is a ball candidate, regardless of whether it's drawn with bezier curves
        // (TI style) or polylines (ST style).
        bool aspectIsSquareIsh = Math.Abs(w - h) / Math.Max(w, h) < 0.35;
        if (aspectIsSquareIsh && w >= 1.0 && w <= 35.0)
            return ShapeKind.Circle;

        // Larger square-ish stroked shape with no curves = potential body outline.
        bool hasCurves = false;
        foreach (var sub in path)
        {
            foreach (var cmd in sub.Commands)
            {
                if (cmd is PdfSubpath.BezierCurve) { hasCurves = true; break; }
            }
            if (hasCurves) break;
        }
        if (aspectIsSquareIsh && !hasCurves && w > 30 && h > 30)
            return ShapeKind.Rectangle;

        return ShapeKind.Other;
    }
}
