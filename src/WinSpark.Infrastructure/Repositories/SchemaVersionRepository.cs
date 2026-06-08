using Microsoft.Data.Sqlite;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class SchemaVersionRepository : ISchemaVersionRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SchemaVersionRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<int> GetCurrentVersionAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaVersions;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result);
    }

    public async Task SetVersionAsync(int version, string description, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO SchemaVersions (Version, Description, AppliedAtUtc)
            VALUES ($version, $description, $appliedAt);
            """;
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$description", description);
        command.Parameters.AddWithValue("$appliedAt", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SchemaVersionRecord>> GetHistoryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Version, Description, AppliedAtUtc FROM SchemaVersions ORDER BY Version;";
        var list = new List<SchemaVersionRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new SchemaVersionRecord
            {
                Version = reader.GetInt32(0),
                Description = reader.GetString(1),
                AppliedAtUtc = DateTime.Parse(reader.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }
}
