using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.Tests.Utilities;

/// <summary>
/// Regression locks for Refresh-chats picker — portable OCR/UIA merge rules (no live WhatsApp).
/// </summary>
public sealed class WhatsAppRefreshPickerStabilityTests
{
    [Fact]
    public void MergePickableChatInfo_PrefersLongerNameAndTrustedCoords()
    {
        var ocr = new WhatsAppSidebarChatInfo
        {
            ChatName = "Novus Tech Gr",
            ClickScreenX = 0,
            ClickScreenY = 0,
            UnreadCount = 0
        };
        var uia = new WhatsAppSidebarChatInfo
        {
            ChatName = "Novus Tech Group",
            ClickScreenX = 120,
            ClickScreenY = 340,
            UnreadCount = 2
        };

        var merged = WhatsAppChatNameRules.MergePickableChatInfo(ocr, uia);

        Assert.Equal("Novus Tech Group", merged.ChatName);
        Assert.Equal(120, merged.ClickScreenX);
        Assert.Equal(340, merged.ClickScreenY);
        Assert.Equal(2, merged.UnreadCount);
    }

    [Fact]
    public void MergePickableChatInfo_NormalizesDroppedLeadingLetterOnDisplayName()
    {
        var ocr = new WhatsAppSidebarChatInfo { ChatName = "nfosys", UnreadCount = 0 };
        var uia = new WhatsAppSidebarChatInfo { ChatName = "nfosys", ClickScreenX = 90, ClickScreenY = 210, UnreadCount = 1 };

        var merged = WhatsAppChatNameRules.MergePickableChatInfo(ocr, uia);

        Assert.Equal("Infosys", WhatsAppChatNameRules.NormalizePickableChatName(merged.ChatName));
    }

    [Theory]
    [InlineData("KTC JOBS", "KTC JOBS 2024", "KTC JOBS 2024")]
    [InlineData("Pravallika", "ravallika", "Pravallika")]
    public void RefreshPickerMerge_KeepsFullestDistinctTitle(string a, string b, string expected)
    {
        Assert.True(WhatsAppChatNameRules.PickerLabelsReferToSameChat(a, b));
        Assert.Equal(expected, WhatsAppChatNameRules.PreferLongerPickerLabel(a, b));
    }

    [Theory]
    [InlineData("You: doing")]
    [InlineData("hii")]
    [InlineData("✓✓ done")]
    [InlineData("v' doing")]
    [InlineData("V https:jpmc.fa.oraclecloud.com")]
    [InlineData("V httpsjpmc.fa.oraclecloud.com")]
    [InlineData("initial-scale-1")]
    [InlineData("External CSS <link")]
    public void RefreshPicker_RejectsMessagePreviewRowsOnAnyMachine(string noise)
    {
        Assert.False(WhatsAppChatNameRules.IsPickableChatName(noise));
    }

    [Fact]
    public void RefreshPicker_StripsGluedMessagePreviewAndKeepsContactName()
    {
        Assert.Equal("Kc Sir", WhatsAppChatNameRules.SanitizePickableChatName(
            "Kc Sir Dear Students Greetings of t"));
        Assert.True(WhatsAppChatNameRules.IsPickableChatName("Kc Sir Dear Students Greetings of t"));
    }

    [Theory]
    [InlineData("Dr. Bharat Anna")]
    [InlineData("4-1 CSE-A 2023-27 GVP E&T (A)")]
    [InlineData("NOVUS CLUB - 2.0")]
    public void RefreshPicker_AcceptsLongGroupTitlesFromOtherAccounts(string title)
    {
        Assert.True(WhatsAppChatNameRules.IsPickableChatName(title));
    }
}
