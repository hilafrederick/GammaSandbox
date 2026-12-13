using System;
using System.Collections.Generic;
using System.Linq;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal enum ResultAction { Run, Continuous, Trace, ClearSpectrum, ClearRois, ClearTracks }

internal sealed record ResultReview(string Heading, string Consequence, string Details, string Confirm,
    bool OfferExport = false, bool Editing = false, bool Destructive = true)
{
    private static string Count(long value, string one, string many) => $"{value:N0} {(value == 1 ? one : many)}";

    private static string Loss(RetainedResults data, bool spectrum = false, bool rois = false,
        bool events = false, bool checkpoint = false, bool target = false)
    {
        var items = new List<string>();
        if (spectrum && data.HasSpectrum)
            items.Add($"the spectrum ({Count(data.Histories, "history", "histories")})");
        if (rois && data.Rois > 0) items.Add(Count(data.Rois, "ROI", "ROIs"));
        if (events && data.RecordedEvents > 0)
            items.Add(Count(data.RecordedEvents, "recorded event", "recorded events") +
                (data.Tracks > 0 ? $" ({Count(data.Tracks, "track", "tracks")})" : ""));
        if (checkpoint && data.HasCheckpoint) items.Add("the continuation checkpoint");
        string text = items.Count == 0 ? "" : "Clears " + string.Join(", ", items) + ".";
        if (target && data.PendingTargetHistories is long pending)
            text += (text.Length == 0 ? "" : " ") + $"Ends the pending target of {pending:N0} histories.";
        return text;
    }

    internal static string Summary(ConfigurationImpact impact, AcquisitionAction action)
    {
        var data = impact.Before;
        if (impact.LosesResults)
            return Loss(data, impact.ClearsSpectrum, impact.ClearsRois, impact.ClearsTracks,
                impact.ClearsCheckpoint, impact.ClearsPendingTarget);
        bool resume = action == AcquisitionAction.Resume;
        string result = impact.Effect switch
        {
            ConfigurationEffect.Rebroaden => $"Reapplies resolution to {data.Histories:N0} retained histories" +
                (impact.RecalculateRois ? " and recalculates ROI analysis." : "."),
            ConfigurationEffect.RecalculateRois => $"Recalculates {Count(data.Rois, "ROI", "ROIs")}. Keeps all histories.",
            ConfigurationEffect.Presentation => "Display or selection changes only. Keeps results.",
            ConfigurationEffect.Unchanged => "No setup changes.",
            _ when resume => "Keeps results.",
            _ => "The next acquisition uses the new settings. Keeps existing results."
        };
        if (resume && data.PendingTargetHistories is long target)
            result += $" Resume to {target:N0} histories." + (impact.Changes.NextRequest ? " The next increment applies afterward." : "");
        else if (data.IsSpectrumStale)
            result += " The retained spectrum is stale.";
        return result;
    }

    internal static ResultReview Configuration(MainViewModel live, PreparedConfiguration prepared,
        string heading, bool editing = false)
    {
        var impact = prepared.Impact!;
        return new(heading, Summary(impact, live.AcquisitionState.NextAction),
            Describe(live, prepared.Candidate!, impact, editing),
            editing ? impact.LosesResults ? "Save and clear results" : "Save" : "Apply to current setup",
            impact.ClearsSpectrum, editing, impact.LosesResults);
    }

    internal static string Sections(ConfigurationChanges changes) =>
        string.Join(", ", changes.Sections.Select(section => section switch
        {
            SetupSection.Acquisition => "Acquisition & MCA",
            SetupSection.Materials => "Materials & Media",
            _ => section.ToString()
        }));

    internal static string Describe(MainViewModel live, ExperimentSetupSnapshot draft, ConfigurationImpact impact, bool editing = true)
    {
        var details = new List<string>();
        if (impact.Changes.Sections.Length > 0) details.Add("Changed sections  ·  " + Sections(impact.Changes));
        void Change<T>(string label, T from, T to, string unit = "")
        {
            if (EqualityComparer<T>.Default.Equals(from, to)) return;
            // Omit floating-point display noise unless it would hide a real difference.
            if (from is double a && to is double b && a.ToString("G10") != b.ToString("G10"))
                details.Add($"{label}   {a:G10} → {b:G10}{unit}");
            else details.Add($"{label}   {from} → {to}{unit}");
        }
        string Mode(SourceEmissionMode mode) => mode switch
        {
            SourceEmissionMode.RadioactiveDecay => "Radioactive decay",
            SourceEmissionMode.DiscreteLines => "Independent lines",
            _ => editing ? "Binned spectrum" : "Continuous spectrum"
        };
        Change("Emission", Mode(live.SelectedEmissionMode), Mode(draft.SelectedEmissionMode));
        if (live.SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay &&
            draft.SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay)
            Change("Active nuclides",
                string.Join(", ", live.ActiveNuclides.Where(n => n.IsEnabled).Select(n => n.Nuclide?.Name)),
                string.Join(", ", draft.ActiveNuclides.Where(n => n.IsEnabled).Select(n => n.NuclideName)));
        string Detector(int index) => index >= 0 && index < live.DetectorPresets.Count
            ? live.DetectorPresets[index].Name : "Custom";
        Change("Detector preset", Detector(live.SelectedPresetIndex), Detector(draft.SelectedPresetIndex));
        Change("Crystal radius", live.DetectorRadiusMm, draft.DetectorRadiusMm, " mm");
        Change("Crystal length", live.DetectorLengthMm, draft.DetectorLengthMm, " mm");
        Change("Crystal width", live.WidthMm, draft.WidthMm, " mm");
        Change("Crystal height", live.HeightMm, draft.HeightMm, " mm");
        Change("Crystal thickness", live.ThicknessMm, draft.ThicknessMm, " mm");
        Change("Housing thickness", live.CasingThicknessMm, draft.CasingThicknessMm, " mm");
        Change("Window thickness", live.WindowThicknessMm, draft.WindowThicknessMm, " mm");
        Change("In-well placement", live.SourceInWell, draft.SourceInWell);
        Change("Crystal material", live.DetectorMaterial, draft.DetectorMaterial);
        Change("Window material", live.WindowMaterial, draft.WindowMaterial);
        static string Container(string id) => id switch
        {
            "point_disk" => "Point / check disk",
            "cylinder_vial" => "Cylindrical vial",
            "marinelli" => "Marinelli beaker",
            _ => id
        };
        Change("Container", Container(live.SourceGeometry), Container(draft.SourceGeometry));
        Change("Atmosphere", live.AtmosphereDisplayName, draft.SelectedAtmosphereIndex == 1 ? "Ideal Vacuum" : "Air (1.205 mg/cm³)");
        Change("Source matrix", live.MatrixMaterial, draft.MatrixMaterial);
        Change("Activity", live.ActivityKBq, draft.ActivityKBq, " kBq");
        Change("Shield thickness", live.EnvironmentLeadThicknessMm, draft.EnvironmentLeadThicknessMm, " mm");
        Change("Cavity radius", live.EnvironmentCavityRadiusMm, draft.EnvironmentCavityRadiusMm, " mm");
        Change("Cavity height", live.EnvironmentCavityHeightMm, draft.EnvironmentCavityHeightMm, " mm");
        Change("Environment objects", live.EnvironmentCustomObjects.Count, draft.EnvironmentCustomObjects.Count);
        Change("MCA maximum", live.MaxEnergyKeV, draft.MaxEnergyKeV, " keV");
        Change("Channels", live.Channels, draft.Channels);
        Change("Seed", live.Seed, draft.Seed);
        Change("Decay timing", live.DecayTimingOptions[live.DecayTimingModeIndex], live.DecayTimingOptions[(int)draft.DecayTimingMode]);
        Change("Simulation cutoff", live.CoincidenceWindowMicroseconds, draft.CoincidenceWindowMicroseconds, " µs");
        Change("Source standoff", live.StandoffDistanceMm, draft.StandoffDistanceMm, " mm");
        Change("Detector X", live.DetectorXMm, draft.DetectorXMm, " mm");
        Change("Detector Y", live.DetectorYMm, draft.DetectorYMm, " mm");
        Change("Detector Z", live.DetectorZMm, draft.DetectorZMm, " mm");
        Change("Detector tilt", live.DetectorTiltThetaDeg, draft.DetectorTiltThetaDeg, "°");
        Change("Detector azimuth", live.DetectorAzimuthPhiDeg, draft.DetectorAzimuthPhiDeg, "°");
        Change("Source offset X", live.SourceXMm, draft.SourceXMm, " mm");
        Change("Source offset Y", live.SourceYMm, draft.SourceYMm, " mm");
        Change("Source offset ΔZ", live.SourceZMm, draft.SourceZMm, " mm");
        Change("Source tilt", live.SourceTiltThetaDeg, draft.SourceTiltThetaDeg, "°");
        Change("Source azimuth", live.SourceAzimuthPhiDeg, draft.SourceAzimuthPhiDeg, "°");
        Change("ROI background", live.RoiBackgroundWidthChannels, draft.RoiBackgroundWidthChannels, " channels per side");
        Change("CPU threads", live.Threads, draft.Threads);
        if (impact.Changes.NextRequest && draft.BatchIncrementUsesTime &&
            live.AcquisitionState.RequestedSeconds == draft.RequestedBatchTime && live.TotalEvents != draft.TotalEvents)
            details.Add($"Same time request   +{draft.RequestedBatchTime:G8} s · {draft.TotalEvents:N0} histories from the new start");
        else if (impact.Changes.NextRequest)
            details.Add(draft.BatchIncrementUsesTime ? $"Next increment   +{draft.RequestedBatchTime:G6} s"
                : $"Next increment   +{draft.TotalEvents:N0} histories");
        if (impact.Changes.Physics)
        {
            Change("Physics model", live.EmConstructorNames[(int)live.Physics.Constructor],
                live.EmConstructorNames[(int)draft.Physics.Constructor]);
            Change("Correlated gamma", live.CorrelatedGamma ? "On" : "Off", draft.Physics.CorrelatedGamma ? "On" : "Off");
            Change("Gamma cut", live.Physics.GammaCutMm, draft.Physics.GammaCutMm, " mm");
            Change("Electron cut", live.Physics.ElectronCutMm, draft.Physics.ElectronCutMm, " mm");
            Change("Positron cut", live.Physics.PositronCutMm, draft.Physics.PositronCutMm, " mm");
            string Choice(ProcessOverride value) => live.ProcessOverrideNames[(int)value];
            Change("Fluorescence", Choice(live.Physics.Fluorescence), Choice(draft.Physics.Fluorescence));
            Change("Auger emission", Choice(live.Physics.Auger), Choice(draft.Physics.Auger));
            Change("Rayleigh scattering", Choice(live.Physics.Rayleigh), Choice(draft.Physics.Rayleigh));
            Change("Bremsstrahlung", Choice(live.Physics.Bremsstrahlung), Choice(draft.Physics.Bremsstrahlung));
        }
        if (impact.Changes.Resolution)
        {
            Change("Resolution A", live.CoeffA, draft.CoeffA);
            Change("Resolution B", live.CoeffB, draft.CoeffB);
            Change("Resolution C", live.CoeffC, draft.CoeffC);
        }
        if (impact.Before.PendingTargetHistories is long target && !impact.ClearsPendingTarget)
            details.Add($"The stored target of {target:N0} histories stays in memory.");
        return string.Join("\n", details);
    }

    internal static ResultReview? Command(MainViewModel live, ResultAction action)
    {
        var data = live.RetainedResults;
        switch (action)
        {
            case ResultAction.ClearRois when data.Rois > 0:
                return new("Clear all ROIs?", Loss(data, rois: true),
                    "Keeps the spectrum and recorded events.", "Clear ROIs", data.HasSpectrum);
            case ResultAction.Trace or ResultAction.ClearTracks when data.RecordedEvents > 0:
                bool trace = action == ResultAction.Trace;
                return new(trace ? "Replace recorded events?" : "Clear recorded events?",
                    Loss(data, events: true),
                    (trace ? $"A successful trace of {live.HistoriesToTrace:N0} histories replaces the current events. Use Append to keep them.\n" : "") +
                    "MCA results stay intact.", trace ? "Trace and replace" : "Clear tracks");
            case ResultAction.ClearSpectrum:
            case ResultAction.Run:
            case ResultAction.Continuous:
                bool continuous = action == ResultAction.Continuous;
                var state = action == ResultAction.Run ? live.AcquisitionState : default;
                if (action == ResultAction.Run && state.NextAction != AcquisitionAction.Run) return null;
                bool reset = !continuous || !live.CanReuseContinuousSpectrum;
                bool clearSpectrum = action == ResultAction.Run ? state.ReplacesSpectrum : reset;
                string loss = Loss(data, spectrum: clearSpectrum, rois: clearSpectrum, checkpoint: reset, target: true);
                if (loss.Length == 0) return null;
                if (continuous)
                    return new("Start Continuous?", loss, (reset ? "Starts a new spectrum." :
                        $"Continues from {data.Histories:N0} retained histories.") + " Acquisition runs until Stop.",
                        "Start Continuous", data.HasSpectrum);
                if (action == ResultAction.Run)
                    return new("Start a new acquisition?", loss,
                        $"The current setup cannot continue this acquisition. Run {state.RequestedHistories:N0} histories from the seed.",
                        "Start new run", data.HasSpectrum);
                return new("Clear the spectrum?", loss, "The next acquisition starts from the seed. Recorded events and logs stay intact.",
                    "Clear spectrum", data.HasSpectrum);
            default:
                return null;
        }
    }
}
