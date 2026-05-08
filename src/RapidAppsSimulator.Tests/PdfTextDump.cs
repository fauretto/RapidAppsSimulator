using RapidAppsSimulator.Core.Repositories;
using Xunit;
using Xunit.Abstractions;

namespace RapidAppsSimulator.Tests;

public class PdfTextDump
{
    private readonly ITestOutputHelper _o;
    public PdfTextDump(ITestOutputHelper o) => _o = o;

    [Theory]
    [InlineData("1.pdf")]
    [InlineData("2.pdf")]
    public void DumpText(string pdf)
    {
        var p = AnalysisServiceTests_Helper.FindPdf(pdf);
        if (!File.Exists(p)) return;
        var snapshot = new PdfRepository().Read(p);
        for (int i = 0; i < snapshot.Pages.Count; i++)
        {
            _o.WriteLine($"---- {pdf} page {snapshot.Pages[i].PageNumber} (chars: {snapshot.Pages[i].Text.Length}) ----");
            _o.WriteLine(snapshot.Pages[i].Text);
        }
    }
}
