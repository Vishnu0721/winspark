using WinSpark.Domain.Models.AI;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppCaptureTraceStore
{
    private WhatsAppCaptureTrace? _last;

    public WhatsAppCaptureTrace? LastTrace => _last;

    public void Set(WhatsAppCaptureTrace trace) => _last = trace;
}
