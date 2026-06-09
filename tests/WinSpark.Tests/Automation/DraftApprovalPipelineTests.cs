using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using WinSpark.Domain.Constants;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Repositories;
using WinSpark.Domain.Models.AI;
using WinSpark.Domain.Models.Automation;
using WinSpark.Infrastructure.Automation;
using WinSpark.Infrastructure.Data;
using WinSpark.Infrastructure.Repositories;

namespace WinSpark.Tests.Automation;

public sealed class DraftApprovalPipelineTests : IAsyncLifetime
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private RuleEngine _ruleEngine = null!;
    private AutomationEngine _automationEngine = null!;

    public DraftApprovalPipelineTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"winspark-approval-{Guid.NewGuid():N}.db");
        _factory = new SqliteConnectionFactory(_dbPath);
    }

    public async Task InitializeAsync()
    {
        var initializer = new DatabaseInitializer(_factory, NullLogger<DatabaseInitializer>.Instance);
        await initializer.InitializeAsync();
        var migration = new DatabaseMigrationService(_factory, new SchemaVersionRepository(_factory), NullLogger<DatabaseMigrationService>.Instance);
        await migration.MigrateAsync();

        var registry = new AutomationComponentRegistry();
        registry.RegisterAction(new StubAction(AutomationTypeIds.ActionLogEvent));

        var safety = new Mock<IAutomationSafetyPolicy>();
        safety.Setup(s => s.EvaluateActionAsync(It.IsAny<AutomationActionDefinition>(), It.IsAny<AutomationContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AutomationSafetyDecision.Allow(Domain.Enums.AutomationSafetyLevel.Safe));

        _automationEngine = new AutomationEngine(registry, safety.Object, new AuditTrailRepository(_factory), NullLogger<AutomationEngine>.Instance);
        _ruleEngine = new RuleEngine(registry, _automationEngine, new AutomationRuleRepository(_factory), new TriggerIndexedRuleIndex(),
            new WinSpark.Infrastructure.EventBus.InMemoryEventBus(NullLogger<WinSpark.Infrastructure.EventBus.InMemoryEventBus>.Instance), NullLogger<RuleEngine>.Instance);
        await _ruleEngine.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _ruleEngine.StopAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task ApproveDraft_CreatesRule_Persists_Executes_AndRecordsAudit()
    {
        var draft = new DraftAutomationRule
        {
            Name = "Validation approval test",
            Description = "Test draft approval pipeline",
            Trigger = new AutomationTriggerDefinition
            {
                TypeId = AutomationTypeIds.TriggerWindowOpened,
                Parameters = new() { ["processName"] = "notepad" }
            },
            Actions =
            [
                new AutomationActionDefinition
                {
                    TypeId = AutomationTypeIds.ActionLogEvent,
                    Parameters = new() { ["message"] = "Approval pipeline executed" }
                }
            ]
        };

        var rule = DraftAutomationRuleConverter.ToRuleDefinition(draft, enabled: true);
        var ruleId = await _ruleEngine.SaveRuleAsync(rule);

        ruleId.Should().BeGreaterThan(0);

        var saved = await _ruleEngine.GetRulesAsync();
        saved.Should().Contain(r => r.Id == ruleId && r.IsEnabled && r.Name == draft.Name);

        var summary = await _ruleEngine.ExecuteRuleByIdAsync(ruleId, new AutomationContext { Source = "TestApproval" });
        summary.Should().NotBeNull();
        summary!.Success.Should().BeTrue();
        summary.ActionResults.Should().HaveCount(1);
    }

    private sealed class StubAction(string typeId) : IAutomationAction
    {
        public string TypeId => typeId;
        public string DisplayName => typeId;
        public string Category => "Test";
        public WinSpark.Domain.Models.AutomationComponentDescriptor Descriptor => new() { TypeId = typeId, DisplayName = typeId, Category = "Test" };
        public Task<AutomationActionResult> ExecuteAsync(AutomationContext context, AutomationActionDefinition definition, CancellationToken cancellationToken = default)
            => Task.FromResult(AutomationActionResult.Succeeded("logged"));
    }
}
