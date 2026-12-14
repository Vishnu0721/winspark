using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Entities;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.Connectors;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;
using WinSpark.Infrastructure.Services.WhatsApp;

namespace WinSpark.Tests.Services;

public sealed class FetchWebhookRelayServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private readonly WhatsAppFetchRelayRepository _repository;
    private readonly Mock<IWhatsAppGroupSender> _groupSender = new();
    private readonly Mock<IWhatsAppFetchApiClient> _apiClient = new();
    private readonly List<WhatsAppFetchRelayMessageEntity> _inserted = [];
    private readonly WhatsAppMonitorActivityService _monitorActivity = new();
    private InMemorySettingsRepository _settings = new();

    public FetchWebhookRelayServiceTests()
    {
        _groupSender
            .Setup(s => s.ResolveGroupBindingAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<bool>()))
            .ReturnsAsync((string name, int _, int _, CancellationToken _, bool _) =>
                WhatsAppGroupBindingResolveResult.Resolved(name, name, 100, 200, "test"));
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-fetch-{Guid.NewGuid():N}.db");
        _factory = new SqliteConnectionFactory(_dbPath);
        var initializer = new DatabaseInitializer(_factory, NullLogger<DatabaseInitializer>.Instance);
        initializer.InitializeAsync().GetAwaiter().GetResult();
        var migration = new DatabaseMigrationService(
            _factory,
            new SchemaVersionRepository(_factory),
            NullLogger<DatabaseMigrationService>.Instance);
        migration.MigrateAsync().GetAwaiter().GetResult();
        _repository = new WhatsAppFetchRelayRepository(_factory);
    }

    [Fact]
    public async Task PollBinding_InsertsMessageBeforeSendAttempt()
    {
        var sendStarted = false;
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("hello", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => sendStarted = _inserted.Count > 0)
            .ReturnsAsync(WhatsAppGroupSendResult.Succeeded("sent-verified", true, true));

        var service = CreateService();
        var binding = await SeedBindingAsync("Infosys");
        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);

        Assert.True(sendStarted);
        Assert.Single(_inserted);
    }

    [Fact]
    public async Task SendFailure_RetriesUpToThreeTimes()
    {
        var attempts = 0;
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("retry me", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                attempts++;
                return WhatsAppGroupSendResult.Failed("simulated failure");
            });

        var service = CreateService();
        var binding = await SeedBindingAsync("RetryGroup");
        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);

        Assert.Equal(1, attempts);
        var msg = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Retrying, msg.State);
        Assert.Equal(1, msg.AttemptCount);

        await _repository.UpdateMessageAsync(msg with { NextRetryUtc = DateTime.UtcNow.AddSeconds(-1) });
        await service.ProcessTickAsync();
        Assert.Equal(2, attempts);

        var final = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Failed, final.State);
        Assert.Equal(2, final.AttemptCount);
    }

    [Fact]
    public async Task SuccessfulSend_DoesNotRetry()
    {
        var attempts = 0;
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("once", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                attempts++;
                return WhatsAppGroupSendResult.Succeeded("sent-verified", true, true);
            });

        var service = CreateService();
        var binding = await SeedBindingAsync("OnceGroup");
        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);
        await service.ProcessTickAsync();

        Assert.Equal(1, attempts);
        var msg = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Sent, msg.State);
    }

    [Fact]
    public async Task SendSkipped_WhenMessageAlreadySending_RecordsActivity()
    {
        var sendAttempts = 0;
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                sendAttempts++;
                return WhatsAppGroupSendResult.Succeeded("sent-verified", true, true);
            });

        var service = CreateService();
        var binding = await SeedBindingAsync("SendingSkipGroup");
        const string messageText = "stuck sending";
        var hash = WhatsAppFetchRelayRepository.ComputeContentHash(messageText);
        var stuck = new WhatsAppFetchRelayMessageEntity
        {
            BindingId = binding.BindingId,
            ExternalId = "ext-sending",
            MessageText = messageText,
            ContentHash = hash,
            State = WhatsAppFetchRelayMessageState.Sending,
            AttemptCount = 1,
            FetchUtc = DateTime.UtcNow
        };
        await _repository.InsertMessageAsync(stuck);

        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage(messageText, "ext-sending", "plain-text"));

        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);

        Assert.Equal(0, sendAttempts);
        var activity = _monitorActivity.GetRecent("SendingSkipGroup");
        Assert.Contains(activity, e =>
            e.Category == "Send" &&
            e.Message.Contains("Skipped", StringComparison.OrdinalIgnoreCase) &&
            e.Message.Contains("Sending", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StaleSending_IsRevivedAndRetried()
    {
        var sendAttempts = 0;
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                sendAttempts++;
                return WhatsAppGroupSendResult.Succeeded("sent-verified", true, true);
            });

        var service = CreateService();
        var binding = await SeedBindingAsync("StaleSendingGroup");
        const string messageText = "recover me";
        var hash = WhatsAppFetchRelayRepository.ComputeContentHash(messageText);
        var stale = new WhatsAppFetchRelayMessageEntity
        {
            BindingId = binding.BindingId,
            ExternalId = "ext-stale",
            MessageText = messageText,
            ContentHash = hash,
            State = WhatsAppFetchRelayMessageState.Sending,
            AttemptCount = 1,
            FetchUtc = DateTime.UtcNow.AddMinutes(-5),
            NextRetryUtc = DateTime.UtcNow.AddSeconds(-1)
        };
        await _repository.InsertMessageAsync(stale);

        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage(messageText, "ext-stale", "plain-text"));

        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);

        Assert.Equal(1, sendAttempts);
        var msg = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Sent, msg.State);
        var activity = _monitorActivity.GetRecent("StaleSendingGroup");
        var monitorActivity = _monitorActivity.GetRecent();
        Assert.True(
            activity.Any(e => e.Message.Contains("Resuming stale send", StringComparison.OrdinalIgnoreCase)) ||
            monitorActivity.Any(e => e.Message.Contains("Queue recovery", StringComparison.OrdinalIgnoreCase)),
            "Expected poll-path stale resume or Phase 4 queue recovery before send");
    }

    [Fact]
    public async Task StartupRecovery_RevivesStaleSendingWithoutSending()
    {
        var sendAttempts = 0;
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => sendAttempts++)
            .ReturnsAsync(WhatsAppGroupSendResult.Succeeded("sent-verified", true, true));

        var service = CreateService();
        var binding = await SeedBindingAsync("StartupRecoveryGroup");
        await _repository.UpdateBindingStatusAsync(binding.BindingId, "sending", null, null, "mid-send");

        const string messageText = "stuck at startup";
        await _repository.InsertMessageAsync(new WhatsAppFetchRelayMessageEntity
        {
            BindingId = binding.BindingId,
            ExternalId = "ext-startup-stale",
            MessageText = messageText,
            ContentHash = WhatsAppFetchRelayRepository.ComputeContentHash(messageText),
            State = WhatsAppFetchRelayMessageState.Sending,
            AttemptCount = 1,
            FetchUtc = DateTime.UtcNow.AddMinutes(-5),
            NextRetryUtc = DateTime.UtcNow.AddSeconds(-1)
        });

        await service.EnsureRelayInactiveAtStartupAsync();

        Assert.Equal(0, sendAttempts);
        var msg = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Retrying, msg.State);
        Assert.Equal("Recovered from stale Sending", msg.LastError);
        Assert.NotNull(msg.NextRetryUtc);

        var updatedBinding = await _repository.GetBindingAsync(binding.BindingId);
        Assert.Equal("blank", updatedBinding!.LastFetchState);

        var activity = _monitorActivity.GetRecent();
        Assert.Contains(activity, e =>
            e.Category == "Monitor" &&
            e.Message.Contains("Queue recovery", StringComparison.OrdinalIgnoreCase) &&
            e.Message.Contains("revived", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MonitorOn_AfterQueueRecovery_DeliversRevivedMessageWithoutNewFetch()
    {
        var sendAttempts = 0;
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                sendAttempts++;
                return WhatsAppGroupSendResult.Succeeded("sent-verified", true, true);
            });

        var service = CreateService();
        var binding = await SeedBindingAsync("RecoveryDeliverGroup");
        const string messageText = "deliver after recovery";
        await _repository.InsertMessageAsync(new WhatsAppFetchRelayMessageEntity
        {
            BindingId = binding.BindingId,
            ExternalId = "ext-recovery-deliver",
            MessageText = messageText,
            ContentHash = WhatsAppFetchRelayRepository.ComputeContentHash(messageText),
            State = WhatsAppFetchRelayMessageState.Sending,
            AttemptCount = 1,
            FetchUtc = DateTime.UtcNow.AddMinutes(-5),
            NextRetryUtc = DateTime.UtcNow.AddSeconds(-1)
        });

        // No API message — delivery must come from recovered Retrying via ProcessRetries.
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.Blank());

        await service.SetRelayEnabledAsync(true, pollBindingsOnEnable: false);

        Assert.Equal(1, sendAttempts);
        var msg = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Sent, msg.State);
    }

    [Fact]
    public async Task StartupRecovery_DoesNotReviveActiveSending()
    {
        var service = CreateService();
        var binding = await SeedBindingAsync("ActiveSendingGroup");
        const string messageText = "still in flight";
        await _repository.InsertMessageAsync(new WhatsAppFetchRelayMessageEntity
        {
            BindingId = binding.BindingId,
            ExternalId = "ext-active",
            MessageText = messageText,
            ContentHash = WhatsAppFetchRelayRepository.ComputeContentHash(messageText),
            State = WhatsAppFetchRelayMessageState.Sending,
            AttemptCount = 1,
            FetchUtc = DateTime.UtcNow,
            NextRetryUtc = DateTime.UtcNow.AddSeconds(60)
        });

        await service.EnsureRelayInactiveAtStartupAsync();

        var msg = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Sending, msg.State);

        var activity = _monitorActivity.GetRecent();
        Assert.DoesNotContain(activity, e =>
            e.Message.Contains("Queue recovery", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MonitorOn_ResetsSendSessionsAfterRecovery()
    {
        var service = CreateService();
        await SeedBindingAsync("SessionResetGroup");
        await service.SetRelayEnabledAsync(true, pollBindingsOnEnable: false);

        _groupSender.Verify(s => s.ResetRelaySendTarget(), Times.AtLeastOnce);
        _groupSender.Verify(s => s.ResetGroupSendSession("SessionResetGroup"), Times.AtLeastOnce);
    }

    [Fact]
    public async Task DuplicateExternalIdAfterSent_RecordsSkipActivity()
    {
        var sendAttempts = 0;
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => sendAttempts++)
            .ReturnsAsync(WhatsAppGroupSendResult.Succeeded("sent-verified", true, true));

        var service = CreateService();
        var binding = await SeedBindingAsync("DuplicateGroup");
        const string messageText = "already delivered";
        var hash = WhatsAppFetchRelayRepository.ComputeContentHash(messageText);
        await _repository.InsertMessageAsync(new WhatsAppFetchRelayMessageEntity
        {
            BindingId = binding.BindingId,
            ExternalId = "ext-dup",
            MessageText = messageText,
            ContentHash = hash,
            State = WhatsAppFetchRelayMessageState.Sent,
            AttemptCount = 1,
            FetchUtc = DateTime.UtcNow,
            SentUtc = DateTime.UtcNow
        });

        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage(messageText, "ext-dup", "plain-text"));

        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);

        Assert.Equal(0, sendAttempts);
        var activity = _monitorActivity.GetRecent("DuplicateGroup");
        Assert.Contains(activity, e =>
            e.Category == "Message" &&
            e.Message.Contains("Skipped duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PausedBinding_DoesNotPoll()
    {
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("x", null, "plain-text"));

        var service = CreateService();
        var binding = await SeedBindingAsync("PausedGroup");
        await EnableRelayAsync(service);
        _apiClient.Invocations.Clear();
        await service.PauseBindingAsync(binding.BindingId);
        await service.PollBindingAsync(binding.BindingId);

        _apiClient.Verify(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ResumedBinding_PollsImmediately()
    {
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("after resume", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppGroupSendResult.Succeeded("sent-verified", true, true));

        var service = CreateService();
        var binding = await SeedBindingAsync("ResumeGroup");
        await EnableRelayAsync(service);
        await service.PauseBindingAsync(binding.BindingId);
        _apiClient.Invocations.Clear();
        await service.ResumeBindingAsync(binding.BindingId);

        _apiClient.Verify(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        var updated = await _repository.GetBindingAsync(binding.BindingId);
        Assert.True(updated!.IsEnabled);
    }

    [Fact]
    public async Task PausedBinding_SkipsRetries()
    {
        var attempts = 0;
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("retry", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                attempts++;
                return WhatsAppGroupSendResult.Failed("simulated failure");
            });

        var service = CreateService();
        var binding = await SeedBindingAsync("RetryPauseGroup");
        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);
        Assert.Equal(1, attempts);

        var msg = (await _repository.GetRecentMessagesAsync()).First();
        await _repository.UpdateMessageAsync(msg with { NextRetryUtc = DateTime.UtcNow.AddSeconds(-1) });
        await service.PauseBindingAsync(binding.BindingId);
        attempts = 0;
        await service.ProcessTickAsync();
        Assert.Equal(0, attempts);
    }

    [Fact]
    public async Task BlankWebhookResponse_DoesNotSend()
    {
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.Blank());

        var service = CreateService();
        var binding = await SeedBindingAsync("BlankGroup");
        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);

        _groupSender.Verify(
            s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Empty(_inserted);
    }

    [Fact]
    public async Task NonEmptyWebhookResponse_SendsToWhatsApp()
    {
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("automated reply", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync("SendGroup", "automated reply", It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppGroupSendResult.Succeeded("sent-verified", true, true));

        var service = CreateService();
        var binding = await SeedBindingAsync("SendGroup");
        await EnableRelayAsync(service);
        await service.PollBindingAsync(binding.BindingId);

        _groupSender.Verify(
            s => s.SendToGroupAsync("SendGroup", "automated reply", It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.Single(_inserted);

        var stored = (await _repository.GetRecentMessagesAsync()).First();
        Assert.Equal(WhatsAppFetchRelayMessageState.Sent, stored.State);
    }

    [Fact]
    public void DefaultPollInterval_IsThreeSeconds() =>
        Assert.Equal(3, FetchWebhookDefaults.DefaultPollIntervalSeconds);

    [Fact]
    public async Task PollBindingNow_WorksWhenRelayDisabled()
    {
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.Blank());

        var service = CreateService();
        var binding = await SeedBindingAsync("Infosys");
        Assert.False(service.IsRelayEnabled);

        await service.PollBindingNowAsync(binding.BindingId);

        _apiClient.Verify(
            a => a.FetchAsync(binding.FetchUrl, It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PollBinding_SkipsWhenRelayDisabledAndNotManual()
    {
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.Blank());

        var service = CreateService();
        var binding = await SeedBindingAsync("Infosys");
        await service.PollBindingAsync(binding.BindingId, manual: false);

        _apiClient.Verify(
            a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task MultipleBindings_SaveTwo_BothStayEnabled()
    {
        var service = CreateService();
        await service.SaveBindingAsync(new WhatsAppFetchBindingEntity
        {
            GroupName = "Infosys",
            FetchUrl = "http://example.com/webhook/infosys",
            IsEnabled = true
        });
        await service.SaveBindingAsync(new WhatsAppFetchBindingEntity
        {
            GroupName = "Support",
            FetchUrl = "http://example.com/webhook/support",
            IsEnabled = true
        });

        var bindings = await service.GetBindingsAsync();
        Assert.Equal(2, bindings.Count);
        Assert.Equal(2, bindings.Count(b => b.IsEnabled));
    }

    [Fact]
    public async Task MultipleBindings_PauseOne_OtherStillPolls()
    {
        var calls = new List<string>();
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, string _, CancellationToken _) =>
            {
                calls.Add(url);
                return WhatsAppFetchApiResult.Blank();
            });

        var service = CreateService();
        var g1 = await SeedBindingAsync("winspark", "http://example.com/webhook/winspark");
        var g2 = await SeedBindingAsync("Infosys", "http://example.com/webhook/infosys");
        var g3 = await SeedBindingAsync("Novus Tech Group", "http://example.com/webhook/novus");
        await EnableRelayAsync(service);
        await service.PauseBindingAsync(g2.BindingId);
        _apiClient.Invocations.Clear();
        calls.Clear();
        await service.TriggerPollNowAsync();

        Assert.Equal(2, calls.Count);
        Assert.Contains("http://example.com/webhook/winspark", calls);
        Assert.Contains("http://example.com/webhook/novus", calls);
        Assert.DoesNotContain("http://example.com/webhook/infosys", calls);
    }

    [Fact]
    public async Task MultipleBindings_ResumeAny_PollsThatGroup()
    {
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, string _, CancellationToken _) =>
                WhatsAppFetchApiResult.WithMessage($"msg for {url}", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppGroupSendResult.Succeeded("sent-verified", true, true));

        var service = CreateService();
        var g1 = await SeedBindingAsync("winspark", "http://example.com/webhook/a");
        var g2 = await SeedBindingAsync("Infosys", "http://example.com/webhook/b");
        await EnableRelayAsync(service);
        await service.PauseBindingAsync(g1.BindingId);
        await service.PauseBindingAsync(g2.BindingId);
        _apiClient.Invocations.Clear();

        await service.ResumeBindingAsync(g2.BindingId);

        _apiClient.Verify(
            a => a.FetchAsync("http://example.com/webhook/b", It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _apiClient.Verify(
            a => a.FetchAsync("http://example.com/webhook/a", It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RefetchedSameText_AfterSent_DeliversAgain()
    {
        var attempts = 0;
        _apiClient.Setup(a => a.FetchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WhatsAppFetchApiResult.WithMessage("test 1", null, "plain-text"));
        _groupSender
            .Setup(s => s.SendToGroupAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                attempts++;
                return WhatsAppGroupSendResult.Succeeded("sent", true, true);
            });

        var service = CreateService();
        var binding = await SeedBindingAsync("winspark");
        await EnableRelayAsync(service);

        await service.PollBindingAsync(binding.BindingId);
        Assert.Equal(1, attempts);

        await service.PollBindingAsync(binding.BindingId);
        Assert.Equal(2, attempts);

        var messages = await _repository.GetRecentMessagesAsync();
        Assert.Equal(2, messages.Count(m => m.State == WhatsAppFetchRelayMessageState.Sent));
    }

    [Fact]
    public async Task ExportImportBindings_RoundTripsApiKeyAndUrl()
    {
        var service = CreateService();
        await EnableRelayAsync(service);
        await service.SaveBindingAsync(new WhatsAppFetchBindingEntity
        {
            BindingId = Guid.NewGuid().ToString("N"),
            GroupName = "winspark",
            FetchUrl = "https://api.example.com/webhook/winspark",
            ApiKey = "secret-key",
            PollIntervalSeconds = 30,
            IsEnabled = true
        });

        var json = await service.ExportBindingsJsonAsync();
        Assert.Contains("secret-key", json, StringComparison.Ordinal);
        Assert.Contains("winspark", json, StringComparison.Ordinal);

        var bindingId = (await _repository.GetBindingsAsync()).First().BindingId;
        await service.DeleteBindingAsync(bindingId);

        var imported = await service.ImportBindingsJsonAsync(json);
        Assert.Equal(1, imported);

        var binding = (await _repository.GetBindingsAsync()).Single();
        Assert.Equal("secret-key", binding.ApiKey);
        Assert.Equal("https://api.example.com/webhook/winspark", binding.FetchUrl);
    }

    public void Dispose()
    {
        try { File.Delete(_dbPath); } catch { /* ignore */ }
    }

    private async Task EnableRelayAsync(WhatsAppFetchRelayService service)
    {
        await service.SetRelayEnabledAsync(true, pollBindingsOnEnable: false);
    }

    private WhatsAppFetchRelayService CreateService()
    {
        _settings = new InMemorySettingsRepository();
        var scheduler = new FetchWebhookBindingScheduler();
        var mockServer = new WhatsAppFetchLocalMockServer(NullLogger<WhatsAppFetchLocalMockServer>.Instance);

        var repoMock = new Mock<IWhatsAppFetchRelayRepository>();
        repoMock.Setup(r => r.GetBindingsAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => _repository.GetBindingsAsync(ct));
        repoMock.Setup(r => r.GetBindingAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, CancellationToken ct) => _repository.GetBindingAsync(id, ct));
        repoMock.Setup(r => r.UpsertBindingAsync(It.IsAny<WhatsAppFetchBindingEntity>(), It.IsAny<CancellationToken>()))
            .Returns((WhatsAppFetchBindingEntity b, CancellationToken ct) => _repository.UpsertBindingAsync(b, ct));
        repoMock.Setup(r => r.InsertMessageAsync(It.IsAny<WhatsAppFetchRelayMessageEntity>(), It.IsAny<CancellationToken>()))
            .Returns(async (WhatsAppFetchRelayMessageEntity m, CancellationToken ct) =>
            {
                await _repository.InsertMessageAsync(m, ct);
                _inserted.Add(m);
            });
        repoMock.Setup(r => r.UpdateMessageAsync(It.IsAny<WhatsAppFetchRelayMessageEntity>(), It.IsAny<CancellationToken>()))
            .Returns((WhatsAppFetchRelayMessageEntity m, CancellationToken ct) => _repository.UpdateMessageAsync(m, ct));
        repoMock.Setup(r => r.GetRetryableMessagesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => _repository.GetRetryableMessagesAsync(ct));
        repoMock.Setup(r => r.GetStaleSendingMessagesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => _repository.GetStaleSendingMessagesAsync(ct));
        repoMock.Setup(r => r.GetSendingMessagesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => _repository.GetSendingMessagesAsync(ct));
        repoMock.Setup(r => r.GetOrphanedPendingMessagesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => _repository.GetOrphanedPendingMessagesAsync(ct));
        repoMock.Setup(r => r.FindMessageAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string bid, string? ext, string hash, CancellationToken ct) => _repository.FindMessageAsync(bid, ext, hash, ct));
        repoMock.Setup(r => r.GetMessageByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, CancellationToken ct) => _repository.GetMessageByIdAsync(id, ct));
        repoMock.Setup(r => r.HasInFlightMessageAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string bid, string? ext, string hash, CancellationToken ct) => _repository.HasInFlightMessageAsync(bid, ext, hash, ct));
        repoMock.Setup(r => r.UpdateBindingStatusAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, string state, DateTime? fetch, DateTime? send, string err, CancellationToken ct) =>
                _repository.UpdateBindingStatusAsync(id, state, fetch, send, err, ct));
        repoMock.Setup(r => r.UpdateBindingStatusAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, string state, DateTime? fetch, DateTime? msg, DateTime? send, string err, CancellationToken ct) =>
                _repository.UpdateBindingStatusAsync(id, state, fetch, msg, send, err, ct));
        repoMock.Setup(r => r.IncrementBindingPollCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, CancellationToken ct) => _repository.IncrementBindingPollCountAsync(id, ct));
        repoMock.Setup(r => r.IncrementBindingSentCountAsync(It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns((string id, DateTime sent, CancellationToken ct) => _repository.IncrementBindingSentCountAsync(id, sent, ct));
        repoMock.Setup(r => r.SetBindingEnabledAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns((string id, bool enabled, CancellationToken ct) => _repository.SetBindingEnabledAsync(id, enabled, ct));
        repoMock.Setup(r => r.GetRecentMessagesAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns((int limit, CancellationToken ct) => _repository.GetRecentMessagesAsync(limit, ct));
        repoMock.Setup(r => r.DeleteBindingAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, CancellationToken ct) => _repository.DeleteBindingAsync(id, ct));

        return new WhatsAppFetchRelayService(
            repoMock.Object,
            _settings,
            new LogRepository(_factory),
            _apiClient.Object,
            _groupSender.Object,
            mockServer,
            scheduler,
            _monitorActivity,
            NullLogger<WhatsAppFetchRelayService>.Instance);
    }

    private async Task<WhatsAppFetchBindingEntity> SeedBindingAsync(string group, string url = "http://example.com/msg")
    {
        var binding = new WhatsAppFetchBindingEntity
        {
            BindingId = Guid.NewGuid().ToString("N"),
            GroupName = group,
            FetchUrl = url,
            PollIntervalSeconds = FetchWebhookDefaults.DefaultPollIntervalSeconds,
            IsEnabled = true
        };
        await _repository.UpsertBindingAsync(binding);
        return binding;
    }

    private sealed class InMemorySettingsRepository : ISettingsRepository
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Task<string?> GetValueAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(_values.TryGetValue(key, out var v) ? v : null);

        public Task SetValueAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            _values[key] = value;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<SettingEntity>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SettingEntity>>(_values.Select(kv => new SettingEntity
            {
                Key = kv.Key,
                Value = kv.Value
            }).ToList());
    }
}
