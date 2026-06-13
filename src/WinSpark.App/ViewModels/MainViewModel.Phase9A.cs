using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IOcrDiagnosticsService _ocrDiagnostics = null!;

    [ObservableProperty] private string _ocrDiagnosticsStatus = "OCR diagnostics ready.";
    [ObservableProperty] private string _ocrRecognizedText = string.Empty;
    [ObservableProperty] private string _ocrConfidenceDisplay = string.Empty;
    [ObservableProperty] private string _ocrDetectedChatName = string.Empty;
    [ObservableProperty] private string _ocrDetectedMessages = string.Empty;
    [ObservableProperty] private string _phase9ACompletionStatus = string.Empty;
    [ObservableProperty] private ImageSource? _ocrPreviewImage;

    private byte[]? _lastOcrImageBytes;

    private void InitializePhase9A(IOcrDiagnosticsService ocrDiagnostics)
    {
        _ocrDiagnostics = ocrDiagnostics;
    }

    private long? FindWhatsAppWindowHandle()
    {
        var window = _discoveryEngine.CurrentSnapshot?.Windows.FirstOrDefault(w =>
            w.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase));
        return window?.Handle;
    }

    [RelayCommand]
    private Task OcrCaptureAsync() =>
        RunSafeAsync(async () =>
        {
            var handle = FindWhatsAppWindowHandle();
            if (handle is null)
            {
                await _dispatcher.InvokeAsync(() => OcrDiagnosticsStatus = "WhatsApp window not found.");
                return;
            }

            var result = await _ocrDiagnostics.CaptureAsync(handle.Value).ConfigureAwait(false);
            _lastOcrImageBytes = result.ImageBytes;
            await _dispatcher.InvokeAsync(() =>
            {
                OcrPreviewImage = CreateImageSource(result.ImageBytes);
                OcrDiagnosticsStatus = result.Message;
            });
        }, msg => OcrDiagnosticsStatus = msg, "OCR capture");

    [RelayCommand]
    private Task OcrRunAsync() =>
        RunSafeAsync(async () =>
        {
            var handle = FindWhatsAppWindowHandle();
            if (handle is null)
            {
                await _dispatcher.InvokeAsync(() => OcrDiagnosticsStatus = "WhatsApp window not found.");
                return;
            }

            await _dispatcher.InvokeAsync(() => OcrDiagnosticsStatus = "Running OCR on chat regions…");
            var result = await Task.Run(async () =>
                await _ocrDiagnostics.RunOcrAsync(handle.Value).ConfigureAwait(false)).ConfigureAwait(false);
            _lastOcrImageBytes = result.ImageBytes;
            await _dispatcher.InvokeAsync(() =>
            {
                OcrPreviewImage = CreateImageSource(result.ImageBytes);
                OcrRecognizedText = result.RecognizedText;
                OcrConfidenceDisplay = $"{result.Confidence:F0}%";
                OcrDetectedChatName = result.DetectedChatName;
                OcrDetectedMessages = result.DetectedMessages.Count > 0
                    ? string.Join("\n", result.DetectedMessages)
                    : result.RecognizedText;
                OcrDiagnosticsStatus = result.Success ? "OCR complete" : result.Message;
            });
        }, msg => OcrDiagnosticsStatus = msg, "OCR run");

    [RelayCommand]
    private Task OcrCopyTextAsync() =>
        RunSafeAsync(async () =>
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (!string.IsNullOrWhiteSpace(OcrRecognizedText))
                    Clipboard.SetText(OcrRecognizedText);
            });
            await _dispatcher.InvokeAsync(() => OcrDiagnosticsStatus = "OCR text copied to clipboard.");
        }, msg => OcrDiagnosticsStatus = msg, "Copy OCR text");

    [RelayCommand]
    private Task OcrSaveSnapshotAsync() =>
        RunSafeAsync(async () =>
        {
            if (_lastOcrImageBytes is null || _lastOcrImageBytes.Length == 0)
            {
                await _dispatcher.InvokeAsync(() => OcrDiagnosticsStatus = "Capture or run OCR first.");
                return;
            }

            var path = await _ocrDiagnostics.SaveSnapshotAsync(_lastOcrImageBytes, OcrRecognizedText).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => OcrDiagnosticsStatus = $"Snapshot saved: {path}");
        }, msg => OcrDiagnosticsStatus = msg, "Save OCR snapshot");

    private static ImageSource? CreateImageSource(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
            return null;

        using var ms = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
