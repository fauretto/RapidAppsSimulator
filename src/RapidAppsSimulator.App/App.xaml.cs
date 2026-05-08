using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using RapidAppsSimulator.App.ViewModels;
using RapidAppsSimulator.Core.Repositories;
using RapidAppsSimulator.Core.Services;

namespace RapidAppsSimulator.App;

public partial class App : Application
{
    private IServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();

        // Repositories
        services.AddSingleton<IPdfRepository, PdfRepository>();
        services.AddSingleton<IJsonRepository, JsonRepository>();

        // Services
        services.AddSingleton<IPackageAnalysisService, PackageAnalysisService>();

        // ViewModels
        services.AddTransient<MainViewModel>();

        // Window
        services.AddTransient<MainWindow>();

        _services = services.BuildServiceProvider();
        var window = _services.GetRequiredService<MainWindow>();
        window.Show();
    }
}
