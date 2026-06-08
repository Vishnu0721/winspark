using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ApplicationProfileRepository : IApplicationProfileRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ApplicationProfileRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> UpsertAsync(ApplicationProfileEntity profile, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ApplicationProfiles
            (ProcessName, FriendlyName, ExecutablePath, ProcessInformationJson, DetectedControlsJson,
             DetectedPatternsJson, SupportedActionsJson, AutomationCapabilitiesJson, ProfiledAtUtc, UpdatedAtUtc)
            VALUES ($process, $friendly, $path, $procInfo, $controls, $patterns, $actions, $capabilities, $profiled, $updated)
            ON CONFLICT(ProcessName) DO UPDATE SET
                FriendlyName = excluded.FriendlyName,
                ExecutablePath = excluded.ExecutablePath,
                ProcessInformationJson = excluded.ProcessInformationJson,
                DetectedControlsJson = excluded.DetectedControlsJson,
                DetectedPatternsJson = excluded.DetectedPatternsJson,
                SupportedActionsJson = excluded.SupportedActionsJson,
                AutomationCapabilitiesJson = excluded.AutomationCapabilitiesJson,
                ProfiledAtUtc = excluded.ProfiledAtUtc,
                UpdatedAtUtc = excluded.UpdatedAtUtc
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$process", profile.ProcessName);
        command.Parameters.AddWithValue("$friendly", profile.FriendlyName);
        command.Parameters.AddWithValue("$path", profile.ExecutablePath);
        command.Parameters.AddWithValue("$procInfo", profile.ProcessInformationJson);
        command.Parameters.AddWithValue("$controls", profile.DetectedControlsJson);
        command.Parameters.AddWithValue("$patterns", profile.DetectedPatternsJson);
        command.Parameters.AddWithValue("$actions", profile.SupportedActionsJson);
        command.Parameters.AddWithValue("$capabilities", profile.AutomationCapabilitiesJson);
        command.Parameters.AddWithValue("$profiled", profile.ProfiledAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", profile.UpdatedAtUtc.ToString("O"));

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<ApplicationProfileEntity?> GetByProcessNameAsync(string processName, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ProcessName, FriendlyName, ExecutablePath, ProcessInformationJson, DetectedControlsJson,
                   DetectedPatternsJson, SupportedActionsJson, AutomationCapabilitiesJson, ProfiledAtUtc, UpdatedAtUtc
            FROM ApplicationProfiles WHERE ProcessName = $process LIMIT 1;
            """;
        command.Parameters.AddWithValue("$process", processName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<ApplicationProfileEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ProcessName, FriendlyName, ExecutablePath, ProcessInformationJson, DetectedControlsJson,
                   DetectedPatternsJson, SupportedActionsJson, AutomationCapabilitiesJson, ProfiledAtUtc, UpdatedAtUtc
            FROM ApplicationProfiles ORDER BY UpdatedAtUtc DESC;
            """;
        var list = new List<ApplicationProfileEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(Map(reader));
        return list;
    }

    private static ApplicationProfileEntity Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        ProcessName = reader.GetString(1),
        FriendlyName = reader.GetString(2),
        ExecutablePath = reader.GetString(3),
        ProcessInformationJson = reader.GetString(4),
        DetectedControlsJson = reader.GetString(5),
        DetectedPatternsJson = reader.GetString(6),
        SupportedActionsJson = reader.GetString(7),
        AutomationCapabilitiesJson = reader.GetString(8),
        ProfiledAtUtc = DateTime.Parse(reader.GetString(9), null, System.Globalization.DateTimeStyles.RoundtripKind),
        UpdatedAtUtc = DateTime.Parse(reader.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
