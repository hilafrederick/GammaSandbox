using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

var vm = new MainViewModel();
Require(vm.CurrentSpectrum == null && !vm.HasRois, "Cold launch seeded empty ROIs");
foreach (var mode in Enum.GetValues<SourceEmissionMode>())
{
    vm.SelectedEmissionMode = mode;
    vm.UpdateRoiSeedingForCurrentMode();
    Require(!vm.HasRois, "Changing emission mode without a spectrum seeded ROIs");
}
vm.TotalEventsDecimal = 1;
Require(vm.TotalEvents == 1, "Single-history acquisition rejected");
vm.TotalEvents = 0;
Require(vm.TotalEvents == 1, "History minimum is not enforced");
foreach (int channels in new[] { 64, 256, 8192, 16384, 32768, 12345 })
{
    vm.Channels = channels;
    Require(vm.Channels == channels, "Custom channel count rejected");
}
vm.Channels = 32769;
Require(vm.Channels == 32768, "Channel upper bound not enforced");
vm.Channels = 0;
Require(vm.Channels == 64, "Channel lower bound not enforced");

foreach (int geometry in new[] { 0, 1, 2, 1, 0 })
{
    vm.SelectedSourceGeometryIndex = geometry;
    Require(vm.ContainerPresets.Count > 0 && vm.ContainerPresets.All(p => p.Geometry == vm.SourceGeometry),
        "Container presets do not match the selected geometry");
    for (int i = 0; i < vm.ContainerPresets.Count; i++)
    {
        vm.SelectedContainerPresetIndex = i;
        var preset = vm.ContainerPresets[i];
        Require(vm.MatrixMaterial == preset.MatrixMaterial && vm.MatrixDensityGcm3 == preset.MatrixDensityGcm3 &&
            vm.MatrixFillHeightMm == preset.MatrixFillHeightMm && vm.ContainerWallMm == preset.ContainerWallMm,
            "Preset did not synchronize material, density, fill, and wall");
        if (geometry == 1)
            Require(vm.VialHeightMm == preset.VialHeightMm && vm.VialOuterRadiusMm == preset.VialOuterRadiusMm,
                "Vial dimensions not synchronized");
        if (geometry == 2)
            Require(vm.MarinelliOuterRadiusMm == preset.MarinelliOuterRadiusMm &&
                vm.MarinelliTotalHeightMm == preset.MarinelliTotalHeightMm &&
                vm.MarinelliWellDepthMm == preset.MarinelliWellDepthMm &&
                vm.MarinelliAnnularGapMm == preset.MarinelliAnnularGapMm, "Marinelli dimensions not synchronized");
    }
}

