using Serilog;
using Serilog.Events;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Logging;

public static class SerilogConfiguration
{
    public static void ConfigureBootstrapLogger()
    {
        var logPath = GetLogFilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", WinSparkConstants.ApplicationName)
            .WriteTo.Debug()
            .WriteTo.File(
                logPath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .CreateLogger();
    }

    public static void ConfigureHostLogger(ILogRepository logRepository)
    {
        var logPath = GetLogFilePath();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", WinSparkConstants.ApplicationName)
            .WriteTo.Debug()
            .WriteTo.File(
                logPath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .WriteTo.Sink(new SqliteLogSink(logRepository))
            .CreateLogger();
    }

    public static string GetLogFilePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appData, WinSparkConstants.ApplicationName, "logs", WinSparkConstants.LogFileName);
    }
}
