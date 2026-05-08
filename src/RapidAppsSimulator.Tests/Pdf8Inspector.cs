using RapidAppsSimulator.Core.Repositories;
using Xunit;
using Xunit.Abstractions;

namespace RapidAppsSimulator.Tests;

public class Pdf8Inspector
{
    private readonly ITestOutputHelper _o;
    public Pdf8Inspector(ITestOutputHelper o) => _o = o;

    [Fact]
    public void All_Circle_Sizes_On_8pdf_Page1()
    {
        var p = AnalysisServiceTests_Helper.FindPdf("8.pdf");
        if (!File.Exists(p)) return;
        var snap = new PdfRepository().Read(p);
        var page = snap.Pages.First(pg => pg.PageNumber == 1);
        var groups = page.Shapes
            .Where(s => s.Kind == ShapeKind.Circle)
            .GroupBy(s => (Math.Round(s.Width, 2), Math.Round(s.Height, 2)))
            .OrderByDescending(g => g.Count());
        foreach (var g in groups)
            _o.WriteLine($"  size {g.Key} count={g.Count()}");
    }
}
