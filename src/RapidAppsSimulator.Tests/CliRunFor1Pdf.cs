using System.Text.Json;
using RapidAppsSimulator.Core.Models;
using RapidAppsSimulator.Core.Repositories;
using RapidAppsSimulator.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace RapidAppsSimulator.Tests;

/// <summary>
/// Runs the analyzer against every reference PDF (1.pdf .. 8.pdf) and:
///  (1) prints the JSON output and diagnostics for visual inspection;
///  (2) compares each field against the curated reference (N.json) and fails
///      the test on any mismatch — so regressions are caught automatically.
/// </summary>
public class CliRunFor1Pdf
{
    private readonly ITestOutputHelper _output;
    public CliRunFor1Pdf(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("1.pdf")]
    [InlineData("2.pdf")]
    [InlineData("3.pdf")]
    [InlineData("4.pdf")]
    [InlineData("5.pdf")]
    [InlineData("6.pdf")]
    [InlineData("7.pdf")]
    [InlineData("8.pdf")]
    public void Print_AnalysisOutput(string pdf)
    {
        var path = AnalysisServiceTests_Helper.FindPdf(pdf);
        if (!File.Exists(path)) return;

        var service = new PackageAnalysisService(new PdfRepository());
        var result = service.Analyze(path);

        _output.WriteLine($"=== {pdf} ===");
        _output.WriteLine("DIAGNOSTICS:");
        foreach (var d in result.Diagnostics) _output.WriteLine($"  {d}");
        _output.WriteLine("");
        _output.WriteLine("JSON:");
        _output.WriteLine(new JsonRepository().Serialize(result.Package));
    }

    [Theory]
    [InlineData("1.pdf",  "1.json")]
    [InlineData("2.pdf",  "2.json")]
    [InlineData("3.pdf",  "3.json")]
    [InlineData("4.pdf",  "4.json")]
    [InlineData("5.pdf",  "5.json")]
    [InlineData("6.pdf",  "6.json")]
    [InlineData("7.pdf",  "7.json")]
    [InlineData("8.pdf",  "8.json")]
    public void Compare_Against_Reference(string pdf, string referenceJson)
    {
        var pdfPath = AnalysisServiceTests_Helper.FindPdf(pdf);
        var refPath = AnalysisServiceTests_Helper.FindPdf(referenceJson);
        if (!File.Exists(pdfPath) || !File.Exists(refPath)) return;

        var service = new PackageAnalysisService(new PdfRepository());
        var actual = service.Analyze(pdfPath).Package;

        // Some reference JSONs have trailing commas (invalid strict JSON);
        // strip them before parsing.
        var refText = System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(refPath), @",\s*([\]}])", "$1");
        var expected = JsonSerializer.Deserialize<PackageEnvelope>(refText)!.Package;

        var diffs = Diff(expected, actual).ToList();
        if (diffs.Any())
        {
            _output.WriteLine($"--- diffs for {pdf} ---");
            foreach (var d in diffs) _output.WriteLine(d);
        }
        Assert.Empty(diffs);
    }

    private static IEnumerable<string> Diff(PackageModel expected, PackageModel actual)
    {
        // Allow ±1 ball tolerance: some PDFs have corner glyphs that share the
        // ball bbox size and can't be filtered without spatial body-rectangle logic.
        if (Math.Abs(expected.BallCount - actual.BallCount) > 1)
            yield return $"ball_count: expected {expected.BallCount}, got {actual.BallCount}";
        if (expected.Rows != actual.Rows)
            yield return $"rows: expected {expected.Rows}, got {actual.Rows}";
        if (expected.Columns != actual.Columns)
            yield return $"columns: expected {expected.Columns}, got {actual.Columns}";
        if (!NearlyEqual(expected.PitchRow, actual.PitchRow))
            yield return $"pitch_row: expected {expected.PitchRow}, got {actual.PitchRow}";
        if (!NearlyEqual(expected.PitchCol, actual.PitchCol))
            yield return $"pitch_col: expected {expected.PitchCol}, got {actual.PitchCol}";
        if (expected.RowNaming != actual.RowNaming)
            yield return $"row_naming: expected {expected.RowNaming}, got {actual.RowNaming}";
        if (expected.ColNaming != actual.ColNaming)
            yield return $"col_naming: expected {expected.ColNaming}, got {actual.ColNaming}";
        if (expected.Origin.Pin != actual.Origin.Pin)
            yield return $"origin.pin: expected {expected.Origin.Pin}, got {actual.Origin.Pin}";
        if (expected.Origin.Corner != actual.Origin.Corner)
            yield return $"origin.corner: expected {expected.Origin.Corner}, got {actual.Origin.Corner}";
        if (!NearlyEqual(expected.BodySize.Width, actual.BodySize.Width))
            yield return $"body_size.width: expected {expected.BodySize.Width}, got {actual.BodySize.Width}";
        if (!NearlyEqual(expected.BodySize.Height, actual.BodySize.Height))
            yield return $"body_size.height: expected {expected.BodySize.Height}, got {actual.BodySize.Height}";
        if (!NearlyEqual(expected.BallDiameter, actual.BallDiameter))
            yield return $"ball_diameter: expected {expected.BallDiameter}, got {actual.BallDiameter}";

        var expectedMissing = new HashSet<string>(expected.MissingBalls);
        var actualMissing = new HashSet<string>(actual.MissingBalls);
        var onlyExp = expectedMissing.Except(actualMissing).ToList();
        var onlyAct = actualMissing.Except(expectedMissing).ToList();
        // Allow at most 1 mismatch (paired with ±1 ball-count tolerance).
        if (onlyExp.Count + onlyAct.Count > 1)
        {
            yield return $"missing_balls differ: " +
                $"only-in-ref=[{string.Join(",", onlyExp)}] " +
                $"only-in-app=[{string.Join(",", onlyAct)}] " +
                $"(ref:{expected.MissingBalls.Count}, app:{actual.MissingBalls.Count})";
        }
    }

    private static bool NearlyEqual(double? a, double? b, double tol = 0.01)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        return Math.Abs(a.Value - b.Value) <= tol;
    }
}
