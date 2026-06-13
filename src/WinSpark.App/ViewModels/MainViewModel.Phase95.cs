using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.Connectors;
using WinSpark.Domain.Models.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    private IManualValidationService _manualValidation = null!;

    [ObservableProperty] private bool _manualMessageRead;
    [ObservableProperty] private bool _manualInputFound;
    [ObservableProperty] private bool _manualTextInserted;
    [ObservableProperty] private bool _manualMessageSent;
    [ObservableProperty] private bool _manualVerificationPassed;
    [ObservableProperty] private string _manualValidationStatus = "Complete the checklist after a harness run, then submit.";
    [ObservableProperty] private string _reliabilityAuditSummary = string.Empty;
    [ObservableProperty] private string _capabilityScores24h = string.Empty;

    public ObservableCollection<string> ManualValidationDiscrepancies { get; } = [];

    private void InitializePhase95(IManualValidationService manualValidation) =>
        _manualValidation = manualValidation;

    [RelayCommand]
    private Task SubmitManualValidationAsync() =>
        RunSafeAsync(async () =>
        {
            var comparison = await _manualValidation.SubmitChecklistAsync(
                new ManualValidationChecklist
                {
                    MessageRead = ManualMessageRead,
                    InputFound = ManualInputFound,
                    TextInserted = ManualTextInserted,
                    MessageSent = ManualMessageSent,
                    VerificationPassed = ManualVerificationPassed
                },
                _connectorValidation.GetLastRunId()).ConfigureAwait(false);

            await _dispatcher.InvokeAsync(() =>
            {
                ManualValidationDiscrepancies.Clear();
                foreach (var d in comparison.Discrepancies)
                    ManualValidationDiscrepancies.Add(d);
                ManualValidationStatus = comparison.Summary;
            });
        }, msg => ManualValidationStatus = msg, "Manual validation");
}
