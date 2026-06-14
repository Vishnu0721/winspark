using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Toolkit.Uwp.Notifications;
using Serilog;
using WinSpark.App.Services;
using WinSpark.App.ViewModels;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.DependencyInjection;
using WinSpark.Infrastructure.Logging;

namespace WinSpark.App;

public partial class App : Application
{
    private const string AppUserModelId = "winSpark.Observation.Platform";

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    private IHost? _host;

    public static IServiceProvider Services =>
        ((App)Current)._host?.Services
        ?? throw new InvalidOperationException("Application host is not initialized.");

    private async void OnStartup(object sender, StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        SerilogConfiguration.ConfigureBootstrapLogger();
        SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
        ToastRegistrationService.EnsureRegistered(AppUserModelId);
        ToastNotificationManagerCompat.OnActivated += _ => { };

        try
        {
            _host = Host.CreateDefaultBuilder()
                .UseSerilog()
                .ConfigureServices(services =>
                {
                    services.AddWinSparkInfrastructure();
                    services.AddSingleton<WinSpark.App.Services.WindowPresentationMapper>();
                    services.AddSingleton<WinSpark.App.Services.AutomationComponentCatalog>();
                    services.AddSingleton<WinSpark.App.Services.PluginRuleCatalogService>();
                    services.AddSingleton<WinSpark.Domain.Interfaces.Automation.ISafetyConfirmationProvider, WinSpark.App.Services.WpfSafetyConfirmationProvider>();
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            var databaseInitializer = Services.GetRequiredService<DatabaseInitializer>();
            await databaseInitializer.InitializeAsync().ConfigureAwait(true);

            var migrationService = Services.GetRequiredService<DatabaseMigrationService>();
            await migrationService.MigrateAsync().ConfigureAwait(true);

            var logRepository = Services.GetRequiredService<ILogRepository>();
            SerilogConfiguration.ConfigureHostLogger(logRepository);

            await _host.StartAsync().ConfigureAwait(true);

            Log.Information("winSpark application starting");

            var gptService = Services.GetRequiredService<IGptService>();
            Log.Information(
                "AgentContext initialized — session history={HistoryCount}, systemPromptChars={PromptChars}",
                gptService.Context.MessageCount,
                gptService.Context.SystemPrompt.Length);

            var mainViewModel = Services.GetRequiredService<MainViewModel>();
            await mainViewModel.EnsureAppearanceInitializedAsync().ConfigureAwait(true);
            mainViewModel.RefreshPluginContributions();

            var mainWindow = Services.GetRequiredService<MainWindow>();
            mainWindow.DataContext = mainViewModel;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "winSpark failed to start");
            MessageBox.Show(
                $"winSpark failed to start:\n{ex.Message}",
                "Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled UI thread exception");
        MessageBox.Show(
            $"winSpark encountered an error and will stay open:\n{e.Exception.Message}",
            "winSpark Error",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            Log.Fatal(ex, "Unhandled domain exception");
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unobserved task exception");
        e.SetObserved();
    }

    private async void OnExit(object sender, ExitEventArgs e)
    {
        try
        {
            if (_host is not null)
            {
                if (Services.GetService<MainViewModel>() is IDisposable disposableVm)
                    disposableVm.Dispose();

                await _host.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                _host.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Error during application shutdown");
        }
        finally
        {
            await Log.CloseAndFlushAsync().ConfigureAwait(true);
        }
    }
}
