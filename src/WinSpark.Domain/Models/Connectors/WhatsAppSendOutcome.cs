namespace WinSpark.Domain.Models.Connectors;

/// <summary>
/// Fetch-Webhook send result — delivery is positively confirmed, failed, or unconfirmed.
/// </summary>
public enum WhatsAppSendOutcome
{
    /// <summary>Message text found in recent area OCR and correct chat header/compose confirmed.</summary>
    Delivered,

    /// <summary>Wrong chat, no usable chat state, or paste+Enter did not complete.</summary>
    Failed,

    /// <summary>Paste+Enter attempted but delivery into the correct chat could not be positively confirmed.</summary>
    Unknown
}
