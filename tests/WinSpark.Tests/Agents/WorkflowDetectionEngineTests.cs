using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.AI.Agents.Application;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.Agents;

public sealed class WorkflowDetectionEngineTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public WorkflowDetectionEngineTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-wf-{Guid.NewGuid():N}.db");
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
    public async Task DetectWorkflows_FindsRepeatedSequences()
    {
        var engine = new WorkflowDetectionEngine(new WorkflowPatternRepository(_factory), new DetectedWorkflowRepository(_factory));

        for (var i = 0; i < 3; i++)
        {
            await engine.RecordStepAsync("explorer", "Folder", CancellationToken.None);
            await engine.RecordStepAsync("excel", "Book1", CancellationToken.None);
        }

        var workflows = await engine.DetectWorkflowsAsync();
        workflows.Should().NotBeEmpty();
        workflows[0].Steps.Should().Contain("explorer");
    }
}
