using System.Collections.Concurrent;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Models.Vision;

namespace WinSpark.Infrastructure.Connectors.WhatsApp;

public sealed class WhatsAppVisualLayoutService : IWhatsAppVisualLayoutService
{
    private static readonly ConcurrentDictionary<string, int> SuccessCounts = new();

    private static readonly Dictionary<string, (double X, double Y, double W, double H)> Defaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sidebar"] = (0.0, 0.0, 0.32, 1.0),
        ["NavStrip"] = (0.0, 0.05, 0.05, 0.18),
        ["ChatList"] = (0.05, 0.06, 0.27, 0.94),
        ["SearchBox"] = (0.06, 0.04, 0.24, 0.06),
        ["ChatHeader"] = (0.28, 0.0, 0.72, 0.08),
        ["MessageArea"] = (0.22, 0.08, 0.78, 0.84),
        ["MessageAreaRecent"] = (0.22, 0.50, 0.78, 0.30),
        ["ComposeArea"] = (0.28, 0.80, 0.72, 0.20),
        ["UnreadBadge"] = (0.22, 0.02, 0.06, 0.04)
    };

    public WhatsAppVisualLayout GetLayout(int windowWidth, int windowHeight)
    {
        var regions = new Dictionary<string, VisualLayoutRegion>(StringComparer.OrdinalIgnoreCase);
        var confidences = new List<double>();

        foreach (var (name, rel) in Defaults)
        {
            var region = BuildRegion(windowWidth, windowHeight, name, rel.X, rel.Y, rel.W, rel.H);
            regions[name] = region;
            confidences.Add(region.Confidence);
        }

        return new WhatsAppVisualLayout
        {
            WindowWidth = windowWidth,
            WindowHeight = windowHeight,
            OverallConfidence = confidences.Count == 0 ? 0 : confidences.Average(),
            Regions = regions
        };
    }

    public CaptureRegion GetRegion(int windowWidth, int windowHeight, string regionName)
    {
        if (!Defaults.TryGetValue(regionName, out var rel))
            return new CaptureRegion { X = 0, Y = 0, Width = Math.Max(1, windowWidth), Height = Math.Max(1, windowHeight) };

        var layoutRegion = BuildRegion(windowWidth, windowHeight, regionName, rel.X, rel.Y, rel.W, rel.H);
        return new CaptureRegion
        {
            X = layoutRegion.X,
            Y = layoutRegion.Y,
            Width = layoutRegion.Width,
            Height = layoutRegion.Height
        };
    }

    public void RecordSuccessfulCapture(int windowWidth, int windowHeight, string regionName)
    {
        var key = $"{windowWidth}x{windowHeight}:{regionName}";
        SuccessCounts.AddOrUpdate(key, 1, (_, c) => c + 1);
    }

    private static VisualLayoutRegion BuildRegion(int w, int h, string name, double xPct, double yPct, double wPct, double hPct)
    {
        var capture = CaptureRegion.FromRelative(w, h, xPct, yPct, wPct, hPct);
        var key = $"{w}x{h}:{name}";
        var successes = SuccessCounts.GetValueOrDefault(key, 0);
        var confidence = Math.Clamp(55 + successes * 5, 55, 98);

        return new VisualLayoutRegion
        {
            Name = name,
            X = capture.X,
            Y = capture.Y,
            Width = capture.Width,
            Height = capture.Height,
            Confidence = confidence
        };
    }
}
