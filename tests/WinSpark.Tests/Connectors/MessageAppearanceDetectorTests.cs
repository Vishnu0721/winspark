using WinSpark.Infrastructure.Connectors.WhatsApp;
using Xunit;

namespace WinSpark.Tests.Connectors;

public sealed class MessageAppearanceDetectorTests
{
    [Fact]
    public void ScoreMatch_exact_text_appears()
    {
        var result = MessageAppearanceDetector.ScoreMatch(
            "Hello there",
            "Today\nHello there\n12:30 PM",
            ocrConfidence: 80,
            regionConfidence: 70);

        Assert.True(result.Appeared);
        Assert.Contains("Hello there", result.MatchedText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScoreMatch_fuzzy_word_overlap_appears()
    {
        var result = MessageAppearanceDetector.ScoreMatch(
            "Please send the invoice tomorrow morning",
            "Please send invoice tomorrow",
            ocrConfidence: 55,
            regionConfidence: 60);

        Assert.True(result.Appeared);
    }

    [Fact]
    public void ScoreMatch_unrelated_text_does_not_appear()
    {
        var result = MessageAppearanceDetector.ScoreMatch(
            "Approved for payment",
            "Good morning\nHow are you?",
            ocrConfidence: 40,
            regionConfidence: 50);

        Assert.False(result.Appeared);
    }
}
