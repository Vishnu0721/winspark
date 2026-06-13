namespace WinSpark.AI.Services.Conversation;

internal static class AiTokenEstimator
{
    public static int Estimate(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, text.Length / 4);
}
