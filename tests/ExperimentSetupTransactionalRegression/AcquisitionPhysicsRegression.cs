using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static ExperimentSetupTransactionalRegression.ResultReviewRegression;

namespace ExperimentSetupTransactionalRegression;

internal static class AcquisitionPhysicsRegression
{
    private sealed class Setup(MainViewModel vm, SetupSection section) : ExperimentSetupDialog(vm, section)
    {
        public string? Copied;
        protected override Task CopySeedAsync(string seed)
        {
            Copied = seed;
            return Task.CompletedTask;
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Use a fresh capture directory.");
            Directory.CreateDirectory(output);
        }
        var original = Application.Current!.RequestedThemeVariant;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var size in new[] { new Size(1040, 620), new Size(1280, 840) })
            {
                Application.Current.RequestedThemeVariant = theme;
                Exercise(theme, size, output);
            }
        }
        finally { Application.Current.RequestedThemeVariant = original; }
        Console.WriteLine("PASS shared increment, evolving paused clock, custom channels, axis, ROI bands, seed, rates, recorded physics, process validation and timing.");
    }

    private static void Exercise(ThemeVariant theme, Size size, string? output)
    {
        bool compact = size.Width == 1040;
        var live = new MainViewModel { Channels = 2048, MaxEnergyKeV = 3000 };
        live.ColorSettings.ApplyPreset(theme == ThemeVariant.Light ? DisplayThemePreset.DarkObsidian : DisplayThemePreset.LightLaboratory);
        live.ActiveNuclides[0].ActivityKBq = 8e-7;
        var provenance = new PhysicsProvenance
        {
            Requested = live.Physics,
            ConstructorDefaults = new()
            {
                Fluorescence = true, Auger = true, Rayleigh = true, ElectronBremsstrahlung = true,
                PositronBremsstrahlung = true, DeexcitationIgnoreCut = true, CorrelatedGamma = false
            },
            Effective = new()
            {
                Geant4Version = "11.4.3 (fixture)", ConstructorName = live.Physics.NativeConstructorName,
                GammaCutMm = .1, ElectronCutMm = .1, PositronCutMm = .1, Fluorescence = true,
                Auger = true, AugerParameter = true, Rayleigh = true, GammaGeneralProcess = true,
                DeexcitationIgnoreCut = true, ElectronBremsstrahlung = true, PositronBremsstrahlung = true,
                CorrelatedGamma = true, MaxTwoJ = 20
            }
        };
        var paused = new PausedAcquisition(live, provenance);
        var metadata = live.CurrentSpectrum!.Metadata;
        metadata.TimingPolicy = DecayTiming.LocalPolicy;
        metadata.CoincidenceWindowSeconds = 1e-5;
        var clock = live.CurrentSpectrum.Clock;
        var setup = Open(SetupSection.Acquisition);
        Setup Open(SetupSection section)
        {
            var window = new Setup(live, section) { RequestedThemeVariant = theme };
            GuiBaselineCapture.ShowOffscreen(window, size);
            return window;
        }
        T Get<T>(string name) where T : Control => setup.FindControl<T>(name)!;
        T Field<T>(string tag) where T : Control => setup.GetLogicalDescendants().OfType<T>().Distinct().Single(c => Equals(c.Tag, tag));
        string Text(string name) => Get<TextBlock>(name).Text ?? "";
        string Status() => Text("ValidationStatus");
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            setup.RefreshValidation();
            setup.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
        void Click(string name)
        {
            var button = Get<Button>(name);
            Check(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, $"Unavailable {name} · {Status()}");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            if (setup.IsVisible) Pump();
        }
        void Show(SetupSection section)
        {
            setup.SelectedSection = section;
            Pump();
        }
        void Capture(string name, TopLevel? root = null)
        {
            Pump();
            root ??= setup;
            root.UpdateLayout();
            var content = (Control)root.Content!;
            if (root == setup)
            {
                Check(content.Bounds.Size == size, $"Unexpected size for {name}");
                foreach (var id in new[] { "CancelButton", "SaveButton", "TimingAdvisoryButton", "SwitchPaneButton", "ReviewChangesButton" })
                {
                    var button = Get<Button>(id);
                    if (!button.IsEffectivelyVisible) continue;
                    var origin = button.TranslatePoint(default, content);
                    Check(origin != null && new Rect(size).Contains(new Rect(origin.Value, button.Bounds.Size)), $"{id} clipped in {name}");
                }
            }
            if (output == null) return;
            using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
            image.Render(content);
            image.Save(Path.Combine(output, $"{name}-{theme}-{size.Width}x{size.Height}.png"));
        }
        void Preview(bool show)
        {
            if (compact) Click("SwitchPaneButton");
            Check(Get<Grid>("ContextPane").IsVisible == (show || !compact), "Wrong context pane visibility");
        }
        string[] Row(string name) => Get<StackPanel>("ContextDetails").Children.OfType<Grid>()
            .Select(g => g.Children.OfType<TextBlock>().Select(t => t.Text ?? "").ToArray()).Single(c => c[0] == name);

        try
        {
            var draft = setup.WorkingViewModel;
            var input = Field<NumericUpDown>(nameof(live.BatchIncrementValue));
            var mode = Field<ComboBox>(nameof(live.BatchIncrementModeIndex));
            var channels = Get<NumericUpDown>("ChannelCount");
            Pump();
            Check(ReferenceEquals(input.DataContext, draft) && !setup.HasUnsavedDraft() && Text("BinWidth") == "1.46484 keV/channel",
                "Wrong initial increment or bin width · " + Status());
            Check(!Field<NumericUpDown>("EffectiveEmissionRate").IsEffectivelyVisible &&
                !setup.GetLogicalDescendants().OfType<ComboBox>().Any(c => Equals(c.Tag, "Channels")), "Duplicate channel or rate input");
            Capture("paused");
            input.Text = "";
            Pump();
            Check(setup.PendingImpact == null && !Get<Button>("SaveButton").IsEnabled && !Text("DraftEquivalent").Contains('≈'),
                "Empty increment used its prior value");
            input.Text = "12.5";
            Pump();
            Check(setup.PendingImpact == null && !Get<Button>("SaveButton").IsEnabled,
                "Fractional history count previewed a rounded request");
            input.Text = "7000";
            Pump();
            Check(draft.TotalEvents == 7000 && live.TotalEvents == 100000 &&
                Text("DraftEquivalent").Contains($"{clock.Duration(100000, 7000):G6} s"), "Wrong history equivalent · " + Text("DraftEquivalent"));
            mode.SelectedIndex = 1;
            input.Value = 10_000_000;
            Pump();
            long after = clock.HistoriesForDuration(100000, 1e7);
            Check(after != clock.HistoriesForDuration(30000, 1e7) && after != clock.HistoriesForDuration(0, 1e7) &&
                Text("DraftEquivalent").Contains($"{after:N0} histories") && Text("DraftEquivalent").Contains("After Resume") &&
                setup.PendingImpact is { ClearsPendingTarget: false, Changes.NextRequest: true }, "Wrong time equivalent · " + Text("DraftEquivalent") + Status());
            Preview(true);
            Capture("request");
            Preview(false);
            channels.Text = "12345";
            Pump();
            var presets = Get<Button>("ChannelPresets");
            var menu = (MenuFlyout)presets.Flyout!;
            menu.ShowAt(presets);
            Pump();
            Check(draft.Channels == 12345 && menu.IsOpen, $"Typed channel count {draft.Channels}");
            Capture("presets", TopLevel.GetTopLevel((MenuItem)menu.Items[0]!)!);
            setup.Close();
            Pump();
            Check(setup.IsVisible && !menu.IsOpen && draft.Channels == 12345 && live.Channels == 2048 &&
                setup.PendingImpact is { ClearsSpectrum: true, ClearsPendingTarget: true } &&
                Text("DraftEquivalent").Contains($"{clock.HistoriesForDuration(0, 1e7):N0} histories"), "Dismissed preset or reset projection");
            Capture("custom");
            menu.ShowAt(presets);
            Pump();
            menu.Items.OfType<MenuItem>().Single(i => Equals(i.Tag, 2048)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Hide();
            Pump();
            Check(draft.Channels == 2048 && setup.PendingImpact?.ClearsSpectrum == false, "Preset did not restore binning");
            foreach (var count in new[] { "64", "32768", "2079", "2048" })
            {
                channels.Text = count;
                Pump();
                Check(draft.Channels == int.Parse(count) && setup.PendingImpact != null, "Channel count rejected · " + count);
            }
            foreach (var invalid in new[] { "32", "32769", "100.25", "" })
            {
                channels.Text = invalid;
                Pump();
                Check(setup.PendingImpact == null && !Text("BinWidth").Contains("keV"), "Invalid channel width forecast · " + invalid);
            }
            channels.Text = "2048";
            var axis = Get<TextBox>("AxisMaximum");
            axis.Text = "1000";
            Pump();
            Check(Text("OutsideAxis").Contains("1173") && setup.PendingImpact?.ClearsSpectrum == true,
                "Missing known line beyond axis · " + Text("OutsideAxis"));
            Capture("outside");
            axis.Text = "";
            Pump();
            Check(setup.PendingImpact == null && !Get<TextBlock>("OutsideAxis").IsVisible, "Invalid axis retained line preview");
            foreach (int mev in new[] { 1, 2, 3 })
            {
                Get<TabItem>("AcquisitionTab").GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, $"{mev} MeV"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
                Check(draft.MaxEnergyKeV == mev * 1000 && axis.Text == (mev * 1000).ToString() && setup.PendingImpact != null,
                    $"Axis shortcut {mev} failed · " + Status());
            }
            var seed = Get<TextBox>("SeedInput");
            seed.BringIntoView();
            seed.Text = "2147483647";
            Pump();
            Click("CopySeedButton");
            Check(setup.Copied == seed.Text && setup.PendingImpact?.ClearsSpectrum == true && live.Seed != draft.Seed, "Seed copy or reset");
            Capture("seed");
            seed.Text = "1.5";
            Pump();
            Check(!Get<Button>("CopySeedButton").IsEnabled && setup.PendingImpact == null, "Invalid seed exposed previous value");
            seed.Text = live.Seed.ToString();
            Pump();
            Click("SaveButton");
            Check(setup.IsCommitted && live.BatchIncrementModeIndex == 1 && live.BatchIncrementValue == 10_000_000 &&
                live.BatchIncrementEquivalent.Contains($"{after:N0} histories"), "Saved increment changed start offset");
            paused.ExpectRetained("increment only");

            setup = Open(SetupSection.Acquisition);
            Get<NumericUpDown>("RoiBackgroundWidthInput").Value = 7;
            Pump();
            var roi = live.SelectedRoi!;
            Check(Text("LeftBand").Contains($"{roi.LowerChannel - 7:N0}") && Text("RightBand").Contains($"{roi.UpperChannel + 7:N0}") &&
                setup.PendingImpact is { RecalculateRois: true, ClearsSpectrum: false }, "Wrong left and right bands");
            Capture("background");
            Click("SaveButton");
            paused.ExpectRetained("background only", recalculate: true);
            Check(roi.LeftBackgroundStartChannel == roi.LowerChannel - 7 && roi.RightBackgroundEndChannel == roi.UpperChannel + 7,
                "Committed bands differ from preview");

            setup = Open(SetupSection.Physics);
            draft = setup.WorkingViewModel;
            Pump();
            var advanced = (Expander)Get<Border>("AdvancedDecaySection").Child!;
            var applied = Text("DisplayedSpectrumPhysicsInfo");
            Check(!advanced.IsExpanded && applied.Contains("11.4.3 (fixture)") && applied.Contains("maxTwoJ 20") &&
                applied.Contains("Constructor defaults") && setup.PendingImpact?.Effect == ConfigurationEffect.Unchanged,
                "Wrong initial physics metadata or timing disclosure · " + Status());
            Capture("physics");
            Preview(true);
            Check(Row("Gamma cut")[2] == "0.1 mm" && Row("Rayleigh")[1] == "Constructor default" &&
                Row("Rayleigh")[2] == "On" && Row("Cutoff")[2] == "10 µs", "Applied defaults or cutoff");
            var pin = Get<CheckBox>("PinGeometry");
            pin.IsChecked = true;
            Pump();
            Check(Get<Border>("GeometryPreviewPane").IsVisible, "Physics replaced pinned geometry");
            Capture("pinned");
            Preview(false);
            Show(SetupSection.Acquisition);
            Preview(true);
            Check(Get<Border>("GeometryPreviewPane").IsVisible, "Acquisition replaced pinned geometry");
            pin.IsChecked = false;
            Pump();
            Check(Text("ContextTitle") == "Request and binning", "Unpin showed stale comparison");
            Preview(false);
            Show(SetupSection.Physics);
            var family = Field<ComboBox>("EmConstructorIndex");
            var rayleigh = Field<ComboBox>("RayleighOverrideIndex");
            var auger = Field<ComboBox>("AugerOverrideIndex");
            var fluorescence = Field<ComboBox>("FluorescenceOverrideIndex");
            family.SelectedIndex = (int)EmConstructor.StandardOption1;
            rayleigh.SelectedIndex = (int)ProcessOverride.Enabled;
            Pump();
            Check(!Get<Button>("SaveButton").IsEnabled && Status().Contains("Rayleigh") &&
                DataValidationErrors.GetHasErrors(rayleigh) && setup.PendingImpact == null, "Rayleigh allowed · " + Status());
            Click("ShowErrorsButton");
            var problems = (MenuFlyout)typeof(ExperimentSetupDialog).GetField("_problemList", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(setup)!;
            problems.Items.OfType<MenuItem>().Single(i => i.Tag is ConfigurationIssue).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            Check(rayleigh.IsKeyboardFocusWithin && Text("DisplayedSpectrumPhysicsInfo") == applied, "Rejected Rayleigh focus or provenance");
            Capture("rejected");
            draft.ResetPhysicsDefaults();
            Pump();
            Check(rayleigh.SelectedIndex == draft.RayleighOverrideIndex && family.SelectedIndex == draft.EmConstructorIndex,
                "Reset left rejected Rayleigh or constructor visible");
            fluorescence.SelectedIndex = (int)ProcessOverride.Disabled;
            auger.SelectedIndex = (int)ProcessOverride.Enabled;
            Pump();
            Check(!Get<Button>("SaveButton").IsEnabled && Status().Contains("Auger") && DataValidationErrors.GetHasErrors(auger),
                "Auger accepted without relaxation · " + Status());
            draft.ResetPhysicsDefaults();
            Pump();
            Check(auger.SelectedIndex == draft.AugerOverrideIndex && fluorescence.SelectedIndex == draft.FluorescenceOverrideIndex,
                "Reset left rejected Auger or fluorescence visible");
            Field<NumericUpDown>("GammaProductionCutMm").Value = 0.25m;
            rayleigh.SelectedIndex = (int)ProcessOverride.Disabled;
            Get<CheckBox>("CorrelatedGammaCheckBox").IsChecked = false;
            Field<NumericUpDown>("CoincidenceWindowMicroseconds").Value = 2.5m;
            Pump();
            Check(setup.PendingImpact is { ClearsSpectrum: true, ClearsPendingTarget: true, Changes.Physics: true } &&
                live.Physics == provenance.Requested && metadata.Physics == provenance && Text("DisplayedSpectrumPhysicsInfo") == applied,
                "Draft relabeled live physics · " + Status());
            Preview(true);
            Check(Row("Gamma cut").Skip(1).SequenceEqual(new[] { "0.25 mm", "0.1 mm" }) &&
                Row("Rayleigh").Skip(1).SequenceEqual(new[] { "Off · override", "On" }) &&
                Row("Cutoff").Skip(1).SequenceEqual(new[] { "2.5 µs", "10 µs" }), "Comparison mixed draft and recorded values");
            Capture("comparison");
            Preview(false);
            Click("ReviewChangesButton");
            var review = Review(setup);
            var detail = review.FindControl<TextBlock>("Details")!.Text!;
            Check(detail.Contains("Gamma cut") && detail.Contains("0.25 mm") && detail.Contains("Rayleigh") &&
                detail.Contains("Correlated gamma") && detail.Contains("2.5 µs") && detail.Contains("Same time request"),
                "Physics review lost detail · " + detail);
            Capture("review", review);
            Respond(setup, false);
            Pump();
            paused.ExpectRetained("physics review cancelled", recalculate: true);
            draft.ResetPhysicsDefaults();
            draft.CoincidenceWindowMicroseconds = 10;
            Pump();
            Check(setup.PendingImpact?.Effect == ConfigurationEffect.Unchanged && !Get<Button>("ReviewChangesButton").IsVisible &&
                !setup.HasUnsavedDraft() && Text("DisplayedSpectrumPhysicsInfo") == applied, "Reverted physics remained dirty · " + Status());
            metadata.TimingDiagnostics = new TimingDiagnostics { LateDecays = new() { ["Fixture IT"] = 42 } };
            live.NotifyLiveAcquisitionProperties();
            Show(SetupSection.Acquisition);
            Click("TimingAdvisoryButton");
            Check(setup.SelectedSection == SetupSection.Physics && advanced.IsExpanded && Field<ComboBox>("DecayTimingModeIndex").IsKeyboardFocusWithin &&
                Text("RecordedDecayWarning").Contains("Fixture IT") && Text("RecordedDecayWarning").Contains("10 µs"),
                "Warning did not reveal recorded diagnostics");
            draft.CoincidenceWindowMicroseconds = 25;
            Pump();
            Check(Text("RecordedDecayWarning").Contains("10 µs") && Text("EventTimingSummary").Contains("25") &&
                Get<Button>("SaveButton").IsEnabled, "Timing advisory used draft values or blocked Save");
            advanced.BringIntoView();
            Capture("timing");
            Get<TextBlock>("DisplayedSpectrumPhysicsInfo").BringIntoView();
            Capture("recorded");
            draft.SelectedNuclide = RadionuclideLibrary.GetById("Cs137")!;
            Pump();
            string Header() => ((StackPanel)advanced.Header!).Children.OfType<TextBlock>().Last().Text!;
            Check(Header().Contains("Legacy delayed response") && Text("DecayTimingCutoffLabel").Contains("mean-lifetime"),
                "Automatic legacy timing summary · " + Header());
            draft.ApplyDiscreteLinesPresetById("th232_eq_photon_lines_5");
            Pump();
            Check(Header().Contains("Local decay block") && Text("DecayTimingCutoffLabel").Contains("energy-deposition"),
                "Automatic local timing summary · " + Header());
            Show(SetupSection.Acquisition);
            Check(!Field<NumericUpDown>("EffectiveEmissionRate").IsEffectivelyVisible && Text("DerivedRate").Contains("parent activity"),
                "Parent rate left direct input · " + Status());
            Capture("parent");
            Click("EditActivityButton");
            Check(setup.SelectedSection == SetupSection.Source && Field<NumericUpDown>("PhotonParentActivityKBq").IsKeyboardFocusWithin,
                "Parent activity link missed its control");
            draft.PhotonNormalizationIndex = 0;
            Show(SetupSection.Acquisition);
            var direct = Field<NumericUpDown>("EffectiveEmissionRate");
            Check(direct.IsEffectivelyVisible && !Get<Button>("EditActivityButton").IsEffectivelyVisible, "Direct rate editor absent");
            direct.Value = 1200;
            Pump();
            Check(draft.EffectiveEmissionRate == 1200 && live.EffectiveEmissionRate != 1200, "Direct rate not isolated");
            Capture("direct");
            draft.SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
            Pump();
            Click("EditActivityButton");
            Check(setup.SelectedSection == SetupSection.Source && Field<TextBox>("ActivityKBq").IsKeyboardFocusWithin, "Decay activity link missed its control");
            Click("CancelButton");
            paused.ExpectRetained("cancelled request and physics", recalculate: true);
            live.ClearSpectrum();
            setup = Open(SetupSection.Physics);
            Pump();
            Preview(true);
            Check(Text("DisplayedSpectrumPhysicsInfo") == "No spectrum." && Row("Rayleigh")[2] == "—", "Invented applied defaults for empty spectrum");
            Capture("empty");
            Preview(false);
            Click("CancelButton");
            var legacy = new McaSpectrum(new SimulationResult
            {
                Metadata = new SpectrumMetadata
                {
                    Channels = live.Channels, MaxEnergyKeV = 3000, TotalEvents = 128,
                    TimingDiagnostics = new TimingDiagnostics { LateDecays = new() { ["Legacy IT"] = 2 } }
                },
                EdepRaw = new long[live.Channels]
            }, 0, 0, 0);
            typeof(MainViewModel).GetProperty(nameof(live.CurrentSpectrum))!.SetValue(live, legacy);
            setup = Open(SetupSection.Physics);
            Pump();
            Preview(true);
            Check(Text("DisplayedSpectrumPhysicsInfo").Contains("Unknown") && Row("Rayleigh")[2] == "Unknown" &&
                Row("Cutoff")[2] == "Unknown" && Text("RecordedDecayWarning").Contains("Legacy IT") &&
                !Text("RecordedDecayWarning").Contains("10 µs"), "Invented process or cutoff for legacy spectrum");
            Capture("unknown");
            Preview(false);
            Show(SetupSection.Acquisition);
            Get<NumericUpDown>("ChannelCount").Text = "12345";
            Pump();
            Click("SaveButton");
            Check(Review(setup).FindControl<TextBlock>("Details")!.Text!.Contains("12345"), "Custom count missing from review");
            Respond(setup, true);
            Pump();
            Check(setup.IsCommitted && live.Channels == 12345 && live.CurrentSpectrum == null, "Custom count did not commit and reset");
            setup = Open(SetupSection.Acquisition);
            Pump();
            Check(Get<NumericUpDown>("ChannelCount").Value == 12345 && !setup.HasUnsavedDraft(), "Reopened custom count changed");
        }
        finally
        {
            if (setup.IsVisible) Click("CancelButton");
            live.DisposeSimulationService();
        }
    }
}
