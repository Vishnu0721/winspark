using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WinSpark.AI.Agents;
using WinSpark.AI.Agents.Application;
using WinSpark.AI.Agents.Communication;
using WinSpark.AI.Analysis;
using WinSpark.AI.Context;
using WinSpark.AI.Gateway;
using WinSpark.AI.Hosting;
using WinSpark.AI.Intent;
using WinSpark.AI.Memory;
using WinSpark.AI.Profiling;
using WinSpark.AI.Connectors;
using WinSpark.AI.Providers;
using WinSpark.AI.Recommendations;
using WinSpark.AI.Security;
using WinSpark.AI.Services;
using WinSpark.AI.Services.Conversation;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;

namespace WinSpark.AI.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWinSparkAI(this IServiceCollection services)
    {
        services.TryAddSingleton<RateLimiter>();

        services.AddHttpClient(nameof(OpenAIProvider), c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient(nameof(AnthropicProvider), c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient(nameof(GeminiProvider), c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient(nameof(OllamaProvider), c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient(nameof(LocalLlmProvider), c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient(nameof(GPT55TurboProvider), c => c.Timeout = TimeSpan.FromSeconds(60));

        services.TryAddSingleton<IEnumerable<IChatProvider>>(sp => new IChatProvider[]
        {
            CreateProvider<GPT55TurboProvider>(sp, GPT55TurboProvider.Id, "https://api.openai.com/v1", GPT55TurboProvider.DefaultModelName),
            CreateProvider<OpenAIProvider>(sp, OpenAIProvider.Id, "https://api.openai.com/v1", "gpt-4o-mini"),
            CreateProvider<AnthropicProvider>(sp, AnthropicProvider.Id, "https://api.anthropic.com/v1", "claude-3-5-haiku-20241022"),
            CreateProvider<GeminiProvider>(sp, GeminiProvider.Id, "https://generativelanguage.googleapis.com/v1beta", "gemini-1.5-flash"),
            CreateProvider<OllamaProvider>(sp, OllamaProvider.Id, "http://localhost:11434", "llama3.2"),
            CreateProvider<LocalLlmProvider>(sp, LocalLlmProvider.Id, "local://", "local-model")
        });

        services.TryAddSingleton<IAIGateway, AIGateway>();
        services.TryAddSingleton<IVisualIntelligenceService, VisualIntelligenceService>();
        services.TryAddSingleton<IAISafetyService, AISafetyLayer>();
        services.TryAddSingleton<IAIMemoryService, AIMemoryService>();
        services.TryAddSingleton<IConversationMemory>(sp => sp.GetRequiredService<IAIMemoryService>());
        services.TryAddSingleton<IApplicationKnowledgeProfileService, ApplicationKnowledgeProfileService>();
        services.TryAddSingleton<IDesktopContextEngine, DesktopContextEngine>();
        services.TryAddSingleton<IContextAnalyzer>(sp => sp.GetRequiredService<IDesktopContextEngine>());
        services.TryAddSingleton<IEventAnalysisEngine, EventAnalysisEngine>();
        services.TryAddSingleton<IRecommendationEngine, RecommendationEngine>();
        services.TryAddSingleton<IIntentProcessor, IntentProcessor>();
        services.TryAddSingleton<IDesktopContextService, DesktopContextService>();
        services.TryAddSingleton<IWorkflowAnalysisService, WorkflowAnalysisService>();
        services.TryAddSingleton<IAiAutomationRecommendationService, AiAutomationRecommendationService>();
        services.TryAddSingleton<IActionPlanningService, ActionPlanningService>();
        services.TryAddSingleton<IAutomationFeedbackService, AutomationFeedbackService>();
        services.TryAddSingleton<IConnectorHealthService, ConnectorHealthService>();
        services.TryAddSingleton<IApplicationConnectorRegistry, ApplicationConnectorRegistry>();
        services.TryAddSingleton<IConversationMemoryService, ConversationMemoryService>();
        services.TryAddSingleton<ICommitmentTracker, CommitmentTracker>();
        services.TryAddSingleton<IQuestionTracker, QuestionTracker>();
        services.TryAddSingleton<IConversationTopicTracker, ConversationTopicTracker>();
        services.TryAddSingleton<IConversationStateService, ConversationStateService>();
        services.TryAddSingleton<IConversationContextService, ConversationContextService>();
        services.TryAddSingleton<IConversationAnalysisService, ConversationAnalysisService>();
        services.TryAddSingleton<IReplyGenerationService, ReplyGenerationService>();
        services.TryAddSingleton<IActionExtractionService, ActionExtractionService>();
        services.TryAddSingleton<IConversationIntelligenceWorkflow, ConversationIntelligenceWorkflow>();
        services.TryAddSingleton<IConversationIntelligenceCertificationService, ConversationIntelligenceCertificationService>();
        services.TryAddSingleton<IConversationReplyAnalyticsService, ConversationReplyAnalyticsService>();
        services.TryAddSingleton<IAiExecutionTraceService, AiExecutionTraceService>();
        services.TryAddSingleton(_ => new AgentContext(AgentContext.DefaultSystemPrompt));
        services.TryAddSingleton<IGptService, GptService>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgent, ContextAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgent, RecommendationAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgent, IntentAgent>());
        services.TryAddSingleton<IAgentManager, AgentManager>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationAgent, ExplorerAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationAgent, NotepadAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationAgent, BrowserAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IApplicationAgent, ProductivityAgent>());
        services.TryAddSingleton<IApplicationAgentManager, ApplicationAgentManager>();
        services.TryAddSingleton<IAgentRegistry, AgentRegistry>();
        services.TryAddSingleton<IAgentHealthMonitoring, AgentHealthMonitoring>();
        services.TryAddSingleton<IWorkflowDetectionEngine, WorkflowDetectionEngine>();
        services.TryAddSingleton<IRuleTemplateLibrary, RuleTemplateLibrary>();
        services.TryAddSingleton<AgentMarketplaceFoundation>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgent, ExplorerAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgent, NotepadAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgent, BrowserAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAgent, ProductivityAgent>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICommunicationAgent, OutlookAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICommunicationAgent, TeamsAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICommunicationAgent, WhatsAppAgent>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICommunicationAgent, SlackAgent>());
        services.TryAddSingleton<ICommunicationAgentManager, CommunicationAgentManager>();
        services.TryAddSingleton<IConversationAnalysisEngine, ConversationAnalysisEngine>();
        services.TryAddSingleton<IMeetingAnalysisEngine, MeetingAnalysisEngine>();
        services.TryAddSingleton<IActionItemEngine, ActionItemEngine>();

        services.AddHostedService<AIHostedService>();
        services.AddHostedService<ApplicationAgentHostedService>();
        services.AddHostedService<CommunicationAgentHostedService>();

        return services;
    }

    private static T CreateProvider<T>(IServiceProvider sp, string providerId, string defaultUrl, string defaultModel)
        where T : BaseChatProvider
    {
        var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient(typeof(T).Name);
        var providerRepo = sp.GetRequiredService<IAIProviderRepository>();
        var settingsRepo = sp.GetRequiredService<ISettingsRepository>();

        return (T)Activator.CreateInstance(typeof(T), httpClient,
            new Func<string?>(() =>
            {
                var entity = providerRepo.GetByProviderIdAsync(providerId).GetAwaiter().GetResult();
                if (entity is not null && !string.IsNullOrEmpty(entity.ApiKeyEncrypted))
                    return Services.ApiKeyProtector.Unprotect(entity.ApiKeyEncrypted);

                if (string.Equals(providerId, GPT55TurboProvider.Id, StringComparison.OrdinalIgnoreCase))
                {
                    var openAi = providerRepo.GetByProviderIdAsync(OpenAIProvider.Id).GetAwaiter().GetResult();
                    if (openAi is not null && !string.IsNullOrEmpty(openAi.ApiKeyEncrypted))
                        return Services.ApiKeyProtector.Unprotect(openAi.ApiKeyEncrypted);
                }

                return null;
            }),
            new Func<string>(() =>
            {
                var entity = providerRepo.GetByProviderIdAsync(providerId).GetAwaiter().GetResult();
                return string.IsNullOrWhiteSpace(entity?.BaseUrl) ? defaultUrl : entity.BaseUrl;
            }),
            new Func<string>(() =>
            {
                var entity = providerRepo.GetByProviderIdAsync(providerId).GetAwaiter().GetResult();
                var activeProvider = settingsRepo.GetValueAsync(WinSparkConstants.SettingsAiActiveProvider).GetAwaiter().GetResult();
                if (string.Equals(providerId, activeProvider, StringComparison.OrdinalIgnoreCase))
                {
                    var globalModel = settingsRepo.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel).GetAwaiter().GetResult();
                    if (!string.IsNullOrWhiteSpace(globalModel))
                        return providerId == GPT55TurboProvider.Id
                            ? GPT55TurboProvider.NormalizeModelName(globalModel)
                            : globalModel;
                }

                var providerModel = entity?.DefaultModel;
                if (!string.IsNullOrWhiteSpace(providerModel))
                    return providerId == GPT55TurboProvider.Id
                        ? GPT55TurboProvider.NormalizeModelName(providerModel)
                        : providerModel;

                return providerId == GPT55TurboProvider.Id
                    ? GPT55TurboProvider.NormalizeModelName(defaultModel)
                    : defaultModel;
            }))!;
    }
}
