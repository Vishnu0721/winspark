namespace WinSpark.App.ViewModels;

public sealed class UnreadChatItemViewModel
{
    public string ChatName { get; init; } = string.Empty;
    public int UnreadCount { get; init; }
    public string TimeDisplay { get; init; } = "—";
    public bool IsNew { get; init; }
    public int ClickScreenX { get; init; }
    public int ClickScreenY { get; init; }

    public bool HasTrustedClickCoords => ClickScreenX > 0 && ClickScreenY > 0;

    public string Initials
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ChatName))
                return "?";

            var parts = ChatName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";

            return char.ToUpperInvariant(ChatName[0]).ToString();
        }
    }
}
