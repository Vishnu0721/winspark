using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Services;

namespace WinSpark.Tests.Services;

public sealed class RetentionServiceTests
{
    [Fact]
    public async Task ApplyRetentionAsync_DeletesFromAllCapableRepositories()
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(s => s.GetValueAsync(WinSparkConstants.SettingsRetentionDays, It.IsAny<CancellationToken>()))
            .ReturnsAsync("30");

        var logs = new Mock<ILogRepository>();
        var events = new Mock<IEventRepository>();
        var notifications = new Mock<INotificationRepository>();
        var audit = new Mock<IAuditTrailRepository>();
        var snapshots = new Mock<IApplicationSnapshotRepository>();

        logs.As<IRetentionCapableRepository>().Setup(r => r.DeleteOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(5);
        events.As<IRetentionCapableRepository>().Setup(r => r.DeleteOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(3);
        notifications.As<IRetentionCapableRepository>().Setup(r => r.DeleteOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(2);
        audit.As<IRetentionCapableRepository>().Setup(r => r.DeleteOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
        snapshots.As<IRetentionCapableRepository>().Setup(r => r.DeleteOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(4);

        var service = new RetentionService(
            settings.Object,
            logs.Object,
            events.Object,
            notifications.Object,
            audit.Object,
            snapshots.Object,
            NullLogger<RetentionService>.Instance);

        await service.ApplyRetentionAsync();

        service.RetentionDays.Should().Be(30);
        logs.As<IRetentionCapableRepository>().Verify(r => r.DeleteOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
        snapshots.As<IRetentionCapableRepository>().Verify(r => r.DeleteOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SetRetentionDaysAsync_PersistsSetting()
    {
        var settings = new Mock<ISettingsRepository>();
        var service = new RetentionService(
            settings.Object,
            Mock.Of<ILogRepository>(),
            Mock.Of<IEventRepository>(),
            Mock.Of<INotificationRepository>(),
            Mock.Of<IAuditTrailRepository>(),
            Mock.Of<IApplicationSnapshotRepository>(),
            NullLogger<RetentionService>.Instance);

        await service.SetRetentionDaysAsync(60);

        service.RetentionDays.Should().Be(60);
        settings.Verify(s => s.SetValueAsync(WinSparkConstants.SettingsRetentionDays, "60", It.IsAny<CancellationToken>()), Times.Once);
    }
}
