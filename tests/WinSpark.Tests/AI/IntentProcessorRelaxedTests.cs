using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using WinSpark.AI.Intent;
using WinSpark.AI.Security;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.AI;

public sealed class IntentProcessorRelaxedTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private IntentProcessor _processor = null!;

    public IntentProcessorRelaxedTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-intent-relaxed-{Guid.NewGuid():N}.db");
        _factory = new SqliteConnectionFactory(_dbPath);
    }

    public async Task InitializeAsync()
    {
        var initializer = new DatabaseInitializer(_factory, NullLogger<DatabaseInitializer>.Instance);
        await initializer.InitializeAsync();
        var migration = new DatabaseMigrationService(_factory, new SchemaVersionRepository(_factory), NullLogger<DatabaseMigrationService>.Instance);
        await migration.MigrateAsync();

        var gateway = new Mock<IAIGateway>();
        gateway.Setup(g => g.IsEnabled).Returns(false);

        var safety = new AISafetyLayer(new SettingsRepository(_factory), new LogRepository(_factory), NullLogger<AISafetyLayer>.Instance);
        await safety.InitializeAsync();

        _processor = new IntentProcessor(gateway.Object, safety, new IntentHistoryRepository(_factory), new Mock<IDesktopContextEngine>().Object, new SettingsRepository(_factory));
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) try { File.Delete(_dbPath); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ProcessIntent_WhenNotepadOpensShowNotification_ProducesDraftRule()
    {
        var result = await _processor.ProcessIntentAsync("when notepad opens show a notification");

        result.Success.Should().BeTrue();
        result.DraftRule.Should().NotBeNull();
        result.DraftRule!.Trigger.Parameters["processName"].Should().Be("notepad");
        result.DraftRule.Actions.Should().Contain(a => a.TypeId == AutomationTypeIds.ActionShowNotification);
    }
}
