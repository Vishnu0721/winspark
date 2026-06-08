using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WinSpark.AI.Security;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.AI;

public sealed class AISafetyLayerTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public AISafetyLayerTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-safety-{Guid.NewGuid():N}.db");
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
    public async Task ValidatePrompt_RejectsSensitivePatterns()
    {
        var safety = new AISafetyLayer(new SettingsRepository(_factory), new LogRepository(_factory), NullLogger<AISafetyLayer>.Instance);
        await safety.InitializeAsync();

        var result = await safety.ValidatePromptAsync("my password: secret123");
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void FilterSensitiveData_RedactsKnownPatterns()
    {
        var safety = new AISafetyLayer(new SettingsRepository(_factory), new LogRepository(_factory), NullLogger<AISafetyLayer>.Instance);
        var filtered = safety.FilterSensitiveData("api_key=abc123");
        filtered.Should().Contain("[REDACTED]");
    }
}
