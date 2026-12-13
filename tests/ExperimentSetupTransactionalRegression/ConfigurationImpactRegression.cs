using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class ConfigurationImpactRegression
{
    internal static void Run()
    {
        CheckRequest();
        CheckMixedEdits();
        CheckNoSpectrum();
        CheckNormalizationAndRejection();
        CheckPreviewLifetime();
        Console.WriteLine("PASS bounded action, prediction/commit parity, mixed edits, normalized materials, rollback and preview invalidation.");
    }

    internal static void CheckOutcome(MainViewModel vm, ConfigurationImpact impact, string label)
    {
        var before = impact.Before;
        var expected = before with
        {
            HasSpectrum = before.HasSpectrum && !impact.ClearsSpectrum,
            Histories = impact.ClearsSpectrum ? 0 : before.Histories,
            ScoredHits = impact.ClearsSpectrum ? 0 : before.ScoredHits,
            Rois = impact.ClearsRois ? 0 : before.Rois,
            RecordedEvents = impact.ClearsTracks ? 0 : before.RecordedEvents,
            Tracks = impact.ClearsTracks ? 0 : before.Tracks,
            HasCheckpoint = before.HasCheckpoint && !impact.ClearsCheckpoint,
            PendingTargetHistories = impact.ClearsPendingTarget ? null : before.PendingTargetHistories,
            IsSpectrumStale = impact.MarksSpectrumStale || (before.IsSpectrumStale && !impact.ClearsSpectrum)
        };
        Require(vm.RetainedResults == expected, $"{label}: predicted {expected}, actual {vm.RetainedResults}");
    }

    private static void CheckRequest()
    {
        var live = new MainViewModel();
        var paused = new PausedAcquisition(live);
        live.StatusText = "unrelated operation";
        live.TotalEvents = 7_000;
        Require(live.AcquisitionState is { RetainedHistories: 30_000, ScoredHits: 1_400, NextAction: AcquisitionAction.Resume,
            PendingTargetHistories: 100_000, RemainingHistories: 70_000, RequestedHistories: 70_000,
            NextTargetHistories: 100_000, IncrementHistories: 7_000 }, "Resume projection after a new increment");
        var next = live.CreateConfigurationWorkingCopy();
        next.Threads = 1;
        next.TotalEvents = 500;
        var prepared = live.PrepareConfiguration(next);
        Require(prepared.Impact is { Effect: ConfigurationEffect.NextRequest, LosesResults: false }, "Next request forecast");
        live.IsTracingTrajectories = true;
        Require(live.AcquisitionState.NextAction == AcquisitionAction.Stop, "Trace must leave Stop available");
        try { prepared.Commit(); throw new Exception("Busy commit succeeded"); }
        catch (InvalidOperationException) { }
        live.IsTracingTrajectories = false;
        Require(live.TotalEvents == 7_000, "Busy commit mutated live request");
        live.PrepareConfiguration(next).Commit();
        paused.ExpectRetained("thread and increment");
        Require(live.AcquisitionState is { NextAction: AcquisitionAction.Resume, RequestedHistories: 70_000,
            IncrementHistories: 500 }, "Edited increment took precedence over Resume");

        var direct = live.PreviewDirectPhysicsChange(live.Physics with { CorrelatedGamma = !live.CorrelatedGamma });
        Require(direct is { Effect: ConfigurationEffect.Stale, ClearsTracks: true, ClearsPendingTarget: false,
            ClearsSpectrum: false, ClearsRois: false }, "Direct physics forecast");
        live.CorrelatedGamma = !live.CorrelatedGamma;
        CheckOutcome(live, direct, "direct physics");
        paused.ExpectRetained("direct physics", stale: true);
        Require(live.AcquisitionState is { IsSpectrumStale: true, NextAction: AcquisitionAction.Run,
            ReplacesSpectrum: true, PendingTargetHistories: 100_000, NextTargetHistories: 500 },
            "Stale target offered as a continuation");

        _ = new PausedAcquisition(live);
        typeof(MainViewModel).GetField("_pendingRunTargetHistories", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(live, null);
        live.TotalEvents = 7_000;
        Require(live.AcquisitionState is { NextAction: AcquisitionAction.Add, NextTargetHistories: 37_000,
            RemainingHistories: null }, "Add projection");
        live.EnvironmentShieldMaterial = "G4_Al";
        Require(!live.IsSpectrumStale && live.AcquisitionState is { NextAction: AcquisitionAction.Run,
            ReplacesSpectrum: true, NextTargetHistories: 7_000 }, "Compatibility mismatch treated as Add");
        live.DisposeSimulationService();
    }

    private static void CheckMixedEdits()
    {
        var live = new MainViewModel();
        var paused = new PausedAcquisition(live);
        var draft = live.CreateConfigurationWorkingCopy();
        draft.CorrelatedGamma = !draft.CorrelatedGamma;
        draft.CorrelatedGamma = live.CorrelatedGamma;
        var unchanged = live.PrepareConfiguration(draft);
        Require(unchanged.Impact is { Effect: ConfigurationEffect.Unchanged, Changes.Sections.Length: 0 }, "Reverted draft dirty");
        var colors = live.ColorSettings;
        unchanged.Commit();
        Require(ReferenceEquals(live.ColorSettings, colors), "Unchanged Save replaced a palette");

        draft.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "disabled", IsEnabled = false, Name = "Disabled", Shape = "box",
            MaterialId = "G4_Al", XMm = 180, SizeXMm = 20, SizeYMm = 20, SizeZMm = 20
        });
        draft.SpectrumColors.RawStrokeColorHex = "#345678";
        draft.ColorSettings.GammaTrackColorHex = "#987654";
        var visual = live.PrepareConfiguration(draft);
        Require(visual.Impact is { Effect: ConfigurationEffect.Presentation, Changes.Spectrum: false }, "View-only edits");
        draft.SpectrumColors.RawStrokeColorHex = "#567890";
        draft.Seed++;
        visual.Commit();
        Require(live.SpectrumColors.RawStrokeColorHex == "#345678" && live.ColorSettings.GammaTrackColorHex == "#987654" &&
            live.Seed != draft.Seed && !live.EnvironmentCustomObjects.Single().IsEnabled, "Commit did not use the isolated candidate");
        paused.ExpectRetained("appearance and disabled object");

        draft = live.CreateConfigurationWorkingCopy();
        draft.CoeffA += .01;
        draft.RoiBackgroundWidthChannels += 3;
        draft.TotalEvents = 7000;
        var safe = live.PrepareConfiguration(draft);
        Require(safe.Impact is { Effect: ConfigurationEffect.Rebroaden, RecalculateRois: true,
            Changes.NextRequest: true, RefreshExpectedLines: false }, "Mixed retained analysis");
        safe.Commit();
        paused.ExpectRetained("mixed analysis", recalculate: true, broaden: true);
        CheckOutcome(live, safe.Impact!, "mixed analysis");

        draft = live.CreateConfigurationWorkingCopy();
        draft.CoeffA += .01;
        draft.RoiBackgroundWidthChannels++;
        draft.Seed++;
        draft.CorrelatedGamma = !draft.CorrelatedGamma;
        draft.SourceXMm = Math.BitIncrement(1.0);
        var reset = live.PrepareConfiguration(draft);
        Require(reset.Impact is { Effect: ConfigurationEffect.Reset, ClearsSpectrum: true, ClearsTracks: true,
            ClearsPendingTarget: true, ClearsRois: true, RefreshExpectedLines: true, Rebroaden: false, RecalculateRois: false,
            Before: { RecordedEvents: 2, Tracks: 2, Rois: 1, Histories: 30_000, PendingTargetHistories: 100_000 } } &&
            reset.Impact.Changes.Sections.SequenceEqual([SetupSection.Source, SetupSection.Detector, SetupSection.Acquisition, SetupSection.Physics]),
            "Mixed reset should dominate analysis and list each section once: " + reset.Impact);
        reset.Commit();
        paused.ExpectCleared("mixed reset");
        CheckOutcome(live, reset.Impact!, "mixed reset");
        live.DisposeSimulationService();
    }

    private static void CheckNoSpectrum()
    {
        var live = new MainViewModel();
        live.SeedRoisFromExpectedLines();
        live.PopulateTrajectories([new EventTrajectory { EventId = 0 }]);
        var draft = live.CreateConfigurationWorkingCopy();
        draft.Channels = 1234;
        var prepared = live.PrepareConfiguration(draft);
        Require(live.HasRois && prepared.Impact is { ClearsSpectrum: false, ClearsRois: false, ClearsTracks: true,
            ClearsPendingTarget: false, Before.RecordedEvents: 1, Before.Tracks: 0 }, "Forecast counted absent spectrum or lost event zero");
        prepared.Commit();
        CheckOutcome(live, prepared.Impact!, "standalone event and pre-acquisition windows");
        draft = live.CreateConfigurationWorkingCopy();
        draft.CoeffA += .01;
        draft.RoiBackgroundWidthChannels++;
        prepared = live.PrepareConfiguration(draft);
        Require(prepared.Impact is { Effect: ConfigurationEffect.NextRequest, Rebroaden: false, RecalculateRois: false },
            "Promised recalculation without data");
        prepared.Commit();
        CheckOutcome(live, prepared.Impact!, "response without spectrum");
        live.DisposeSimulationService();
    }

    private static void CheckNormalizationAndRejection()
    {
        var live = new MainViewModel();
        var paused = new PausedAcquisition(live);
        var before = JsonSerializer.Serialize(live.CreateConfigurationSnapshot());
        var checkpoint = typeof(MainViewModel).GetField("_lastCommittedEngineStatusBytes", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var bytes = new byte[] { 1, 2, 3 };
        checkpoint.SetValue(live, bytes);
        var colors = live.ColorSettings;
        var spectrumColors = live.SpectrumColors;
        int published = 0;
        live.SpectrumThemeChanged += () => published++;
        live.GeometryChanged += () => published++;
        var draft = live.CreateConfigurationWorkingCopy();
        draft.Seed++;
        draft.SpectrumColors.ApplyPreset(SpectrumThemePreset.DeepNavyBlueprint);
        draft.ColorSettings.ApplyPreset(DisplayThemePreset.TechnicalBlueprint);
        draft.AddCustomMaterial();
        var material = draft.SelectedCustomMaterial!;
        material.DensityGcm3 = -1;
        Require(live.PrepareConfiguration(draft) is { Impact: null, Issues.Length: > 0 }, "Invalid draft has a forecast");
        try { live.CommitConfigurationFromWorkingCopy(draft); throw new Exception("Invalid commit succeeded"); }
        catch (ArgumentException) { }
        Require(published == 0 && ReferenceEquals(bytes, checkpoint.GetValue(live)) &&
            ReferenceEquals(colors, live.ColorSettings) && ReferenceEquals(spectrumColors, live.SpectrumColors) &&
            !DetectorLibrary.TryGetMaterial(material.Id, out _) && before == JsonSerializer.Serialize(live.CreateConfigurationSnapshot()),
            "Rejected commit published configuration, registry or palette changes");
        paused.ExpectRetained("rejected transaction");

        var snapshot = live.CreateConfigurationSnapshot();
        snapshot.CustomMaterials[0].DensityGcm3 = -1;
        try { live.CommitConfigurationSnapshot(snapshot); throw new Exception("Invalid snapshot succeeded"); }
        catch (ArgumentException) { }
        Require(published == 0 && before == JsonSerializer.Serialize(live.CreateConfigurationSnapshot()),
            "Invalid normalized snapshot reached live state");

        draft = live.CreateConfigurationWorkingCopy();
        foreach (var element in draft.CustomMaterials[0].Elements) element.MassFractionPercent *= 2;
        var equivalent = live.PrepareConfiguration(draft);
        Require(equivalent.Impact is { Effect: ConfigurationEffect.Unchanged } &&
            draft.CustomMaterials[0].TotalFractionPercent == 200, "Equivalent relative amounts marked as a reset or mutated in preview");
        equivalent.Commit();
        paused.ExpectRetained("normalized equivalent");

        draft = live.CreateConfigurationWorkingCopy();
        draft.CoeffA = -100;
        Require(live.PrepareConfiguration(draft).Impact == null, "Invalid resolution advertised rebroadening");
        draft = live.CreateConfigurationWorkingCopy();
        draft.GammaProductionCutMm = 0;
        Require(draft.Physics == live.Physics && live.PrepareConfiguration(draft).Issues.Any(i => i.Section == SetupSection.Physics),
            "Rejected physics editor value hidden by snapshot cloning");
        draft = live.CreateConfigurationWorkingCopy();
        draft.WindowMaterial = "unknown-material-id";
        Require(live.PrepareConfiguration(draft).Impact == null, "Unresolved material preview");
        draft = live.CreateConfigurationWorkingCopy();
        draft.DetectorRadiusMm = Math.BitIncrement(live.DetectorRadiusMm);
        Require(live.PrepareConfiguration(draft).Impact is { Changes.Geometry: true, ClearsSpectrum: true }, "Sub-display geometry change lost");
        draft = live.CreateConfigurationWorkingCopy();
        draft.CustomMaterials[0].Elements[0].MassFractionPercent = 1;
        var normalized = live.PrepareConfiguration(draft);
        Require(normalized.Impact is { ClearsSpectrum: true, ClearsCheckpoint: true } &&
            normalized.Impact.Changes.Sections.SequenceEqual([SetupSection.Materials]),
            "Relative composition forecast");
        paused.ExpectRetained("normalization preview");
        normalized.Commit();
        Require(draft.CustomMaterials[0].Elements[0].MassFractionPercent == 1 && live.CustomMaterials[0].IsNormalized &&
            Math.Abs(live.CustomMaterials[0].Elements[0].MassFractionPercent - 100d / 31) < 1e-12, "Normalized candidate was not committed in isolation");
        CheckOutcome(live, normalized.Impact!, "normalized material");
        live.DisposeSimulationService();
    }

    private static void CheckPreviewLifetime()
    {
        var live = new MainViewModel();
        var paused = new PausedAcquisition(live);
        var dialog = new ExperimentSetupDialog(live, SetupSection.Acquisition);
        dialog.RefreshValidation();
        var preview = dialog.PendingImpact;
        live.StatusText = "unrelated update";
        live.WorkerLog.Receive("worker message");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        for (int i = 0; i < 5; i++) dialog.RefreshValidation();
        Require(preview != null && ReferenceEquals(dialog.PendingImpact, preview), "Unchanged validation recreated the candidate");
        dialog.WorkingViewModel.CustomMaterials.Last().DensityGcm3 += .01;
        Require(dialog.PendingImpact == null, "Unselected material left stale impact visible");
        dialog.RefreshValidation();
        Require(dialog.PendingImpact is { ClearsSpectrum: true }, "Nested edit did not refresh forecast");
        var nested = dialog.PendingImpact;
        var seed = dialog.GetLogicalDescendants().OfType<TextBox>().Single(t => Equals(t.Tag, nameof(live.Seed)));
        foreach (string invalid in new[] { "not a number", "1.5", "NaN", "" })
        {
            seed.Text = invalid;
            dialog.RefreshValidation();
            Require(dialog.PendingImpact == null, "Unparsed seed exposed bound-value impact: " + invalid);
        }
        seed.Text = live.Seed.ToString();
        dialog.RefreshValidation();
        Require(ReferenceEquals(nested, dialog.PendingImpact), "Restoring the original seed needlessly rebuilt a valid candidate");
        dialog.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        paused.ExpectRetained("invalid preview cancelled");
        live.DisposeSimulationService();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
