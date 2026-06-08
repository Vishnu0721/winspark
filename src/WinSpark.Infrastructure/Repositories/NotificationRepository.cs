using Microsoft.Data.Sqlite;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Infrastructure.Repositories;

public sealed class NotificationRepository : INotificationRepository, IRetentionCapableRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public NotificationRepository(SqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> InsertAsync(NotificationEntity notification, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Notifications (ApplicationName, Title, Message, AppUserModelId, NotificationId, ReceivedAtUtc)
            VALUES ($app, $title, $message, $aumid, $nid, $received);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$app", notification.ApplicationName);
        command.Parameters.AddWithValue("$title", notification.Title);
        command.Parameters.AddWithValue("$message", notification.Message);
        command.Parameters.AddWithValue("$aumid", notification.AppUserModelId);
        command.Parameters.AddWithValue("$nid", notification.NotificationId);
        command.Parameters.AddWithValue("$received", notification.ReceivedAtUtc.ToString("O"));

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<NotificationEntity>> GetRecentAsync(int count = 100, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ApplicationName, Title, Message, AppUserModelId, NotificationId, ReceivedAtUtc
            FROM Notifications ORDER BY ReceivedAtUtc DESC LIMIT $count;
            """;
        command.Parameters.AddWithValue("$count", count);

        var list = new List<NotificationEntity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new NotificationEntity
            {
                Id = reader.GetInt64(0),
                ApplicationName = reader.GetString(1),
                Title = reader.GetString(2),
                Message = reader.GetString(3),
                AppUserModelId = reader.GetString(4),
                NotificationId = reader.GetString(5),
                ReceivedAtUtc = DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    public async Task<bool> ExistsAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM Notifications WHERE NotificationId = $nid LIMIT 1;";
        command.Parameters.AddWithValue("$nid", notificationId);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<int> DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await RetentionRepositoryExtensions.DeleteOlderThanAsync(connection, "Notifications", "ReceivedAtUtc", cutoffUtc, cancellationToken).ConfigureAwait(false);
    }
}
