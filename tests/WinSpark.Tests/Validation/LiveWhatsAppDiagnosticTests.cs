using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.DependencyInjection;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Validation;

/// <summary>
/// Live desktop diagnostic — discovers WhatsApp, scans sidebar, captures open chat. Requires WhatsApp Desktop open.
/// </summary>
public sealed class LiveWhatsAppDiagnosticTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-wa-live-{Guid.NewGuid():N}.db");
    private ServiceProvider? _services;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Information));
        services.AddSingleton(new SqliteConnectionFactory(_dbPath));
        services.AddWinSparkInfrastructure();
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        await _services.GetRequiredService<DatabaseMigrationService>().MigrateAsync();
        await _services.GetRequiredService<IWindowDiscoveryEngine>().StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_services is null)
            return;

        try
        {
            await _services.GetRequiredService<IWindowDiscoveryEngine>().StopAsync();
        }
        catch { /* best effort */ }

        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch { }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task RunLiveWhatsAppDiagnostic()
    {
        _services.Should().NotBeNull();
        var discovery = _services!.GetRequiredService<IWindowDiscoveryEngine>();
        var sidebar = _services.GetRequiredService<IWhatsAppSidebarScanner>();
        var pipeline = _services.GetRequiredService<IWhatsAppConversationPipelineService>();
        var agent = _services.GetRequiredService<IEnumerable<ICommunicationAgent>>()
            .OfType<WhatsAppAgent>()
            .First();

        await discovery.DiscoverAsync();
        var snapshot = discovery.CurrentSnapshot;
        snapshot.Should().NotBeNull();

        var waWindows = snapshot!.Windows
            .Where(w => WhatsAppWindowTitles.IsObservationTarget(w.ProcessName, w.Title))
            .OrderByDescending(w => WhatsAppWindowTitles.ScoreObservationWindow(w.ProcessName, w.Title))
            .ThenByDescending(w => w.IsActive)
            .Select(w => new { w.Handle, w.Title, w.ProcessName, w.IsActive })
            .ToList();

        var detection = await agent.GetDetectionSnapshotAsync();
        var context = await agent.ExtractConversationContextAsync();

        long handle = sidebar.ResolveWhatsAppHandle(null);
        string? boundProcessName = null;
        if (handle > 0)
        {
            try
            {
                NativeMethods.GetWindowThreadProcessId(new IntPtr(handle), out var pid);
                boundProcessName = Process.GetProcessById((int)pid).ProcessName;
            }
            catch { /* best effort */ }
        }

        if (handle <= 0 && waWindows.Count > 0)
            handle = sidebar.ResolveWhatsAppHandle(waWindows[0].Handle);

        var sidebarScan = handle > 0
            ? await sidebar.ScanAsync(handle, requireForegroundCapture: true)
            : null;

        WhatsAppConversationSession? capture = null;
        if (handle > 0)
        {
            capture = await pipeline.CaptureConversationAsync(
                windowHandle: handle,
                useCachedCaptureIfFresh: false);
        }

        var chatTitle = capture?.ChatName ?? context.ConversationTitle ?? "(unknown)";
        var report = new
        {
            ranAtUtc = DateTime.UtcNow.ToString("O"),
            whatsAppRunning = detection.IsRunning,
            mainWindowTitle = detection.MainWindowTitle,
            agentContext = context.Summary,
            conversationTitle = context.ConversationTitle,
            unreadCount = context.UnreadCount,
            resolvedHandle = handle,
            boundProcessName,
            observationWindows = waWindows,
            sidebar = sidebarScan is null ? null : new
            {
                sidebarScan.Success,
                sidebarScan.UnreadChatCount,
                sidebarScan.Source,
                sidebarScan.FailureReason,
                chatNames = sidebarScan.Chats.Select(c => new { c.ChatName, c.UnreadCount }).ToList()
            },
            capture = capture is null ? null : new
            {
                capture.ChatName,
                capture.LatestMessage,
                capture.MessageCount,
                capture.CaptureSource,
                capture.CaptureFailureReason,
                capture.ProcessingSkipReason,
                preview = WhatsAppOcrQualityHelper.TruncateForDisplay(capture.LatestMessage, 200)
            }
        };

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        var outPath = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "docs", "whatsapp-live-diagnostic.json");
        outPath = Path.GetFullPath(outPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        await File.WriteAllTextAsync(outPath, json);

        Console.WriteLine(json);

        detection.IsRunning.Should().BeTrue("WhatsApp Desktop must be running for live diagnostic");
        handle.Should().BeGreaterThan(0, "winSpark must bind a WhatsApp HWND");
        waWindows.Should().NotBeEmpty("at least one WhatsApp observation window expected");

        if (sidebarScan is not null && !sidebarScan.Success && sidebarScan.Chats.Count == 0)
        {
            Console.WriteLine(
                $"Sidebar scan note (non-fatal): {sidebarScan.FailureReason ?? "no chats detected"}");
        }

        if (capture is not null && capture.IsCaptured)
        {
            capture.MessageCount.Should().BeGreaterThan(0, "open chat should yield at least one OCR message");
            chatTitle.Should().NotBe("WhatsApp_Default", "chat title should be resolved from open conversation");
            chatTitle.Should().NotBe("WhatsApp", "agent should not treat the root shell title as the open chat");
        }
        else
        {
            Console.WriteLine("Conversation capture skipped — open a WhatsApp chat for full diagnostic validation.");
        }

        var webViewListed = waWindows.Any(w => WhatsAppWindowTitles.IsWebViewHostProcess(w.ProcessName));
        if (webViewListed && capture is not null && capture.IsCaptured)
        {
            boundProcessName.Should().NotBeNull();
            if (!WhatsAppWindowTitles.IsWebViewHostProcess(boundProcessName!))
            {
                Console.WriteLine(
                    $"WebView bind note: listed WebView2 but bound to '{boundProcessName}' — non-fatal on some layouts.");
            }
        }
    }
}
