using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private void InitializeChannelPresets()
    {
        // Commands only. Opening the menu never selects or writes a channel count.
        var menu = (MenuFlyout)ChannelPresets.Flyout!;
        foreach (int count in _workingViewModel.AvailableChannels)
        {
            var item = new MenuItem { Header = $"{count:N0} channels", Tag = count };
            item.Click += (_, _) =>
            {
                ChannelCount.SetCurrentValue(NumericUpDown.TextProperty, count.ToString("N0"));
                RefreshValidation();
            };
            menu.Items.Add(item);
        }
    }

    private void OnEditActivity(object? sender, RoutedEventArgs e)
    {
        SelectedSection = SetupSection.Source;
        Dispatcher.UIThread.Post(() =>
        {
            if (_presentationClosed || SelectedSection != SetupSection.Source) return;
            UpdateLayout();
            var inputs = SourceEmissionSection.GetLogicalDescendants().OfType<Control>();
            Control? activity = _workingViewModel.IsParentPhotonNormalization
                ? inputs.OfType<NumericUpDown>().FirstOrDefault(n => Equals(n.Tag, nameof(MainViewModel.PhotonParentActivityKBq)))
                : inputs.OfType<TextBox>().FirstOrDefault(t => Equals(t.Tag, nameof(MainViewModel.ActivityKBq))
                    && t.DataContext is SourceNuclideItem { IsEnabled: true });
            RevealField(activity ?? NuclideSearchBox);
        }, DispatcherPriority.Loaded);
    }

    protected virtual Task CopySeedAsync(string seed) =>
        Clipboard?.SetTextAsync(seed) ?? throw new InvalidOperationException("Clipboard unavailable.");

    private async void OnCopySeed(object? sender, RoutedEventArgs e)
    {
        RefreshValidation();
        if (!CopySeedButton.IsEnabled) return;
        string seed = _workingViewModel.Seed.ToString(CultureInfo.InvariantCulture);
        try
        {
            await CopySeedAsync(seed);
            ReportTemplateAction($"Copied seed  {seed}");
        }
        catch (Exception error) { ReportTemplateAction($"Could not copy the seed. {error.Message}"); }
    }

    private SectionPreview? _requestDetails;
    private ConfigurationImpact? _shownRequest;
    private SectionPreview AcquisitionDetails() => _requestDetails ??
        new("Request and binning", new ContextRow("Draft", "Checking the next request…"));

    private void UpdateAcquisitionPresentation()
    {
        var draft = _workingViewModel;
        if (SelectedSection != SetupSection.Acquisition || draft.IsApplyingBulkUpdate) return;
        // Reuse the validated projection until an editor, retained result or
        // source row invalidates the prepared candidate. Invalid text has no impact.
        var impact = PendingImpact;
        if (impact != null && ReferenceEquals(_shownRequest, impact)) return;
        _shownRequest = impact;
        var live = _liveViewModel ?? draft;
        bool Invalid(string field) => _settingsIssues.Any(i => i.Issue.Property == field);
        bool sourceIssue = _settingsIssues.Any(i => i.Issue.Section == SetupSection.Source);
        bool axisIssue = Invalid(nameof(draft.MaxEnergyKeV)) || Invalid(nameof(draft.Channels));
        CopySeedButton.IsEnabled = !Invalid(nameof(draft.Seed));
        EditActivityButton.Content = draft.IsParentPhotonNormalization ? "Edit parent activity…" : "Edit source activities…";
        BinWidth.Text = axisIssue ? "Check channelization" : draft.EnergyBinWidthText;
        OutsideAxis.Text = axisIssue || sourceIssue ? null : LinesOutsideAxis(draft);
        OutsideAxis.IsVisible = OutsideAxis.Text != null;

        var state = live.AcquisitionState;
        string current = impact?.ClearsPendingTarget == true
            ? $"Paused  ·  {state.RetainedHistories:N0} of {state.PendingTargetHistories:N0} retained  ·  Save ends this target"
            : state.NextAction == AcquisitionAction.Resume || state.IsSpectrumStale ? live.AcquisitionSummary
            : state.PendingTargetHistories is long target ? $"{state.RetainedHistories:N0} retained  ·  {target:N0} pending  ·  {state.RemainingHistories:N0} remaining"
            : $"{state.RetainedHistories:N0} histories retained  ·  {state.ScoredHits:N0} scored hits";
        LiveRequest.Text = current;
        var preview = impact == null ? null : live.PreviewIncrement(draft, impact);
        string request = draft.BatchIncrementModeIndex == 1
            ? $"+{draft.BatchIncrementValue:G10} s live time" : $"+{draft.TotalEvents:N0} histories";
        string rate = draft.IsRadioactiveDecayMode ? "Rate from source activities and cooling" :
            draft.IsParentPhotonNormalization ? "Rate from parent activity and cooling" : "Direct emission rate";
        string equivalent;
        string projection;
        if (preview is { } next)
        {
            string when = next.AfterResume ? "After Resume" : next.Start == 0 ? "New run" : "Add";
            equivalent = $"{when}  ·  {next.Equivalent}";
            projection = $"{when}  ·  {request}\n{next.Equivalent}  →  {next.Start + next.Histories:N0} total";
            if (next.UsesTime && next.Histories == 1_000_000_000 && next.Seconds < (double)draft.BatchIncrementValue)
            {
                string limit = $"History limit  ·  {next.Seconds:G6} s represented";
                equivalent += "\n" + limit;
                projection += "\n" + limit;
            }
            rate = draft.IsRadioactiveDecayMode ? $"Source mixture after cooling  ·  {next.Rate / 1000:G6} kBq" :
                draft.IsParentPhotonNormalization ? $"From parent activity and cooling  ·  {next.Rate:G6} photons/s" :
                $"Direct rate  ·  {next.Rate:G6} photons/s";
            if (next.Start != 0) rate += $" at {next.Start:N0} histories";
        }
        else
        {
            equivalent = impact == null ? "Resolve errors to preview the increment." :
                state.NextAction == AcquisitionAction.Resume && !impact.ClearsPendingTarget
                    ? "After Resume, reduce the increment to fit the remaining inventory."
                    : "Insufficient source inventory for this request.";
            projection = equivalent;
        }
        DraftEquivalent.Text = equivalent;
        DerivedRate.Text = rate;
        bool bandIssue = Invalid(nameof(draft.RoiBackgroundWidthChannels)) || axisIssue;
        BackgroundBands.IsVisible = !bandIssue;
        if (bandIssue) RoiExample.Text = "Check channelization and background width.";
        else UpdateBackgroundExample(impact?.ClearsSpectrum == false ? live.SelectedRoi ?? live.Rois.FirstOrDefault() : null);
        _requestDetails = new("Request and binning",
            new("Current acquisition", $"{current}\n{live.CurrentSpectrum?.LiveTimeSeconds ?? 0:G6} s effective live time"),
            new("Draft increment", projection),
            new("Rate at increment start", rate),
            new("MCA axis", axisIssue ? "Check the channel count and axis maximum." :
                $"{draft.Channels:N0} channels to {draft.MaxEnergyKeV:G10} keV\n{draft.EnergyBinWidthText}"),
            new("ROI background", bandIssue ? "Unavailable" : $"{draft.RoiBackgroundWidthChannels} channels per side"),
            new("Random seed", CopySeedButton.IsEnabled ? draft.Seed.ToString() : "Unavailable"));
    }

    // The MCA list has already removed out-of-range lines. Inspect the same
    // underlying line collections without changing that list or its selection.
    private static string? LinesOutsideAxis(MainViewModel draft)
    {
        var lines = draft.SelectedEmissionMode switch
        {
            SourceEmissionMode.RadioactiveDecay => draft.ActiveNuclides.Where(n => n.IsEnabled)
                .SelectMany(n => n.Nuclide.TargetLines.Select(t => t.EnergyKeV)
                    .Concat(n.Nuclide.DiscreteLines.Select(l => l.EnergyKeV))),
            SourceEmissionMode.DiscreteLines => draft.DiscreteLines.Where(l => l.SamplingWeight > 0).Select(l => l.EnergyKeV),
            _ => Enumerable.Empty<double>()
        };
        var first = lines.Where(v => v > draft.MaxEnergyKeV).DefaultIfEmpty().Min();
        return first > 0 ? $"Outside the axis  ·  Known lines above {draft.MaxEnergyKeV:G8} keV start at {first:G8} keV." : null;
    }

    private void UpdateBackgroundExample(RoiRecord? roi)
    {
        var draft = _workingViewModel;
        int n = draft.Channels, width = draft.RoiBackgroundWidthChannels;
        int left = roi?.LowerChannel ?? n / 2 - 4, right = roi?.UpperChannel ?? n / 2 + 4;
        int gap = roi?.BackgroundGapChannels ?? 0;
        RoiExample.Text = (roi == null ? "Example ROI" : $"ROI {roi.Id}") + "  ·  channel indices" +
            (gap == 0 ? "" : $"  ·  gap {gap}");
        static string Range(int start, int end) => end < start ? "none" : $"{start:N0}–{end:N0}";
        LeftBand.Text = "Left  " + Range(Math.Max(0, left - gap - width), left - gap - 1);
        RegionBand.Text = "ROI  " + Range(left, right);
        RightBand.Text = "Right  " + Range(right + gap + 1, Math.Min(n - 1, right + gap + width));
    }
}
