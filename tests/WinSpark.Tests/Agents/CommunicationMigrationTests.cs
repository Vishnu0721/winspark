using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Domain.Constants;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.Agents;

public sealed class CommunicationMigrationTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public CommunicationMigrationTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-comm-mig-{Guid.NewGuid():N}.db");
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
    public async Task Migration5_CreatesCommunicationTables()
    {
        var repo = new CommunicationContextRepository(_factory);
        var id = await repo.InsertAsync(new WinSpark.Domain.Entities.CommunicationContextEntity
        {
            ContextId = Guid.NewGuid().ToString("N"),
            AgentId = "outlook-agent",
            Platform = "Outlook",
            CapturedAtUtc = DateTime.UtcNow
        });

        id.Should().BeGreaterThan(0);
        var version = await new SchemaVersionRepository(_factory).GetCurrentVersionAsync();
        version.Should().Be(WinSparkConstants.SchemaVersion);
    }

    [Fact]
    public async Task Migration5_CreatesActionItemsTable()
    {
        var repo = new ActionItemRepository(_factory);
        var id = await repo.InsertAsync(new WinSpark.Domain.Entities.ActionItemEntity
        {
            ActionItemId = Guid.NewGuid().ToString("N"),
            AgentId = "teams-agent",
            Title = "Test action",
            ExtractedAtUtc = DateTime.UtcNow
        });

        id.Should().BeGreaterThan(0);
    }
}
