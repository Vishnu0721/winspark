using System.Text;
using System.Windows.Automation;
using WinSpark.Domain.Utilities;
using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public static class WhatsAppConversationStateHelper
{
    public static bool IsConversationOpen(long windowHandle)
    {
        var title = GetActiveConversationTitle(windowHandle);
        if (!string.IsNullOrWhiteSpace(title) &&
            WhatsAppChatNameRules.IsLikelyChatName(title))
        {
            return true;
        }

        // WhatsApp Desktop often keeps the HWND title as "WhatsApp" even with a chat open.
        return HasVisibleComposeInput(windowHandle);
    }

    public static bool HasVisibleComposeInput(long windowHandle)
    {
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        try
        {
            var root = AutomationElement.FromHandle(new IntPtr(boundsHandle));
            if (root is null)
                return false;

            return WhatsAppUiAutomation.FindComposeInput(root) is not null;
        }
        catch
        {
            return false;
        }
    }

    public static bool WaitForVisibleComposeInput(long windowHandle, int timeoutMs = 4000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (HasVisibleComposeInput(windowHandle))
                return true;

            Thread.Sleep(150);
        }

        return false;
    }

    public static bool IsSendableConversationOpen(long windowHandle, string expectedChatName)
    {
        var active = GetActiveConversationTitle(windowHandle);
        if (string.IsNullOrWhiteSpace(active))
            return false;
        if (WhatsAppChatNameRules.IsSystemOrListViewTitle(active))
            return false;
        if (!WhatsAppChatNameRules.IsLikelyChatName(active))
            return false;
        if (string.IsNullOrWhiteSpace(expectedChatName))
            return true;

        return WhatsAppChatNameRules.ChatNamesMatch(expectedChatName, active);
    }

    public static string? GetActiveConversationTitle(long windowHandle)
    {
        foreach (var title in EnumerateCandidateTitles(windowHandle))
        {
            if (WhatsAppChatDetector.IsGenericWhatsAppTitle(title))
                continue;

            var chat = WhatsAppUiAutomation.ExtractConversationTitle(title);
            if (!WhatsAppChatDetector.IsGenericWhatsAppTitle(chat))
                return chat;
        }

        return null;
    }

    public static bool IsClickInChatListRegion(long windowHandle, int clickScreenX, int clickScreenY)
    {
        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out var rect, out var width, out var height))
            return false;

        if (clickScreenX < rect.Left || clickScreenY < rect.Top ||
            clickScreenX > rect.Right || clickScreenY > rect.Bottom)
        {
            return false;
        }

        var relX = (double)(clickScreenX - rect.Left) / width;
        var relY = (double)(clickScreenY - rect.Top) / height;
        // Stay in the left chat list only — below search, above overlap with the title bar.
        return relX is >= 0.03 and <= 0.32 && relY is >= 0.10 and <= 0.98;
    }

    /// <summary>
    /// Clicks on the conversation title bar open Group Info and block compose — never automate here.
    /// </summary>
    public static bool IsClickOnChatHeader(long windowHandle, int clickScreenX, int clickScreenY)
    {
        if (!TryGetRelativePosition(windowHandle, clickScreenX, clickScreenY, out var relX, out var relY))
            return false;

        return relX is >= 0.26 and <= 0.92 && relY <= 0.10;
    }

    public static bool TryGetRelativePosition(long windowHandle, int screenX, int screenY, out double relX, out double relY)
    {
        relX = 0;
        relY = 0;

        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out var rect, out var width, out var height))
            return false;

        if (screenX < rect.Left || screenY < rect.Top || screenX > rect.Right || screenY > rect.Bottom)
            return false;

        relX = (double)(screenX - rect.Left) / width;
        relY = (double)(screenY - rect.Top) / height;
        return true;
    }

    private static IEnumerable<string> EnumerateCandidateTitles(long windowHandle)
    {
        var observation = WhatsAppCaptureHandleResolver.Resolve(windowHandle);
        if (observation > 0)
        {
            var observationTitle = GetWindowTitle(observation);
            if (!string.IsNullOrWhiteSpace(observationTitle))
                yield return observationTitle;
        }

        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle > 0 && boundsHandle != observation)
        {
            var boundsTitle = GetWindowTitle(boundsHandle);
            if (!string.IsNullOrWhiteSpace(boundsTitle))
                yield return boundsTitle;
        }

        if (windowHandle > 0 && windowHandle != observation && windowHandle != boundsHandle)
        {
            var directTitle = GetWindowTitle(windowHandle);
            if (!string.IsNullOrWhiteSpace(directTitle))
                yield return directTitle;
        }
    }

    private static string GetWindowTitle(long windowHandle)
    {
        var handle = new IntPtr(windowHandle);
        if (!WindowActionNativeMethods.IsWindow(handle))
            return string.Empty;

        var length = NativeMethods.GetWindowTextLength(handle);
        if (length <= 0)
            return string.Empty;

        var builder = new StringBuilder(length + 1);
        _ = NativeMethods.GetWindowText(handle, builder, builder.Capacity);
        return builder.ToString();
    }
}
