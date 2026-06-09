using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class ApplicationAgentRepository : IApplicationAgentRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    public ApplicationAgentRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> UpsertAsync(ApplicationAgentEntity agent, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ApplicationAgents (AgentId, DisplayName, Version, PackageId, SupportedProcessesJson, CapabilitiesJson, IsEnabled, IsBuiltIn, InstalledAtUtc, UpdatedAtUtc)
            VALUES ($id, $name, $ver, $pkg, $proc, $cap, $enabled, $builtin, $installed, $updated)
            ON CONFLICT(AgentId) DO UPDATE SET DisplayName=excluded.DisplayName, Version=excluded.Version, SupportedProcessesJson=excluded.SupportedProcessesJson,
                CapabilitiesJson=excluded.CapabilitiesJson, IsEnabled=excluded.IsEnabled, UpdatedAtUtc=excluded.UpdatedAtUtc
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", agent.AgentId);
        command.Parameters.AddWithValue("$name", agent.DisplayName);
        command.Parameters.AddWithValue("$ver", agent.Version);
        command.Parameters.AddWithValue("$pkg", agent.PackageId);
        command.Parameters.AddWithValue("$proc", agent.SupportedProcessesJson);
        command.Parameters.AddWithValue("$cap", agent.CapabilitiesJson);
        command.Parameters.AddWithValue("$enabled", agent.IsEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$builtin", agent.IsBuiltIn ? 1 : 0);
        command.Parameters.AddWithValue("$installed", agent.InstalledAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", agent.UpdatedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<ApplicationAgentEntity?> GetByAgentIdAsync(string agentId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, AgentId, DisplayName, Version, PackageId, SupportedProcessesJson, CapabilitiesJson, IsEnabled, IsBuiltIn, InstalledAtUtc, UpdatedAtUtc FROM ApplicationAgents WHERE AgentId=$id LIMIT 1;";
        command.Parameters.AddWithValue("$id", agentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<ApplicationAgentEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, AgentId, DisplayName, Version, PackageId, SupportedProcessesJson, CapabilitiesJson, IsEnabled, IsBuiltIn, InstalledAtUtc, UpdatedAtUtc FROM ApplicationAgents ORDER BY DisplayName;";
        var list = new List<ApplicationAgentEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add(Map(reader));
        return list;
    }

    private static ApplicationAgentEntity Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), AgentId = r.GetString(1), DisplayName = r.GetString(2), Version = r.GetString(3),
        PackageId = r.GetString(4), SupportedProcessesJson = r.GetString(5), CapabilitiesJson = r.GetString(6),
        IsEnabled = r.GetInt64(7) == 1, IsBuiltIn = r.GetInt64(8) == 1,
        InstalledAtUtc = DateTime.Parse(r.GetString(9), null, System.Globalization.DateTimeStyles.RoundtripKind),
        UpdatedAtUtc = DateTime.Parse(r.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
