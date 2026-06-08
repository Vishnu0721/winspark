using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.Integration;

public sealed class SqliteRepositoryIntegrationTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public SqliteRepositoryIntegrationTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-test-{Guid.NewGuid():N}.db");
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
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); }
            catch (IOException) { }
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SettingsRepository_RoundTripsValues()
    {
        var repo = new SettingsRepository(_factory);
        await repo.SetValueAsync("test.key", "value");
        var result = await repo.GetValueAsync("test.key");
        result.Should().Be("value");
    }

    [Fact]
    public async Task LogRepository_InsertAndQuery()
    {
        var repo = new LogRepository(_factory);
        await repo.InsertAsync(new WinSpark.Domain.Entities.LogEntity
        {
            Level = "Information",
            Message = "integration test",
            TimestampUtc = DateTime.UtcNow,
            Source = "tests"
        });

        var logs = await repo.GetRecentAsync(10);
        logs.Should().ContainSingle(l => l.Message == "integration test");
    }

    [Fact]
    public async Task SchemaVersionRepository_TracksMigrations()
    {
        var repo = new SchemaVersionRepository(_factory);
        var version = await repo.GetCurrentVersionAsync();
        version.Should().BeGreaterOrEqualTo(2);
    }
}
