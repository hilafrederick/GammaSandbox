using System;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private static string PolicyName(string? policy) => policy switch
    {
        DecayTiming.LocalPolicy => "Local decay block",
        DecayTiming.LegacyPolicy => "Legacy delayed response",
        _ => "Unknown"
    };

    private bool InvalidTiming => _settingsIssues.Any(i => i.Issue.Property is
        nameof(MainViewModel.DecayTimingModeIndex) or nameof(MainViewModel.CoincidenceWindowMicroseconds));

    private string DecaySummary()
    {
        var draft = _workingViewModel;
        string policy = PolicyName(draft.EffectiveDecayPolicy);
        if (InvalidTiming) return "Check the timing policy and simulation cutoff.";
        return (draft.DecayTimingModeIndex == (int)DecayTimingMode.Automatic ? "Automatic → " : "") +
            $"{policy}  ·  {draft.CoincidenceWindowMicroseconds:G8} µs simulation cutoff";
    }

    private void OnTimingAdvisory(object? sender, RoutedEventArgs e)
    {
        SelectedSection = SetupSection.Physics;
        NavigateTo(SetupDestination.Decay);
    }

    private static string State(bool? enabled) => enabled switch { true => "On", false => "Off", null => "Unknown" };
    private static string Requested(ProcessOverride process) => process switch
    {
        ProcessOverride.ConstructorDefault => "Constructor default",
        ProcessOverride.Enabled => "On · override",
        ProcessOverride.Disabled => "Off · override",
        _ => "Unknown"
    };

    private static string Cut(double? value) => value is > 0 and <= 1000 ? $"{value:G10} mm" : "Unknown";

    // A rejected selection is kept visible with its error. If Reset or another
    // valid edit clears the error, the accepted index may be unchanged, so the
    // two-way binding alone cannot restore the previously rejected selector.
    private void RestorePhysicsSelection(ComboBox editor)
    {
        var draft = _workingViewModel;
        if (draft.IsApplyingBulkUpdate || draft.RejectedPhysicsEditor != null) return;
        int index = editor.Tag switch
        {
            nameof(draft.EmConstructorIndex) => draft.EmConstructorIndex,
            nameof(draft.FluorescenceOverrideIndex) => draft.FluorescenceOverrideIndex,
            nameof(draft.AugerOverrideIndex) => draft.AugerOverrideIndex,
            nameof(draft.RayleighOverrideIndex) => draft.RayleighOverrideIndex,
            _ => editor.SelectedIndex
        };
        if (editor.SelectedIndex != index) editor.SetCurrentValue(ComboBox.SelectedIndexProperty, index);
    }

    private void UpdatePhysicsPresentation()
    {
        var live = _liveViewModel ?? _workingViewModel;
        TimingAdvisoryButton.IsVisible = LateDecayWarningBanner.IsVisible = live.HasLateDecayWarning;
        RecordedDecayWarning.Text = live.HasLateDecayWarning ? "Displayed spectrum  ·  " + live.LateDecayWarningText : null;
        EventTimingSummary.IsVisible = !InvalidTiming;
        if (SelectedSection != SetupSection.Physics) return;
        var metadata = live.CurrentSpectrum?.Metadata;
        var applied = metadata?.Physics?.Effective;
        // A legacy record can contain a version or correlation flag but no
        // constructor. Its non-nullable booleans are not evidence of disabled processes.
        string version = string.IsNullOrWhiteSpace(applied?.Geant4Version) ? "Unknown" : applied.Geant4Version;
        string details = metadata == null ? "No spectrum." :
            string.IsNullOrWhiteSpace(applied?.ConstructorName) ? $"Unknown applied physics. No constructor recorded. Geant4  ·  {version}" :
            $"Geant4  ·  {version}    {applied.ConstructorName}\n" +
            $"Range cuts  ·  γ {Cut(applied.GammaCutMm)}    e− {Cut(applied.ElectronCutMm)}    e+ {Cut(applied.PositronCutMm)}\n" +
            $"Fluorescence {State(applied.Fluorescence)}    Auger {State(applied.Auger)} (parameter {State(applied.AugerParameter)})    Ignore cuts {State(applied.DeexcitationIgnoreCut)}\n" +
            $"Rayleigh {State(applied.Rayleigh)}    Gamma general process {State(applied.GammaGeneralProcess)}    Bremsstrahlung e− {State(applied.ElectronBremsstrahlung)}, e+ {State(applied.PositronBremsstrahlung)}\n" +
            $"Angular correlation {State(applied.CorrelatedGamma)}" +
            (applied.MaxTwoJ is int limit ? $" (maxTwoJ {limit})" : "") +
            "\n" + RecordedDefaults(metadata.Physics?.ConstructorDefaults);
        if (metadata != null)
            details += $"\nTiming  ·  {PolicyName(metadata.TimingPolicy)}    {RecordedCutoff(metadata)}";
        DisplayedSpectrumPhysicsInfo.Text = details;
    }

    private static string RecordedDefaults(ResolvedProcessDefaults? defaults) => defaults == null
        ? "Constructor defaults  ·  Unknown"
        : $"Constructor defaults  ·  Fluorescence {State(defaults.Fluorescence)}, Auger {State(defaults.Auger)}, " +
          $"Rayleigh {State(defaults.Rayleigh)}, bremsstrahlung e− {State(defaults.ElectronBremsstrahlung)}, e+ {State(defaults.PositronBremsstrahlung)}, " +
          $"angular correlation {State(defaults.CorrelatedGamma)}, ignore cuts {State(defaults.DeexcitationIgnoreCut)}";

    private static string RecordedCutoff(SpectrumMetadata? metadata) =>
        metadata?.CoincidenceWindowSeconds is > 0 and < double.PositiveInfinity
            ? $"{metadata.CoincidenceWindowSeconds * 1e6:G10} µs" : "Unknown";

    private SectionPreview PhysicsDetails()
    {
        var vm = _workingViewModel;
        var requested = vm.Physics;
        var metadata = (_liveViewModel ?? vm).CurrentSpectrum?.Metadata;
        var effective = metadata?.Physics?.Effective;
        var processes = string.IsNullOrWhiteSpace(effective?.ConstructorName) ? null : effective;
        bool invalid = _settingsIssues.Any(i => i.Issue.Section == SetupSection.Physics && i.Issue.Property is not
            (nameof(vm.DecayTimingModeIndex) or nameof(vm.CoincidenceWindowMicroseconds)));
        ContextRow Compare(string setting, string request, string applied, bool timing = false) =>
            new(setting, (timing ? InvalidTiming : invalid) ? "Check input" : request,
                Applied: metadata == null ? "—" : applied);
        return new("Physics comparison",
            new("Setting", "Requested for next run", Applied: "Applied to displayed spectrum"),
            Compare("EM family", PhysicsConfiguration.ConstructorLabel(requested.Constructor), processes?.ConstructorName ?? "Unknown"),
            Compare("Gamma cut", Cut(requested.GammaCutMm), Cut(effective?.GammaCutMm)),
            Compare("Electron cut", Cut(requested.ElectronCutMm), Cut(effective?.ElectronCutMm)),
            Compare("Positron cut", Cut(requested.PositronCutMm), Cut(effective?.PositronCutMm)),
            Compare("Fluorescence", Requested(requested.Fluorescence), State(processes?.Fluorescence)),
            Compare("Auger", Requested(requested.Auger), State(processes?.Auger)),
            Compare("Rayleigh", Requested(requested.Rayleigh), State(processes?.Rayleigh)),
            Compare("Brems. e−", Requested(requested.Bremsstrahlung), State(processes?.ElectronBremsstrahlung)),
            Compare("Brems. e+", Requested(requested.Bremsstrahlung), State(processes?.PositronBremsstrahlung)),
            Compare("Angular corr.", State(requested.CorrelatedGamma), State(effective?.CorrelatedGamma)),
            Compare("Timing", PolicyName(vm.EffectiveDecayPolicy), PolicyName(metadata?.TimingPolicy), true),
            Compare("Cutoff", $"{vm.CoincidenceWindowMicroseconds:G8} µs", RecordedCutoff(metadata), true),
            new("Displayed spectrum", metadata == null ? "No spectrum." :
                processes == null ? "Unknown native physics. No constructor recorded." :
                $"Geant4  ·  {(string.IsNullOrWhiteSpace(processes.Geant4Version) ? "Unknown" : processes.Geant4Version)}\n" +
                RecordedDefaults(metadata.Physics?.ConstructorDefaults)));
    }

    private static Grid ComparisonRow(ContextRow row)
    {
        bool heading = row.Label == "Setting";
        var grid = new Grid { ColumnDefinitions = new("1*,1.4*,1.3*"), ColumnSpacing = 8 };
        void Cell(int column, string value)
        {
            var text = new TextBlock
            {
                Text = value, TextWrapping = TextWrapping.Wrap, FontSize = heading ? 12 : 13,
                FontWeight = heading || column == 0 ? FontWeight.SemiBold : FontWeight.Normal
            };
            if (heading) App.BindDynamicResource(text, TextBlock.ForegroundProperty, "AppAccentTextBrush");
            if (!heading && column != 0)
                AutomationProperties.SetName(text, $"{row.Label}, {(column == 1 ? "requested" : "applied")}, {value}");
            Grid.SetColumn(text, column);
            grid.Children.Add(text);
        }
        Cell(0, row.Label);
        Cell(1, row.Value);
        Cell(2, row.Applied!);
        return grid;
    }
}
