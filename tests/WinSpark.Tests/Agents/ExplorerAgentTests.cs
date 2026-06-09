using FluentAssertions;
using Moq;
using WinSpark.AI.Agents.Application;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;

namespace WinSpark.Tests.Agents;

public sealed class ExplorerAgentTests
{
    [Fact]
    public async Task ExtractContext_ReturnsSummaryWhenExplorerNotOpen()
    {
        var discovery = new Mock<IWindowDiscoveryEngine>();
        discovery.Setup(d => d.CurrentSnapshot).Returns(new WindowDiscoverySnapshot { Windows = [] });
        var memory = new Mock<IAIMemoryService>();
        var safety = new Mock<IAISafetyService>();

        var agent = new ExplorerAgent(discovery.Object, memory.Object, safety.Object);
        var context = await agent.ExtractContextAsync();

        context.AgentId.Should().Be(ExplorerAgent.Id);
        context.Summary.Should().Contain("not currently open");
    }

    [Fact]
    public void SupportsProcess_MatchesExplorer()
    {
        var agent = new ExplorerAgent(Mock.Of<IWindowDiscoveryEngine>(), Mock.Of<IAIMemoryService>(), Mock.Of<IAISafetyService>());
        agent.SupportsProcess("explorer").Should().BeTrue();
        agent.SupportsProcess("chrome").Should().BeFalse();
    }
}
