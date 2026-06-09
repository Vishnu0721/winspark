using FluentAssertions;
using Moq;
using WinSpark.AI.Agents.Communication;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Communication;

namespace WinSpark.Tests.Agents;

public sealed class ConversationAnalysisEngineTests
{
    [Fact]
    public async Task AnalyzeConversation_ProducesSummaryWithPriorityScore()
    {
        var repo = new Mock<IConversationSummaryRepository>();
        repo.Setup(r => r.InsertAsync(It.IsAny<WinSpark.Domain.Entities.ConversationSummaryEntity>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1L);

        var engine = new ConversationAnalysisEngine(repo.Object);
        var context = new ConversationContext
        {
            AgentId = "teams-agent",
            Platform = "Teams",
            ConversationTitle = "Project Chat",
            UnreadCount = 3,
            Summary = "Teams chat active"
        };
        var messages = new List<MessageContext>
        {
            new() { ConversationId = context.ContextId, IsMention = true, IsUnread = true }
        };

        var summary = await engine.AnalyzeConversationAsync(context, messages);

        summary.PriorityScore.Should().BeGreaterThan(0);
        summary.ActionItems.Should().NotBeEmpty();
        summary.Summary.Should().Contain("Teams chat active");
    }
}
