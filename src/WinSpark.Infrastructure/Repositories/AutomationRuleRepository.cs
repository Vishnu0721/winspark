using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Repositories;

public sealed class AutomationRuleRepository : IAutomationRuleRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AutomationRuleRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(AutomationRuleEntity rule, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AutomationRules (Name, Description, IsEnabled, TriggerTypeId, TriggerConfigJson, ConditionsJson, ActionsJson, CreatedAtUtc, UpdatedAtUtc)
            VALUES ($name, $description, $enabled, $triggerType, $triggerConfig, $conditions, $actions, $created, $updated);
            SELECT last_insert_rowid();
            """;
        BindRule(command, rule);
        command.Parameters.AddWithValue("$created", rule.CreatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$updated", rule.UpdatedAtUtc.ToString("O"));

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task UpdateAsync(AutomationRuleEntity rule, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AutomationRules SET
                Name = $name, Description = $description, IsEnabled = $enabled,
                TriggerTypeId = $triggerType, TriggerConfigJson = $triggerConfig,
                ConditionsJson = $conditions, ActionsJson = $actions, UpdatedAtUtc = $updated
            WHERE Id = $id;
            """;
        BindRule(command, rule);
        command.Parameters.AddWithValue("$id", rule.Id);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM AutomationRules WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AutomationRuleEntity?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Description, IsEnabled, TriggerTypeId, TriggerConfigJson, ConditionsJson, ActionsJson, CreatedAtUtc, UpdatedAtUtc FROM AutomationRules WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<AutomationRuleEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Description, IsEnabled, TriggerTypeId, TriggerConfigJson, ConditionsJson, ActionsJson, CreatedAtUtc, UpdatedAtUtc FROM AutomationRules ORDER BY Name;";
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AutomationRuleEntity>> GetEnabledAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Description, IsEnabled, TriggerTypeId, TriggerConfigJson, ConditionsJson, ActionsJson, CreatedAtUtc, UpdatedAtUtc FROM AutomationRules WHERE IsEnabled = 1 ORDER BY Name;";
        return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetEnabledAsync(long id, bool enabled, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE AutomationRules SET IsEnabled = $enabled, UpdatedAtUtc = $updated WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindRule(SqliteCommand command, AutomationRuleEntity rule)
    {
        command.Parameters.AddWithValue("$name", rule.Name);
        command.Parameters.AddWithValue("$description", rule.Description);
        command.Parameters.AddWithValue("$enabled", rule.IsEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$triggerType", rule.TriggerTypeId);
        command.Parameters.AddWithValue("$triggerConfig", rule.TriggerConfigJson);
        command.Parameters.AddWithValue("$conditions", rule.ConditionsJson);
        command.Parameters.AddWithValue("$actions", rule.ActionsJson);
    }

    private static async Task<IReadOnlyList<AutomationRuleEntity>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var list = new List<AutomationRuleEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(Map(reader));
        return list;
    }

    private static AutomationRuleEntity Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Name = reader.GetString(1),
        Description = reader.GetString(2),
        IsEnabled = reader.GetInt32(3) == 1,
        TriggerTypeId = reader.GetString(4),
        TriggerConfigJson = reader.GetString(5),
        ConditionsJson = reader.GetString(6),
        ActionsJson = reader.GetString(7),
        CreatedAtUtc = DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind),
        UpdatedAtUtc = DateTime.Parse(reader.GetString(9), null, System.Globalization.DateTimeStyles.RoundtripKind)
    };
}
