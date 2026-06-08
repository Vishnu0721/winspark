namespace WinSpark.Domain.Interfaces.Repositories;

public interface ISchemaVersionRepository
{
    Task<int> GetCurrentVersionAsync(CancellationToken cancellationToken = default);
    Task SetVersionAsync(int version, string description, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SchemaVersionRecord>> GetHistoryAsync(CancellationToken cancellationToken = default);
}

public sealed class SchemaVersionRecord
{
    public int Version { get; init; }
    public string Description { get; init; } = string.Empty;
    public DateTime AppliedAtUtc { get; init; }
}