foreach (var mode in Enum.GetValues<SourceEmissionMode>())
{
    var spectrum = Create(mode, 1, 1);
    double rate = mode == SourceEmissionMode.RadioactiveDecay ? 37000 : 10000;
    Near(spectrum.LiveTimeSeconds, 1 / rate, "Single-history effective time is wrong");
    Require(spectrum.RawCounts.Sum() == 1 && spectrum.SmearedCounts.Sum() == 1 && spectrum.TotalPhysicalCounts == 1,
        "Physical counts were scaled");
    spectrum.Accumulate(Create(mode, 999, 99));
    Near(spectrum.LiveTimeSeconds, 1000 / rate, "Accumulated effective time is wrong");
    Require(spectrum.RawCounts.Sum() == 100 && spectrum.SmearedCounts.Sum() == 100 && spectrum.TotalPhysicalCounts == 100,
        "Accumulation lost or rescaled counts");
    var roi = spectrum.CalculateRoi(10, 22, 3, useSmeared: true, snapToValleys: false);
    Near(roi.NetCounts, 100, "ROI count changed");
    Near(roi.NetCountsUncertainty, 10, "ROI Poisson uncertainty changed");
    Near(roi.PhysicalNetCounts, roi.NetCounts, "ROI physical count scaling remains");
    Near(roi.PhysicalNetUncertainty, roi.NetCountsUncertainty, "ROI uncertainty was scaled");
    Near(roi.NetCPS, 100 / spectrum.LiveTimeSeconds, "ROI rate uses the wrong live time");
    Near(roi.NetCPSUncertainty, 10 / spectrum.LiveTimeSeconds, "ROI Net CPS uncertainty does not match propagated Poisson sigma / live time");
    Require(roi.NetCpsDisplay.Contains("±") && roi.NetCpsDisplay.EndsWith("CPS"), "NetCpsDisplay must include ± standard uncertainty and CPS");

    // Exercise the actual streaming consumer, including a zero-hit batch and partial draining.
    var stream = new MainViewModel { SelectedEmissionMode = mode, SelectedPlaybackRate = "1.0x (Real-time)" };
    var queue = typeof(MainViewModel).GetField("_incomingBatchQueue", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(stream)!;
    var itemType = typeof(MainViewModel).GetNestedType("QueuedBatchItem", BindingFlags.NonPublic)!;
    foreach (var batch in new[] { Create(mode, 1000, 100), Create(mode, 1, 0) })
        queue.GetType().GetMethod("Enqueue")!.Invoke(queue, new[] { Activator.CreateInstance(itemType, new object?[] { batch, null }) });
    var tick = typeof(MainViewModel).GetMethod("DrainStreamTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
    stream.IsContinuousAcquiring = true;
    tick.Invoke(stream, new object[] { 0.001 });
    Require(stream.CurrentSpectrum!.TotalScoredEvents is > 0 and < 100, "Paced streaming did not partially drain the batch");
    var partial = stream.AcquisitionState;
    Require(partial.NextAction == AcquisitionAction.Stop && partial.NextTargetHistories == null &&
        partial.RetainedHistories == stream.CurrentSpectrum.TotalSimulatedHistories && partial.ScoredHits == stream.CurrentSpectrum.TotalScoredEvents,
        "Stream projection included queued histories or offered a bounded action");
    Near(stream.CurrentSpectrum.LiveTimeSeconds, stream.CurrentSpectrum.TotalSimulatedHistories / rate,
        "Partial streaming effective live time is wrong");
    stream.SelectedPlaybackRate = "Uncapped";
    for (int i = 0; i < 3; i++) tick.Invoke(stream, new object[] { 0.033 });
    Require(stream.CurrentSpectrum.TotalSimulatedHistories == 1001 && stream.CurrentSpectrum.RawCounts.Sum() == 100,
        "Streaming lost histories or counts");
    Near(stream.CurrentSpectrum.LiveTimeSeconds, 1001 / rate, "Streaming live time did not accumulate");
    stream.IsContinuousAcquiring = false;
    Require(stream.AcquisitionState is { RetainedHistories: 1001, ScoredHits: 100, NextAction: AcquisitionAction.Add },
        "Stopped stream did not project the fully drained result");
    stream.ClearSpectrum();
    stream.UpdateRoiSeedingForCurrentMode();
    Require(!stream.HasRois && stream.SelectedRoi == null, "Clear re-seeded empty ROIs");
}

// Verify FEPE & Expected Photons Emitted for isolated vs non-isolated lines and Manual ROI boundary preservation
{
    var cs137 = RadionuclideLibrary.GetById("Cs-137");
    var rawCs = new long[1000];
    rawCs[32] = 50;   // 32.2 keV Ba K-alpha X-ray
    rawCs[662] = 851; // 661.7 keV gamma photopeak
    var csResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 1000,
            MaxEnergyKeV = 1000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 10_000,
            ScoredEvents = 901,
            Source = "Cs-137"
        },
        EdepRaw = rawCs,
        EdepSmeared = (long[])rawCs.Clone()
    };
    var csSpec = new McaSpectrum(csResult, 0.0, 0.0, 0.0, nuclide: cs137, activityKBq: 10.0, emissionMode: SourceEmissionMode.RadioactiveDecay);

    // 1. Isolated 661.657 keV gamma-ray ROI
    var roi662 = csSpec.CalculateRoiByEnergy(640.0, 685.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(roi662.HasIsolatedGammaLine, "Cs-137 661.7 keV ROI should be identified as an isolated single gamma line");
    Near(roi662.ExpectedPhotonsEmitted, 10_000 * 0.851, "Cs-137 expected photons emitted mismatch");
    Near(roi662.Fepe, roi662.NetCounts / (10_000 * 0.851), "Cs-137 FEPE mismatch");
    Near(roi662.FepeUncertainty, roi662.NetCountsUncertainty / (10_000 * 0.851), "Cs-137 FEPE uncertainty mismatch");
    Require(roi662.ExpectedPhotonsDisplay != "—" && roi662.FepeDisplay.Contains("±"), "Cs-137 FEPE display strings not populated");

    // 2. X-ray ROI (32.19 keV Ba Kα) must NOT report FEPE as an isolated gamma line
    var roiXray = csSpec.CalculateRoiByEnergy(20.0, 45.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiXray.HasIsolatedGammaLine && roiXray.ExpectedPhotonsDisplay == "—" && roiXray.FepeDisplay == "—",
        "X-ray line ROI must not report isolated gamma FEPE");

    // 3. Wide ROI spanning both 32.19 keV X-ray and 661.657 keV gamma must NOT report isolated FEPE
    var roiWide = csSpec.CalculateRoiByEnergy(20.0, 700.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiWide.HasIsolatedGammaLine, "ROI containing both X-ray and gamma line must not report isolated FEPE");

    // 4. Na-22: 511 keV annihilation, 1274.53 keV gamma (99.94%), 1785.53 keV sum peak, SE @ 763.53 keV, DE @ 252.53 keV
    var na22 = RadionuclideLibrary.GetById("Na-22");
    var rawNa = new long[2000];
    rawNa[511] = 1500;
    rawNa[1275] = 800;
    rawNa[1786] = 50;
    var naResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 2000,
            MaxEnergyKeV = 2000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 20_000,
            ScoredEvents = 2350,
            Source = "Na-22"
        },
        EdepRaw = rawNa,
        EdepSmeared = (long[])rawNa.Clone()
    };
    var naSpec = new McaSpectrum(naResult, 0.0, 0.0, 0.0, nuclide: na22, activityKBq: 20.0, emissionMode: SourceEmissionMode.RadioactiveDecay);

    var roi511 = naSpec.CalculateRoiByEnergy(490.0, 530.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roi511.HasIsolatedGammaLine, "511 keV annihilation peak must not be treated as an isolated gamma line");

    var roi1274 = naSpec.CalculateRoiByEnergy(1240.0, 1310.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(roi1274.HasIsolatedGammaLine, "Na-22 1274.53 keV prompt gamma should be isolated");
    Near(roi1274.ExpectedPhotonsEmitted, 20_000 * 0.9994, "Na-22 1274.53 keV expected photons mismatch");

    var roiSum = naSpec.CalculateRoiByEnergy(1760.0, 1810.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiSum.HasIsolatedGammaLine, "Coincidence sum peak must not be treated as an isolated gamma line");

    var roiWithSe = naSpec.CalculateRoiByEnergy(750.0, 1310.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiWithSe.HasIsolatedGammaLine, "ROI overlapping single-escape peak (763.5 keV) must not be treated as isolated");

    // 5. Manual ROI boundaries must be strictly preserved without valley snapping or range override
    var roiVm = new MainViewModel();
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(roiVm, csSpec);
    roiVm.RoiStartEnergyKeV = 605.3;
    roiVm.RoiEndEnergyKeV = 718.7;
    roiVm.AddManualRoi();
    Require(roiVm.Rois.Count == 1, "Manual ROI was not added");
    var manualRoi = roiVm.Rois[0];
    Require(manualRoi.IsManual && !manualRoi.SnapToValleys, "Manual ROI flags were not set");
    Near(manualRoi.LowerEnergyKeV, 605.3, "Manual ROI lower energy bound was altered");
    Near(manualRoi.UpperEnergyKeV, 718.7, "Manual ROI upper energy bound was altered");
    Require(manualRoi.LowerChannel == 605 && manualRoi.UpperChannel == 719, "Manual ROI channel bounds were snapped to valleys");

    // Recalculating ROIs must preserve manual ROI bounds without valley snapping
    roiVm.RecalculateRois();
    var recalcManual = roiVm.Rois[0];
    Require(recalcManual.IsManual && !recalcManual.SnapToValleys, "Recalculated manual ROI lost manual flags");
    Near(recalcManual.LowerEnergyKeV, 605.3, "RecalculateRois altered manual ROI lower energy bound");
    Near(recalcManual.UpperEnergyKeV, 718.7, "RecalculateRois altered manual ROI upper energy bound");
    Require(recalcManual.LowerChannel == 605 && recalcManual.UpperChannel == 719, "RecalculateRois snapped manual ROI channels");

    // 6. Interactive ROI Boundary Editing & Validation
    // Invalid boundary rejection
    Require(!roiVm.UpdateRoiBoundaries(manualRoi, -5.0, 700.0), "Negative lower energy boundary was accepted");
    Require(!roiVm.UpdateRoiBoundaries(manualRoi, 700.0, 600.0), "Inverted lower > upper energy boundary was accepted");
    Require(!roiVm.UpdateRoiBoundaries(manualRoi, 600.0, 600.0), "Zero-width energy boundary was accepted");
    Require(!roiVm.UpdateRoiBoundaries(manualRoi, 600.0, 1500.0), "Upper energy boundary exceeding MaxEnergyKeV was accepted");
    Near(manualRoi.LowerEnergyKeV, 605.3, "Rejected boundary edit corrupted lower energy bound");
    Near(manualRoi.UpperEnergyKeV, 718.7, "Rejected boundary edit corrupted upper energy bound");

    // Selecting and editing a row must leave the new ROI draft intact.
    roiVm.RoiStartEnergyKeV = 630.0;
    roiVm.RoiEndEnergyKeV = 680.0;
    roiVm.SelectedRoi = manualRoi;
    Near(roiVm.RoiStartEnergyKeV, 630.0, "Selecting an ROI changed the draft lower bound");
    Near(roiVm.RoiEndEnergyKeV, 680.0, "Selecting an ROI changed the draft upper bound");

    bool editSuccess = roiVm.UpdateRoiBoundaries(manualRoi, 620.0, 690.0);
    Require(editSuccess, "Valid boundary modification was rejected");
    Near(manualRoi.LowerEnergyKeV, 620.0, "Modified lower energy bound mismatch");
    Near(manualRoi.UpperEnergyKeV, 690.0, "Modified upper energy bound mismatch");
    Require(manualRoi.LowerChannel == 620 && manualRoi.UpperChannel == 690, "Modified channel bounds mismatch");
    Require(manualRoi.IsManual && !manualRoi.SnapToValleys, "Modified ROI lost manual flags");
    Require(manualRoi.NetCounts > 0, "Modified ROI net counts should be positive");
    Require(Math.Abs(manualRoi.CentroidEnergyKeV - 662.0) < 1.0, "Modified ROI centroid mismatch for Cs-137 662 keV line");
    Require(manualRoi.FitArea > 0, "Gaussian fit area should be computed");

    Near(roiVm.RoiStartEnergyKeV, 630.0, "Editing an ROI changed the draft lower bound");
    Near(roiVm.RoiEndEnergyKeV, 680.0, "Editing an ROI changed the draft upper bound");

    roiVm.AddManualRoi();
    Require(roiVm.Rois.Count == 2, "The toolbar did not add a new ROI while another ROI was selected");
    var draftRoi = roiVm.Rois.Single(roi => roi.Id != manualRoi.Id);
    Near(draftRoi.LowerEnergyKeV, 630.0, "New ROI did not use the draft lower bound");
    Near(draftRoi.UpperEnergyKeV, 680.0, "New ROI did not use the draft upper bound");
    Near(manualRoi.LowerEnergyKeV, 620.0, "Adding an ROI changed the selected ROI lower bound");
    Near(manualRoi.UpperEnergyKeV, 690.0, "Adding an ROI changed the selected ROI upper bound");

    // Quantitative ROI Spectrometry Labeling & FEPE Blanking Checks
    // a) Same Nuclide Multi-Peak: Co-60 encompassing 1173.2 and 1332.5 keV
    var co60 = RadionuclideLibrary.GetById("Co-60");
    var rawCo = new long[3000];
    rawCo[1173] = 1000;
    rawCo[1332] = 1000;
    var coResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 3000,
            MaxEnergyKeV = 3000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 10_000,
            ScoredEvents = 2000,
            Source = "Co-60"
        },
        EdepRaw = rawCo,
        EdepSmeared = (long[])rawCo.Clone()
    };
    var coSpec = new McaSpectrum(coResult, 0.0, 0.0, 0.0, nuclide: co60, emissionMode: SourceEmissionMode.RadioactiveDecay);
    var coVm = new MainViewModel { SelectedNuclide = co60, SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay };
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(coVm, coSpec);
    coVm.RoiStartEnergyKeV = 1100.0;
    coVm.RoiEndEnergyKeV = 1400.0;
    coVm.AddManualRoi();
    Require(coVm.Rois.Count == 1, "Co-60 manual ROI not added");
    var coMultiRoi = coVm.Rois[0];
    Require(coMultiRoi.Label == "Co-60 (Multi-Peak: 1173.2, 1332.5 keV)", $"Co-60 multi-peak label mismatch: '{coMultiRoi.Label}'");
    Require(!coMultiRoi.HasIsolatedGammaLine, "Multi-peak ROI must not be treated as isolated gamma line");
    Require(coMultiRoi.ExpectedPhotonsDisplay == "—", "Multi-peak ExpectedPhotonsDisplay must be '—'");
    Require(coMultiRoi.FepeDisplay == "—", "Multi-peak FepeDisplay must be '—'");

    // Recalculating ROIs preserves multi-peak label
    coVm.RecalculateRois();
    var coRecalcRoi = coVm.Rois[0];
    Require(coRecalcRoi.Label == "Co-60 (Multi-Peak: 1173.2, 1332.5 keV)", $"Recalculated Co-60 multi-peak label mismatch: '{coRecalcRoi.Label}'");
    Require(coRecalcRoi.FepeDisplay == "—", "Recalculated multi-peak FepeDisplay must be '—'");

    // b) Multi-Nuclide Interference: decay mixture with Cs-137 and Co-60
    var mixItems = new List<SourceNuclideItem> {
        new(RadionuclideLibrary.GetById("Cs-137")!, 10),
        new(RadionuclideLibrary.GetById("Co-60")!, 20)
    };
    var rawMix = new long[3000];
    rawMix[662] = 1000;
    rawMix[1173] = 1000;
    var mixResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 3000,
            MaxEnergyKeV = 3000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 10_000,
            ScoredEvents = 2000,
            Source = "Mixture"
        },
        EdepRaw = rawMix,
        EdepSmeared = (long[])rawMix.Clone()
    };
    var mixSpec = new McaSpectrum(mixResult, 0.0, 0.0, 0.0, nuclideMixture: mixItems, emissionMode: SourceEmissionMode.RadioactiveDecay);
    var mixVm = new MainViewModel { SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay };
    mixVm.ActiveNuclides.Clear();
    foreach (var item in mixItems) mixVm.ActiveNuclides.Add(item);
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mixVm, mixSpec);
    mixVm.RoiStartEnergyKeV = 600.0;
    mixVm.RoiEndEnergyKeV = 1200.0;
    mixVm.AddManualRoi();
    Require(mixVm.Rois.Count == 1, "Mixture manual ROI not added");
    var mixRoi = mixVm.Rois[0];
    Require(mixRoi.Label == "Multi-Nuclide (Cs-137, Co-60)", $"Multi-nuclide label mismatch: '{mixRoi.Label}'");
    Require(!mixRoi.HasIsolatedGammaLine, "Multi-nuclide ROI must not have FEPE");
    Require(mixRoi.ExpectedPhotonsDisplay == "—" && mixRoi.FepeDisplay == "—", "Multi-nuclide FEPE/photons must be '—'");
    mixVm.RecalculateRois();
    Require(mixVm.Rois[0].Label == "Multi-Nuclide (Cs-137, Co-60)", "Recalculated multi-nuclide label mismatch");

    // c) Single Photopeak
    mixVm.ClearRois();
    mixVm.RoiStartEnergyKeV = 630.0;
    mixVm.RoiEndEnergyKeV = 690.0;
    mixVm.AddManualRoi();
    var singleRoi = mixVm.Rois[0];
    Require(singleRoi.Label == "Cs-137 (661.7 keV)", $"Single photopeak label mismatch: '{singleRoi.Label}'");

    // d) Continuum / No Known Lines
    mixVm.ClearRois();
    mixVm.RoiStartEnergyKeV = 200.0;
    mixVm.RoiEndEnergyKeV = 300.0;
    mixVm.AddManualRoi();
    var continuumRoi = mixVm.Rois[0];
    Require(continuumRoi.Label.StartsWith("ROI 1 (") && continuumRoi.Label.EndsWith(" keV)"), $"Continuum ROI label mismatch: '{continuumRoi.Label}'");
    Require(!continuumRoi.HasIsolatedGammaLine && continuumRoi.FepeDisplay == "—", "Continuum ROI must not have FEPE");

    // CPU Threads Option Display checks
    foreach (var opt in mixVm.AvailableThreads)
    {
        Require(!opt.Title.Contains("%"), $"CpuThreadOption.Title '{opt.Title}' must not contain '%'");
        Require(opt.Title.EndsWith("Thread") || opt.Title.EndsWith("Threads"), $"CpuThreadOption.Title '{opt.Title}' must end with 'Thread' or 'Threads'");
        Require(opt.BadgeText.Contains("%"), $"CpuThreadOption.BadgeText '{opt.BadgeText}' must contain '%'");
    }
}

