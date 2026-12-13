using System;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace GammaSandbox;

public partial class MainWindow
{
    private void OnShowWorkerFailure(object? sender, RoutedEventArgs e)
    {
        MainTabControl.SelectedIndex = 3;
        _viewModel.RefreshWorkerReport();
        CopyWorkerSummaryButton.Focus();
    }

    private void OnFailurePanelLoaded(object? sender, RoutedEventArgs e) => _viewModel.RefreshWorkerReport();

    protected virtual async Task<bool> LaunchReportAsync(string path)
    {
        using var file = await StorageProvider.TryGetFileFromPathAsync(path);
        return file != null && await Launcher.LaunchFileAsync(file);
    }

    private async void OnOpenWorkerReport(object? sender, RoutedEventArgs e)
    {
        _viewModel.RefreshWorkerReport();
        if (_viewModel.LatestWorkerFailure is not { CanOpenReport: true, ReportPath: { } path })
        {
            _viewModel.StatusText = "The worker report is missing or inaccessible.";
            return;
        }
        try
        {
            if (!await LaunchReportAsync(path))
                _viewModel.StatusText = "Could not open the worker report. Check the file and its application association.";
        }
        catch (Exception ex) { _viewModel.StatusText = $"Could not open the worker report. {ex.Message}"; }
        finally { _viewModel.RefreshWorkerReport(); }
    }

    protected virtual Task CopySummaryAsync(string summary) =>
        Clipboard?.SetTextAsync(summary) ?? throw new InvalidOperationException("The clipboard is unavailable.");

    private async void OnCopyWorkerSummary(object? sender, RoutedEventArgs e)
    {
        _viewModel.RefreshWorkerReport();
        if (_viewModel.LatestWorkerFailure is not { } failure) return;
        try
        {
            await CopySummaryAsync(failure.Summary);
            _viewModel.StatusText = "Worker failure summary copied.";
        }
        catch (Exception ex) { _viewModel.StatusText = $"Could not copy the worker summary. {ex.Message}"; }
    }
}
