namespace WinSpark.Domain.Models.Connectors;

/// <summary>Portable binding config for export/import (e.g. deploy to another PC).</summary>
public sealed class FetchBindingExportDto
{
    public string GroupName { get; init; } = string.Empty;
    public string FetchUrl { get; init; } = string.Empty;
    public string ApiKey { get; init; } = string.Empty;
    public int PollIntervalSeconds { get; init; } = FetchWebhookDefaults.DefaultPollIntervalSeconds;
    public bool IsEnabled { get; init; } = true;
}

public sealed class FetchBindingsExportFile
{
    public int Version { get; init; } = 1;
    public List<FetchBindingExportDto> Bindings { get; init; } = [];
}
