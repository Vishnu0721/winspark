using WinSpark.AI.Services.Conversation;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Services;

/// <summary>
/// Regression: GPT must reply to the visible latest teaching content, not only the last sentence
/// or a "next topic" offer (Meta AI heap notes → virtual memory).
/// </summary>
public sealed class WhatsAppReplyLatestMessageTests
{
    private const string HeapLecture =
        "vector. greater and we'll maxHeap maxHeap cout maxHeap " +
        "Key interview point. Insert/Delete/Peek: O(log N). Build Heap. O(N) " +
        "Google favorite: Top K Elements, Merge K Sorted Lists, Kth Largest. " +
        "Next up: Concept #11: OS - Virtual Memory. Want me to jump into that now?";

    [Fact]
    public void CleanMessageForGpt_KeepsTeachingHeadNotOnlyLastSentence()
    {
        // Force truncation path (>1400 chars) — old code kept only the last sentence.
        var longLecture = string.Join(
            " ",
            Enumerable.Repeat("maxHeap insert delete peek interview complexity O(log N) build heap O(N).", 40)) +
            " Next up: Concept #11: OS - Virtual Memory. Want me to jump into that now?";

        var prepared = ReplyGenerationService.CleanMessageForGpt(longLecture);

        Assert.Contains("maxHeap", prepared, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("interview", prepared, StringComparison.OrdinalIgnoreCase);
        Assert.False(prepared.Trim().StartsWith("Want me", StringComparison.OrdinalIgnoreCase));
        Assert.False(
            prepared.Contains("Want me to jump", StringComparison.OrdinalIgnoreCase) &&
            !prepared.Contains("maxHeap", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CleanMessageForGpt_ShortMessageUnchanged()
    {
        const string shortMsg = "Can we meet tomorrow at 5?";
        Assert.Equal(shortMsg, ReplyGenerationService.CleanMessageForGpt(shortMsg));
    }

    [Fact]
    public void ValidateReplyBody_RejectsNextTopicOnlyWhenLatestWasTeaching()
    {
        var (ok, reason) = ReplyGenerationService.ValidateReplyBody(
            "Sure, let's jump into virtual memory! What do you want to know?",
            HeapLecture);

        Assert.False(ok);
        Assert.Equal("OffTopicVsLatest", reason);
    }

    [Fact]
    public void ValidateReplyBody_AcceptsReplyAboutHeapSubstance()
    {
        var (ok, reason) = ReplyGenerationService.ValidateReplyBody(
            "Nice — the O(N) build heap tip is the one I always forget.",
            HeapLecture);

        Assert.True(ok, reason);
    }

    [Fact]
    public void PreferFullIncomingBody_KeepsMultiLineLecture()
    {
        var body = WhatsAppOcrQualityHelper.PreferFullIncomingBody(
            "Key interview point.\nInsert/Delete/Peek: O(log N)\nWant me to jump into that now?");

        Assert.Contains("Key interview point", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Want me to jump", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PreferFullIncomingBody_StillStripsQuotedAssistantStack()
    {
        const string quoted =
            "Could you clarify what you mean by 'reciate 1 718'? I'm not sure I understand.\nI have no idea about";

        Assert.Equal("I have no idea about", WhatsAppOcrQualityHelper.PreferFullIncomingBody(quoted));
    }

    [Fact]
    public void CombineLatestContactRun_KeepsFullBubbleNotLastLineOnly()
    {
        var thread = new List<WhatsAppMessage>
        {
            new()
            {
                Sender = MessageSender.Contact,
                Text = "Key interview point.\nInsert/Delete/Peek: O(log N)\nWant me to jump into that now?"
            }
        };

        var latest = WhatsAppOcrQualityHelper.CombineLatestContactRun(thread);

        Assert.Contains("Key interview point", latest, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Want me to jump", latest, StringComparison.OrdinalIgnoreCase);
    }
}
