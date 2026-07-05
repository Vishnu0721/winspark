using WinSpark.Infrastructure.Native;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

/// <summary>Screen clicks using the same relative regions as <see cref="WhatsAppVisualLayoutService"/>.</summary>
internal static class WhatsAppLayoutClickHelper
{
    private static readonly Dictionary<string, (double X, double Y, double W, double H)> Regions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ChatList"] = (0.05, 0.06, 0.27, 0.94),
        ["SearchBox"] = (0.06, 0.04, 0.24, 0.06),
        ["MessageArea"] = (0.22, 0.08, 0.78, 0.84),
        ["MessageAreaRecent"] = (0.22, 0.50, 0.78, 0.30),
        ["ComposeArea"] = (0.28, 0.80, 0.72, 0.20),
    };

    /// <summary>Left nav Chats icon — safe during refresh (does not hit a chat row).</summary>
    public static bool TryClickNavChatsSafe(long windowHandle) =>
        TryClickWindowRelative(windowHandle, 0.025, 0.10);

    public static bool TryClickComposeInputSafe(long windowHandle)
    {
        // Bottom-center of the right pane — "Type a message" row, below message bubbles/URLs.
        return TryClickWindowRelative(windowHandle, 0.58, 0.94);
    }

    /// <summary>Right conversation header — safe to dismiss search focus without hitting message links.</summary>
    public static bool TryClickRightPaneHeaderSafe(long windowHandle) =>
        TryClickWindowRelative(windowHandle, 0.55, 0.06);

    public static bool TryClickSearchBoxSafe(long windowHandle) =>
        TryClickRegionCenter(windowHandle, "SearchBox");

    public static bool TryClickRegionCenter(long windowHandle, string regionName)
    {
        if (!TryGetRegionCenter(windowHandle, regionName, out var x, out var y))
            return false;

        WhatsAppMouseHelper.TryClickWhatsAppWindow(windowHandle, x, y);
        return true;
    }

    /// <summary>Click a point relative to the WhatsApp window (0..1).</summary>
    public static bool TryClickWindowRelative(long windowHandle, double relX, double relY)
    {
        if (!TryGetWindowRelativePoint(windowHandle, relX, relY, out var x, out var y))
            return false;

        if (WhatsAppConversationStateHelper.IsClickOnChatHeader(windowHandle, x, y))
            return false;

        WhatsAppMouseHelper.TryClickWhatsAppWindow(windowHandle, x, y);
        return true;
    }

    public static bool TryGetWindowRelativePoint(long windowHandle, double relX, double relY, out int x, out int y)
    {
        x = 0;
        y = 0;

        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out var rect, out var width, out var height))
            return false;

        if (width < 100 || height < 100)
            return false;

        x = rect.Left + (int)(width * relX);
        y = rect.Top + (int)(height * relY);
        return true;
    }

    public static bool TryGetRegionCenter(long windowHandle, string regionName, out int x, out int y)
    {
        x = 0;
        y = 0;

        if (!Regions.TryGetValue(regionName, out var rel))
            return false;

        var boundsHandle = WhatsAppCaptureHandleResolver.ResolveCaptureBoundsHandle(windowHandle);
        if (boundsHandle <= 0)
            boundsHandle = windowHandle;

        if (!WhatsAppCaptureHandleResolver.TryGetScreenBounds(boundsHandle, out var rect, out var width, out var height))
            return false;

        if (width < 100 || height < 100)
            return false;

        // ComposeArea: click the "Type a message" row (~upper quarter), not the bottom toolbar.
        // SearchBox: click the center of the search field.
        var verticalFraction = regionName switch
        {
            "ComposeArea" => 0.22,
            "SearchBox" => 0.50,
            _ => 0.75
        };
        x = rect.Left + (int)(width * (rel.X + rel.W / 2.0));
        y = rect.Top + (int)(height * (rel.Y + rel.H * verticalFraction));
        return true;
    }
}
