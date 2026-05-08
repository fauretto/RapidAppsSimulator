using RapidAppsSimulator.Core.Repositories;
using Xunit;
using Xunit.Abstractions;

namespace RapidAppsSimulator.Tests;

public class PdfShapeDumpTests
{
    private readonly ITestOutputHelper _output;
    public PdfShapeDumpTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("1.pdf")]
    [InlineData("2.pdf")]
    [InlineData("8.pdf")]
    public void DumpTopSizes(string pdf)
    {
        var path = AnalysisServiceTests_Helper.FindPdf(pdf);
        if (!File.Exists(path)) return;
        var snapshot = new PdfRepository().Read(path);
        for (int p = 0; p < snapshot.Pages.Count; p++)
        {
            var page = snapshot.Pages[p];
            _output.WriteLine($"page {page.PageNumber}: {page.Shapes.Count} shapes");
            var top = page.Shapes
                .GroupBy(s => (Math.Round(s.Width, 2), Math.Round(s.Height, 2), s.Kind))
                .OrderByDescending(g => g.Count())
                .Take(8);
            foreach (var g in top)
                _output.WriteLine($"  {g.Key} : {g.Count()}");
        }
    }
}

internal static class AnalysisServiceTests_Helper
{
    public static string FindPdf(string name)
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            var c = Path.Combine(dir, name);
            if (File.Exists(c)) return c;
            dir = Path.GetDirectoryName(dir);
        }
        return @"C:\Projects_Git\Data\RapidApps\" + name;
    }
}
