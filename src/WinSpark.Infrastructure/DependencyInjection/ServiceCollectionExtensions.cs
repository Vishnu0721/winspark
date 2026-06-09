using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Interfaces.EventBus;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Interfaces.Services;
using WinSpark.Infrastructure.Automation;
using WinSpark.Infrastructure.Automation.BuiltIn;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Engines;
using WinSpark.Infrastructure.EventBus;
using WinSpark.Infrastructure.Hosting;
using WinSpark.Infrastructure.Repositories;
using WinSpark.Infrastructure.Services;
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

        services.AddWinSparkAI();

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

        return services;
    }
}
