using System.Diagnostics;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Services.WhatsApp;

public sealed class WhatsAppConversationSessionService : IWhatsAppConversationSessionService
{
    private static readonly TimeSpan SessionMaxAge = TimeSpan.FromMinutes(30);
    private readonly object _lock = new();
    private WhatsAppConversationSession? _current;

    public WhatsAppConversationSession? Current
    {
        get { lock (_lock) return _current; }
    }

    public void Set(WhatsAppConversationSession session)
    {
        lock (_lock) _current = session;
    }

    public void UpdateGeneratedReply(string reply)
    {
        lock (_lock)
        {
            if (_current is null)
                return;
            _current.GeneratedReply = reply;
        }
    }

    public (bool Valid, string Reason) TryRevalidate()
    {
        lock (_lock)
        {
            if (_current is null)
                return (false, "No active conversation session — run Analyze Conversation first.");

            if (_current.IsExpired(SessionMaxAge))
                return (false, "Session expired — run Analyze Conversation again.");

            var handle = new IntPtr(_current.WindowHandle);
            if (!WindowActionNativeMethods.IsWindow(handle))
                return (false, "WhatsApp window is no longer available.");

            try
            {
                var proc = Process.GetProcessById(_current.ProcessId);
                if (proc.HasExited)
                    return (false, "WhatsApp process has exited.");
            }
            catch
            {
                return (false, "WhatsApp process is not running.");
            }

            return (true, "Session valid");
        }
    }

    public (bool Valid, string Reason) TryRevalidateChat(ChatFingerprint? currentFingerprint)
    {
        var (valid, reason) = TryRevalidate();
        if (!valid)
            return (valid, reason);

        lock (_lock)
        {
            if (_current?.Fingerprint is null || currentFingerprint is null)
                return (true, "Session valid");

            if (!_current.Fingerprint.MatchesContext(currentFingerprint))
                return (false, "WhatsApp chat changed — reopen the same chat and analyze again.");

            return (true, "Session valid");
        }
    }
}
