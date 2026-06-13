using WinSpark.Domain.Models.AI;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppSendTraceStore
{
    private WhatsAppSendTrace? _last;

    public WhatsAppSendTrace? LastTrace => _last;

    public void Set(WhatsAppSendTrace trace) => _last = trace;
}
