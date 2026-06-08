using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Domain.Constants;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.AI;

public sealed class AIMigrationTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public AIMigrationTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-mig-{Guid.NewGuid():N}.db");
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
    public async Task Migration3_CreatesAIProviderTable()
    {
        var repo = new AIProviderRepository(_factory);
        var id = await repo.UpsertAsync(new WinSpark.Domain.Entities.AIProviderEntity
        {
            ProviderId = "test-provider",
            DisplayName = "Test",
            ProviderKind = "Custom",
            IsEnabled = true,
            BaseUrl = "http://localhost",
            DefaultModel = "test",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });

        id.Should().BeGreaterThan(0);
        var version = await new SchemaVersionRepository(_factory).GetCurrentVersionAsync();
        version.Should().Be(WinSparkConstants.SchemaVersion);
    }
}
