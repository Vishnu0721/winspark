using WinSpark.Domain.Models.Agents;

namespace WinSpark.Domain.Interfaces.Agents;

public interface IRuleTemplateLibrary
{
    IReadOnlyList<RuleTemplate> GetBuiltInTemplates();
    Task<IReadOnlyList<RuleTemplate>> GetAllTemplatesAsync(CancellationToken cancellationToken = default);
    Task<RuleTemplate?> GetTemplateAsync(string templateId, CancellationToken cancellationToken = default);
}