// Legacy group columns remain importable but cannot create coincidence peaks.
{
    var dVm = new MainViewModel { SelectedEmissionMode = SourceEmissionMode.DiscreteLines };
    dVm.DiscreteLinesTextInput = "200, 1.0, 1, Low line\n400, 3.0, 1, High line\n600, 0, Disabled line";
    dVm.ApplyDiscreteLinesFromText();
    Require(dVm.DiscreteLines.Count == 3 && dVm.DiscreteLines[0].Description == "Low line" &&
        dVm.DiscreteLines[1].Description == "High line", "Legacy line import lost its energies or labels");
    Require(dVm.DiscreteLinesTextInput.Split('\n')[0].Split(',').Length == 3,
        "Export retained the obsolete group column");

    var dRaw = new long[1000];
    dRaw[200] = 100;
    dRaw[400] = 300;
    var dSpec = new McaSpectrum(new SimulationResult
    {
        Metadata = new SpectrumMetadata { Channels = 1000, MaxEnergyKeV = 1000, KeVPerChannel = 1,
            TotalEvents = 10_000, ScoredEvents = 400, Source = "Discrete" },
        EdepRaw = dRaw, EdepSmeared = (long[])dRaw.Clone()
    }, 0, 0, 0, discreteLines: dVm.DiscreteLines.ToList(), emissionMode: SourceEmissionMode.DiscreteLines);
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(dVm, dSpec);
    dVm.RefreshExpectedEmissionLines();
    Require(dVm.ExpectedEmissionLines.Count == 2, "Disabled line or synthetic sum entered the expected-line table");
    var low = dVm.ExpectedEmissionLines.Single(l => l.EnergyKeV == 200);
    var high = dVm.ExpectedEmissionLines.Single(l => l.EnergyKeV == 400);
    Near(low.YieldPercent, 25, "Low line sampling probability");
    Near(high.YieldPercent, 75, "High line sampling probability");
    Near(low.EmittedPhotons, 2500, "Low line emitted tally");
    Near(high.EmittedPhotons, 7500, "High line emitted tally");
    dVm.UpdateRoiSeedingForCurrentMode();
    Require(dVm.Rois.Count == 2 && dVm.Rois.All(r => !r.Label.Contains("Sum")),
        "Discrete ROI seeding included an artificial coincidence sum");
    var lowRoi = dSpec.CalculateRoiByEnergy(180, 220, 1, useSmeared: false, snapToValleys: false);
    Near(lowRoi.ExpectedPhotonsEmitted, 2500, "ROI emitted tally ignored relative line weights");
    Near(lowRoi.Fepe, 100.0 / 2500, "ROI efficiency used an unnormalized line yield");
    dSpec.Metadata.TotalEvents = 20_000;
    dVm.UpdateExpectedEmissionLineCounts();
    Near(low.EmittedPhotons, 5000, "Live low line tally");
    Near(high.EmittedPhotons, 15000, "Live high line tally");

    dVm.DiscreteLinesTextInput = "200, 1, New label\n400 3 Whitespace label";
    dVm.ApplyDiscreteLinesFromText();
    Require(dVm.DiscreteLines.Count == 2 && dVm.DiscreteLines[0].Description == "New label" &&
        dVm.DiscreteLines[1].Description == "Whitespace label", "Three-column independent line import failed");
}

