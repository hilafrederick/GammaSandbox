using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static ExperimentSetupTransactionalRegression.ResultReviewRegression;

namespace ExperimentSetupTransactionalRegression;

internal static class SourceDetectorRegression
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Use a new directory for Setup captures.");
            Directory.CreateDirectory(output);
        }
        var original = Application.Current!.RequestedThemeVariant;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var size in new[] { new Size(1040, 620), new Size(1280, 840) })
            {
                Application.Current.RequestedThemeVariant = theme;
                var live = new MainViewModel();
                var paused = new PausedAcquisition(live);
                live.ColorSettings.ApplyPreset(theme == ThemeVariant.Light ? DisplayThemePreset.DarkObsidian : DisplayThemePreset.LightLaboratory);
                var setup = new ExperimentSetupDialog(live) { RequestedThemeVariant = theme };
                GuiBaselineCapture.ShowOffscreen(setup, size);
                var draft = setup.WorkingViewModel;
                T Get<T>(string name) where T : Control => setup.FindControl<T>(name)!;
                TextBox Field(string tag) => setup.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(b => Equals(b.Tag, tag));
                Expander Panel(string name) => (Expander)Get<Border>(name + "Section").Child!;
                string Summary(string name) => ((StackPanel)Panel(name).Header!).Children.OfType<TextBlock>().Last().Text!;
                string Text(string name) => Get<TextBlock>(name).Text!;
                string State() => JsonSerializer.Serialize(draft.CreateConfigurationSnapshot());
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
                    Check(button.IsEffectivelyEnabled && button.IsEffectivelyVisible, "Unavailable " + name + ": " + Text("ValidationStatus"));
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                }
                void Capture(string name, Window? window = null)
                {
                    if (output == null && name != "fit") return;
                    Pump();
                    var root = window ?? setup;
                    root.UpdateLayout();
                    var content = (Control)root.Content!;
                    if (root == setup) Check(content.Bounds.Size == size, $"Unexpected {name} client {content.Bounds.Size}");
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
                    image.Render(content);
                    if (output != null) image.Save(Path.Combine(output, $"{name}-{theme}-{size.Width}x{size.Height}.png"));
                }
                string ReviewText() => Review(setup).FindControl<TextBlock>("Details")!.Text!;
                void RespondToReview(bool confirm)
                {
                    Respond(setup, confirm);
                    Pump();
                }
                try
                {
                    Pump();
                    Check(Summary("SourceEmission").Contains("kBq") && Summary("SourceSample").Contains("standoff"), "Closed source cards omit values");
                    Capture("source");
                    Panel("SourceEmission").IsExpanded = true;
                    draft.ApplyCocktailPresetById("th232_eq_gamma_roots");
                    draft.CoolingTimeMinutes = 45;
                    draft.ActiveNuclides[0].IsEnabled = false;
                    Pump();
                    Check(Text("EnabledCount").StartsWith($"{draft.ActiveNuclides.Count - 1} of") &&
                        Text("MixtureTotals").Contains($"{draft.TotalCocktailActivityKBq:G6} kBq") &&
                        Text("MixtureSupport").Contains("Th232") && Summary("SourceEmission").Contains("45 min") &&
                        DetectorSchematicControl.SourceLabel(draft) == "2 nuclides", "Supported inventory readout");
                    Capture("mixture");
                    draft.NuclideSearchText = "Co-60";
                    Pump();
                    Get<Button>("ReplaceNuclideButton").BringIntoView();
                    Pump();
                    int count = draft.ActiveNuclides.Count;
                    Click("AddNuclideToCocktailButton");
                    Check(draft.ActiveNuclides.Count == count + 1 && Text("MixtureSupport").Contains("independent"), "Add lost the active mixture");
                    Capture("catalog");
                    string before = State();
                    Click("ReplaceNuclideButton");
                    Check(ReviewText().Contains("Co-60"), "Missing replacement nuclide");
                    RespondToReview(false);
                    Check(State() == before, "Cancelled single replacement mutated draft");
                    Click("ReplaceNuclideButton");
                    RespondToReview(true);
                    Check(draft.ActiveNuclides.Single().Nuclide.Id == "Co60" && draft.ActiveNuclides[0].Support == null, "Replace kept prior roots");
                    var activity = Field("ActivityKBq");
                    activity.Text = "";
                    Pump();
                    Check(!Get<Button>("SaveButton").IsEnabled, "Invalid active decay input accepted");
                    var modes = Get<TabControl>("EmissionModeTabs");
                    modes.SelectedIndex = 1;
                    draft.ApplyDiscreteLinesPresetById("th232_eq_photon_lines_5");
                    Pump();
                    Check(Get<Button>("SaveButton").IsEnabled && Summary("SourceEmission").Contains("parent-equivalent") &&
                        Summary("SourceEmission").Contains("photons/s") && DetectorSchematicControl.SourceLabel(draft) == "Discrete lines",
                        "Hidden decay input blocks evaluated lines: " + Text("ValidationStatus"));
                    modes.BringIntoView();
                    Capture("evaluated");
                    modes.SelectedIndex = 0;
                    Pump();
                    Field("ActivityKBq").Text = "37";
                    var cooling = Field("CoolingTimeMinutes");
                    cooling.Text = "-1";
                    Pump();
                    Check(!Get<Button>("SaveButton").IsEnabled, "Negative cooling time accepted");
                    modes.SelectedIndex = 2;
                    Pump();
                    Check(Get<Button>("SaveButton").IsEnabled && draft.CoolingTimeMinutes == 45, "Inactive cooling blocked bins or broke evaluated normalization");
                    modes.SelectedIndex = 0;
                    Pump();
                    Check(cooling.Text == "-1" && !Get<Button>("SaveButton").IsEnabled, "Rejected cooling input disappeared");
                    cooling.Text = "45";
                    modes.SelectedIndex = 1;
                    Pump();
                    Get<Expander>("LineImportPanel").IsExpanded = true;
                    var lines = Get<TextBox>("LinePaste");
                    lines.Text = "# header\r\n200.125, 1, Low\r\n\r\n400, bad\r\nNaN, 3";
                    before = State();
                    Click("PreviewLines");
                    Check(ReviewText().Contains("Line 4") && ReviewText().Contains("Line 5") &&
                        ReviewText().Contains("200.125 keV") && !Review(setup).FindControl<Button>("ConfirmButton")!.IsVisible, "Invalid lines can be applied");
                    Capture("rejected", Review(setup));
                    RespondToReview(false);
                    Check(State() == before, "Rejected line paste mutated the draft");
                    lines.Text = "200.125, 1, 0, Low\n5000 3 High line";
                    Click("PreviewLines");
                    Check(ReviewText().Contains("MCA maximum") && ReviewText().Contains("parent normalization"), "Missing paste consequences");
                    RespondToReview(false);
                    Check(State() == before && draft.IsParentPhotonNormalization, "Cancelled line paste changed normalization");
                    Click("PreviewLines");
                    RespondToReview(true);
                    Check(!draft.HasEvaluatedPhotonPreset && draft.DiscreteLines.Count == 2 && draft.DiscreteLines[0].Description == "Low" &&
                        draft.DiscreteLines[1].Description == "High line" && draft.MaxEnergyKeV == 6500 && draft.SelectedDiscretePresetIndex == -1,
                        "Custom lines, labels or derived maximum");
                    Get<Button>("PreviewLines").BringIntoView();
                    Capture("lines");
                    Field("NewLineEnergyKeV").Text = "";
                    Pump();
                    Check(!Get<Button>("SaveButton").IsEnabled, "Bad line field accepted");
                    modes.SelectedIndex = 2;
                    Pump();
                    Check(Get<Button>("SaveButton").IsEnabled && Summary("SourceEmission").Contains("Binned spectrum") &&
                        DetectorSchematicControl.SourceLabel(draft) == "Binned spectrum", "Hidden line field blocked bins");
                    var bins = Get<TextBox>("BinPaste");
                    before = State();
                    bins.Text = "0, 12, 1\n12, 3, 1\n14,,23,1\n20, 30, Infinity";
                    Click("PreviewBins");
                    Check(ReviewText().Contains("Line 2") && ReviewText().Contains("Line 3") && ReviewText().Contains("Line 4"), "Missing rejected bin numbers");
                    RespondToReview(false);
                    Check(before == State(), "Rejected bin paste modified the draft");
                    bins.Text = "0 12.12345 0.000123456\n12.12345;8000;4";
                    Click("PreviewBins");
                    Capture("bins-review", Review(setup));
                    RespondToReview(false);
                    Check(before == State(), "Cancelled bins paste changed the draft");
                    Click("PreviewBins");
                    RespondToReview(true);
                    Check(draft.SpectrumBins.Count == 2 && draft.SpectrumBins[0].Weight == .000123456 &&
                        draft.MaxEnergyKeV == 9200 && draft.SelectedSpectrumPresetIndex == -1, "Wrong parsed bins or derived axis");
                    Get<Button>("PreviewBins").BringIntoView();
                    Capture("bins");
                    var scroll = Get<ScrollViewer>("BinScroll");
                    Check(Get<ItemsControl>("ActiveBins").ItemCount == 2 && scroll.Extent.Height <= scroll.Viewport.Height + 1,
                        $"Two active bins clipped ({scroll.Extent.Height} vs {scroll.Viewport.Height})");
                    Click("ReviewChangesButton");
                    Check(ReviewText().Contains("MCA maximum") && ReviewText().Contains("9200") &&
                        ReviewText().Contains("Binned spectrum"), "Review missing axis or mode change");
                    RespondToReview(false);
                    Panel("SourceEmission").IsExpanded = false;
                    Panel("SourceSample").IsExpanded = true;
                    draft.SelectedEncapsulationPresetIndex = draft.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
                    draft.SourceXMm = 1;
                    Pump();
                    Capture("sample");
                    Click("FitSourceButton");
                    Capture("fit");
                    var geometry = Get<DetectorSchematicControl>("DialogSchematicPreview");
                    Check(geometry.IsEffectivelyVisible && geometry.ZoomFactor > 10 && geometry.LastFoilCardBounds.Width > 0, "Fit missed the foil");
                    if (size.Width == 1040) Click("SwitchPaneButton");
                    paused.ExpectRetained("source edits");
                    Click("CancelButton");

                    setup = new ExperimentSetupDialog(live, SetupSection.Detector) { RequestedThemeVariant = theme };
                    GuiBaselineCapture.ShowOffscreen(setup, size);
                    draft = setup.WorkingViewModel;
                    var family = Get<ComboBox>("DetectorFamilyComboBox");
                    var preset = Get<ComboBox>("DetectorPresetComboBox");
                    Pump();
                    Capture("detector");
                    Panel("DetectorPreset").IsExpanded = true;
                    foreach (var group in MainViewModel.Presets.GroupBy(p => p.Family))
                    {
                        family.SelectedItem = group.Key;
                        Pump();
                        foreach (var p in group)
                        {
                            preset.SelectedItem = draft.DetectorPresetChoices.Single(c => c.Preset == p);
                            Pump();
                            bool box = p.Shape == "rectangular";
                            string dimensions = box ? $"{p.WidthMm:G6} × {p.HeightMm:G6} × {p.ThicknessMm:G6} mm"
                                : $"Ø{2 * (p.RadiusMm + (p.UseExpandedCoaxial ? p.Coaxial.OuterDeadLayerMm : 0)):G6}";
                            Check(draft.SelectedDetectorPresetId == p.Id && family.SelectedItem as string == p.Family &&
                                Summary("DetectorPreset").Contains(dimensions) && Get<Button>("SaveButton").IsEnabled,
                                $"Wrong preset or dimensions for {p.Id}: {Summary("DetectorPreset")} {Text("ValidationStatus")}");
                            Check(Field("WidthMm").IsEffectivelyVisible == box && Field("DetectorRadiusMm").IsEffectivelyVisible != box &&
                                Get<Border>("DetectorWellSection").IsVisible == (p.Topology == "well_type") &&
                                Get<Border>("DetectorCoaxialSection").IsVisible == (p.Topology == "coaxial") &&
                                Get<StackPanel>("GenericDeadLayerControls").IsVisible == draft.ShowInactiveDeadLayers &&
                                Get<StackPanel>("CoaxialDeadLayerControls").IsVisible == draft.IsCoaxial,
                                "Wrong topology controls for " + p.Id);
                            if (p.Id is "hpge-well" or "hpge-large-coaxial" or "czt-15") Capture(p.Id);
                        }
                    }
                    draft.SelectedDetectorPresetId = "hpge-well";
                    Pump();
                    var topology = setup.GetLogicalDescendants().OfType<ComboBox>().First(c => Equals(c.Tag, "Topology"));
                    var shape = setup.GetLogicalDescendants().OfType<ComboBox>().First(c => Equals(c.Tag, "CrystalShape"));
                    topology.SelectedIndex = 2;
                    Pump();
                    Check(draft.IsCoaxial && !draft.SourceInWell && !Get<Border>("DetectorWellSection").IsVisible,
                        "Well → coaxial kept well controls");
                    shape.SelectedIndex = 1;
                    Pump();
                    Check(draft.IsRectangular && !draft.IsCoaxial && !topology.IsEffectivelyVisible &&
                        !Get<Border>("DetectorCoaxialSection").IsVisible && Get<StackPanel>("GenericDeadLayerControls").IsVisible,
                        "Coaxial → rectangular kept bore fields");
                    draft.SelectedDetectorPresetId = "hpge-well";
                    draft.WellDepthMm -= 1;
                    draft.DetectorXMm = 3;
                    draft.CoolingTimeMinutes = 12;
                    Pump();
                    Check(preset.SelectedItem is DetectorPresetChoice { IsCurrentCustom: true } && Text("StandoffReference").Contains("well floor"), "Missing Custom or in-well reference");
                    Capture("custom");
                    before = State();
                    Click("CompareDetector");
                    Check(ReviewText().Contains("Well depth") && ReviewText().Contains(" mm"), "Compare omitted custom fields");
                    Capture("compare", Review(setup));
                    RespondToReview(false);
                    string destination = MainViewModel.Presets.First(p => p.Id == "nai-3x3").Family;
                    family.SelectedItem = destination;
                    Pump();
                    Check(Review(setup).FindControl<TextBlock>("Consequence")!.Text!.Contains(MainViewModel.Presets.First(p => p.Family == destination).Name)
                        && ReviewText().Contains("inside well → external"), "Wrong family preview");
                    Capture("switch", Review(setup));
                    RespondToReview(false);
                    Check(before == State() && family.SelectedItem as string == draft.DetectorCategory &&
                        preset.SelectedItem is DetectorPresetChoice { IsCurrentCustom: true }, "Family cancel lost custom definition");
                    family.SelectedItem = destination;
                    Pump();
                    RespondToReview(true);
                    Check(draft.SelectedDetectorPresetId == MainViewModel.Presets.First(p => p.Family == destination).Id, "Family confirmation");
                    draft.SelectedDetectorPresetId = "hpge-well";
                    Pump();
                    Click("RevertDetector");
                    Check(ReviewText().Contains("inside well → external") && ReviewText().Contains("Detector X"), "Revert omitted dependent changes");
                    RespondToReview(true);
                    Check(draft.SelectedDetectorPresetId == live.SelectedDetectorPresetId && draft.DetectorXMm == live.DetectorXMm &&
                        !draft.SourceInWell && draft.CoolingTimeMinutes == 12, "Revert changed other sections");
                    draft.CoolingTimeMinutes = live.CoolingTimeMinutes;
                    Panel("DetectorPreset").IsExpanded = false;
                    Panel("DetectorResolution").IsExpanded = true;
                    Get<Expander>("ResponsePanel").IsExpanded = true;
                    draft.MaxEnergyKeV = 6000;
                    Pump();
                    Field("CoeffA").Text = "-2";
                    Pump();
                    Check(!Get<Button>("SaveButton").IsEnabled && !Text("ResponseSamples").Contains("FWHM") && draft.CoeffA == -2, "Invalid response was hidden or clamped");
                    Get<Expander>("ResponsePanel").BringIntoView();
                    Capture("invalid-response");
                    Field("CoeffA").Text = "0.002";
                    Pump();
                    Check(Text("ResolutionAxis").Contains("6000") && Text("ResponseSamples").Contains("extrapolated") &&
                        Text("ResponseSamples").Contains($"{McaSpectrum.CalculateFwhmKeV(6000, draft.CoeffA, draft.CoeffB, draft.CoeffC):G6} keV FWHM"),
                        "Wrong response or axis");
                    Get<Expander>("ResponsePanel").BringIntoView();
                    Capture("response");
                    draft.MaxEnergyKeV = live.MaxEnergyKeV;
                    Pump();
                    Capture("retained");
                    Click("SaveButton");
                    Check(setup.IsCommitted, "Resolution-only edit did not save");
                    paused.ExpectRetained("resolution-only Save", broaden: true);
                    Console.WriteLine($"PASS {theme} {size} · emission modes, atomic replacement, fit, {MainViewModel.Presets.Count} presets, custom review, revert and retention");
                }
                finally
                {
                    foreach (var child in setup.OwnedWindows.ToArray()) child.Close();
                    if (setup.IsVisible) Get<Button>("CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                }
            }
        }
        finally { Application.Current.RequestedThemeVariant = original; }
    }
}
