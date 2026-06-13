namespace WinSpark.Domain.Models.Vision;

public sealed class RecognizedTextLine
{
    public string Text { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public TextBoundingBox BoundingBox { get; init; } = new();
}

public sealed class TextBoundingBox
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class OcrExtractionResult
{
    public string Text { get; init; } = string.Empty;
    public double Confidence { get; init; }
    public IReadOnlyList<RecognizedTextLine> Lines { get; init; } = [];
    public IReadOnlyList<TextBoundingBox> BoundingBoxes { get; init; } = [];
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class CaptureRegion
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public static CaptureRegion FromRelative(int windowWidth, int windowHeight, double xPct, double yPct, double wPct, double hPct) =>
        new()
        {
            X = (int)(windowWidth * xPct),
            Y = (int)(windowHeight * yPct),
            Width = Math.Max(1, (int)(windowWidth * wPct)),
            Height = Math.Max(1, (int)(windowHeight * hPct))
        };
}

public enum WindowCaptureArea
{
    FullWindow,
    ChatHeader,
    MessageArea,
    InputArea,
    Sidebar,
    Custom
}

public sealed class WindowCaptureMetadata
{
    public string Area { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public int WindowWidth { get; init; }
    public int WindowHeight { get; init; }
}

public sealed class WindowCapture
{
    public byte[] ImageBytes { get; init; } = [];
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
    public long WindowHandle { get; init; }
    public WindowCaptureMetadata Metadata { get; init; } = new();
    public CaptureRegion? Region { get; init; }
}
