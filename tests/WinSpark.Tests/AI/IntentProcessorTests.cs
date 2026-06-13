using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using WinSpark.AI.Intent;
using WinSpark.AI.Security;
using WinSpark.Domain.Interfaces.AI;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.AI;

public sealed class IntentProcessorTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public IntentProcessorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-ai-test-{Guid.NewGuid():N}.db");
        _factory = new SqliteConnectionFactory(_dbPath);
    }

    public async Task InitializeAsync()
    {
        var initializer = new DatabaseInitializer(_factory, NullLogger<DatabaseInitializer>.Instance);
        await initializer.InitializeAsync();
        var migration = new DatabaseMigrationService(_factory, new SchemaVersionRepository(_factory), NullLogger<DatabaseMigrationService>.Instance);
        await migration.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) try { File.Delete(_dbPath); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ProcessIntent_ParsesHeuristicAutomationRule()
    {
        var gateway = new Mock<IAIGateway>();
        gateway.Setup(g => g.IsEnabled).Returns(false);

        var safety = new AISafetyLayer(new SettingsRepository(_factory), new LogRepository(_factory), NullLogger<AISafetyLayer>.Instance);
        await safety.InitializeAsync();

        var processor = new IntentProcessor(
            gateway.Object,
            safety,
            new IntentHistoryRepository(_factory),
            new Mock<IDesktopContextEngine>().Object,
            new SettingsRepository(_factory));

        var result = await processor.ProcessIntentAsync("When I open Excel, open File Explorer and load my reports folder.");

        result.Success.Should().BeTrue();
        result.DraftRule.Should().NotBeNull();
        result.DraftRule!.Trigger.Parameters.Should().ContainKey("processName");
        result.RequiresUserApproval.Should().BeTrue();
    }
}
