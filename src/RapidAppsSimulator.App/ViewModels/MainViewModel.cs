using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RapidAppsSimulator.Core.Models;
using RapidAppsSimulator.Core.Repositories;
using RapidAppsSimulator.Core.Services;

namespace RapidAppsSimulator.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IPackageAnalysisService _analysisService;
    private readonly IJsonRepository _jsonRepo;

    public MainViewModel(IPackageAnalysisService analysisService, IJsonRepository jsonRepo)
    {
        _analysisService = analysisService;
        _jsonRepo = jsonRepo;
    }

    [ObservableProperty]
    private string? _selectedPdfPath;

    [ObservableProperty]
    private string _statusMessage = "Open a PDF to start.";

    [ObservableProperty]
    private string _jsonText = "";

    [ObservableProperty]
    private GridLayout? _gridLayout;

    [ObservableProperty]
    private PackageModel? _package;

    public ObservableCollection<string> Diagnostics { get; } = new();

    [RelayCommand]
    private async Task OpenPdfAsync()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*",
            Title = "Select a package outline PDF",
        };
        if (dialog.ShowDialog() != true) return;

        SelectedPdfPath = dialog.FileName;
        StatusMessage = $"Analyzing {Path.GetFileName(SelectedPdfPath)}…";
        Diagnostics.Clear();
        JsonText = "";
        GridLayout = null;
        Package = null;

        try
        {
            var result = await Task.Run(() => _analysisService.Analyze(SelectedPdfPath));
            Package = result.Package;
            GridLayout = result.Layout;
            JsonText = _jsonRepo.Serialize(result.Package);
            foreach (var d in result.Diagnostics) Diagnostics.Add(d);
            StatusMessage = $"Analyzed: {result.Package.BallCount} balls in {result.Package.Rows}×{result.Package.Columns} grid.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
            Diagnostics.Add(ex.ToString());
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveJson))]
    private void SaveJson()
    {
        if (Package == null || SelectedPdfPath == null) return;
        var dialog = new SaveFileDialog
        {
            Filter = "JSON files (*.json)|*.json",
            FileName = Path.GetFileNameWithoutExtension(SelectedPdfPath) + ".json",
            Title = "Save extracted JSON",
        };
        if (dialog.ShowDialog() != true) return;
        _jsonRepo.WriteToFile(dialog.FileName, Package);
        StatusMessage = $"Saved {dialog.FileName}";
    }

    private bool CanSaveJson() => Package != null;

    partial void OnPackageChanged(PackageModel? value) => SaveJsonCommand.NotifyCanExecuteChanged();
}
