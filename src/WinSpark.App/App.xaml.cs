using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Toolkit.Uwp.Notifications;
using Serilog;
using WinSpark.App.ViewModels;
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
        SerilogConfiguration.ConfigureBootstrapLogger();
        SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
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

            var mainViewModel = Services.GetRequiredService<MainViewModel>();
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
