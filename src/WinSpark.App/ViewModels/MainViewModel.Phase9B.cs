using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinSpark.Domain.Interfaces.Connectors;

namespace WinSpark.App.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string _phase9BCompletionStatus = string.Empty;
    [ObservableProperty] private string _productionHarnessStatus = "Production harness not run yet.";

    public ObservableCollection<FailureReasonViewModel> OcrFailureCauses { get; } = [];

    [RelayCommand]
    private Task RunProductionHarnessAsync() =>
        RunSafeAsync(async () =>
        {
            await _dispatcher.InvokeAsync(() => ProductionHarnessStatus = "Running 20 production validations…");
            var report = await _connectorValidation.RunWhatsAppProductionHarnessAsync(20).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                var caps = string.Join(", ", report.CapabilityProvenRates.Select(kv => $"{kv.Key} {kv.Value:F0}%"));
                ProductionHarnessStatus = $"{report.Summary} | {caps}";
            });
            await RefreshReliabilityDashboardAsync().ConfigureAwait(false);
            await RefreshValidationDashboardAsync().ConfigureAwait(false);
        }, msg => ProductionHarnessStatus = msg, "Production harness");
}
