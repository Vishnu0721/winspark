using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Vision;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class WhatsAppOcrTimestampFilterTests
{
    [Theory]
    [InlineData("8:05 am")]
    [InlineData("8:04 am v'/")]
    [InlineData("8:05 AM")]
    [InlineData("12:30 pm")]
    public void IsTimestampOnly_rejects_whatsapp_time_lines(string line)
    {
        Assert.True(WhatsAppOcrQualityHelper.IsTimestampOnly(line));
        Assert.True(WhatsAppOcrQualityHelper.IsGarbageMessage(line));
        Assert.False(WhatsAppChatMessageFilter.IsLikelyChatMessage(line));
    }

    [Theory]
    [InlineData("hmm 8:05 am v'/", "hmm")]
    [InlineData("unpin chey 8:03 am v'/", "unpin chey")]
    [InlineData("nee personal ki pampu 8:03 am", "nee personal ki pampu")]
    public void CleanMessageText_strips_inline_timestamps(string input, string expected)
    {
        Assert.Equal(expected, WhatsAppOcrQualityHelper.CleanMessageText(input));
    }

    [Theory]
    [InlineData("Don't ignore 1 pm", "Don't ignore")]
    [InlineData("Be alert 1 pnm", "Be alert")]
    [InlineData("t ignore 1 pm", "t ignore")]
    [InlineData("I mean be noticed by my message 11 pm", "I mean be noticed by my message")]
    public void CleanMessageText_strips_colonless_ocr_timestamp_fragments(string input, string expected)
    {
        Assert.Equal(expected, WhatsAppOcrQualityHelper.CleanMessageText(input));
    }

    [Theory]
    [InlineData("1 pm")]
    [InlineData("1 pnm")]
    [InlineData("11 pm")]
    public void IsTimestampOnly_rejects_colonless_ocr_times(string line)
    {
        Assert.True(WhatsAppOcrQualityHelper.IsTimestampOnly(line));
        Assert.False(WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(line));
    }

    [Fact]
    public void Colonless_time_stripping_preserves_genuine_message_with_time()
    {
        Assert.Equal("By 7pm?", WhatsAppOcrQualityHelper.CleanMessageText("By 7pm?"));
        Assert.True(WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget("By 7pm?"));
    }

    [Fact]
    public void ExtractLatestIncomingMessage_skips_timestamp_ocr_line()
    {
        const string raw =
            "lallika fix chestee baguntadhi kunta latest msgs capture ayela msgs ra see pin badulu delete for me chesa aku 8:04 am un pin karoo 8:04 am 8:05 am 8:04 am haa aa pin msgs personal ki pampay 8:02 am v' / fwd chey 8:02 am v'/ pinned msgs 8:03 am v'/ nee personal ki pampu 8:03 am v'/ unpin chey 8:03 am v'/ hmm 8:05 am v'/";

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Text = raw,
            Lines =
            [
                new RecognizedTextLine { Text = "unpin chey", BoundingBox = new TextBoundingBox { Y = 100, X = 40, Width = 80, Height = 12 } },
                new RecognizedTextLine { Text = "8:03 am v'/", BoundingBox = new TextBoundingBox { Y = 112, X = 40, Width = 60, Height = 10 } },
                new RecognizedTextLine { Text = "hmm", BoundingBox = new TextBoundingBox { Y = 124, X = 42, Width = 30, Height = 12 } },
                new RecognizedTextLine { Text = "8:05 am", BoundingBox = new TextBoundingBox { Y = 136, X = 40, Width = 50, Height = 10 } },
                new RecognizedTextLine { Text = "v'/", BoundingBox = new TextBoundingBox { Y = 148, X = 40, Width = 20, Height = 8 } }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(raw, ocr, 400);

        Assert.Equal("hmm", latest);
    }

    [Fact]
    public void PickLatestContactMessage_skips_outgoing_bottom_messages()
    {
        var messages = new List<WhatsAppMessage>
        {
            new() { Text = "ea ayindhi kada", Sender = MessageSender.Contact },
            new() { Text = "Sare", Sender = MessageSender.Contact },
            new() { Text = "Thini amaina do", Sender = MessageSender.Contact },
            new() { Text = "Nen thini works ayaka I'll do", Sender = MessageSender.Us }
        };

        var latest = WhatsAppOcrQualityHelper.PickLatestContactMessage(messages);

        Assert.Equal("Thini amaina do", latest);
    }

    [Fact]
    public void ReplyLanguageHelper_detects_telugu_romanized()
    {
        Assert.Equal("te", ReplyLanguageHelper.DetectLanguageCode("ea ayindhi kada"));
    }

    [Fact]
    public void ExtractLatestIncomingMessage_skips_outgoing_english_bubble()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "That sounds like a solid plan! Prioritizing by urgency",
                    BoundingBox = new TextBoundingBox { X = 220, Y = 460, Width = 170, Height = 16 }
                },
                new RecognizedTextLine
                {
                    Text = "will definitely help us stay focused.",
                    BoundingBox = new TextBoundingBox { X = 225, Y = 478, Width = 165, Height = 16 }
                },
                new RecognizedTextLine
                {
                    Text = "I'm having work catch you soon",
                    BoundingBox = new TextBoundingBox { X = 38, Y = 510, Width = 210, Height = 16 }
                }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal("I'm having work catch you soon", latest);
    }

    [Fact]
    public void PickLatestIncomingFromThread_uses_last_contact_in_ordered_thread()
    {
        var parsed = new List<WhatsAppMessage>
        {
            new() { Text = "I'm having work catch you soon", Sender = MessageSender.Contact },
            new()
            {
                Text = "That sounds like a solid plan! Prioritizing by urgency will definitely help us stay focused.",
                Sender = MessageSender.Us
            }
        };

        var latest = WhatsAppOcrQualityHelper.PickLatestIncomingFromThread(parsed);

        Assert.Equal("I'm having work catch you soon", latest);
    }

    [Fact]
    public void PickLatestIncomingFromThread_selects_short_follow_up_over_earlier_long_message()
    {
        var parsed = new List<WhatsAppMessage>
        {
            new() { Text = "I wanted to have gmeet to follow up further", Sender = MessageSender.Contact },
            new()
            {
                Text = "Sure! I'm available for a Google Meet to follow up. What time works for you?",
                Sender = MessageSender.Us
            },
            new() { Text = "By 7pm?", Sender = MessageSender.Contact }
        };

        var latest = WhatsAppOcrQualityHelper.PickLatestIncomingFromThread(parsed);

        Assert.Equal("By 7pm?", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_selects_by_7pm_over_earlier_gmeet_line()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "I wanted to have gmeet to follow up further",
                    BoundingBox = new TextBoundingBox { X = 38, Y = 300, Width = 280, Height = 14 }
                },
                new RecognizedTextLine
                {
                    Text = "Sure! I'm available for a Google Meet to follow up. What time works for you?",
                    BoundingBox = new TextBoundingBox { X = 160, Y = 330, Width = 240, Height = 14 }
                },
                new RecognizedTextLine
                {
                    Text = "By 7pm?",
                    BoundingBox = new TextBoundingBox { X = 40, Y = 360, Width = 90, Height = 14 }
                }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal("By 7pm?", latest);
    }

    [Theory]
    [InlineData("You mean?", false)]
    [InlineData("Okay", false)]
    [InlineData("Could you clarify what you mean by 'x'?", true)]
    public void IsLikelyAssistantReply_distinguishes_sender_from_ai(string text, bool expected)
    {
        Assert.Equal(expected, WhatsAppOcrQualityHelper.IsLikelyAssistantReply(text));
        if (!expected)
            Assert.True(WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(text));
    }

    [Theory]
    [InlineData("7 1:2g")]
    [InlineData("1:2g")]
    [InlineData("reciate 1 718")]
    public void IsCorruptedOcrTimestamp_rejects_garbled_times(string line)
    {
        Assert.True(WhatsAppOcrQualityHelper.IsCorruptedOcrTimestamp(line));
        Assert.False(WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(line));
    }

    [Fact]
    public void You_mean_is_valid_incoming_target()
    {
        Assert.True(WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget("You mean?"));
        Assert.True(WhatsAppChatMessageFilter.IsLikelyChatMessage("You mean?"));
    }

    [Fact]
    public void ExtractLatestIncomingMessage_picks_sender_reply_not_ai_clarification()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "Hey! Can you clarify what you mean by '7 1:2g'? I'm not quite sure what you're referring to.",
                    BoundingBox = new TextBoundingBox { X = 215, Y = 480, Width = 180, Height = 20 }
                },
                new RecognizedTextLine
                {
                    Text = "You mean?",
                    BoundingBox = new TextBoundingBox { X = 42, Y = 520, Width = 90, Height = 16 }
                }
            ]
        };

        var single = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(
            string.Empty,
            new OcrExtractionResult
            {
                Success = true,
                Lines =
                [
                    new RecognizedTextLine
                    {
                        Text = "You mean?",
                        BoundingBox = new TextBoundingBox { X = 42, Y = 520, Width = 90, Height = 16 }
                    }
                ]
            },
            420);
        Assert.Equal("You mean?", single);

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal("You mean?", latest);
    }

    [Fact]
    public void ExtractSenderReplyBody_keeps_tail_from_quoted_incoming()
    {
        const string quoted =
            "Could you clarify what you mean by 'reciate 1 718'? I'm not sure I understand.\nI have no idea about";

        Assert.Equal("I have no idea about", WhatsAppOcrQualityHelper.ExtractSenderReplyBody(quoted));
    }

    [Fact]
    public void ExtractLatestIncomingMessage_picks_bottom_sender_over_our_courtesy_reply()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine { Text = "Hello", BoundingBox = new TextBoundingBox { X = 38, Y = 300, Width = 80, Height = 14 } },
                new RecognizedTextLine { Text = "12:01 pm", BoundingBox = new TextBoundingBox { X = 70, Y = 312, Width = 55, Height = 10 } },
                new RecognizedTextLine
                {
                    Text = "Hey! I'm good, thanks for asking. How about you?",
                    BoundingBox = new TextBoundingBox { X = 210, Y = 340, Width = 200, Height = 18 }
                },
                new RecognizedTextLine { Text = "12:04 pm", BoundingBox = new TextBoundingBox { X = 350, Y = 352, Width = 55, Height = 10 } },
                new RecognizedTextLine { Text = "Yea I'm doing great", BoundingBox = new TextBoundingBox { X = 40, Y = 380, Width = 150, Height = 14 } },
                new RecognizedTextLine { Text = "12:04 pm", BoundingBox = new TextBoundingBox { X = 120, Y = 392, Width = 55, Height = 10 } }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal("Yea I'm doing great", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_same_row_prefers_left_sender_bubble()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "Hey! I'm good, thanks for asking. How about you?",
                    BoundingBox = new TextBoundingBox { X = 210, Y = 380, Width = 200, Height = 18 }
                },
                new RecognizedTextLine
                {
                    Text = "Yea I'm doing great",
                    BoundingBox = new TextBoundingBox { X = 40, Y = 380, Width = 150, Height = 14 }
                }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal("Yea I'm doing great", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_wide_left_bubble_at_bottom_is_not_skipped()
    {
        const string latest =
            "I'm guessing 3 is the lie — you seem too curious to have skipped planes.";

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "Alright, here we go! 1) I once met a celebrity at a coffee shop.",
                    BoundingBox = new TextBoundingBox { X = 145, Y = 330, Width = 240, Height = 14 }
                },
                new RecognizedTextLine
                {
                    Text = "2) I can play the guitar. 3) I've never been on a plane.",
                    BoundingBox = new TextBoundingBox { X = 150, Y = 346, Width = 235, Height = 14 }
                },
                new RecognizedTextLine
                {
                    Text = "Which one do you think is the lie?",
                    BoundingBox = new TextBoundingBox { X = 160, Y = 362, Width = 220, Height = 14 }
                },
                new RecognizedTextLine
                {
                    Text = latest,
                    BoundingBox = new TextBoundingBox { X = 36, Y = 390, Width = 310, Height = 16 }
                }
            ]
        };

        var result = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal(latest, result);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_game_chat_picks_bottom_sender_not_user_green()
    {
        const string latest =
            "I'm guessing 3 is the lie — you seem too curious to have skipped planes.";

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine { Text = "Your job. guess the lie.", BoundingBox = new TextBoundingBox { X = 38, Y = 120, Width = 180, Height = 14 } },
                new RecognizedTextLine { Text = "do sinle line msgs", BoundingBox = new TextBoundingBox { X = 210, Y = 160, Width = 140, Height = 14 } },
                new RecognizedTextLine { Text = "Got it — single line mode activated.", BoundingBox = new TextBoundingBox { X = 40, Y = 200, Width = 250, Height = 14 } },
                new RecognizedTextLine { Text = "1", BoundingBox = new TextBoundingBox { X = 300, Y = 240, Width = 12, Height = 14 } },
                new RecognizedTextLine { Text = "one line msg", BoundingBox = new TextBoundingBox { X = 215, Y = 300, Width = 100, Height = 14 } },
                new RecognizedTextLine { Text = "Bet, one line only — your turn with 2 truths + 1 lie.", BoundingBox = new TextBoundingBox { X = 38, Y = 340, Width = 280, Height = 14 } },
                new RecognizedTextLine
                {
                    Text = "Alright, here we go! 1) I once met a celebrity. 2) I can play the guitar. 3) I've never been on a plane. Which one do you think is the lie?",
                    BoundingBox = new TextBoundingBox { X = 150, Y = 370, Width = 240, Height = 16 }
                },
                new RecognizedTextLine
                {
                    Text = latest,
                    BoundingBox = new TextBoundingBox { X = 36, Y = 410, Width = 320, Height = 16 }
                }
            ]
        };

        var result = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal(latest, result);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_kyoto_chat_picks_incoming_not_outgoing_fragment()
    {
        const string incoming =
            "Same — Kyoto's gardens are a must, plus I'd add Fushimi Inari's torii gates and Tokyo's Shibuya Crossing for the pure chaos energy.";

        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "I'd love to visit Kyoto for its temples and gardens, and Tokyo for the vibrant city life!",
                    BoundingBox = new TextBoundingBox { X = 120, Y = 280, Width = 280, Height = 14 }
                },
                new RecognizedTextLine
                {
                    Text = "How about you? Any must-see spots on your list?",
                    BoundingBox = new TextBoundingBox { X = 145, Y = 296, Width = 250, Height = 14 }
                },
                new RecognizedTextLine { Text = "7:22 pm", BoundingBox = new TextBoundingBox { X = 360, Y = 310, Width = 50, Height = 10 } },
                new RecognizedTextLine
                {
                    Text = incoming,
                    BoundingBox = new TextBoundingBox { X = 38, Y = 330, Width = 310, Height = 28 }
                },
                new RecognizedTextLine { Text = "7:22 pm", BoundingBox = new TextBoundingBox { X = 120, Y = 358, Width = 50, Height = 10 } }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal(incoming, latest);
        Assert.False(WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget("must-see spots on your list?"));
    }

    [Fact]
    public void ExtractLatestIncomingMessage_merges_same_row_fragments_keeps_leading_word()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "Yea",
                    BoundingBox = new TextBoundingBox { X = 40, Y = 400, Width = 32, Height = 16 }
                },
                new RecognizedTextLine
                {
                    Text = "it's fine for now",
                    BoundingBox = new TextBoundingBox { X = 78, Y = 400, Width = 120, Height = 16 }
                }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal("Yea it's fine for now", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_merges_ok_catch_you_later_fragments()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "Ok",
                    BoundingBox = new TextBoundingBox { X = 38, Y = 360, Width = 26, Height = 16 }
                },
                new RecognizedTextLine
                {
                    Text = "catch you later",
                    BoundingBox = new TextBoundingBox { X = 70, Y = 360, Width = 110, Height = 16 }
                }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 420);

        Assert.Equal("Ok catch you later", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_merges_same_row_segments_keeps_leading_word()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine
                {
                    Text = "When",
                    BoundingBox = new TextBoundingBox { X = 65, Y = 200, Width = 42, Height = 14 }
                },
                new RecognizedTextLine
                {
                    Text = "will you come to college?",
                    BoundingBox = new TextBoundingBox { X = 112, Y = 200, Width = 210, Height = 14 }
                }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 700);

        Assert.Equal("When will you come to college?", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_merges_three_same_row_segments()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine { Text = "Yea", BoundingBox = new TextBoundingBox { X = 40, Y = 300, Width = 34, Height = 14 } },
                new RecognizedTextLine { Text = "it's fine", BoundingBox = new TextBoundingBox { X = 80, Y = 300, Width = 70, Height = 14 } },
                new RecognizedTextLine { Text = "for now", BoundingBox = new TextBoundingBox { X = 156, Y = 300, Width = 64, Height = 14 } }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 700);

        Assert.Equal("Yea it's fine for now", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_combines_all_lines_of_multiline_bubble()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine { Text = "I'm in those always get weird fast", BoundingBox = new TextBoundingBox { X = 40, Y = 200, Width = 260, Height = 16 } },
                new RecognizedTextLine { Text = "Would you rather be able to teleport anywhere once a day", BoundingBox = new TextBoundingBox { X = 40, Y = 220, Width = 330, Height = 16 } },
                new RecognizedTextLine { Text = "or never be late again but you can only travel by walking?", BoundingBox = new TextBoundingBox { X = 40, Y = 240, Width = 330, Height = 16 } },
                new RecognizedTextLine { Text = "8:36 am", BoundingBox = new TextBoundingBox { X = 300, Y = 262, Width = 50, Height = 10 } }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 700);

        Assert.StartsWith("I'm in those always get weird fast", latest);
        Assert.Contains("Would you rather be able to teleport", latest);
        Assert.Contains("travel by walking?", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_preserves_long_multiline_message_without_truncation()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine { Text = "I'd pick movie quotes too — 'I'll be back' covers like 70% of life situations.", BoundingBox = new TextBoundingBox { X = 40, Y = 200, Width = 360, Height = 16 } },
                new RecognizedTextLine { Text = "Dance-only would end with me getting arrested for miming.", BoundingBox = new TextBoundingBox { X = 40, Y = 220, Width = 340, Height = 16 } },
                new RecognizedTextLine { Text = "Next: Would you rather always know the exact date of your death", BoundingBox = new TextBoundingBox { X = 40, Y = 240, Width = 360, Height = 16 } },
                new RecognizedTextLine { Text = "or never know, but every birthday you get a mysterious gift with no note?", BoundingBox = new TextBoundingBox { X = 40, Y = 260, Width = 360, Height = 16 } },
                new RecognizedTextLine { Text = "10:29 am", BoundingBox = new TextBoundingBox { X = 300, Y = 282, Width = 55, Height = 10 } }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 700);

        Assert.StartsWith("I'd pick movie quotes too", latest);
        Assert.Contains("getting arrested for miming", latest);
        Assert.Contains("always know the exact date of your death", latest);
        Assert.EndsWith("mysterious gift with no note?", latest);
        Assert.DoesNotContain("...", latest);
    }

    [Fact]
    public void ExtractLatestIncomingMessage_keeps_separate_timestamped_bubbles_apart()
    {
        var ocr = new OcrExtractionResult
        {
            Success = true,
            Lines =
            [
                new RecognizedTextLine { Text = "Ok", BoundingBox = new TextBoundingBox { X = 40, Y = 200, Width = 30, Height = 16 } },
                new RecognizedTextLine { Text = "11:45 pm", BoundingBox = new TextBoundingBox { X = 90, Y = 218, Width = 55, Height = 10 } },
                new RecognizedTextLine { Text = "Be alert", BoundingBox = new TextBoundingBox { X = 40, Y = 250, Width = 80, Height = 16 } },
                new RecognizedTextLine { Text = "11:46 pm", BoundingBox = new TextBoundingBox { X = 90, Y = 268, Width = 55, Height = 10 } }
            ]
        };

        var latest = WhatsAppOcrTextNormalizer.ExtractLatestIncomingMessage(string.Empty, ocr, 700);

        Assert.Equal("Be alert", latest);
    }

    [Fact]
    public void PickLatestContactMessage_ignores_timestamp_only_lines()
    {
        var messages = new List<WhatsAppMessage>
        {
            new() { Text = "nee personal ki pampu", Sender = MessageSender.Contact },
            new() { Text = "8:05 am", Sender = MessageSender.Contact },
            new() { Text = "hmm", Sender = MessageSender.Contact }
        };

        var latest = WhatsAppOcrQualityHelper.PickLatestContactMessage(messages);

        Assert.Equal("hmm", latest);
    }

    [Fact]
    public void LooksLikeWinSparkPanelOcr_detects_own_ui_labels()
    {
        var panelText =
            "LATEST MESSAGE AUTO QUEUE Captured 16 messages via OCR-ScreenChat SUGGESTED REPLY Capture & draft reply";

        Assert.True(WhatsAppOcrQualityHelper.LooksLikeWinSparkPanelOcr(panelText));
        Assert.True(WhatsAppOcrQualityHelper.IsGarbageMessage(panelText));
        Assert.False(WhatsAppOcrQualityHelper.IsValidIncomingReplyTarget(panelText));
    }

    [Fact]
    public void IsWinSparkUiNoise_detects_auto_queue_compose_ocr()
    {
        var text = "A TO Q'EUE auto queue (analyze open chat";

        Assert.True(WhatsAppOcrQualityHelper.IsWinSparkUiNoise(text));
        Assert.False(WhatsAppOcrQualityHelper.DraftTextPresent(text, "What's that about? Sounds interesting!"));
    }
}
