using System.Text.Json;
using Microsoft.Data.Sqlite;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Data;

namespace WinSpark.Infrastructure.Services;

public sealed class ManualValidationService : IManualValidationService
{
    private readonly IConnectorValidationRepository _validationRepository;
    private readonly SqliteConnectionFactory _connectionFactory;

    public ManualValidationService(
        IConnectorValidationRepository validationRepository,
        SqliteConnectionFactory connectionFactory)
    {
        _validationRepository = validationRepository;
        _connectionFactory = connectionFactory;
    }

    public async Task<ManualValidationComparison> SubmitChecklistAsync(
        ManualValidationChecklist operatorChecklist,
        string? runId = null,
        CancellationToken cancellationToken = default)
    {
        var system = await BuildSystemChecklistAsync(runId, cancellationToken).ConfigureAwait(false);
        var discrepancies = new List<string>();

        Compare(discrepancies, "Message Read", operatorChecklist.MessageRead, system.MessageRead);
        Compare(discrepancies, "Input Found", operatorChecklist.InputFound, system.InputFound);
        Compare(discrepancies, "Text Inserted", operatorChecklist.TextInserted, system.TextInserted);
        Compare(discrepancies, "Message Sent", operatorChecklist.MessageSent, system.MessageSent);
        Compare(discrepancies, "Verification Passed", operatorChecklist.VerificationPassed, system.VerificationPassed);

        var sessionId = Guid.NewGuid().ToString("N");
        var comparison = new ManualValidationComparison
        {
            SessionId = sessionId,
            RunId = runId,
            Operator = operatorChecklist,
            System = system,
            Discrepancies = discrepancies,
            Summary = discrepancies.Count == 0
                ? "Operator and system results match."
                : $"{discrepancies.Count} discrepancy(ies) — system may be reporting false positives.",
            CreatedAtUtc = DateTime.UtcNow
        };

        await PersistAsync(comparison, cancellationToken).ConfigureAwait(false);
        return comparison;
    }

    public async Task<ManualValidationComparison?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SessionId, RunId, OperatorMessageRead, OperatorInputFound, OperatorTextInserted,
                   OperatorMessageSent, OperatorVerificationPassed, SystemMessageRead, SystemInputFound,
                   SystemTextInserted, SystemMessageSent, SystemVerificationPassed, DiscrepancyJson, Summary, CreatedAtUtc
            FROM ManualValidationSessions ORDER BY CreatedAtUtc DESC LIMIT 1;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;

        var discrepancies = JsonSerializer.Deserialize<List<string>>(reader.GetString(12)) ?? [];
        return new ManualValidationComparison
        {
            SessionId = reader.GetString(0),
            RunId = reader.IsDBNull(1) ? null : reader.GetString(1),
            Operator = new ManualValidationChecklist
            {
                MessageRead = reader.GetInt64(2) == 1,
                InputFound = reader.GetInt64(3) == 1,
                TextInserted = reader.GetInt64(4) == 1,
                MessageSent = reader.GetInt64(5) == 1,
                VerificationPassed = reader.GetInt64(6) == 1
            },
            System = new ManualValidationChecklist
            {
                MessageRead = reader.GetInt64(7) == 1,
                InputFound = reader.GetInt64(8) == 1,
                TextInserted = reader.GetInt64(9) == 1,
                MessageSent = reader.GetInt64(10) == 1,
                VerificationPassed = reader.GetInt64(11) == 1
            },
            Discrepancies = discrepancies,
            Summary = reader.GetString(13),
            CreatedAtUtc = DateTime.Parse(reader.GetString(14), null, System.Globalization.DateTimeStyles.RoundtripKind)
        };
    }

    private async Task<ManualValidationChecklist> BuildSystemChecklistAsync(string? runId, CancellationToken cancellationToken)
    {
        IReadOnlyList<Domain.Entities.ConnectorValidationResultEntity> steps;
        if (!string.IsNullOrWhiteSpace(runId))
            steps = await _validationRepository.GetByRunIdAsync(runId, cancellationToken).ConfigureAwait(false);
        else
            steps = await _validationRepository.GetRecentAsync(limit: 20, cancellationToken: cancellationToken).ConfigureAwait(false);

        bool ProvenFor(string testName) =>
            steps.Any(s => s.TestName.Equals(testName, StringComparison.OrdinalIgnoreCase) && s.ProvenSuccess);

        return new ManualValidationChecklist
        {
            MessageRead = ProvenFor("Read Messages"),
            InputFound = ProvenFor("Find Input Box"),
            TextInserted = ProvenFor("Insert Message"),
            MessageSent = ProvenFor("Send Message"),
            VerificationPassed = ProvenFor("Verify Message")
        };
    }

    private static void Compare(List<string> discrepancies, string label, bool operatorValue, bool systemValue)
    {
        if (operatorValue != systemValue)
            discrepancies.Add($"{label}: operator={operatorValue}, system={systemValue}");
    }

    private async Task PersistAsync(ManualValidationComparison comparison, CancellationToken cancellationToken)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ManualValidationSessions
                (SessionId, RunId, OperatorMessageRead, OperatorInputFound, OperatorTextInserted,
                 OperatorMessageSent, OperatorVerificationPassed, SystemMessageRead, SystemInputFound,
                 SystemTextInserted, SystemMessageSent, SystemVerificationPassed, DiscrepancyJson, Summary, CreatedAtUtc)
            VALUES ($sid, $runId, $omr, $oif, $oti, $oms, $ovp, $smr, $sif, $sti, $sms, $svp, $disc, $summary, $created);
            """;
        command.Parameters.AddWithValue("$sid", comparison.SessionId);
        command.Parameters.AddWithValue("$runId", (object?)comparison.RunId ?? DBNull.Value);
        command.Parameters.AddWithValue("$omr", comparison.Operator.MessageRead ? 1 : 0);
        command.Parameters.AddWithValue("$oif", comparison.Operator.InputFound ? 1 : 0);
        command.Parameters.AddWithValue("$oti", comparison.Operator.TextInserted ? 1 : 0);
        command.Parameters.AddWithValue("$oms", comparison.Operator.MessageSent ? 1 : 0);
        command.Parameters.AddWithValue("$ovp", comparison.Operator.VerificationPassed ? 1 : 0);
        command.Parameters.AddWithValue("$smr", comparison.System.MessageRead ? 1 : 0);
        command.Parameters.AddWithValue("$sif", comparison.System.InputFound ? 1 : 0);
        command.Parameters.AddWithValue("$sti", comparison.System.TextInserted ? 1 : 0);
        command.Parameters.AddWithValue("$sms", comparison.System.MessageSent ? 1 : 0);
        command.Parameters.AddWithValue("$svp", comparison.System.VerificationPassed ? 1 : 0);
        command.Parameters.AddWithValue("$disc", JsonSerializer.Serialize(comparison.Discrepancies));
        command.Parameters.AddWithValue("$summary", comparison.Summary);
        command.Parameters.AddWithValue("$created", comparison.CreatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
