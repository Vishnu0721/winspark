using WinSpark.Domain.Entities;
using WinSpark.Domain.Enums;

namespace WinSpark.App.ViewModels;

public sealed class AuditItemViewModel
{
    public long Id { get; }
    public string RuleName { get; }
    public string TriggeredBy { get; }
    public string ActionName { get; }
    public string TargetProcessName { get; }
    public string TargetWindowTitle { get; }
    public bool Success { get; }
    public AuditResultKind Result { get; }
    public string Details { get; }
    public DateTime ExecutedAtUtc { get; }

    public string TimeDisplay => ExecutedAtUtc.ToLocalTime().ToString("HH:mm:ss.fff");
    public string ResultDisplay => Success ? "Success" : "Failed";

    public AuditItemViewModel(AuditTrailEntity entity)
    {
        Id = entity.Id;
        RuleName = entity.RuleName;
        TriggeredBy = entity.TriggeredBy;
        ActionName = entity.ActionName;
        TargetProcessName = entity.TargetProcessName;
        TargetWindowTitle = entity.TargetWindowTitle;
        Success = entity.Success;
        Result = entity.Result;
        Details = entity.Details;
        ExecutedAtUtc = entity.ExecutedAtUtc;
    }
}