vm = new MainViewModel { SelectedEmissionMode = SourceEmissionMode.DiscreteLines, EffectiveEmissionRate = 1234 };
vm.BatchLiveTimeSeconds = 1.25;
Require(vm.TotalEvents == 1542, "Time increment did not use Math.Round to whole histories");
Require(vm.AcquisitionState is { RequestedSeconds: 1.25, RequestedHistories: 1542, NextTargetHistories: 1542 },
    "Projection lost requested time or rounded histories");
Near(vm.BatchLiveTimeSeconds, 1542.0 / 1234, "Time did not reflect its representable history increment");
vm.TotalEvents = 2468;
Near(vm.BatchLiveTimeSeconds, 2, "History edit did not update time");
vm.EffectiveEmissionRate = 2468;
Near(vm.BatchLiveTimeSeconds, 1, "Rate edit did not update time");
vm.BatchLiveTimeSeconds = 0;
Require(vm.TotalEvents == 1, "Minimum batch increment must remain one history");
vm.SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
vm.BatchLiveTimeSeconds = 0.01;
Require(vm.TotalEvents == (long)Math.Round(vm.AcquisitionEmissionRate * 0.01), "Decay time increment ignored total activity");

var finite = new MainViewModel { Channels = 64, MaxEnergyKeV = 1000 };
finite.ActiveNuclides[0].ActivityKBq = 4e-7;
var clock = finite.ActiveAcquisitionClock;
var retained = new McaSpectrum(Result(30_000, 100), 0, 0, 0, acquisitionClock: clock);
typeof(MainViewModel).GetProperty(nameof(finite.CurrentSpectrum))!.SetValue(finite, retained);
finite.BatchLiveTimeSeconds = 10_000_000;
long equivalent = clock.HistoriesForDuration(30_000, 10_000_000);
Require(equivalent != clock.HistoriesForDuration(0, 10_000_000) &&
    finite.AcquisitionState is { NextAction: AcquisitionAction.Add, RequestedSeconds: 10_000_000 } plan &&
    plan.RequestedHistories == equivalent && plan.NextTargetHistories == 30_000 + equivalent,
    "Time request must use the evolving acquisition clock at the retained count");
var sameTime = finite.PrepareConfiguration(finite.CreateConfigurationWorkingCopy());
Require(sameTime.Impact?.Effect == ConfigurationEffect.Unchanged, "Time-equivalent working copy fabricated a new request");
finite.TotalEvents = clock.MaximumHistories;
var blocked = finite.AcquisitionState;
Require(blocked.NextAction == AcquisitionAction.Blocked && blocked.NextTargetHistories == null && blocked.BlockedReason != null,
    "Over-inventory projection offered a new target");
finite.RunSimulationAsync().GetAwaiter().GetResult();
Require(finite.StatusText == blocked.BlockedReason && ReferenceEquals(finite.CurrentSpectrum, retained),
    "Actual command disagreed with the inventory block");
finite.DisposeSimulationService();

