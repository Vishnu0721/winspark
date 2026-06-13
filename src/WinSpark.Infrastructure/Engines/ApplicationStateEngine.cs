using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Application;

namespace WinSpark.Infrastructure.Engines;

public sealed class ApplicationStateEngine : IApplicationStateEngine
{
    private static readonly string[] MonitoredApps = ["WhatsApp", "OUTLOOK", "Teams", "Slack"];

    private readonly IWindowDiscoveryEngine _discoveryEngine;
    private readonly IApplicationConnectorRegistry _connectorRegistry;
    private readonly IApplicationStateRepository _stateRepository;
    private readonly ILogger<ApplicationStateEngine> _logger;
    private readonly Dictionary<string, DateTime> _lastCapture = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan CaptureInterval = TimeSpan.FromSeconds(3);

    public ApplicationStateEngine(
        IWindowDiscoveryEngine discoveryEngine,
        IApplicationConnectorRegistry connectorRegistry,
        IApplicationStateRepository stateRepository,
        ILogger<ApplicationStateEngine> logger)
    {
        _discoveryEngine = discoveryEngine;
        _connectorRegistry = connectorRegistry;
        _stateRepository = stateRepository;
        _logger = logger;
    }

    public async Task<ApplicationStateSnapshot?> CaptureStateAsync(string appName, CancellationToken cancellationToken = default)
    {
        await _discoveryEngine.DiscoverAsync(cancellationToken).ConfigureAwait(false);

        var connector = _connectorRegistry.GetConnectors()
            .FirstOrDefault(c => c.Platform.Equals(appName, StringComparison.OrdinalIgnoreCase) ||
                                 c.ConnectorId.Equals(appName, StringComparison.OrdinalIgnoreCase));

        if (connector is not null && connector.IsAvailable)
        {
            try
            {
                var connectorState = await connector.GetStateAsync(cancellationToken).ConfigureAwait(false);
                var version = await _stateRepository.GetNextVersionAsync(appName, cancellationToken).ConfigureAwait(false);
                var properties = connectorState.Properties.ToDictionary(
                    kvp => kvp.Key,
                    kvp => (object)kvp.Value);

                var snapshot = new ApplicationStateSnapshot
                {
                    AppName = appName,
                    Platform = connectorState.Platform,
                    State = connectorState.Summary,
                    Version = version,
                    Properties = properties,
                    CapturedAtUtc = DateTime.UtcNow
                };

                await PersistAsync(snapshot, cancellationToken).ConfigureAwait(false);
                return snapshot;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Connector state capture failed for {AppName}", appName);
            }
        }

        var window = _discoveryEngine.CurrentSnapshot?.Windows
            .FirstOrDefault(w => w.ProcessName.Equals(appName, StringComparison.OrdinalIgnoreCase) ||
                                 w.FriendlyName.Contains(appName, StringComparison.OrdinalIgnoreCase));

        if (window is null)
            return null;

        var fallbackVersion = await _stateRepository.GetNextVersionAsync(appName, cancellationToken).ConfigureAwait(false);
        var fallback = new ApplicationStateSnapshot
        {
            AppName = appName,
            Platform = window.ProcessName,
            State = window.IsActive ? "Window Active" : "Window Open",
            Version = fallbackVersion,
            Properties = new Dictionary<string, object>
            {
                ["WindowTitle"] = window.Title,
                ["IsActive"] = window.IsActive,
                ["ProcessName"] = window.ProcessName
            },
            CapturedAtUtc = DateTime.UtcNow
        };

        await PersistAsync(fallback, cancellationToken).ConfigureAwait(false);
        return fallback;
    }

    public async Task<ApplicationStateSnapshot?> GetLatestStateAsync(string appName, CancellationToken cancellationToken = default)
    {
        var entity = await _stateRepository.GetLatestAsync(appName, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return null;

        var properties = ParseStateProperties(entity.StateJson);

        return new ApplicationStateSnapshot
        {
            AppName = entity.AppName,
            Platform = entity.Platform,
            State = properties.TryGetValue("State", out var state) ? state?.ToString() ?? entity.StateJson : entity.StateJson,
            Version = entity.Version,
            Properties = properties,
            CapturedAtUtc = entity.CapturedAtUtc
        };
    }

    public async Task ProcessSnapshotUpdateAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _discoveryEngine.CurrentSnapshot;
        if (snapshot is null)
            return;

        var activeApps = snapshot.Windows
            .Where(w => w.IsActive)
            .Select(w => w.ProcessName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => MonitoredApps.Any(m => p.Contains(m, StringComparison.OrdinalIgnoreCase)));

        foreach (var app in activeApps)
        {
            if (_lastCapture.TryGetValue(app, out var last) && DateTime.UtcNow - last < CaptureInterval)
                continue;

            await CaptureStateAsync(app, cancellationToken).ConfigureAwait(false);
            _lastCapture[app] = DateTime.UtcNow;
        }
    }

    private static Dictionary<string, object> ParseStateProperties(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new Dictionary<string, object>();

            var dict = new Dictionary<string, object>();
            foreach (var prop in doc.RootElement.EnumerateObject())
                dict[prop.Name] = prop.Value.ToString();
            return dict;
        }
        catch
        {
            return new Dictionary<string, object>();
        }
    }

    private async Task PersistAsync(ApplicationStateSnapshot snapshot, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["State"] = snapshot.State,
            ["Properties"] = snapshot.Properties
        });

        await _stateRepository.InsertAsync(new ApplicationStateEntity
        {
            AppName = snapshot.AppName,
            Platform = snapshot.Platform,
            Version = snapshot.Version,
            StateJson = json,
            CapturedAtUtc = snapshot.CapturedAtUtc
        }, cancellationToken).ConfigureAwait(false);
    }
}
