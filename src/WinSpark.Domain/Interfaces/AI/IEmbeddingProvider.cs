namespace WinSpark.Domain.Interfaces.AI;

public interface IEmbeddingProvider : IAIProvider
{
    Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default);
}
