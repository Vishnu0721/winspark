using System.Diagnostics;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppCaptureValidationService : IWhatsAppCaptureValidationService
{
    private readonly WhatsAppOcrMessageExtractor _extractor;
    private readonly WhatsAppCaptureTraceStore _traceStore;

    public WhatsAppCaptureValidationService(
        WhatsAppOcrMessageExtractor extractor,
        WhatsAppCaptureTraceStore traceStore)
    {
        _extractor = extractor;
        _traceStore = traceStore;
    }

    public WhatsAppCaptureTrace? LastTrace => _traceStore.LastTrace;

    public async Task<WhatsAppCaptureValidationResult> ValidateCaptureAsync(
        long? windowHandle = null,
        CancellationToken cancellationToken = default)
    {
        var handle = WhatsAppCaptureHandleResolver.Resolve(windowHandle ?? ResolveWhatsAppHandle());
        if (handle <= 0)
        {
            var fail = new WhatsAppCaptureValidationResult
            {
                Success = false,
                FailureReason = WhatsAppCaptureFailureReason.WindowNotFound,
                StatusMessage = "WhatsApp window not found — open WhatsApp Desktop first."
            };
            return fail;
        }

        return await _extractor.ValidateCaptureAsync(handle, cancellationToken).ConfigureAwait(false);
    }

    private static long ResolveWhatsAppHandle()
    {
        var proc = Process.GetProcessesByName("WhatsApp").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        return proc?.MainWindowHandle.ToInt64() ?? 0;
    }
}
