using LinkEasy.Services;
using LinkEasy.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Application = System.Windows.Application;
using StartupEventArgs = System.Windows.StartupEventArgs;
using ExitEventArgs = System.Windows.ExitEventArgs;

namespace LinkEasy;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var registrations = new ServiceCollection();
        registrations.AddLogging(logging => logging.AddDebug().SetMinimumLevel(LogLevel.Information));
        registrations.AddSingleton<PathValidationService>();
        registrations.AddSingleton<LinkService>();
        registrations.AddSingleton<ILinkService>(provider => provider.GetRequiredService<LinkService>());
        registrations.AddSingleton<FolderMoveService>();
        registrations.AddSingleton<OperationHistoryService>();
        registrations.AddSingleton<DialogService>();
        registrations.AddSingleton<MainViewModel>();
        _services = registrations.BuildServiceProvider();

        var window = new MainWindow
        {
            DataContext = _services.GetRequiredService<MainViewModel>()
        };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
