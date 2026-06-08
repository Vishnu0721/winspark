using Microsoft.Data.Sqlite;

namespace WinSpark.Infrastructure.Repositories;

internal static class RetentionRepositoryExtensions
{
    public static async Task<int> DeleteOlderThanAsync(SqliteConnection connection, string tableName, string timestampColumn, DateTime cutoffUtc, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM {tableName} WHERE {timestampColumn} < $cutoff;";
        command.Parameters.AddWithValue("$cutoff", cutoffUtc.ToString("O"));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