var mixture = new List<SourceNuclideItem> {
    new(RadionuclideLibrary.GetById("Cs-137")!, 10),
    new(RadionuclideLibrary.GetById("Co-60")!, 20),
    new(RadionuclideLibrary.GetById("Cs-137")!, 99) { IsEnabled = false }
};
var mixed = new McaSpectrum(Result(30000, 100), 0, 0, 0, nuclideMixture: mixture);
Near(mixed.Clock.ExpectedDuring(0, mixed.LiveTimeSeconds), 30000, "Mixture live time must integrate enabled activities");
if (args.Contains("--native"))
{
    foreach (var mode in Enum.GetValues<SourceEmissionMode>())
    {
        var native = new MainViewModel { SelectedEmissionMode = mode, TotalEvents = 1,
            Channels = 123, Threads = 1, SelectedPlaybackRate = "Uncapped" };
        native.RunSimulationAsync(false).GetAwaiter().GetResult();
        Require(native.CurrentSpectrum?.TotalSimulatedHistories == 1 && native.CurrentSpectrum.Channels == 123,
            $"Native {mode} did not accept one history and custom channels: {native.StatusText}");
        Near(native.CurrentSpectrum!.LiveTimeSeconds, native.CurrentSpectrum.Clock.Duration(0, 1),
            "Native single-history live time is wrong");
        var preservedSpectrum = native.CurrentSpectrum;
        var preservedRaw = (long[])preservedSpectrum.RawCounts.Clone();
        var progressStarted = new System.Threading.Tasks.TaskCompletionSource(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var service = (GammaSandbox.Services.Geant4SimulationService)typeof(MainViewModel)
            .GetField("_simulationService", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)!;
        void OnProgress(double percent, double elapsed) => progressStarted.TrySetResult();
        service.ProgressChanged += OnProgress;
        native.TotalEvents = 1_000_000_000;
        var cancelledBatch = native.RunSimulationAsync(true);
        try
        {
            Require(System.Threading.SpinWait.SpinUntil(() => progressStarted.Task.IsCompleted || cancelledBatch.IsCompleted,
                TimeSpan.FromSeconds(60)), "Large batch did not initialize for cancellation test");
        }
        finally
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            native.StopSimulation();
            Require(cancelledBatch.Wait(TimeSpan.FromSeconds(30)), "Native batch Stop failed to finish");
            Console.WriteLine($"Native {mode} batch Stop completed in {timer.ElapsedMilliseconds} ms.");
            service.ProgressChanged -= OnProgress;
        }
        Require(ReferenceEquals(native.CurrentSpectrum, preservedSpectrum) &&
            native.CurrentSpectrum.TotalSimulatedHistories == 1 && native.CurrentSpectrum.RawCounts.SequenceEqual(preservedRaw),
            "Cancelling an unfinished batch changed the previously committed spectrum");
        native.ClearSpectrum();
        native.BatchLiveTimeSeconds = 0.001;
        long increment = native.TotalEvents;
        native.RunSimulationAsync(false).GetAwaiter().GetResult();
        Require(native.CurrentSpectrum?.TotalSimulatedHistories == increment,
            $"Native {mode} batch ignored the time increment: {native.StatusText}");
        var firstCounts = (long[])native.CurrentSpectrum!.RawCounts.Clone();
        native.RunSimulationAsync(true).GetAwaiter().GetResult();
        Require(native.CurrentSpectrum!.TotalSimulatedHistories == 2 * increment, "Repeated batch did not add its full increment");
        Require(native.CurrentSpectrum.RawCounts.Zip(firstCounts).All(pair => pair.First >= pair.Second), "Repeated batch lost counts");
        native.ClearSpectrum();
        native.TotalEvents = 1; // Continuous acquisition must ignore this batch increment.
        var acquisition = native.ToggleContinuousAcquisitionAsync();
        try
        {
            Require(System.Threading.SpinWait.SpinUntil(() => native.CurrentSpectrum?.TotalSimulatedHistories >= 50000,
                TimeSpan.FromSeconds(120)), $"Continuous stream did not pass its tiny batch increment: {native.StatusText}");
            Require(native.IsContinuousAcquiring && !acquisition.IsCompleted, "Continuous stream terminated at the batch increment");
            long previous = native.CurrentSpectrum!.TotalSimulatedHistories;
            Require(System.Threading.SpinWait.SpinUntil(() => native.CurrentSpectrum!.TotalSimulatedHistories > previous,
                TimeSpan.FromSeconds(120)), $"Continuous stream stopped growing: {native.StatusText}");
        }
        finally
        {
            var stopTimer = System.Diagnostics.Stopwatch.StartNew();
            native.StopSimulation();
            long requestMs = stopTimer.ElapsedMilliseconds;
            Require(acquisition.Wait(TimeSpan.FromSeconds(30)), "Explicit Stop did not finish continuous acquisition");
            Console.WriteLine($"Native {mode} Stop: request {requestMs} ms, complete {stopTimer.ElapsedMilliseconds} ms.");
            Require(requestMs < 500, "Native Stop request blocked the caller");
        }
        Require(!native.IsContinuousAcquiring && native.CurrentSpectrum!.TotalSimulatedHistories > 1,
            "Continuous acquisition did not preserve its accumulated histories on Stop");
        Near(native.CurrentSpectrum!.LiveTimeSeconds, native.CurrentSpectrum.Clock.Duration(0, native.CurrentSpectrum.TotalSimulatedHistories),
            "Native continuous live time is wrong");
    }
    Console.WriteLine("Passed native single-history/custom-channel acquisition and linked batch increments and explicit-stop free-running acquisition in all three emission modes.");

    // Verify that stopping/aborting continuous acquisition does not poison resident daemon workers on subsequent runs
    var testVm = new MainViewModel { Threads = 4, SelectedPlaybackRate = "Uncapped" };
    testVm.TotalEvents = 1000;
    testVm.RunSimulationAsync(false).GetAwaiter().GetResult();
    long firstRunHits = testVm.CurrentSpectrum?.TotalScoredEvents ?? 0;
    Require(firstRunHits > 0, "Initial test run scored zero hits");

    var contTask = testVm.ToggleContinuousAcquisitionAsync();
    System.Threading.Thread.Sleep(500);
    testVm.StopSimulation();
    contTask.Wait();

    testVm.ClearSpectrum();
    Require(testVm.CurrentSpectrum == null, "Spectrum failed to clear after stop");

    testVm.TotalEvents = 1000;
    testVm.RunSimulationAsync(false).GetAwaiter().GetResult();
    Require(testVm.CurrentSpectrum?.TotalScoredEvents == firstRunHits,
        $"Simulation after Stop did not score hits (runAborted stuck): got {testVm.CurrentSpectrum?.TotalScoredEvents}, expected {firstRunHits}");

    // Custom photon sources must remain independent of the selected decay isotope.
    {
        var service = new GammaSandbox.Services.Geant4SimulationService();
        McaSpectrum RunPhotonSource(SourceEmissionMode mode, string isotope)
        {
            var config = new SimulationConfig
            {
                Source = isotope, Nuclide = RadionuclideLibrary.GetById(isotope), EmissionMode = mode,
                TotalEvents = 2000, Threads = 2, Channels = 1000, MaxEnergyKeV = 1000,
                Topology = "well_type", SourceInWell = true, StandoffDistanceMm = 2,
                SourceDiskRadiusMm = 0.1, RecordTrajectories = true, MaxRecordedTrajectories = 1000,
                DiscreteLines = new List<DiscreteLineItem> { new(200, 1, "Low"), new(400, 3, "High") },
                SpectrumBins = new List<SpectrumBinItem> { new(200, 400, 1) }
            };
            var spectrum = service.RunSimulationAsync(config).GetAwaiter().GetResult();
            Require(spectrum.TotalSimulatedHistories == 2000 && spectrum.TotalScoredEvents > 0,
                $"{mode} acquisition did not complete or score");
            Require(spectrum.RawCounts.Skip(402).Sum() == 0, $"{mode} emitted a false coincidence sum");
            Require(spectrum.Trajectories != null && spectrum.Trajectories.Count >= 500,
                $"{mode} did not record enough histories to check primary multiplicity");
            foreach (var history in spectrum.Trajectories!)
                Require(history.Tracks.Count(t => t.ParentId == 0 && t.Particle == "gamma") == 1,
                    $"{mode} must emit exactly one primary photon per history");
            return spectrum;
        }
        var discreteCo = RunPhotonSource(SourceEmissionMode.DiscreteLines, "Co-60");
        var discreteCs = RunPhotonSource(SourceEmissionMode.DiscreteLines, "Cs-137");
        Require(discreteCo.RawCounts.SequenceEqual(discreteCs.RawCounts),
            "The selected decay isotope changed the discrete photon source");
        var photons = discreteCo.Trajectories!.Select(e => e.Tracks.Single(t => t.ParentId == 0)).ToList();
        double highFraction = photons.Count(t => Math.Abs(t.InitialEnergyKeV - 400) < 0.01) / (double)photons.Count;
        Require(Math.Abs(highFraction - 0.75) < 0.05, $"Relative intensity 1:3 sampled as {highFraction:P1}");
        var continuum = RunPhotonSource(SourceEmissionMode.HistogramSpectrum, "Co-60");
        Require(continuum.Trajectories!.SelectMany(e => e.Tracks.Where(t => t.ParentId == 0))
            .All(t => t.InitialEnergyKeV >= 200 && t.InitialEnergyKeV <= 400), "Continuous source escaped its energy interval");

        var decay = service.RunSimulationAsync(new SimulationConfig
        {
            Source = "Co-60", Nuclide = RadionuclideLibrary.GetById("Co-60"),
            EmissionMode = SourceEmissionMode.RadioactiveDecay, TotalEvents = 5000, Threads = 2,
            Channels = 3000, MaxEnergyKeV = 3000, Topology = "well_type", SourceInWell = true,
            StandoffDistanceMm = 2, SourceDiskRadiusMm = 0.1
        }).GetAwaiter().GetResult();
        Require(decay.RawCounts.Skip(2504).Take(5).Sum() > 0, "Physical Co-60 decay lost its coincidence sum peak");
        Console.WriteLine($"Passed native independent photon sources: 1 primary/history, 1:3 intensity sampled {highFraction:P1}, no false sums; Co-60 physical sum preserved.");
    }

}

