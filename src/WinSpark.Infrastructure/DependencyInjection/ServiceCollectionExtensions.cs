using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Infrastructure.Connectors;
using WinSpark.Infrastructure.Connectors.WhatsApp;
using WinSpark.Infrastructure.Automation;
using WinSpark.Infrastructure.Automation.BuiltIn;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Engines;
using WinSpark.Infrastructure.EventBus;
using WinSpark.Infrastructure.Hosting;
using WinSpark.Infrastructure.Repositories;
using WinSpark.Infrastructure.Services;
using WinSpark.Infrastructure.Services.WhatsApp;
using WinSpark.AI.DependencyInjection;

namespace WinSpark.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWinSparkInfrastructure(this IServiceCollection services)
    {
        var databasePath = SqliteConnectionFactory.GetDefaultDatabasePath();
        services.AddSingleton(new SqliteConnectionFactory(databasePath));

        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<DatabaseMigrationService>();

        services.TryAddSingleton<IUwpPackageResolver, UwpPackageResolver>();
        services.TryAddSingleton<IApplicationNameFormatter, ApplicationNameFormatter>();
        services.TryAddSingleton<IWindowTitleFormatter, WindowTitleFormatter>();
        services.TryAddSingleton<ApplicationIconService>();
        services.TryAddSingleton<IPluginRegistry, PluginRegistry>();
        services.TryAddSingleton<PluginAssemblyLoader>();
        services.TryAddSingleton<PluginManifestLoader>();
        services.TryAddSingleton<IPluginManager, PluginManager>();

        services.TryAddSingleton<IApplicationRepository, ApplicationRepository>();
        services.TryAddSingleton<IApplicationSnapshotRepository, ApplicationSnapshotRepository>();
        services.TryAddSingleton<IEventRepository, EventRepository>();
        services.TryAddSingleton<ILogRepository, LogRepository>();
        services.TryAddSingleton<ISettingsRepository, SettingsRepository>();
        services.TryAddSingleton<IAutomationRuleRepository, AutomationRuleRepository>();
        services.TryAddSingleton<IAuditTrailRepository, AuditTrailRepository>();
        services.TryAddSingleton<INotificationRepository, NotificationRepository>();
        services.TryAddSingleton<IApplicationProfileRepository, ApplicationProfileRepository>();
        services.TryAddSingleton<ISchemaVersionRepository, SchemaVersionRepository>();

        services.TryAddSingleton<IAIProviderRepository, AIProviderRepository>();
        services.TryAddSingleton<IAIUsageRepository, AIUsageRepository>();
        services.TryAddSingleton<IAIConversationRepository, AIConversationRepository>();
        services.TryAddSingleton<IAIMemoryRepository, AIMemoryRepository>();
        services.TryAddSingleton<IRecommendationRepository, RecommendationRepository>();
        services.TryAddSingleton<IContextSnapshotRepository, ContextSnapshotRepository>();
        services.TryAddSingleton<IIntentHistoryRepository, IntentHistoryRepository>();

        services.TryAddSingleton<IApplicationAgentRepository, ApplicationAgentRepository>();
        services.TryAddSingleton<IAgentRecommendationRepository, AgentRecommendationRepository>();
        services.TryAddSingleton<IDetectedWorkflowRepository, DetectedWorkflowRepository>();
        services.TryAddSingleton<IWorkflowPatternRepository, WorkflowPatternRepository>();
        services.TryAddSingleton<IAgentMetricRepository, AgentMetricRepository>();

        services.TryAddSingleton<ICommunicationContextRepository, CommunicationContextRepository>();
        services.TryAddSingleton<IConversationSummaryRepository, ConversationSummaryRepository>();
        services.TryAddSingleton<IMeetingInsightRepository, MeetingInsightRepository>();
        services.TryAddSingleton<IActionItemRepository, ActionItemRepository>();
        services.TryAddSingleton<ICommunicationRecommendationRepository, CommunicationRecommendationRepository>();
        services.TryAddSingleton<IWorkflowInsightRepository, WorkflowInsightRepository>();
        services.TryAddSingleton<IAutomationExecutionRepository, AutomationExecutionRepository>();
        services.TryAddSingleton<IApplicationStateRepository, ApplicationStateRepository>();
        services.TryAddSingleton<IAutomationTimelineRepository, AutomationTimelineRepository>();
        services.TryAddSingleton<IAutomationFeedbackRepository, AutomationFeedbackRepository>();
        services.TryAddSingleton<IConversationReplyAnalyticsRepository, ConversationReplyAnalyticsRepository>();
        services.TryAddSingleton<IAiExecutionTraceRepository, AiExecutionTraceRepository>();
        services.TryAddSingleton<IConnectorValidationRepository, ConnectorValidationRepository>();
        services.TryAddSingleton<IConnectorSelectorRepository, ConnectorSelectorRepository>();
        services.TryAddSingleton<IUnifiedSelectorRepository, UnifiedSelectorRepository>();
        services.TryAddSingleton<IWhatsAppSelectorRepository, WhatsAppSelectorRepository>();
        services.TryAddSingleton<IWhatsAppDiagnosticsRepository, WhatsAppDiagnosticsRepository>();
        services.TryAddSingleton<Connectors.WhatsApp.SqliteStrategyMetricStore>();
        services.TryAddSingleton<INotificationMonitorConnector, Connectors.WhatsApp.NotificationMonitorConnector>();
        services.TryAddSingleton<IWhatsAppReadStrategy, Connectors.WhatsApp.WhatsAppReadStrategy>();
        services.TryAddSingleton<IWhatsAppConnectorAnalytics, Connectors.WhatsApp.WhatsAppConnectorAnalyticsService>();
        services.TryAddSingleton<IWhatsAppConnectorSandbox, Connectors.WhatsApp.WhatsAppConnectorSandboxService>();
        services.TryAddSingleton<IInputDetectionService, Connectors.WhatsApp.InputDetectionService>();
        services.TryAddSingleton<IReadReliabilityEngine, Connectors.WhatsApp.ReadReliabilityEngine>();
        services.TryAddSingleton<IReliabilityDashboardService, ReliabilityDashboardService>();
        services.TryAddSingleton<IReliabilityFailureClusterService, Connectors.WhatsApp.ReliabilityFailureClusterService>();
        services.TryAddSingleton<ICertificationHarnessService, CertificationHarnessService>();
        services.TryAddSingleton<IManualValidationService, ManualValidationService>();
        services.TryAddSingleton<IChatFingerprintService, Connectors.WhatsApp.ChatFingerprintService>();
        services.TryAddSingleton<IWhatsAppSendAutomationService, Connectors.WhatsApp.WhatsAppSendAutomationService>();
        services.TryAddSingleton<IVerificationEvidenceEngine, Connectors.WhatsApp.VerificationEvidenceEngine>();
        services.TryAddSingleton<IMessageTrackingRepository, MessageTrackingRepository>();
        services.TryAddSingleton<IWhatsAppVisualLayoutService, Connectors.WhatsApp.WhatsAppVisualLayoutService>();
        services.TryAddSingleton<Domain.Interfaces.Vision.IWindowVisualCaptureService, Vision.WindowVisualCaptureService>();
        services.TryAddSingleton<Domain.Interfaces.Vision.IOcrService, Vision.WindowsOcrService>();
        services.TryAddSingleton<IWhatsAppOcrReader, Connectors.WhatsApp.WhatsAppOcrReader>();
        services.TryAddSingleton<IVisualFingerprintService, Connectors.WhatsApp.VisualFingerprintService>();
        services.TryAddSingleton<IMessageAppearanceDetector, Connectors.WhatsApp.MessageAppearanceDetector>();
        services.TryAddSingleton<IVisualChatDetector, Connectors.WhatsApp.VisualChatDetector>();
        services.TryAddSingleton<IWhatsAppSidebarScanner, Connectors.WhatsApp.WhatsAppSidebarScanner>();
        services.TryAddSingleton<IWhatsAppChatSwitcher, Connectors.WhatsApp.WhatsAppChatSwitcher>();
        services.TryAddSingleton<IUnreadBadgeDetector, Connectors.WhatsApp.UnreadBadgeDetector>();
        services.TryAddSingleton<IHybridVerificationService, Connectors.WhatsApp.HybridVerificationService>();
        services.TryAddSingleton<IOcrDiagnosticsService, Connectors.WhatsApp.OcrDiagnosticsService>();

        services.TryAddSingleton<IWhatsAppConversationSessionService, Services.WhatsApp.WhatsAppConversationSessionService>();
        services.TryAddSingleton<Services.WhatsApp.WhatsAppCaptureTraceStore>();
        services.TryAddSingleton<Services.WhatsApp.WhatsAppOcrMessageExtractor>();
        services.TryAddSingleton<IWhatsAppCaptureValidationService, Services.WhatsApp.WhatsAppCaptureValidationService>();
        services.TryAddSingleton<Services.WhatsApp.WhatsAppSendTraceStore>();
        services.TryAddSingleton<Services.WhatsApp.WhatsAppComposeProbe>();
        services.TryAddSingleton<Services.WhatsApp.WhatsAppSendPipelineExecutor>();
        services.TryAddSingleton<IWhatsAppSendValidationService, Services.WhatsApp.WhatsAppSendValidationService>();
        services.AddWinSparkAI();
        services.TryAddSingleton<IWhatsAppMonitorService, Services.WhatsApp.WhatsAppMonitorService>();
        services.TryAddSingleton<IWhatsAppSendService, Services.WhatsApp.WhatsAppSendService>();
        services.TryAddSingleton<IWhatsAppConversationPipelineService, Services.WhatsApp.WhatsAppConversationPipelineService>();

        services.TryAddSingleton<IWhatsAppFetchRelayRepository, WhatsAppFetchRelayRepository>();
        services.TryAddSingleton<FetchWebhookResponseParser>();
        services.AddHttpClient("FetchWebhook", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("WinSpark-FetchWebhook/1.0");
        });
        services.TryAddSingleton<IWhatsAppFetchApiClient, WhatsAppFetchApiClient>();
        services.TryAddSingleton<WhatsAppFetchApiClient>();
        services.TryAddSingleton<Domain.Interfaces.Services.IWhatsAppMonitorActivityService, WhatsAppMonitorActivityService>();
        services.TryAddSingleton<WhatsAppFetchLocalMockServer>();
        services.TryAddSingleton<WhatsAppChatNavigationService>();
        services.TryAddSingleton<WhatsAppReliableChatAutomation>();
        services.TryAddSingleton<IWhatsAppGroupSender, WhatsAppGroupSender>();
        services.TryAddSingleton<WhatsAppGroupSender>();
        services.TryAddSingleton<FetchWebhookBindingScheduler>();
        services.TryAddSingleton<IWhatsAppFetchRelayService, WhatsAppFetchRelayService>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationConnector, WhatsAppConnector>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationConnector, OutlookConnector>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationConnector, BrowserConnector>());
        services.TryAddSingleton<IBrowserObservationService, BrowserObservationService>();
        services.TryAddSingleton<IAppWindowObservationService, AppWindowObservationService>();
        services.TryAddSingleton<IObservationWindowAutomationService, ObservationWindowAutomationService>();

        services.TryAddSingleton<IAutomationThreadManager, StaAutomationThreadManager>();
        services.TryAddSingleton<IRuleIndex, TriggerIndexedRuleIndex>();
        services.TryAddSingleton<IAutomationSafetyPolicy, AutomationSafetyPolicy>();
        services.TryAddSingleton<IRetentionService, RetentionService>();

        services.TryAddSingleton<InMemoryEventBus>();
        services.TryAddSingleton<IEventBus>(sp => sp.GetRequiredService<InMemoryEventBus>());
        services.TryAddSingleton<IEventBusMetrics>(sp => sp.GetRequiredService<InMemoryEventBus>());

        services.TryAddSingleton<IWindowDiscoveryEngine, WindowDiscoveryEngine>();
        services.TryAddSingleton<IWindowIntelligenceEngine, WindowIntelligenceEngine>();
        services.TryAddSingleton<IEventMonitoringEngine, EventMonitoringEngine>();
        services.TryAddSingleton<IUiAutomationInteractionEngine, UiAutomationInteractionEngine>();
        services.TryAddSingleton<IWindowActionService, WindowActionService>();
        services.TryAddSingleton<ITextInjectionEngine, TextInjectionEngine>();
        services.TryAddSingleton<INotificationMonitoringEngine, NotificationMonitoringEngine>();
        services.TryAddSingleton<IApplicationProfilingService, ApplicationProfilingService>();
        services.TryAddSingleton<IApplicationStateEngine, ApplicationStateEngine>();
        services.TryAddSingleton<IAutomationTimelineService, AutomationTimelineService>();
        services.TryAddSingleton<IReliabilityMetricsService, ReliabilityMetricsService>();
        services.TryAddSingleton<IConnectorDiagnosticsService, ConnectorDiagnosticsService>();
        services.TryAddSingleton<IUiSelectorEngine, UiSelectorEngine>();
        services.TryAddSingleton<IConnectorValidationService, ConnectorValidationService>();
        services.TryAddSingleton<IAutomationReplayService, AutomationReplayService>();
        services.TryAddSingleton<IVerificationService, VerificationService>();
        services.TryAddSingleton<IAutomationExecutionService, AutomationExecutionService>();

        services.TryAddSingleton<LogEventAction>();
        services.TryAddSingleton<ShowNotificationAction>();
        services.TryAddSingleton<ExecuteRuleAction>();
        services.TryAddSingleton<BringToFrontAction>();
        services.TryAddSingleton<ActivateWindowAction>();
        services.TryAddSingleton<MinimizeWindowAction>();
        services.TryAddSingleton<MaximizeWindowAction>();
        services.TryAddSingleton<RestoreWindowAction>();
        services.TryAddSingleton<CloseWindowAction>();
        services.TryAddSingleton<InjectTextAction>();
        services.TryAddSingleton<ConnectorSendAction>();

        services.TryAddSingleton<IAutomationComponentRegistry>(sp =>
        {
            var registry = new AutomationComponentRegistry();
            AutomationBootstrapper.RegisterBuiltInComponents(registry, sp);
            return registry;
        });

        services.TryAddSingleton<IAutomationEngine, AutomationEngine>();
        services.TryAddSingleton<IRuleEngine, RuleEngine>();
        services.TryAddSingleton<DefaultRulesSeeder>();

        services.AddHostedService<PluginHostedService>();
        services.AddHostedService<EngineHostedService>();
        services.AddHostedService<AutomationHostedService>();
        services.AddHostedService<RetentionHostedService>();
        services.AddHostedService<WhatsAppFetchRelayHostedService>();

        return services;
    }
}
