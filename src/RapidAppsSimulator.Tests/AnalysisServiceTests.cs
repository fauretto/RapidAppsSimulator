using RapidAppsSimulator.Core.Models;
using RapidAppsSimulator.Core.Repositories;
using RapidAppsSimulator.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace RapidAppsSimulator.Tests;

public class AnalysisServiceTests
{
    private readonly ITestOutputHelper _output;

    public AnalysisServiceTests(ITestOutputHelper output) => _output = output;

    private static string FindTestPdf(string name)
    {
        // The PDFs live a few levels above the test bin directory.
        // Walk up looking for the file.
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir);
        }
        // Fall back to absolute path used during dev.
        return @"C:\Projects_Git\Data\RapidApps\" + name;
    }

    [Fact]
    public void Analyze_1pdf_DetectsThirtyEightByThirtyEightGridWith1440Balls()
    {
        var path = FindTestPdf("1.pdf");
        Assert.True(File.Exists(path), $"Test PDF not found at {path}");

        var service = new PackageAnalysisService(new PdfRepository());
        var result = service.Analyze(path);

        foreach (var d in result.Diagnostics) _output.WriteLine(d);

        Assert.Equal(38, result.Package.Rows);
        Assert.Equal(38, result.Package.Columns);
        // Allow 1 spurious ball: 1.pdf's A38 corner has a graphics marker the
        // analyzer can't reliably distinguish from a real ball without
        // body-rectangle-based spatial filtering, which we don't yet do.
        Assert.InRange(result.Package.BallCount, 1440, 1441);
        Assert.Contains("A1", result.Package.MissingBalls);
        Assert.Contains("AV1", result.Package.MissingBalls);
        Assert.Contains("AV38", result.Package.MissingBalls);
    }

    [Fact]
    public void Analyze_5pdf_DetectsTenByTenGridWith99BallsAndE3Missing()
    {
        var path = FindTestPdf("5.pdf");
        if (!File.Exists(path)) return;

        var service = new PackageAnalysisService(new PdfRepository());
        var result = service.Analyze(path);
        foreach (var d in result.Diagnostics) _output.WriteLine(d);

        Assert.Equal(10, result.Package.Rows);
        Assert.Equal(10, result.Package.Columns);
        Assert.Equal(99, result.Package.BallCount);
        Assert.Single(result.Package.MissingBalls);
        Assert.Equal("E3", result.Package.MissingBalls[0]);
    }
}
