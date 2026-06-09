namespace WinSpark.Domain.Entities;

public sealed class ApplicationAgentEntity
{
    public long Id { get; set; }
    public string AgentId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string PackageId { get; set; } = string.Empty;
    public string SupportedProcessesJson { get; set; } = "[]";
    public string CapabilitiesJson { get; set; } = "{}";
    public bool IsEnabled { get; set; } = true;
    public bool IsBuiltIn { get; set; }
    public DateTime InstalledAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