// =========================================================================================
// Expected Emission Lines & Spectrometry Tally Table Regression Verification
// =========================================================================================
{
    var expVm = new MainViewModel
    {
        SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay,
        TotalEvents = 50_000
    };

    // 1. Cs-137 expected emission lines verification
    var cs137 = RadionuclideLibrary.GetById("Cs-137");
    expVm.SelectedNuclide = cs137;
    expVm.RefreshExpectedEmissionLines();

    Require(expVm.HasExpectedLines, "Cs-137 should populate expected emission lines");
    var cs662 = expVm.ExpectedEmissionLines.FirstOrDefault(l => Math.Abs(l.EnergyKeV - 661.66) < 1.0);
    Require(cs662 != null, "Cs-137 661.7 keV photopeak line missing from expected lines");
    Require(cs662!.TransitionType == "Photopeak", $"Cs-137 661.7 keV transition type expected Photopeak, got {cs662.TransitionType}");
    Near(cs662.YieldPercent, 85.1, "Cs-137 661.7 keV branching yield mismatch");
    Near(cs662.ExpectedDecays, 0, "Requested events must not count as acquired decays");
    Near(cs662.EmittedPhotons, 0, "Photons emitted must be zero before acquisition");
    Require(cs662.EmittedPhotonsDisplay == "—", "Unacquired lines must display a dash");
    expVm.UpdateExpectedEmissionLineCounts();
    Require(expVm.ExpectedEmissionLines.All(l => l.ExpectedDecays == 0 && l.EmittedPhotons == 0),
        "Refreshing live tallies before acquisition must retain zero counts");
    Require(cs662.LineColorHex == "#06B6D4", "Cs-137 Photopeak color hex mismatch");

    var csXray = expVm.ExpectedEmissionLines.FirstOrDefault(l => l.TransitionType == "X-Ray");
    Require(csXray != null, "Cs-137 Ba X-ray line missing from expected lines");
    Require(csXray!.LineColorHex == "#F59E0B", "X-ray color hex mismatch (must be amber/orange)");

    // 2. Co-60 cascade gammas and sum peak verification
    var co60 = RadionuclideLibrary.GetById("Co-60");
    expVm.SelectedNuclide = co60;
    expVm.MaxEnergyKeV = 3000.0;
    expVm.RefreshExpectedEmissionLines();

    var co1173 = expVm.ExpectedEmissionLines.FirstOrDefault(l => Math.Abs(l.EnergyKeV - 1173.2) < 2.0);
    var co1332 = expVm.ExpectedEmissionLines.FirstOrDefault(l => Math.Abs(l.EnergyKeV - 1332.5) < 2.0);
    var coSum = expVm.ExpectedEmissionLines.FirstOrDefault(l => Math.Abs(l.EnergyKeV - 2505.7) < 5.0);

    Require(co1173 != null && co1173.TransitionType == "Photopeak", "Co-60 1173 keV line missing or not Photopeak");
    Require(co1332 != null && co1332.TransitionType == "Photopeak", "Co-60 1332 keV line missing or not Photopeak");
    Require(coSum != null && coSum.TransitionType == "Cascade Sum", "Co-60 2505 keV sum peak missing or not Cascade Sum");
    Require(coSum!.LineColorHex == "#94A3B8", "Cascade Sum color hex mismatch (must be slate/grey)");

    // 3. Na-22 annihilation line verification
    var na22 = RadionuclideLibrary.GetById("Na-22");
    expVm.SelectedNuclide = na22;
    expVm.MaxEnergyKeV = 2000.0;
    expVm.RefreshExpectedEmissionLines();

    var na511 = expVm.ExpectedEmissionLines.FirstOrDefault(l => Math.Abs(l.EnergyKeV - 511.0) < 1.0);
    Require(na511 != null, "Na-22 511 keV annihilation line missing");
    Require(na511!.TransitionType == "Annihilation", $"Na-22 511 keV type expected Annihilation, got {na511.TransitionType}");
    Require(na511.LineColorHex == "#A855F7", "Annihilation 511 keV color hex mismatch (must be purple/magenta)");

    // 4. Ba-133 multi-line verification
    var ba133 = RadionuclideLibrary.GetById("Ba-133");
    expVm.SelectedNuclide = ba133;
    expVm.MaxEnergyKeV = 500.0;
    expVm.RefreshExpectedEmissionLines();
    Require(expVm.ExpectedEmissionLines.Count >= 5, $"Ba-133 expected at least 5 lines, got {expVm.ExpectedEmissionLines.Count}");
    Require(expVm.ExpectedEmissionLines.Any(l => l.TransitionType == "X-Ray"), "Ba-133 should contain X-ray lines");
    Require(expVm.ExpectedEmissionLines.Any(l => l.TransitionType == "Photopeak"), "Ba-133 should contain Photopeak lines");

    // 5. Spectrum association, ROI matching, and FEPE calculation
    expVm.SelectedNuclide = cs137;
    expVm.MaxEnergyKeV = 1000.0;
    var raw = new long[1000];
    raw[662] = 4255; // Detected net area
    var csSimResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 1000,
            MaxEnergyKeV = 1000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 50_000,
            ScoredEvents = 4255,
            Source = "Cs-137"
        },
        EdepRaw = raw,
        EdepSmeared = (long[])raw.Clone()
    };
    var testSpec = new McaSpectrum(csSimResult, 0.0, 0.0, 0.0, nuclide: cs137, activityKBq: 10.0, emissionMode: SourceEmissionMode.RadioactiveDecay);
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(expVm, testSpec);
    expVm.RefreshExpectedEmissionLines();

    // Before ROI placed: HasMatchingRoi must be false
    var csLine = expVm.ExpectedEmissionLines.First(l => Math.Abs(l.EnergyKeV - 661.66) < 1.0);
    Near(csLine.EmittedPhotons, 50_000 * 0.851, "Cs-137 emitted photons mismatch after 50k acquired decays");
    Require(!csLine.HasMatchingRoi && csLine.DetectedNetCountsDisplay == "—", "Expected line should not have matching ROI before placement");

    // Add ROI covering 661.7 keV (640 - 685 keV)
    expVm.RoiStartEnergyKeV = 640.0;
    expVm.RoiEndEnergyKeV = 685.0;
    expVm.AddManualRoi();

    Require(csLine.HasMatchingRoi, "Cs-137 661.7 keV line should match the placed ROI");
    Require(csLine.MatchingRoi != null, "MatchingRoi reference must not be null");
    Near(csLine.DetectedNetCounts ?? 0, 4255, "DetectedNetCounts must equal ROI net area");
    double expectedFepe = (4255.0 / (50_000 * 0.851)) * 100.0;
    Near(csLine.FepePercent ?? 0, expectedFepe, "FEPE % calculation mismatch");
    Require(csLine.FepeDisplay.Contains("%"), "FepeDisplay must contain %");

    // 6. Auto-Seed ROIs from lines
    expVm.ClearRois();
    Require(!expVm.HasRois && !csLine.HasMatchingRoi, "ClearRois did not clear matching state");
    expVm.SeedRoisFromExpectedLines();
    Require(expVm.HasRois, "SeedRoisFromExpectedLines failed to populate ROIs");
    Require(csLine.HasMatchingRoi, "SeedRoisFromExpectedLines should match 661.7 keV line");

    // Verify manual ROI preservation during SeedRoisFromExpectedLines and AutoFindPeaks
    expVm.RoiStartEnergyKeV = 200.0;
    expVm.RoiEndEnergyKeV = 250.0;
    expVm.AddManualRoi();
    Require(expVm.Rois.Any(r => r.IsManual && Math.Abs(r.CentroidEnergyKeV - 225.0) < 10.0), "Manual ROI not added");

    expVm.SeedRoisFromExpectedLines();
    Require(expVm.Rois.Any(r => r.IsManual && Math.Abs(r.CentroidEnergyKeV - 225.0) < 10.0), "SeedRoisFromExpectedLines wiped out manual ROI");
    Require(csLine.HasMatchingRoi, "Cs-137 line lost its matching ROI after seeding");

    expVm.AutoFindPeaks();
    Require(expVm.Rois.Any(r => r.IsManual && Math.Abs(r.CentroidEnergyKeV - 225.0) < 10.0), "AutoFindPeaks wiped out manual ROI");

    // 7. CSV Export verification
    string csv = expVm.GenerateExpectedLinesReportCsv();
    Require(!string.IsNullOrEmpty(csv), "GenerateExpectedLinesReportCsv returned empty string");
    Require(csv.Contains("Cs-137") && csv.Contains("661.66") && csv.Contains("FEPE_Pct"), "CSV missing required headers or Cs-137 data");

    // 8. Discrete Lines Mode expected lines
    expVm.SelectedEmissionMode = SourceEmissionMode.DiscreteLines;
    expVm.DiscreteLinesTextInput =
