using RapidAppsSimulator.Core.Repositories;
using Xunit;
using Xunit.Abstractions;

namespace RapidAppsSimulator.Tests;

public class PdfClusterDebug
{
    private readonly ITestOutputHelper _o;
    public PdfClusterDebug(ITestOutputHelper o) => _o = o;

    [Theory]
    [InlineData("6.pdf", 4, 2.83)]   // corner-arc on STENCIL page
    [InlineData("7.pdf", 3, 7.09)]
    [InlineData("2.pdf", 7, 12.96)]
    public void DumpSpacings(string pdf, int pageNum, double targetSize)
    {
        var path = AnalysisServiceTests_Helper.FindPdf(pdf);
        if (!File.Exists(path)) return;
        var snap = new PdfRepository().Read(path);
        var page = snap.Pages.First(p => p.PageNumber == pageNum);

        var balls = page.Shapes
            .Where(s => Math.Abs(Math.Round(s.Width, 2) - targetSize) < 0.01
                     && Math.Abs(Math.Round(s.Height, 2) - targetSize) < 0.01)
            .ToList();
        _o.WriteLine($"{pdf} page {pageNum} size {targetSize}: {balls.Count} candidates");
        var xs = balls.Select(b => Math.Round(b.XCenter, 2)).Distinct().OrderBy(v => v).ToList();
        var ys = balls.Select(b => Math.Round(b.YCenter, 2)).Distinct().OrderBy(v => v).ToList();
        _o.WriteLine($"  unique xs ({xs.Count}): {string.Join(", ", xs.Take(20))}");
        _o.WriteLine($"  unique ys ({ys.Count}): {string.Join(", ", ys.Take(20))}");
        var xsp = new List<double>(); for (int i = 1; i < xs.Count; i++) xsp.Add(Math.Round(xs[i] - xs[i-1], 2));
        var ysp = new List<double>(); for (int i = 1; i < ys.Count; i++) ysp.Add(Math.Round(ys[i] - ys[i-1], 2));
        _o.WriteLine($"  x spacings: {string.Join(", ", xsp.Take(20))}");
        _o.WriteLine($"  y spacings: {string.Join(", ", ysp.Take(20))}");
    }
}
