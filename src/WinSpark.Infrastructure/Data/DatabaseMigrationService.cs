using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.Infrastructure.Data;

public sealed class DatabaseMigrationService
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly ISchemaVersionRepository _schemaVersion;
    private readonly ILogger<DatabaseMigrationService> _logger;

    public DatabaseMigrationService(
        SqliteConnectionFactory connectionFactory,
        ISchemaVersionRepository schemaVersion,
        ILogger<DatabaseMigrationService> logger)
    {
        _connectionFactory = connectionFactory;
        _schemaVersion = schemaVersion;
        _logger = logger;
    }

    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await _connectionFactory.InitializeDatabasePragmasAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS SchemaVersions (
                Version INTEGER PRIMARY KEY,
                Description TEXT NOT NULL,
                AppliedAtUtc TEXT NOT NULL
            );
            """, cancellationToken).ConfigureAwait(false);

        var current = await _schemaVersion.GetCurrentVersionAsync(cancellationToken).ConfigureAwait(false);

        if (current < 1)
            await ApplyMigration1Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 2)
            await ApplyMigration2Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 3)
            await ApplyMigration3Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 4)
            await ApplyMigration4Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 5)
            await ApplyMigration5Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 6)
            await ApplyMigration6Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 7)
            await ApplyMigration7Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 8)
            await ApplyMigration8Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 9)
            await ApplyMigration9Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 10)
            await ApplyMigration10Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 11)
            await ApplyMigration11Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 12)
            await ApplyMigration12Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 13)
            await ApplyMigration13Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 14)
            await ApplyMigration14Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 15)
            await ApplyMigration15Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 16)
            await ApplyMigration16Async(connection, cancellationToken).ConfigureAwait(false);

        if (current < 17)
            await ApplyMigration17Async(connection, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Database schema at version {Version}", WinSparkConstants.SchemaVersion);
    }

    private async Task ApplyMigration1Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 1: baseline schema marker");
        await _schemaVersion.SetVersionAsync(1, "Phase-1/2 baseline tables", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration2Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 2: retention indexes and dead letter table");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS EventBusDeadLetters (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EventType TEXT NOT NULL,
                HandlerName TEXT NOT NULL,
                ErrorMessage TEXT NOT NULL,
                OccurredAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_EventBusDeadLetters_OccurredAtUtc ON EventBusDeadLetters(OccurredAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_Logs_TimestampUtc_Retention ON Logs(TimestampUtc);
            CREATE INDEX IF NOT EXISTS IX_Events_OccurredAtUtc_Retention ON Events(OccurredAtUtc);
            CREATE INDEX IF NOT EXISTS IX_Notifications_ReceivedAtUtc_Retention ON Notifications(ReceivedAtUtc);
            CREATE INDEX IF NOT EXISTS IX_AutomationAuditTrail_ExecutedAtUtc_Retention ON AutomationAuditTrail(ExecutedAtUtc);
            CREATE INDEX IF NOT EXISTS IX_ApplicationSnapshots_CapturedAtUtc_Retention ON ApplicationSnapshots(CapturedAtUtc);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(2, "Retention indexes and dead letter store", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration3Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 3: Phase-3 AI tables");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS AIProviders (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProviderId TEXT NOT NULL UNIQUE,
                DisplayName TEXT NOT NULL,
                ProviderKind TEXT NOT NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 0,
                IsPrimary INTEGER NOT NULL DEFAULT 0,
                ApiKeyEncrypted TEXT NOT NULL DEFAULT '',
                BaseUrl TEXT NOT NULL DEFAULT '',
                DefaultModel TEXT NOT NULL DEFAULT '',
                Priority INTEGER NOT NULL DEFAULT 99,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS AIUsage (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProviderId TEXT NOT NULL,
                Model TEXT NOT NULL,
                Operation TEXT NOT NULL,
                PromptTokens INTEGER NOT NULL DEFAULT 0,
                CompletionTokens INTEGER NOT NULL DEFAULT 0,
                EstimatedCostUsd REAL NOT NULL DEFAULT 0,
                Success INTEGER NOT NULL DEFAULT 1,
                ErrorMessage TEXT,
                OccurredAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AIUsage_OccurredAtUtc ON AIUsage(OccurredAtUtc DESC);
            CREATE TABLE IF NOT EXISTS AIConversations (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SessionId TEXT NOT NULL,
                Role TEXT NOT NULL,
                Content TEXT NOT NULL,
                ProviderId TEXT NOT NULL DEFAULT '',
                Model TEXT NOT NULL DEFAULT '',
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AIConversations_SessionId ON AIConversations(SessionId, CreatedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS AIMemory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                MemoryKind TEXT NOT NULL,
                Key TEXT NOT NULL,
                ContentJson TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                UNIQUE(MemoryKind, Key)
            );
            CREATE TABLE IF NOT EXISTS Recommendations (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RecommendationId TEXT NOT NULL UNIQUE,
                Category TEXT NOT NULL,
                Title TEXT NOT NULL,
                Description TEXT NOT NULL,
                Confidence REAL NOT NULL DEFAULT 0,
                SuggestedRuleJson TEXT,
                IsDismissed INTEGER NOT NULL DEFAULT 0,
                IsAccepted INTEGER NOT NULL DEFAULT 0,
                GeneratedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ContextSnapshots (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SnapshotId TEXT NOT NULL UNIQUE,
                ContextJson TEXT NOT NULL,
                Summary TEXT NOT NULL DEFAULT '',
                ActiveProcessName TEXT NOT NULL DEFAULT '',
                CapturedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ContextSnapshots_CapturedAtUtc ON ContextSnapshots(CapturedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS IntentHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                OriginalInput TEXT NOT NULL,
                InterpretedIntent TEXT NOT NULL,
                DraftRuleJson TEXT,
                WasApproved INTEGER NOT NULL DEFAULT 0,
                WasRejected INTEGER NOT NULL DEFAULT 0,
                ProcessedAtUtc TEXT NOT NULL
            );
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(3, "Phase-3 AI intelligence tables", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration4Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 4: Phase-4 application agent tables");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS ApplicationAgents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                AgentId TEXT NOT NULL UNIQUE,
                DisplayName TEXT NOT NULL,
                Version TEXT NOT NULL DEFAULT '1.0.0',
                PackageId TEXT NOT NULL DEFAULT '',
                SupportedProcessesJson TEXT NOT NULL DEFAULT '[]',
                CapabilitiesJson TEXT NOT NULL DEFAULT '{}',
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                IsBuiltIn INTEGER NOT NULL DEFAULT 0,
                InstalledAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS AgentRecommendations (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RecommendationId TEXT NOT NULL UNIQUE,
                AgentId TEXT NOT NULL,
                Category TEXT NOT NULL,
                Title TEXT NOT NULL,
                Description TEXT NOT NULL,
                Confidence REAL NOT NULL DEFAULT 0,
                IsDismissed INTEGER NOT NULL DEFAULT 0,
                GeneratedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AgentRecommendations_AgentId ON AgentRecommendations(AgentId);
            CREATE TABLE IF NOT EXISTS DetectedWorkflows (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                WorkflowId TEXT NOT NULL UNIQUE,
                Name TEXT NOT NULL,
                StepsJson TEXT NOT NULL DEFAULT '[]',
                OccurrenceCount INTEGER NOT NULL DEFAULT 1,
                Confidence REAL NOT NULL DEFAULT 0,
                SuggestedAutomationJson TEXT,
                LastDetectedAtUtc TEXT NOT NULL,
                FirstDetectedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS WorkflowPatterns (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                PatternKey TEXT NOT NULL,
                ProcessName TEXT NOT NULL,
                WindowTitle TEXT,
                SequenceIndex INTEGER NOT NULL DEFAULT 0,
                OccurredAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_WorkflowPatterns_OccurredAtUtc ON WorkflowPatterns(OccurredAtUtc DESC);
            CREATE TABLE IF NOT EXISTS AgentMetrics (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                AgentId TEXT NOT NULL,
                MetricName TEXT NOT NULL,
                MetricValue REAL NOT NULL DEFAULT 0,
                RecordedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AgentMetrics_AgentId ON AgentMetrics(AgentId, RecordedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(4, "Phase-4 application agent tables", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration5Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 5: Phase-5 communication agent tables");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS CommunicationContexts (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ContextId TEXT NOT NULL UNIQUE,
                AgentId TEXT NOT NULL,
                Platform TEXT NOT NULL,
                ProcessName TEXT NOT NULL DEFAULT '',
                WindowTitle TEXT NOT NULL DEFAULT '',
                ConversationTitle TEXT NOT NULL DEFAULT '',
                ConversationType TEXT NOT NULL DEFAULT '',
                Summary TEXT NOT NULL DEFAULT '',
                PropertiesJson TEXT NOT NULL DEFAULT '{}',
                UnreadCount INTEGER NOT NULL DEFAULT 0,
                IsActive INTEGER NOT NULL DEFAULT 0,
                CapturedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_CommunicationContexts_CapturedAtUtc ON CommunicationContexts(CapturedAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_CommunicationContexts_AgentId ON CommunicationContexts(AgentId);
            CREATE TABLE IF NOT EXISTS ConversationSummaries (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SummaryId TEXT NOT NULL UNIQUE,
                AgentId TEXT NOT NULL,
                ConversationTitle TEXT NOT NULL DEFAULT '',
                Platform TEXT NOT NULL DEFAULT '',
                Summary TEXT NOT NULL DEFAULT '',
                PriorityScore REAL NOT NULL DEFAULT 0,
                ActionItemsJson TEXT NOT NULL DEFAULT '[]',
                FollowUpsJson TEXT NOT NULL DEFAULT '[]',
                RisksJson TEXT NOT NULL DEFAULT '[]',
                GeneratedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ConversationSummaries_GeneratedAtUtc ON ConversationSummaries(GeneratedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS MeetingInsights (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                InsightId TEXT NOT NULL UNIQUE,
                AgentId TEXT NOT NULL,
                Title TEXT NOT NULL,
                Platform TEXT NOT NULL DEFAULT '',
                ScheduledAtUtc TEXT,
                Status TEXT NOT NULL DEFAULT '',
                InsightType TEXT NOT NULL DEFAULT '',
                Description TEXT NOT NULL DEFAULT '',
                Confidence REAL NOT NULL DEFAULT 0,
                GeneratedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_MeetingInsights_GeneratedAtUtc ON MeetingInsights(GeneratedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS ActionItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ActionItemId TEXT NOT NULL UNIQUE,
                AgentId TEXT NOT NULL,
                SourceConversation TEXT NOT NULL DEFAULT '',
                Title TEXT NOT NULL,
                Description TEXT NOT NULL DEFAULT '',
                ActionType TEXT NOT NULL DEFAULT '',
                DeadlineUtc TEXT,
                RequiresApproval INTEGER NOT NULL DEFAULT 1,
                IsCompleted INTEGER NOT NULL DEFAULT 0,
                ExtractedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ActionItems_ExtractedAtUtc ON ActionItems(ExtractedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS CommunicationRecommendations (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RecommendationId TEXT NOT NULL UNIQUE,
                AgentId TEXT NOT NULL,
                Category TEXT NOT NULL,
                Title TEXT NOT NULL,
                Description TEXT NOT NULL DEFAULT '',
                Confidence REAL NOT NULL DEFAULT 0,
                IsDismissed INTEGER NOT NULL DEFAULT 0,
                GeneratedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_CommunicationRecommendations_AgentId ON CommunicationRecommendations(AgentId);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(5, "Phase-5 communication agent tables", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration6Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 6: AI workflow insights");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS WorkflowInsights (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                InsightId TEXT NOT NULL UNIQUE,
                Name TEXT NOT NULL,
                Description TEXT NOT NULL DEFAULT '',
                Confidence REAL NOT NULL DEFAULT 0,
                StepsJson TEXT NOT NULL DEFAULT '[]',
                FirstSeenUtc TEXT NOT NULL,
                LastSeenUtc TEXT NOT NULL,
                Occurrences INTEGER NOT NULL DEFAULT 1,
                AiReasoning TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_WorkflowInsights_LastSeenUtc ON WorkflowInsights(LastSeenUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(6, "AI workflow insights table", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration7Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 7: Phase-6 automation execution and application state");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS AutomationExecutions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ExecutionId TEXT NOT NULL UNIQUE,
                RuleId INTEGER NOT NULL,
                RuleName TEXT NOT NULL DEFAULT '',
                Source TEXT NOT NULL DEFAULT '',
                Status TEXT NOT NULL DEFAULT 'Pending',
                StartedAtUtc TEXT NOT NULL,
                CompletedAtUtc TEXT,
                Error TEXT,
                VerificationResult TEXT,
                VerificationStatus TEXT NOT NULL DEFAULT 'Unknown',
                ActionResultsJson TEXT NOT NULL DEFAULT '[]'
            );
            CREATE INDEX IF NOT EXISTS IX_AutomationExecutions_StartedAtUtc ON AutomationExecutions(StartedAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_AutomationExecutions_RuleId ON AutomationExecutions(RuleId);
            CREATE TABLE IF NOT EXISTS ApplicationStates (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                StateId TEXT NOT NULL,
                AppName TEXT NOT NULL,
                Platform TEXT NOT NULL DEFAULT '',
                Version INTEGER NOT NULL DEFAULT 1,
                StateJson TEXT NOT NULL,
                CapturedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ApplicationStates_AppName_Captured ON ApplicationStates(AppName, CapturedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS AutomationTimelineEvents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EventId TEXT NOT NULL UNIQUE,
                ExecutionId TEXT,
                RuleId INTEGER,
                Stage TEXT NOT NULL,
                Summary TEXT NOT NULL DEFAULT '',
                DetailsJson TEXT,
                OccurredAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AutomationTimelineEvents_OccurredAtUtc ON AutomationTimelineEvents(OccurredAtUtc DESC);
            CREATE TABLE IF NOT EXISTS AutomationFeedback (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                FeedbackId TEXT NOT NULL UNIQUE,
                FeedbackType TEXT NOT NULL,
                ReferenceId TEXT NOT NULL DEFAULT '',
                Summary TEXT NOT NULL DEFAULT '',
                DetailsJson TEXT,
                RecordedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AutomationFeedback_RecordedAtUtc ON AutomationFeedback(RecordedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(7, "Phase-6 execution, state, timeline, feedback", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration8Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 8: Phase-7 validation, selectors, reliability");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS ConnectorValidationResults (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ResultId TEXT NOT NULL UNIQUE,
                ConnectorId TEXT NOT NULL,
                TestName TEXT NOT NULL,
                Success INTEGER NOT NULL DEFAULT 0,
                FailureReason TEXT,
                ExecutionTimeMs REAL NOT NULL DEFAULT 0,
                RanAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ConnectorValidationResults_ConnectorId ON ConnectorValidationResults(ConnectorId, RanAtUtc DESC);
            CREATE TABLE IF NOT EXISTS ConnectorSelectors (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SelectorId TEXT NOT NULL UNIQUE,
                ConnectorId TEXT NOT NULL,
                ProcessName TEXT NOT NULL DEFAULT '',
                SelectorJson TEXT NOT NULL DEFAULT '{}',
                Confidence REAL NOT NULL DEFAULT 0,
                LastValidatedUtc TEXT,
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ConnectorSelectors_ConnectorId ON ConnectorSelectors(ConnectorId);
            CREATE TABLE IF NOT EXISTS ReliabilityMetricEvents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EventId TEXT NOT NULL UNIQUE,
                MetricKind TEXT NOT NULL,
                ReferenceId TEXT NOT NULL DEFAULT '',
                Summary TEXT NOT NULL DEFAULT '',
                RecordedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ReliabilityMetricEvents_RecordedAtUtc ON ReliabilityMetricEvents(RecordedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, """
            ALTER TABLE AutomationExecutions ADD COLUMN VerificationLevel INTEGER NOT NULL DEFAULT 0;
            """, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, """
            ALTER TABLE AutomationExecutions ADD COLUMN VerificationConfidence REAL NOT NULL DEFAULT 0;
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(8, "Phase-7 validation, selectors, reliability", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration9Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 9: Phase-8 WhatsApp reliability");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS WhatsAppSelectors (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SelectorId TEXT NOT NULL UNIQUE,
                Purpose TEXT NOT NULL,
                SelectorJson TEXT NOT NULL DEFAULT '{}',
                WhatsAppVersion TEXT NOT NULL DEFAULT 'unknown',
                SuccessCount INTEGER NOT NULL DEFAULT 0,
                FailureCount INTEGER NOT NULL DEFAULT 0,
                LastSuccessUtc TEXT,
                Confidence REAL NOT NULL DEFAULT 0.5,
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_WhatsAppSelectors_Purpose ON WhatsAppSelectors(Purpose, Confidence DESC);
            CREATE TABLE IF NOT EXISTS WhatsAppDiagnostics (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DiagnosticId TEXT NOT NULL UNIQUE,
                RunId TEXT NOT NULL,
                TestName TEXT NOT NULL,
                WindowTitle TEXT NOT NULL DEFAULT '',
                TreeSnapshotJson TEXT NOT NULL DEFAULT '{}',
                FailurePoint TEXT NOT NULL DEFAULT '',
                CapturedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_WhatsAppDiagnostics_RunId ON WhatsAppDiagnostics(RunId, CapturedAtUtc DESC);
            CREATE TABLE IF NOT EXISTS WhatsAppStrategyMetrics (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                StrategyName TEXT NOT NULL UNIQUE,
                SuccessCount INTEGER NOT NULL DEFAULT 0,
                FailureCount INTEGER NOT NULL DEFAULT 0,
                LastUsedUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS WhatsAppConnectorAnalytics (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Operation TEXT NOT NULL,
                Success INTEGER NOT NULL,
                StrategyUsed TEXT,
                RecordedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_WhatsAppConnectorAnalytics_Operation ON WhatsAppConnectorAnalytics(Operation, RecordedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await TryAddColumnAsync(connection, "ConnectorValidationResults", "StepStatus", "TEXT NOT NULL DEFAULT 'Pass'", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorValidationResults", "SelectorUsed", "TEXT", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorValidationResults", "StrategyUsed", "TEXT", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorValidationResults", "RunId", "TEXT", cancellationToken);

        await _schemaVersion.SetVersionAsync(9, "Phase-8 WhatsApp reliability", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration10Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 10: Phase-9 unified selectors and reliability");

        await TryAddColumnAsync(connection, "ConnectorSelectors", "Purpose", "TEXT NOT NULL DEFAULT ''", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorSelectors", "SuccessCount", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorSelectors", "FailureCount", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorSelectors", "LastSuccessUtc", "TEXT", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorSelectors", "LastFailureUtc", "TEXT", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorSelectors", "IsActive", "INTEGER NOT NULL DEFAULT 1", cancellationToken);

        await ExecuteAsync(connection, """
            INSERT OR IGNORE INTO ConnectorSelectors
                (SelectorId, ConnectorId, ProcessName, Purpose, SelectorJson, Confidence, SuccessCount, FailureCount, LastSuccessUtc, LastValidatedUtc, IsActive, CreatedAtUtc)
            SELECT
                SelectorId, 'whatsapp', 'WhatsApp', Purpose, SelectorJson, Confidence, SuccessCount, FailureCount, LastSuccessUtc, LastSuccessUtc, 1, CreatedAtUtc
            FROM WhatsAppSelectors;
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(10, "Phase-9 unified selectors and reliability", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration11Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 11: Phase-9.5 evidence-based reliability");

        await TryAddColumnAsync(connection, "ConnectorValidationResults", "EvidenceJson", "TEXT", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorValidationResults", "ProvenSuccess", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await TryAddColumnAsync(connection, "ConnectorValidationResults", "ClaimedSuccess", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await TryAddColumnAsync(connection, "WhatsAppConnectorAnalytics", "EvidenceJson", "TEXT", cancellationToken);
        await TryAddColumnAsync(connection, "WhatsAppConnectorAnalytics", "ProvenSuccess", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await TryAddColumnAsync(connection, "WhatsAppConnectorAnalytics", "ClaimedSuccess", "INTEGER NOT NULL DEFAULT 0", cancellationToken);

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS ManualValidationSessions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SessionId TEXT NOT NULL UNIQUE,
                RunId TEXT,
                OperatorMessageRead INTEGER NOT NULL DEFAULT 0,
                OperatorInputFound INTEGER NOT NULL DEFAULT 0,
                OperatorTextInserted INTEGER NOT NULL DEFAULT 0,
                OperatorMessageSent INTEGER NOT NULL DEFAULT 0,
                OperatorVerificationPassed INTEGER NOT NULL DEFAULT 0,
                SystemMessageRead INTEGER NOT NULL DEFAULT 0,
                SystemInputFound INTEGER NOT NULL DEFAULT 0,
                SystemTextInserted INTEGER NOT NULL DEFAULT 0,
                SystemMessageSent INTEGER NOT NULL DEFAULT 0,
                SystemVerificationPassed INTEGER NOT NULL DEFAULT 0,
                DiscrepancyJson TEXT NOT NULL DEFAULT '[]',
                Summary TEXT NOT NULL DEFAULT '',
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ManualValidationSessions_Created ON ManualValidationSessions(CreatedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(11, "Phase-9.5 evidence-based reliability", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration12Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 12: Phase-9.6 send verification and message tracking");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS MessageTrackingRecords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                TrackingId TEXT NOT NULL UNIQUE,
                ExecutionId TEXT NOT NULL,
                RunId TEXT,
                MessageText TEXT NOT NULL DEFAULT '',
                ChatFingerprintJson TEXT NOT NULL DEFAULT '{}',
                SendMethod TEXT NOT NULL DEFAULT '',
                SentUtc TEXT,
                VerifiedUtc TEXT,
                VerificationConfidence REAL NOT NULL DEFAULT 0,
                ProvenSend INTEGER NOT NULL DEFAULT 0,
                ProvenVerify INTEGER NOT NULL DEFAULT 0,
                EvidenceJson TEXT NOT NULL DEFAULT '{}',
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_MessageTracking_Execution ON MessageTrackingRecords(ExecutionId);
            CREATE INDEX IF NOT EXISTS IX_MessageTracking_Created ON MessageTrackingRecords(CreatedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await TryAddColumnAsync(connection, "WhatsAppConnectorAnalytics", "SendMethod", "TEXT", cancellationToken);
        await TryAddColumnAsync(connection, "WhatsAppConnectorAnalytics", "ExecutionId", "TEXT", cancellationToken);

        await _schemaVersion.SetVersionAsync(12, "Phase-9.6 send verification and message tracking", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration13Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 13: Phase-9A OCR intelligence snapshots");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS OcrSnapshots (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SnapshotId TEXT NOT NULL UNIQUE,
                ImagePath TEXT NOT NULL,
                RecognizedText TEXT NOT NULL DEFAULT '',
                Confidence REAL NOT NULL DEFAULT 0,
                ChatName TEXT NOT NULL DEFAULT '',
                WindowHandle INTEGER NOT NULL DEFAULT 0,
                CapturedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_OcrSnapshots_Captured ON OcrSnapshots(CapturedAtUtc DESC);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(13, "Phase-9A OCR intelligence snapshots", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration14Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 14: Phase-9D.1 conversation reply analytics");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS ConversationReplyAnalytics (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EventId TEXT NOT NULL UNIQUE,
                ChatName TEXT NOT NULL,
                EventType TEXT NOT NULL,
                OriginalReply TEXT,
                FinalReply TEXT,
                LatestMessage TEXT,
                Intent TEXT,
                IsDuplicate INTEGER NOT NULL DEFAULT 0,
                RecordedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ConversationReplyAnalytics_Recorded ON ConversationReplyAnalytics(RecordedAtUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_ConversationReplyAnalytics_EventType ON ConversationReplyAnalytics(EventType);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(14, "Phase-9D.1 conversation reply analytics", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration15Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 15: Phase-9D.2A AI execution traces");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS AiExecutionTraces (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                TraceId TEXT NOT NULL UNIQUE,
                OperationType TEXT NOT NULL,
                ChatName TEXT,
                TimestampUtc TEXT NOT NULL,
                ProviderRequested TEXT NOT NULL DEFAULT '',
                ProviderUsed TEXT NOT NULL DEFAULT '',
                ModelRequested TEXT NOT NULL DEFAULT '',
                ModelUsed TEXT NOT NULL DEFAULT '',
                RequestSucceeded INTEGER NOT NULL DEFAULT 0,
                FailureReason TEXT,
                RetryCount INTEGER NOT NULL DEFAULT 0,
                RequestTokens INTEGER NOT NULL DEFAULT 0,
                ResponseTokens INTEGER NOT NULL DEFAULT 0,
                DurationMs REAL NOT NULL DEFAULT 0,
                SystemPrompt TEXT,
                UserPrompt TEXT,
                ConversationHistory TEXT,
                MemorySnapshot TEXT,
                Topic TEXT,
                CommitmentsJson TEXT,
                QuestionsJson TEXT,
                ActionItemsJson TEXT,
                PromptSizeChars INTEGER NOT NULL DEFAULT 0,
                PromptSizeTokens INTEGER NOT NULL DEFAULT 0,
                RawResponse TEXT,
                ProcessedResponse TEXT,
                ReplySource TEXT NOT NULL DEFAULT '',
                SelectionReason TEXT,
                ContextValidationJson TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_AiExecutionTraces_Timestamp ON AiExecutionTraces(TimestampUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_AiExecutionTraces_Operation ON AiExecutionTraces(OperationType);
            CREATE INDEX IF NOT EXISTS IX_AiExecutionTraces_Source ON AiExecutionTraces(ReplySource);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(15, "Phase-9D.2A AI execution traces", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration16Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 16: WhatsApp Fetch-Webhook relay bindings");

        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS WhatsAppFetchBindings (
                BindingId TEXT PRIMARY KEY,
                GroupName TEXT NOT NULL,
                FetchUrl TEXT NOT NULL,
                ApiKey TEXT NOT NULL DEFAULT '',
                PollIntervalSeconds INTEGER NOT NULL DEFAULT 60,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                LastFetchUtc TEXT,
                LastFetchState TEXT NOT NULL DEFAULT '',
                LastSendUtc TEXT,
                LastError TEXT NOT NULL DEFAULT '',
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_WhatsAppFetchBindings_Group ON WhatsAppFetchBindings(GroupName);

            CREATE TABLE IF NOT EXISTS WhatsAppFetchRelayMessages (
                MessageId TEXT PRIMARY KEY,
                BindingId TEXT NOT NULL,
                ExternalId TEXT,
                MessageText TEXT NOT NULL,
                ContentHash TEXT NOT NULL,
                State INTEGER NOT NULL DEFAULT 0,
                FetchUtc TEXT NOT NULL,
                SentUtc TEXT,
                LastError TEXT NOT NULL DEFAULT '',
                AttemptCount INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (BindingId) REFERENCES WhatsAppFetchBindings(BindingId) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_WhatsAppFetchRelayMessages_Binding ON WhatsAppFetchRelayMessages(BindingId);
            CREATE INDEX IF NOT EXISTS IX_WhatsAppFetchRelayMessages_State ON WhatsAppFetchRelayMessages(State);
            CREATE INDEX IF NOT EXISTS IX_WhatsAppFetchRelayMessages_Hash ON WhatsAppFetchRelayMessages(BindingId, ContentHash);
            """, cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(16, "WhatsApp Fetch-Webhook relay bindings", cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyMigration17Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Applying migration 17: Fetch-Webhook stats and retry columns");

        await TryAddColumnAsync(connection, "WhatsAppFetchBindings", "LastMessageReceivedUtc", "TEXT", cancellationToken).ConfigureAwait(false);
        await TryAddColumnAsync(connection, "WhatsAppFetchBindings", "TotalPolls", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
        await TryAddColumnAsync(connection, "WhatsAppFetchBindings", "TotalSent", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
        await TryAddColumnAsync(connection, "WhatsAppFetchRelayMessages", "NextRetryUtc", "TEXT", cancellationToken).ConfigureAwait(false);
        await TryAddColumnAsync(connection, "WhatsAppFetchRelayMessages", "ParseStrategy", "TEXT NOT NULL DEFAULT ''", cancellationToken).ConfigureAwait(false);

        await _schemaVersion.SetVersionAsync(17, "Fetch-Webhook stats, retry scheduling", cancellationToken).ConfigureAwait(false);
    }

    private static async Task TryAddColumnAsync(SqliteConnection connection, string table, string column, string definition, CancellationToken cancellationToken)
    {
        try
        {
            await ExecuteAsync(connection, $"ALTER TABLE {table} ADD COLUMN {column} {definition};", cancellationToken).ConfigureAwait(false);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
        {
            // Column already exists.
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
