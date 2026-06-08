using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;

namespace WinSpark.AI.Security;

public sealed class AISafetyLayer : IAISafetyService
{
    private readonly ISettingsRepository _settingsRepository;
    private readonly ILogRepository _logRepository;
    private readonly ILogger<AISafetyLayer> _logger;
    private bool _isAiEnabled = true;
    private bool _allowSensitiveData;

    private static readonly Regex SensitivePatterns =
        new(@"(password|api[_-]?key|secret|token|ssn|credit\s*card)\s*[:=]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public AISafetyLayer(ISettingsRepository settingsRepository, ILogRepository logRepository, ILogger<AISafetyLayer> logger)
    {
        _settingsRepository = settingsRepository;
        _logRepository = logRepository;
        _logger = logger;
    }

    public bool IsAiEnabled => _isAiEnabled;
    public bool AllowSensitiveDataInPrompts => _allowSensitiveData;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var enabled = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiEnabled, cancellationToken).ConfigureAwait(false);
        _isAiEnabled = enabled is not "false" and not "0";

        var allowSensitive = await _settingsRepository.GetValueAsync(WinSparkConstants.SettingsAiAllowSensitiveData, cancellationToken).ConfigureAwait(false);
        _allowSensitiveData = allowSensitive is "true" or "1";
    }

    public Task<(bool IsValid, string? Reason)> ValidatePromptAsync(string prompt, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            return Task.FromResult<(bool, string?)>((false, "Prompt is empty."));

        if (prompt.Length > 32_000)
            return Task.FromResult<(bool, string?)>((false, "Prompt exceeds maximum length."));

        if (!_allowSensitiveData && SensitivePatterns.IsMatch(prompt))
            return Task.FromResult<(bool, string?)>((false, "Prompt contains sensitive data patterns. Enable 'Allow sensitive data' in AI settings or remove sensitive content."));

        return Task.FromResult<(bool, string?)>((true, null));
    }

    public string FilterSensitiveData(string input)
    {
        if (_allowSensitiveData || string.IsNullOrEmpty(input))
            return input;

        return SensitivePatterns.Replace(input, "[REDACTED]");
    }

    public async Task LogAuditAsync(string action, string details, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("AI Audit: {Action} — {Details}", action, details);
        await _logRepository.InsertAsync(new Domain.Entities.LogEntity
        {
            Level = "Information",
            Message = $"[AI Audit] {action}: {details}",
            Source = "WinSpark.AI",
            TimestampUtc = DateTime.UtcNow
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> RequestUserApprovalAsync(string actionDescription, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("AI action requires user approval: {Action}", actionDescription);
        return Task.FromResult(false);
    }
}