@"2000, 1.0, 1, 2 MeV Gamma (Group 1)
10000, 1.0, 1, 10 MeV Gamma (Group 1)
15000, 1.0, 0, 15 MeV Independent";
    expVm.ApplyDiscreteLinesFromText();
    expVm.RefreshExpectedEmissionLines();

    Require(expVm.ExpectedEmissionLines.Count == 3, $"Expected 3 independent lines, got {expVm.ExpectedEmissionLines.Count}");
    var sum12 = expVm.ExpectedEmissionLines.FirstOrDefault(l => Math.Abs(l.EnergyKeV - 12000) < 1.0);
    Require(sum12 == null, "Discrete lines must not synthesize a coincidence sum");
    Near(expVm.ExpectedEmissionLines.Sum(l => l.YieldPercent), 100, "Discrete line probabilities are not normalized");

    // 9. Live updating of Emitted Photons & FEPE without collection recreation
    expVm.SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
    expVm.SelectedNuclide = cs137;
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(expVm, testSpec);
    expVm.RefreshExpectedEmissionLines();
    var liveCsLine = expVm.ExpectedEmissionLines.First(l => Math.Abs(l.EnergyKeV - 661.66) < 1.0);
    var firstItemRef = liveCsLine;
    double initialEmitted = liveCsLine.EmittedPhotons;
    Require(initialEmitted > 0.0, "Initial emitted photons should be > 0");

    // Simulate batch accumulation: double the simulated events
    testSpec.Metadata.TotalEvents = 100_000;
    testSpec.Metadata.ScoredEvents = 8510;
    raw[16] = 8510;
    bool propChangedFired = false;
    liveCsLine.PropertyChanged += (s, e) =>
    {
        if (e.PropertyName == nameof(ExpectedEmissionLineItem.EmittedPhotons))
            propChangedFired = true;
    };

    expVm.UpdateExpectedEmissionLineCounts();
    Require(ReferenceEquals(expVm.ExpectedEmissionLines.First(l => Math.Abs(l.EnergyKeV - 661.66) < 1.0), firstItemRef),
        "UpdateExpectedEmissionLineCounts must not replace or recreate collection items");
    Require(propChangedFired, "ExpectedEmissionLineItem.EmittedPhotons must fire PropertyChanged on live update");
    Near(liveCsLine.ExpectedDecays, 100_000, "ExpectedDecays did not update to 100,000");
    Near(liveCsLine.EmittedPhotons, 100_000 * 0.851, "EmittedPhotons did not update to 85,100");

    // Test ROI recalculation updates ROI ExpectedPhotonsEmitted and Fepe
    expVm.RecalculateRois();
    var csRoi = expVm.Rois.FirstOrDefault(r => r.HasIsolatedGammaLine);
    if (csRoi != null)
    {
        Near(csRoi.ExpectedPhotonsEmitted, 100_000 * 0.851, "ROI ExpectedPhotonsEmitted did not accumulate");
    }

    Console.WriteLine("Passed Expected Emission Lines & Spectrometry Tally Table verification (Cs-137, Co-60, Na-22, Ba-133, ROI matching, FEPE, auto-seed, CSV, independent discrete lines, and live updates).");
}
// Resolution priors must prevent single-channel spikes at both low and high statistics.
foreach (var detector in new[] { (A: 0.0, B: 0.05599, C: 0.289452),
    (A: 0.000579606, B: 0.00077485, C: 0.0), (A: 0.0, B: 0.0, C: 0.0) })
{
    foreach (double binWidth in new[] { 0.5, 1.0, 2.5 })
    {
        foreach (int counts in new[] { 1, 20, 99, 100, 1000 })
        {
            var spectrum = FitSpectrum(1173, counts, binWidth, detector.A, detector.B, detector.C);
            var roi = spectrum.CalculateRoiByEnergy(1050, 1250, snapToValleys: false);
            double expectedFwhm = McaSpectrum.CalculateFwhmKeV(roi.CentroidEnergyKeV, detector.A, detector.B, detector.C);
            if (expectedFwhm <= 0) expectedFwhm = 2.354820045 * 0.03 * Math.Sqrt(roi.CentroidEnergyKeV * 662);
            Require(roi.FwhmKeV >= 0.75 * expectedFwhm - 1e-9, "Fitted width fell below the detector floor");
            if (0.75 * expectedFwhm > binWidth)
                Near(roi.FwhmKeV, expectedFwhm, "A sub-resolution spike must use the detector width");
            else
                Require(roi.FwhmKeV <= Math.Max(binWidth, expectedFwhm) + 1e-9,
                    "A detector narrower than one channel must retain its sampled channel width");
            CheckFitArea(roi, binWidth);
        }
    }
}

