namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>Returns WhatsApp to the full Chats list without opening a row or typing in search.</summary>
internal static class WhatsAppSearchUiHelper
{
    public static void ClearToFullChatList(long windowHandle)
    {
        if (!WhatsAppKeyboardAutomation.FocusWindow(windowHandle))
            return;

        // Clearing the search query (not clicking a guessed nav-icon pixel) is the
        // reliable way to restore the full chat list before an OCR/UIA refresh scan.
        WhatsAppKeyboardAutomation.ClearSearchToFullChatList(windowHandle);
    }
}
