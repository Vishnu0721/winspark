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
using WinSpark.AI.Providers;
using WinSpark.AI.Recommendations;
using WinSpark.AI.Security;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.AI.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWinSparkAI(this IServiceCollection services)
    {
        services.TryAddSingleton<RateLimiter>();

        services.AddHttpClient(nameof(OpenAIProvider));
        services.AddHttpClient(nameof(AnthropicProvider));
        services.AddHttpClient(nameof(GeminiProvider));
        services.AddHttpClient(nameof(OllamaProvider));
        services.AddHttpClient(nameof(LocalLlmProvider));

        services.TryAddSingleton<IEnumerable<IChatProvider>>(sp => new IChatProvider[]
        {
            CreateProvider<OpenAIProvider>(sp, OpenAIProvider.Id, "https://api.openai.com/v1", "gpt-4o-mini"),
            CreateProvider<AnthropicProvider>(sp, AnthropicProvider.Id, "https://api.anthropic.com/v1", "claude-3-5-haiku-20241022"),
            CreateProvider<GeminiProvider>(sp, GeminiProvider.Id, "https://generativelanguage.googleapis.com/v1beta", "gemini-1.5-flash"),
            CreateProvider<OllamaProvider>(sp, OllamaProvider.Id, "http://localhost:11434", "llama3.2"),
            CreateProvider<LocalLlmProvider>(sp, LocalLlmProvider.Id, "local://", "local-model")
        });

        services.TryAddSingleton<IAIGateway, AIGateway>();
        services.TryAddSingleton<IAISafetyService, AISafetyLayer>();
        services.TryAddSingleton<IAIMemoryService, AIMemoryService>();
        services.TryAddSingleton<IConversationMemory>(sp => sp.GetRequiredService<IAIMemoryService>());
        services.TryAddSingleton<IApplicationKnowledgeProfileService, ApplicationKnowledgeProfileService>();
        services.TryAddSingleton<IDesktopContextEngine, DesktopContextEngine>();
        services.TryAddSingleton<IContextAnalyzer>(sp => sp.GetRequiredService<IDesktopContextEngine>());
        services.TryAddSingleton<IEventAnalysisEngine, EventAnalysisEngine>();
        services.TryAddSingleton<IRecommendationEngine, RecommendationEngine>();
        services.TryAddSingleton<IIntentProcessor, IntentProcessor>();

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
                return entity is null || string.IsNullOrEmpty(entity.ApiKeyEncrypted)
                    ? null
                    : Services.ApiKeyProtector.Unprotect(entity.ApiKeyEncrypted);
            }),
            new Func<string>(() =>
            {
                var entity = providerRepo.GetByProviderIdAsync(providerId).GetAwaiter().GetResult();
                return string.IsNullOrWhiteSpace(entity?.BaseUrl) ? defaultUrl : entity.BaseUrl;
            }),
            new Func<string>(() =>
            {
                var model = settingsRepo.GetValueAsync(WinSparkConstants.SettingsAiDefaultModel).GetAwaiter().GetResult();
                if (!string.IsNullOrWhiteSpace(model))
                    return model;
                var entity = providerRepo.GetByProviderIdAsync(providerId).GetAwaiter().GetResult();
                return string.IsNullOrWhiteSpace(entity?.DefaultModel) ? defaultModel : entity.DefaultModel;
            }))!;
    }
}
