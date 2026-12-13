using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using GammaSandbox.ViewModels;

namespace GammaSandbox;

public partial class MainWindow
{
    private enum ExportSource { Spectrum, Roi, ExpectedLines }

    private sealed record ResultExport(string Label, string Title, string Prefix, string Extension,
        ExportSource Source, Func<MainViewModel, string>? Generate, KeyGesture? Gesture = null)
    {
        public MenuItem CreateItem()
        {
            var item = new MenuItem { Header = Label, InputGesture = Gesture };
            var (availability, reason) = Source switch
            {
                ExportSource.Spectrum => ((IBinding)new Binding(nameof(MainViewModel.HasSpectrum)), "needs a spectrum"),
                ExportSource.ExpectedLines => (new Binding(nameof(MainViewModel.HasExpectedLines)), "no expected lines"),
                // Expected-line windows can be seeded before there is data to quantify.
                _ => (new MultiBinding
                {
                    Converter = BoolConverters.And,
                    Bindings = { new Binding(nameof(MainViewModel.HasSpectrum)), new Binding(nameof(MainViewModel.HasRois)) }
                }, "needs a spectrum and ROIs")
            };
            item.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsEnabledProperty)
                    item.Header = item.IsEnabled ? Label : $"{Label} · {reason}";
            };
            item.Bind(IsEnabledProperty, availability);
            return item;
        }
    }

    private static readonly ResultExport[] ResultExports =
    [
        new("Spectrum CSV", "Export MCA Spectrum CSV", "spectrum", "csv", ExportSource.Spectrum,
            vm => vm.GenerateSpectrumCsv(), new(Key.S, KeyModifiers.Control)),
        new("Spectrum JSON", "Save Spectrum as JSON", "spectrum", "json", ExportSource.Spectrum,
            vm => vm.GenerateSpectrumJson(), new(Key.S, KeyModifiers.Control | KeyModifiers.Shift)),
        new("Plot PNG", "Export MCA Plot Image (PNG)", "mca_plot", "png", ExportSource.Spectrum,
            null, new(Key.P, KeyModifiers.Control)),
        new("ROI Report CSV", "Export Quantitative ROI Spectrometry Report (CSV)", "roi_report", "csv",
            ExportSource.Roi, vm => vm.GenerateRoiReportCsv()),
        new("Expected Lines CSV", "Export Expected Emission Lines Report (CSV)", "expected_lines", "csv",
            ExportSource.ExpectedLines, vm => vm.GenerateExpectedLinesReportCsv())
    ];

    private bool _exportInProgress;

    private void PopulateResultExports()
    {
        var flyout = (MenuFlyout)SpectrumExportButton.Flyout!;
        var collapsed = (MenuFlyout)CollapsedExportButton.Flyout!;
        foreach (var export in ResultExports)
        {
            if (export.Source == ExportSource.Roi)
            {
                FileExportMenu.Items.Add(new Separator());
                flyout.Items.Add(new Separator());
                collapsed.Items.Add(new Separator());
            }
            FileExportMenu.Items.Add(CreateItem(export));
            flyout.Items.Add(CreateItem(export));
            collapsed.Items.Add(CreateItem(export));
        }

        MenuItem CreateItem(ResultExport export)
        {
            var item = export.CreateItem();
            item.Click += async (_, _) =>
            {
                if (item.IsEnabled) await ExportResultAsync(export);
            };
            return item;
        }
    }

    internal void PopulateReviewExports(Views.ResultReviewDialog review, MenuFlyout menu)
    {
        foreach (var export in ResultExports)
        {
            if (export.Source == ExportSource.Roi && !_viewModel.HasRois ||
                export.Source == ExportSource.ExpectedLines && !_viewModel.HasExpectedLines) continue;
            var item = new MenuItem { Header = export.Label };
            item.Click += async (_, _) => await review.ExportAsync(() => ExportResultAsync(export, review));
            menu.Items.Add(item);
        }
    }

    protected virtual Task<IStorageFile?> PickResultFileAsync(Window owner, FilePickerSaveOptions options) =>
        owner.StorageProvider.SaveFilePickerAsync(options);

    private async Task<string> ExportResultAsync(ResultExport export, Window? owner = null)
    {
        if (_exportInProgress) return "An export is already in progress.";
        _exportInProgress = true;
        try
        {
            string? text = export.Generate?.Invoke(_viewModel);
            if (text == "" || (text == null && !_viewModel.HasSpectrum)) return "No results to export.";
            string source = _viewModel.CurrentSpectrum?.Metadata.Source ?? _viewModel.SelectedNuclide.Name;
            string prefix = text == null ? export.Prefix : $"{export.Prefix}_{source}";
            var file = await PickResultFileAsync(owner ?? this, new FilePickerSaveOptions
            {
                Title = export.Title,
                DefaultExtension = export.Extension,
                SuggestedFileName = $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}.{export.Extension}"
            });
            if (file == null) return "Export cancelled. Results are unchanged.";

            if (text != null)
                await Views.TemplatePromptDialogs.WriteStorageFileUtf8Async(file, text);
            else
            {
                lock (PlotControl.Plot.Sync)
                {
                    ApplySpectrumPlotThemeCore(PlotControl.Plot, _viewModel.SpectrumColors);
                    PlotControl.Plot.SavePng(file.Path.LocalPath, 1600, 900);
                }
            }
            return _viewModel.StatusText = $"Exported {export.Label} to {file.Name}";
        }
        catch (Exception ex)
        {
            return _viewModel.StatusText = $"Could not export {export.Label}. {ex.Message}";
        }
        finally { _exportInProgress = false; }
    }
}
