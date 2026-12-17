using LinkEasy.Services;
using LinkEasy.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Application = System.Windows.Application;
using StartupEventArgs = System.Windows.StartupEventArgs;
using ExitEventArgs = System.Windows.ExitEventArgs;
using WpfMessageBox = System.Windows.MessageBox;

namespace LinkEasy;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, eventArgs) =>
        {
            var logger = _services?.GetService<ILogger<App>>();
            logger?.LogCritical(eventArgs.Exception, "An unexpected application error occurred");
            eventArgs.Handled = true;
            WpfMessageBox.Show(
                "LinkEasy encountered an unexpected error. No safe operation is being discarded intentionally.",
                "Unexpected error",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
        };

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
