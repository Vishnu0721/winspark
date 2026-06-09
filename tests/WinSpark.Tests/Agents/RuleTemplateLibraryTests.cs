using FluentAssertions;
using Moq;
using WinSpark.AI.Agents.Application;
using WinSpark.Domain.Interfaces.Agents;
using WinSpark.Domain.Models.Agents;

namespace WinSpark.Tests.Agents;

public sealed class RuleTemplateLibraryTests
{
    [Fact]
    public void GetBuiltInTemplates_IncludesAllCategories()
    {
        var manager = new Mock<IApplicationAgentManager>();
        manager.Setup(m => m.GetAllRuleTemplatesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var library = new RuleTemplateLibrary(manager.Object);

        var templates = library.GetBuiltInTemplates();
        templates.Select(t => t.Category).Should().Contain(["Explorer", "Notepad", "Browser", "Productivity"]);
    }
}
