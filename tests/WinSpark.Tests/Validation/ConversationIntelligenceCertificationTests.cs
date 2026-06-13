using FluentAssertions;
using WinSpark.AI.Services.Conversation;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Tests.Validation;

public sealed class ConversationIntelligenceCertificationTests
{
    [Fact]
    public void ScenarioBank_HasAtLeastFiftyScenarios()
    {
        ConversationCertificationScenarioBank.All.Count.Should().BeGreaterThanOrEqualTo(50);
    }

    [Fact]
    public void ReplyRelevanceEvaluator_RejectsGenericReplyToInvoiceRequest()
    {
        var result = ReplyRelevanceEvaluator.Evaluate(
            "Thanks for the update.",
            "Can you send the invoice?",
            "Invoice",
            "Invoice Discussion",
            null);

        result.IsRelevant.Should().BeFalse();
        result.IsGeneric.Should().BeTrue();
    }

    [Fact]
    public void ReplyRelevanceEvaluator_AcceptsContextualInvoiceReply()
    {
        var result = ReplyRelevanceEvaluator.Evaluate(
            "I'll send the latest invoice shortly.",
            "Can you send the invoice?",
            "Invoice",
            "Invoice Discussion",
            null);

        result.IsRelevant.Should().BeTrue();
        result.ReferencesTopic.Should().BeTrue();
    }

    [Fact]
    public void ReplyRelevanceEvaluator_FollowUpReferencesCommitment()
    {
        var commitments = new List<TrackedCommitment>
        {
            new() { Promise = "I'll send the invoice today.", Status = CommitmentStatus.Open }
        };

        var result = ReplyRelevanceEvaluator.Evaluate(
            "I mentioned earlier that I'd send the invoice today. I'm still working on it and will share it shortly.",
            "Any update?",
            "FollowUp",
            "Invoice Discussion",
            commitments);

        result.IsRelevant.Should().BeTrue();
        result.ReferencesCommitment.Should().BeTrue();
    }

    [Fact]
    public void IntentClassifier_MatchesScenarioBankExpectations()
    {
        var mismatches = ConversationCertificationScenarioBank.All
            .Select(s => new
            {
                s.Id,
                s.ExpectedIntent,
                Got = ConversationIntentHelper.ClassifyIntent(s.InputMessage, []),
                s.InputMessage
            })
            .Where(x => !x.Got.Equals(x.ExpectedIntent, StringComparison.OrdinalIgnoreCase))
            .ToList();

        mismatches.Should().BeEmpty(string.Join("; ",
            mismatches.Select(m => $"{m.Id}: {m.ExpectedIntent}->{m.Got}")));
    }

    [Fact]
    public async Task ScenarioSuite_MeetsIntentAndRelevanceTargets()
    {
        var service = new ConversationIntelligenceCertificationService(new NoOpAnalytics());
        var report = await service.RunScenarioSuiteAsync();

        report.ScenarioCount.Should().BeGreaterThanOrEqualTo(50);
        report.ScenarioMetrics.IntentAccuracyPercent.Should().BeGreaterThanOrEqualTo(90);
        report.ScenarioMetrics.ReplyRelevancePercent.Should().BeGreaterThanOrEqualTo(90);
    }

    private sealed class NoOpAnalytics : IConversationReplyAnalyticsService
    {
        public Task RecordGeneratedAsync(string chatName, string reply, string latestMessage, string intent, bool isDuplicate, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RecordApprovedAsync(string chatName, string originalReply, string finalReply, string intent, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RecordEditedAsync(string chatName, string originalReply, string editedReply, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RecordRejectedAsync(string chatName, string reply, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RecordDuplicateAsync(string chatName, string reply, string reason, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<ConversationReplyAnalyticsSummary> GetSummaryAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConversationReplyAnalyticsSummary());
    }
}
