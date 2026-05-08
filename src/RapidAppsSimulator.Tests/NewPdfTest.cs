using System.Text.Json;
using RapidAppsSimulator.Core.Models;
using RapidAppsSimulator.Core.Repositories;
using RapidAppsSimulator.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace RapidAppsSimulator.Tests;

public class NewPdfTest
{
    private readonly ITestOutputHelper _o;
    public NewPdfTest(ITestOutputHelper o) => _o = o;

    [Fact]
    public void Analyze_4229977_pdf()
    {
        var path = @"C:\Projects_Git\Data\RapidApps\BackupOriginal\4229977.pdf";
        if (!File.Exists(path)) return;
        var service = new PackageAnalysisService(new PdfRepository());
        var result = service.Analyze(path);

        _o.WriteLine("=== DIAGNOSTICS ===");
        foreach (var d in result.Diagnostics) _o.WriteLine(d);
        _o.WriteLine("");
        _o.WriteLine("=== JSON ===");
        var json = new JsonRepository().Serialize(result.Package);
        _o.WriteLine(json);

        // Also compare with reference
        var refPath = @"C:\Projects_Git\Data\RapidApps\BackupOriginal\4229977_Max.json";
        if (File.Exists(refPath))
        {
            var refText = System.Text.RegularExpressions.Regex.Replace(
                File.ReadAllText(refPath), @",\s*([\]}])", "$1");
            var expected = JsonSerializer.Deserialize<PackageEnvelope>(refText)!.Package;
            _o.WriteLine("");
            _o.WriteLine("=== DIFFS vs reference ===");
            DiffPrint(expected, result.Package);
        }
    }

    private void DiffPrint(PackageModel exp, PackageModel act)
    {
        if (exp.BallCount != act.BallCount) _o.WriteLine($"  ball_count: exp={exp.BallCount} act={act.BallCount}");
        if (exp.Rows != act.Rows) _o.WriteLine($"  rows: exp={exp.Rows} act={act.Rows}");
        if (exp.Columns != act.Columns) _o.WriteLine($"  columns: exp={exp.Columns} act={act.Columns}");
        if (!Near(exp.PitchRow, act.PitchRow)) _o.WriteLine($"  pitch_row: exp={exp.PitchRow} act={act.PitchRow}");
        if (!Near(exp.PitchCol, act.PitchCol)) _o.WriteLine($"  pitch_col: exp={exp.PitchCol} act={act.PitchCol}");
        if (exp.Origin.Pin != act.Origin.Pin) _o.WriteLine($"  origin.pin: exp={exp.Origin.Pin} act={act.Origin.Pin}");
        if (exp.Origin.Corner != act.Origin.Corner) _o.WriteLine($"  origin.corner: exp={exp.Origin.Corner} act={act.Origin.Corner}");
        if (!Near(exp.BodySize.Width, act.BodySize.Width)) _o.WriteLine($"  body_size.width: exp={exp.BodySize.Width} act={act.BodySize.Width}");
        if (!Near(exp.BodySize.Height, act.BodySize.Height)) _o.WriteLine($"  body_size.height: exp={exp.BodySize.Height} act={act.BodySize.Height}");
        if (!Near(exp.BallDiameter, act.BallDiameter)) _o.WriteLine($"  ball_diameter: exp={exp.BallDiameter} act={act.BallDiameter}");
        var em = new HashSet<string>(exp.MissingBalls);
        var am = new HashSet<string>(act.MissingBalls);
        var oe = em.Except(am).ToList();
        var oa = am.Except(em).ToList();
        if (oe.Any() || oa.Any())
            _o.WriteLine($"  missing_balls: only-in-ref=[{string.Join(",", oe)}] only-in-app=[{string.Join(",", oa)}]");
    }
    private static bool Near(double? a, double? b, double tol = 0.005)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        return Math.Abs(a.Value - b.Value) <= tol;
    }
}
