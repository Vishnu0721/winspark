using FluentAssertions;
using Moq;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;

namespace WinSpark.Tests.Agents;

public sealed class OutlookAgentTests
{
    [Fact]
    public async Task ExtractConversationContext_ReturnsSummaryWhenOutlookNotOpen()
    {
        var discovery = new Mock<IWindowDiscoveryEngine>();
        discovery.Setup(d => d.CurrentSnapshot).Returns(new WindowDiscoverySnapshot { Windows = [] });
        var safety = new Mock<IAISafetyService>();

        var agent = new OutlookAgent(discovery.Object, safety.Object);
        var context = await agent.ExtractConversationContextAsync();

        context.AgentId.Should().Be(OutlookAgent.Id);
        context.Summary.Should().Contain("not currently open");
    }

    [Fact]
    public void SupportsProcess_MatchesOutlook()
    {
        var agent = new OutlookAgent(Mock.Of<IWindowDiscoveryEngine>(), Mock.Of<IAISafetyService>());
        agent.SupportsProcess("OUTLOOK").Should().BeTrue();
        agent.SupportsProcess("olk").Should().BeTrue();
        agent.SupportsProcess("chrome").Should().BeFalse();
    }

    [Fact]
    public async Task GetDraftResponses_RequiresUserApproval()
    {
        var discovery = new Mock<IWindowDiscoveryEngine>();
        discovery.Setup(d => d.CurrentSnapshot).Returns(new WindowDiscoverySnapshot
        {
            Windows =
            [
                new WindowInfo
                {
                    ProcessName = "OUTLOOK",
                    Title = "Project Update - Outlook",
                    IsActive = true
                }
            ]
        });

        var agent = new OutlookAgent(discovery.Object, Mock.Of<IAISafetyService>());
        var drafts = await agent.GetDraftResponsesAsync();

        drafts.Should().NotBeEmpty();
        drafts.Should().OnlyContain(d => d.RequiresUserApproval);
    }
}
