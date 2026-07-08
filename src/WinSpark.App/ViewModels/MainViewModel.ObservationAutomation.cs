using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Domain.Utilities;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IObservationWindowAutomationService _observationAutomationService = null!;

    [ObservableProperty] private string _browserNavigateQuery = string.Empty;
    [ObservableProperty] private string _browserActionStatus = string.Empty;
    [ObservableProperty] private BrowserTabItemViewModel? _selectedBrowserTab;
    [ObservableProperty] private string _appActionStatus = string.Empty;
    [ObservableProperty] private string _outlookDraftTo = string.Empty;
    [ObservableProperty] private string _outlookDraftSubject = string.Empty;
    [ObservableProperty] private string _outlookDraftBody = string.Empty;
    [ObservableProperty] private string _outlookMailSender = string.Empty;
    [ObservableProperty] private string _outlookMailSenderEmail = string.Empty;
    [ObservableProperty] private string _outlookMailSubject = string.Empty;
    [ObservableProperty] private string _outlookMailReceived = string.Empty;
    [ObservableProperty] private string _outlookMailPreview = string.Empty;
    [ObservableProperty] private string _outlookMailSummary = string.Empty;
    [ObservableProperty] private bool _outlookAssistedSendEnabled;
    [ObservableProperty] private bool _showOutlookSendConfirmation;
    [ObservableProperty] private string _outlookSendPreviewTo = string.Empty;
    [ObservableProperty] private string _outlookSendPreviewSubject = string.Empty;

    public ObservableCollection<BrowserTabItemViewModel> BrowserTabs { get; } = [];
    public ObservableCollection<string> BrowserQuickActions { get; } = [];
    public ObservableCollection<string> AppQuickActions { get; } = [];

    public bool HasBrowserAutomationPanel => BrowserTabs.Count > 0 || BrowserQuickActions.Count > 0;
    public bool HasBrowserTabs => BrowserTabs.Count > 0;
    public bool HasAppAutomationPanel => AppQuickActions.Count > 0;
    public bool IsOutlookAutomationAvailable => SelectedAppObservationKind == AppObservationKind.Outlook;
    public bool HasOutlookCapturedMail => !string.IsNullOrWhiteSpace(OutlookMailSubject) || !string.IsNullOrWhiteSpace(OutlookMailPreview);

    private void InitializeObservationAutomation(IObservationWindowAutomationService observationAutomationService)
    {
        _observationAutomationService = observationAutomationService;
    }

    internal void PopulateBrowserAutomationTargets(
        BrowserCaptureReport? report,
        IReadOnlyList<BrowserTabInfo> tabs)
    {
        BrowserTabs.Clear();
        BrowserQuickActions.Clear();

        foreach (var tab in tabs)
        {
            BrowserTabs.Add(new BrowserTabItemViewModel(tab.Title, tab.IsSelected));
        }

        SelectedBrowserTab = BrowserTabs.FirstOrDefault(t => t.IsSelected) ?? BrowserTabs.FirstOrDefault();

        if (report is not null)
        {
            var sections = report.Sections
                .Select(s => (s.Title, (IReadOnlyList<string>)s.Items))
                .ToList();

            foreach (var action in ObservationActionRules.CollectQuickActions(sections))
                BrowserQuickActions.Add(action);
        }

        OnPropertyChanged(nameof(HasBrowserAutomationPanel));
        OnPropertyChanged(nameof(HasBrowserTabs));
    }

    internal void PopulateAppAutomationTargets(BrowserCaptureReport? report)
    {
        AppQuickActions.Clear();

        if (report is not null)
        {
            var sections = report.Sections
                .Select(s => (s.Title, (IReadOnlyList<string>)s.Items))
                .ToList();

            foreach (var action in ObservationActionRules.CollectQuickActions(sections))
                AppQuickActions.Add(action);
        }

        OnPropertyChanged(nameof(HasAppAutomationPanel));
    }

    internal void ClearBrowserAutomationTargets()
    {
        BrowserTabs.Clear();
        BrowserQuickActions.Clear();
        BrowserNavigateQuery = string.Empty;
        BrowserActionStatus = string.Empty;
        SelectedBrowserTab = null;
        OnPropertyChanged(nameof(HasBrowserAutomationPanel));
        OnPropertyChanged(nameof(HasBrowserTabs));
    }

    internal void ClearAppAutomationTargets()
    {
        AppQuickActions.Clear();
        AppActionStatus = string.Empty;
        OutlookDraftTo = string.Empty;
        OutlookDraftSubject = string.Empty;
        OutlookDraftBody = string.Empty;
        OutlookMailSender = string.Empty;
        OutlookMailSenderEmail = string.Empty;
        OutlookMailSubject = string.Empty;
        OutlookMailReceived = string.Empty;
        OutlookMailPreview = string.Empty;
        OutlookMailSummary = string.Empty;
        OutlookAssistedSendEnabled = false;
        ShowOutlookSendConfirmation = false;
        OutlookSendPreviewTo = string.Empty;
        OutlookSendPreviewSubject = string.Empty;
        OnPropertyChanged(nameof(HasAppAutomationPanel));
        OnPropertyChanged(nameof(HasOutlookCapturedMail));
    }

    [RelayCommand]
    private Task SwitchBrowserTabAsync()
    {
        var tab = SelectedBrowserTab;
        if (tab is null || string.IsNullOrWhiteSpace(tab.Title))
            return Task.CompletedTask;

        return RunBrowserUserActionAsync(
            handle => _observationAutomationService.SelectBrowserTabAsync(handle, tab.Title, CancellationToken.None),
            status => BrowserActionStatus = status);
    }

    [RelayCommand]
    private Task NavigateBrowserAsync()
    {
        if (string.IsNullOrWhiteSpace(BrowserNavigateQuery))
        {
            BrowserActionStatus = "Enter a URL or search term first.";
            return Task.CompletedTask;
        }

        var query = BrowserNavigateQuery.Trim();
        return RunBrowserUserActionAsync(
            handle => _observationAutomationService.ExecuteBrowserCommandAsync(handle, query, CancellationToken.None),
            status => BrowserActionStatus = status);
    }

    [RelayCommand]
    private Task InvokeBrowserActionAsync(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return Task.CompletedTask;

        return RunBrowserUserActionAsync(
            handle => _observationAutomationService.InvokeBrowserControlAsync(handle, label, CancellationToken.None),
            status => BrowserActionStatus = status);
    }

    [RelayCommand]
    private Task InvokeAppActionAsync(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return Task.CompletedTask;

        return RunAppUserActionAsync(
            handle => _observationAutomationService.InvokeAppControlAsync(handle, label, CancellationToken.None),
            status => AppActionStatus = status);
    }

    [RelayCommand]
    private Task OpenOutlookLatestUnreadAsync() =>
        RunAppUserActionAsync(
            handle => _observationAutomationService.OpenOutlookLatestUnreadAsync(handle, CancellationToken.None),
            status => AppActionStatus = status);

    [RelayCommand]
    private Task CreateOutlookDraftAsync()
    {
        if (string.IsNullOrWhiteSpace(OutlookDraftTo) &&
            string.IsNullOrWhiteSpace(OutlookDraftSubject) &&
            string.IsNullOrWhiteSpace(OutlookDraftBody))
        {
            AppActionStatus = "Enter at least one draft field (To, Subject, or Body).";
            return Task.CompletedTask;
        }

        var to = OutlookDraftTo.Trim();
        var subject = OutlookDraftSubject.Trim();
        var body = OutlookDraftBody.Trim();

        return RunAppUserActionAsync(
            handle => _observationAutomationService.CreateOutlookDraftAsync(handle, to, subject, body, CancellationToken.None),
            status => AppActionStatus = status);
    }

    [RelayCommand]
    private Task PrepareOutlookSendApprovalAsync()
    {
        if (!OutlookAssistedSendEnabled)
        {
            AppActionStatus = "Enable Assisted Send first. Default mode stays manual.";
            return Task.CompletedTask;
        }

        var to = OutlookDraftTo.Trim();
        var subject = OutlookDraftSubject.Trim();
        var body = OutlookDraftBody.Trim();
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(body))
        {
            AppActionStatus = "Prepare draft subject and body first.";
            return Task.CompletedTask;
        }

        OutlookSendPreviewTo = string.IsNullOrWhiteSpace(to) ? "(no recipient)" : to;
        OutlookSendPreviewSubject = subject;
        ShowOutlookSendConfirmation = true;
        AppActionStatus = "Approval required. Review recipient and subject below.";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task CancelOutlookSendApprovalAsync()
    {
        ShowOutlookSendConfirmation = false;
        AppActionStatus = "Approved send canceled. Manual send remains available.";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ConfirmOutlookSendAsync()
    {
        if (!ShowOutlookSendConfirmation || !OutlookAssistedSendEnabled)
            return Task.CompletedTask;

        var to = OutlookDraftTo.Trim();
        var subject = OutlookDraftSubject.Trim();
        var body = OutlookDraftBody.Trim();

        ShowOutlookSendConfirmation = false;
        return RunAppUserActionAsync(
            handle => _observationAutomationService.SendOutlookDraftAsync(handle, to, subject, body, CancellationToken.None),
            status => AppActionStatus = status);
    }

    [RelayCommand]
    private Task CaptureOutlookSelectedMailAsync() =>
        RunAppUserActionAsync(async handle =>
        {
            var result = await _observationAutomationService
                .CaptureOutlookSelectedMailAsync(handle, CancellationToken.None)
                .ConfigureAwait(false);

            if (result.Success && result.Mail is not null)
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    OutlookMailSubject = result.Mail.Subject;
                    OutlookMailSender = result.Mail.Sender;
                    OutlookMailSenderEmail = result.Mail.SenderEmail;
                    OutlookMailReceived = result.Mail.Received;
                    OutlookMailPreview = string.IsNullOrWhiteSpace(result.Mail.BodySnippet)
                        ? result.Mail.Preview
                        : result.Mail.BodySnippet;
                    if (!string.IsNullOrWhiteSpace(result.Mail.SenderEmail))
                        OutlookDraftTo = result.Mail.SenderEmail;
                    OnPropertyChanged(nameof(HasOutlookCapturedMail));
                });
            }

            return new ObservationActionResult
            {
                Success = result.Success,
                Message = result.Message
            };
        }, status => AppActionStatus = status);

    [RelayCommand]
    private Task SummarizeOutlookMailAsync()
    {
        if (!HasOutlookCapturedMail)
        {
            AppActionStatus = "Capture selected mail first.";
            return Task.CompletedTask;
        }

        return RunAppUserActionAsync(async _ =>
        {
            var context = BuildOutlookContextPrompt();
            var prompt =
                "Summarize this email in 3 short bullet lines: purpose, key asks, and urgency. " +
                "Keep factual and concise.\n\n" + context;

            var gpt = await _gptService.GenerateReplyAsync(prompt, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            var summary = gpt.Success
                ? gpt.Reply.Trim()
                : BuildOutlookSummaryFallback();

            await _dispatcher.InvokeAsync(() =>
            {
                OutlookMailSummary = summary;
                OnPropertyChanged(nameof(HasOutlookCapturedMail));
            });

            return new ObservationActionResult
            {
                Success = true,
                Message = gpt.Success
                    ? "Mail summarized."
                    : "Summary generated with local fallback (AI unavailable)."
            };
        }, status => AppActionStatus = status);
    }

    [RelayCommand]
    private Task GenerateOutlookDraftFromMailAsync()
    {
        if (!HasOutlookCapturedMail)
        {
            AppActionStatus = "Capture selected mail first.";
            return Task.CompletedTask;
        }

        return RunAppUserActionAsync(async _ =>
        {
            var summary = string.IsNullOrWhiteSpace(OutlookMailSummary) ? BuildOutlookSummaryFallback() : OutlookMailSummary;
            var prompt =
                "Draft a professional email reply.\n" +
                "Return plain text only with this format:\n" +
                "Subject: <subject>\nBody:\n<body>\n\n" +
                "Mail context:\n" + BuildOutlookContextPrompt() + "\n\nSummary:\n" + summary;

            var gpt = await _gptService.GenerateReplyAsync(prompt, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            var reply = gpt.Success ? gpt.Reply : BuildFallbackDraft(summary);
            var (subject, body) = ParseDraftResponse(reply);

            await _dispatcher.InvokeAsync(() =>
            {
                if (string.IsNullOrWhiteSpace(OutlookDraftTo))
                    OutlookDraftTo = string.IsNullOrWhiteSpace(OutlookMailSenderEmail)
                        ? OutlookMailSender
                        : OutlookMailSenderEmail;
                OutlookDraftSubject = subject;
                OutlookDraftBody = body;
            });

            return new ObservationActionResult
            {
                Success = true,
                Message = gpt.Success
                    ? "Draft generated. Review and click Create draft."
                    : "Draft generated with fallback template. Review before creating."
            };
        }, status => AppActionStatus = status);
    }

    private async Task RunBrowserUserActionAsync(
        Func<long, Task<ObservationActionResult>> action,
        Action<string> setStatus)
    {
        if (!SelectedAppIsBrowser)
            return;

        var window = ResolveBrowserWindowForDisplay();
        if (window is null)
        {
            await _dispatcher.InvokeAsync(() => setStatus("Select a browser window first."));
            return;
        }

        try
        {
            PinObservationToUserSelection();
            await _browserObservationLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            return;
        }

        try
        {
            await _dispatcher.InvokeAsync(() => BrowserObservationBusy = true);

            var result = await action(window.Handle).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => setStatus(result.Message));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Browser] User action failed");
            await _dispatcher.InvokeAsync(() =>
                setStatus("Action failed — run Monitor first, then try again."));
        }
        finally
        {
            _browserObservationLock.Release();
            await _dispatcher.InvokeAsync(() => BrowserObservationBusy = false);
        }
    }

    private async Task RunAppUserActionAsync(
        Func<long, Task<ObservationActionResult>> action,
        Action<string> setStatus)
    {
        if (!SelectedAppIsObserved)
            return;

        var window = ResolveAppWindowForDisplay();
        if (window is null)
        {
            await _dispatcher.InvokeAsync(() => setStatus("Select an application window first."));
            return;
        }

        try
        {
            PinObservationToUserSelection();
            await _dispatcher.InvokeAsync(() => setStatus("Running action..."));

            var acquired = await _appObservationLock
                .WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None)
                .ConfigureAwait(false);
            if (!acquired)
            {
                await _dispatcher.InvokeAsync(() =>
                    setStatus("Action queue is busy. Wait a moment and try again."));
                return;
            }
        }
        catch
        {
            return;
        }

        try
        {
            await _dispatcher.InvokeAsync(() => AppObservationBusy = true);

            var result = await action(window.Handle).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => setStatus(result.Message));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[AppObservation] User action failed");
            await _dispatcher.InvokeAsync(() =>
                setStatus("Action failed — run Monitor first, then try again."));
        }
        finally
        {
            _appObservationLock.Release();
            await _dispatcher.InvokeAsync(() => AppObservationBusy = false);
        }
    }

    private string BuildOutlookContextPrompt() =>
        $"From: {OutlookMailSender}\nSubject: {OutlookMailSubject}\nReceived: {OutlookMailReceived}\nPreview: {OutlookMailPreview}";

    private string BuildOutlookSummaryFallback()
    {
        var subject = string.IsNullOrWhiteSpace(OutlookMailSubject) ? "(no subject)" : OutlookMailSubject.Trim();
        var sender = string.IsNullOrWhiteSpace(OutlookMailSender) ? "unknown sender" : OutlookMailSender.Trim();
        var preview = string.IsNullOrWhiteSpace(OutlookMailPreview) ? "No preview captured." : OutlookMailPreview.Trim();
        return $"- Purpose: Email from {sender} about \"{subject}\".\n- Key ask: Review details in preview.\n- Urgency: Assess based on deadlines/tone.\n\nPreview: {preview}";
    }

    private static (string Subject, string Body) ParseDraftResponse(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return ("Re: Follow-up", "Hi,\n\nThanks for your email.\n\nBest regards,");

        var lines = reply.Replace("\r", string.Empty).Split('\n');
        var subject = lines
            .FirstOrDefault(l => l.StartsWith("Subject:", StringComparison.OrdinalIgnoreCase))?
            ["Subject:".Length..].Trim();

        var bodyStart = Array.FindIndex(lines, l => l.StartsWith("Body:", StringComparison.OrdinalIgnoreCase));
        string body;
        if (bodyStart >= 0 && bodyStart < lines.Length - 1)
            body = string.Join(Environment.NewLine, lines[(bodyStart + 1)..]).Trim();
        else
            body = reply.Trim();

        var normalizedSubject = NormalizeDraftSubject(subject);
        var normalizedBody = NormalizeDraftBody(body, normalizedSubject);
        return (normalizedSubject, normalizedBody);
    }

    private string BuildFallbackDraft(string summary)
    {
        var subjectBase = string.IsNullOrWhiteSpace(OutlookMailSubject) ? "Follow-up" : OutlookMailSubject.Trim();
        var firstLine = summary.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Thank you for your email.";
        return
            $"Subject: Re: {subjectBase}\n" +
            "Body:\n" +
            "Hi,\n\n" +
            $"{firstLine}\n\n" +
            "I reviewed your email and will follow up shortly.\n\n" +
            "Best regards,";
    }

    private static string NormalizeDraftSubject(string? subject)
    {
        var value = string.IsNullOrWhiteSpace(subject) ? "Re: Follow-up" : subject.Trim();
        value = value.Replace("Subject:", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        if (!value.StartsWith("Re:", StringComparison.OrdinalIgnoreCase))
            value = "Re: " + value;
        return value.Length > 100 ? value[..100].Trim() : value;
    }

    private static string NormalizeDraftBody(string? body, string subject)
    {
        var raw = string.IsNullOrWhiteSpace(body)
            ? "Hi,\n\nThanks for your email.\n\nBest regards,"
            : body.Replace("\r", string.Empty).Trim();

        var lines = raw
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Where(l => !l.StartsWith("Subject:", StringComparison.OrdinalIgnoreCase))
            .Where(l => !string.Equals(l, subject, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        if (lines.Count == 0)
            return "Hi,\n\nThanks for your email.\n\nBest regards,";

        if (!lines[0].StartsWith("Hi", StringComparison.OrdinalIgnoreCase) &&
            !lines[0].StartsWith("Hello", StringComparison.OrdinalIgnoreCase))
        {
            lines.Insert(0, "Hi,");
        }

        if (!lines[^1].Contains("regards", StringComparison.OrdinalIgnoreCase))
            lines.Add("Best regards,");

        return string.Join(Environment.NewLine, lines);
    }
}
