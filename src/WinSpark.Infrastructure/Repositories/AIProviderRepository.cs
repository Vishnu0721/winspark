using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AIProviderRepository : IAIProviderRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AIProviderRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> UpsertAsync(AIProviderEntity provider, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AIProviders
            (ProviderId, DisplayName, ProviderKind, IsEnabled, IsPrimary, ApiKeyEncrypted, BaseUrl, DefaultModel, Priority, CreatedAtUtc, UpdatedAtUtc)
            VALUES ($id, $name, $kind, $enabled, $primary, $key, $url, $model, $priority, $created, $updated)
            ON CONFLICT(ProviderId) DO UPDATE SET
                DisplayName = excluded.DisplayName,
                ProviderKind = excluded.ProviderKind,
                IsEnabled = excluded.IsEnabled,
                IsPrimary = excluded.IsPrimary,
                ApiKeyEncrypted = CASE WHEN excluded.ApiKeyEncrypted != '' THEN excluded.ApiKeyEncrypted ELSE AIProviders.ApiKeyEncrypted END,
                BaseUrl = excluded.BaseUrl,
                DefaultModel = excluded.DefaultModel,
                Priority = excluded.Priority,
                UpdatedAtUtc = excluded.UpdatedAtUtc
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$id", provider.ProviderId);
        command.Parameters.AddWithValue("$name", provider.DisplayName);
        command.Parameters.AddWithValue("$kind", provider.ProviderKind);
        command.Parameters.AddWithValue("$enabled", provider.IsEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$primary", provider.IsPrimary ? 1 : 0);
        command.Parameters.AddWithValue("$key", provider.ApiKeyEncrypted);
        command.Parameters.AddWithValue("$url", provider.BaseUrl);
        command.Parameters.AddWithValue("$model", provider.DefaultModel);
        command.Parameters.AddWithValue("$priority", provider.Priority);
        command.Parameters.AddWithValue("$created", provider.CreatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", provider.UpdatedAtUtc.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<AIProviderEntity?> GetByProviderIdAsync(string providerId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ProviderId, DisplayName, ProviderKind, IsEnabled, IsPrimary, ApiKeyEncrypted, BaseUrl, DefaultModel, Priority, CreatedAtUtc, UpdatedAtUtc FROM AIProviders WHERE ProviderId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", providerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<AIProviderEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ProviderId, DisplayName, ProviderKind, IsEnabled, IsPrimary, ApiKeyEncrypted, BaseUrl, DefaultModel, Priority, CreatedAtUtc, UpdatedAtUtc FROM AIProviders ORDER BY Priority;";
        var list = new List<AIProviderEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(Map(reader));
        return list;
    }

    public async Task<AIProviderEntity?> GetPrimaryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ProviderId, DisplayName, ProviderKind, IsEnabled, IsPrimary, ApiKeyEncrypted, BaseUrl, DefaultModel, Priority, CreatedAtUtc, UpdatedAtUtc FROM AIProviders WHERE IsPrimary = 1 AND IsEnabled = 1 ORDER BY Priority LIMIT 1;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    private static AIProviderEntity Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        ProviderId = reader.GetString(1),
        DisplayName = reader.GetString(2),
        ProviderKind = reader.GetString(3),
        IsEnabled = reader.GetInt64(4) == 1,
        IsPrimary = reader.GetInt64(5) == 1,
        ApiKeyEncrypted = reader.GetString(6),
        BaseUrl = reader.GetString(7),
        DefaultModel = reader.GetString(8),
        Priority = (int)reader.GetInt64(9),
        CreatedAtUtc = DateTime.Parse(reader.GetString(10), null, System.Globalization.DateTimeStyles.RoundtripKind),
        UpdatedAtUtc = DateTime.Parse(reader.GetString(11), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