// High-statistics broad peaks must retain their measured width instead of being clamped to the prior.
{
    var spectrum = FitSpectrum(1173, 0, 1, 0, 0.05599, 0.289452);
    for (int i = 0; i < spectrum.Channels; i++)
        spectrum.SmearedCounts[i] = (long)Math.Round(1000 * Math.Exp(-0.5 * Math.Pow((i - 1173) / 50.0, 2)));
    var roi = spectrum.CalculateRoiByEnergy(950, 1400, snapToValleys: false);
    Require(roi.FwhmKeV > 110 && roi.FwhmKeV < 125, "Regularization suppressed a well-measured broad peak");
    CheckFitArea(roi, 1);
}

// Constant detector width makes the quadrature floor stricter than the width at the sum energy.
foreach (var line in new[] { (Source: "Co-60", Energy: 2505.72), (Source: "Na-22", Energy: 1785.53) })
{
    var spectrum = FitSpectrum(line.Energy, 10, 0.5, 0.01, 0, 0, RadionuclideLibrary.GetById(line.Source));
    var roi = spectrum.CalculateRoiByEnergy(line.Energy - 40, line.Energy + 40, snapToValleys: false);
    Require(roi.FwhmKeV >= Math.Sqrt(2) * 10 - 1e-9, "Coincidence sum width collapsed below its component convolution");
    CheckFitArea(roi, 0.5);
}

// Background subtraction can produce non-positive net area; it must not invent a positive Gaussian.
{
    var spectrum = FitSpectrum(1173, 0, 1, 0, 0, 0);
    Array.Fill(spectrum.SmearedCounts, 10L);
    spectrum.SmearedCounts[1173] = 0;
    var roi = spectrum.CalculateRoiByEnergy(1160, 1185, snapToValleys: false);
    Require(roi.NetCounts < 0 && roi.FitAmplitude == 0 && roi.FitArea == 0 && double.IsFinite(roi.FitSigmaKeV),
        "A background-only ROI produced a positive or invalid Gaussian fit");
}
Console.WriteLine("Passed detector resolution floors, zero-coefficient fallback, low/high-count spikes, broad peaks, sum convolution widths, and Gaussian area conservation.");
Console.WriteLine("Passed cold/cleared ROI state, single histories, custom channels, cascading presets, integer counts, Poisson errors, cumulative live time, streaming, mixtures, and batch increment checks.");

static McaSpectrum FitSpectrum(double energy, long counts, double binWidth, double a, double b, double c, NuclideDefinition? nuclide = null)
{
    int channels = (int)(3000 / binWidth);
    var raw = new long[channels];
    raw[(int)Math.Round(energy / binWidth)] = counts;
    return new McaSpectrum(new SimulationResult
    {
        Metadata = new SpectrumMetadata { Channels = channels, MaxEnergyKeV = 3000, KeVPerChannel = binWidth, TotalEvents = 5000, ScoredEvents = counts },
        EdepRaw = raw, EdepSmeared = (long[])raw.Clone()
    }, a, b, c, nuclide: nuclide);
}

static void CheckFitArea(RoiRecord roi, double binWidth)
{
    Near(roi.FitArea, roi.NetCounts, "Gaussian area must equal integrated net counts");
    Near(roi.FitAmplitude * roi.FitSigmaKeV * Math.Sqrt(2 * Math.PI) / binWidth, roi.NetCounts,
        "Gaussian amplitude did not conserve net counts");
    Near(roi.FwhmKeV, roi.FitSigmaKeV * 2.354820045, "Reported FWHM and plotted Gaussian width diverged");
}

static SimulationResult Result(long histories, long hits)
{
    var raw = new long[64];
    raw[16] = hits;
    return new SimulationResult { Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 1000,
        TotalEvents = histories, ScoredEvents = hits, Source = "Cs-137" }, EdepRaw = raw, EdepSmeared = (long[])raw.Clone() };
}
static McaSpectrum Create(SourceEmissionMode mode, long histories, long hits) =>
    new(Result(histories, hits), 0, 0, 0, activityKBq: 37, emissionMode: mode, effectiveEmissionRate: 10000);
static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
static void Near(double actual, double expected, string message) => Require(Math.Abs(actual - expected) < 1e-9, message);
