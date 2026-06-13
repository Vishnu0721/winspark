using WinSpark.Domain.Models.Connectors;

namespace WinSpark.Domain.Interfaces.AI;

public interface IVisualIntelligenceService
{
    Task<WhatsAppConversationContext?> InterpretLowConfidenceAsync(
        string ocrText,
        string windowTitle,
        string? notificationContext,
        double currentConfidence,
        CancellationToken cancellationToken = default);
}
