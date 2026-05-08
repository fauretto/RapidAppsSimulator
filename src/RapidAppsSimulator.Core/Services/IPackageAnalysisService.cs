using RapidAppsSimulator.Core.Models;

namespace RapidAppsSimulator.Core.Services;

public interface IPackageAnalysisService
{
    AnalysisResult Analyze(string pdfPath);
}
