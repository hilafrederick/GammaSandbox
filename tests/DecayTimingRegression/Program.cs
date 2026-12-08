using System.Text.Json;
using System.Text.Json.Nodes;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

var vm = new MainViewModel(); vm.ApplyCocktailPresetById("th232_eq_gamma_roots");
Require(DecayTiming.Resolve(vm.CreateSimulationConfig()) == DecayTiming.LocalPolicy, "New equilibrium preset uses local timing");
var oldJson = JsonNode.Parse(JsonSerializer.Serialize(vm.CreateConfigurationSnapshot()))!;
oldJson.AsObject().Remove("DecayTimingMode"); oldJson.AsObject().Remove("CoincidenceWindowMicroseconds");
var historical = new MainViewModel(); historical.ApplyConfigurationSnapshot(oldJson.Deserialize<ExperimentSetupSnapshot>()!);
Require(DecayTiming.Resolve(historical.CreateSimulationConfig()) == DecayTiming.LegacyPolicy, "Historical snapshot must retain legacy timing");
var signature = SourceModel.Signature(vm.CreateSimulationConfig());
var diagnosticConfig = vm.CreateSimulationConfig(); diagnosticConfig.ProfileTransport = true;
Require(SourceModel.Signature(diagnosticConfig) == signature && !JsonSerializer.Serialize(diagnosticConfig.DetectorSnapshot()).Contains("ProfileTransport"),
    "Profiling must not change source identity or persisted detector settings");
var profileFixture = new TransportProfile { GenerationSeconds = .5, Categories = new() { ["alpha"] = new() { Tracks = 2, Steps = 7, Seconds = .1 } } };
var mergedProfile = new TransportProfile(); mergedProfile.Merge(profileFixture); mergedProfile.Merge(profileFixture);
Require(mergedProfile.GenerationSeconds == 1 && mergedProfile.Categories["alpha"].Steps == 14 && profileFixture.Categories["alpha"].Tracks == 2,
    "Profile accumulation must add worker/batch counters without aliasing its source");
vm.CoincidenceWindowMicroseconds = 5;
Require(SourceModel.Signature(vm.CreateSimulationConfig()) != signature, "Window changes invalidate source identity");
var restored = new MainViewModel(); restored.ApplyConfigurationSnapshot(vm.CreateConfigurationSnapshot());
Require(restored.CoincidenceWindowMicroseconds == 5 && restored.DecayTimingModeIndex == vm.DecayTimingModeIndex, "Timing snapshot round trip");
typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsContinuousAcquiring))!.SetValue(restored, true);
try
{
    restored.CoincidenceWindowMicroseconds = 20;
    restored.DecayTimingModeIndex = (int)DecayTimingMode.LegacyDelayedResponse;
    Require(restored.CoincidenceWindowMicroseconds == 5 && restored.DecayTimingModeIndex == vm.DecayTimingModeIndex,
        "Timing and window must remain frozen during acquisition");
}
finally { typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsContinuousAcquiring))!.SetValue(restored, false); }
foreach (var id in DecayTiming.DelayedResponseIds)
{
    var config = For(RadionuclideLibrary.GetById(id)!);
    Require(DecayTiming.Resolve(config) == DecayTiming.LegacyPolicy, "Delayed-response compatibility: " + id);
    config.DecayTimingMode = DecayTimingMode.LocalDecayBlock;
    bool rejected = false; try { SourceModel.Validate(config); } catch (ArgumentException) { rejected = true; }
    Require(rejected, "Unmigrated delayed calibration must reject an incompatible local policy");
}

// Verify supported equilibrium inventories (including Th234/Pa234) keep local_decay_block_v1
// and never conflict with delayed-isomer guards.
{
    var eqVm = new MainViewModel();
    foreach (var eqId in new[] { ExtendedDecaySeries.ThoriumId, ExtendedDecaySeries.UraniumId })
    {
        eqVm.ApplyCocktailPresetById(eqId);
        var eqCfg = eqVm.CreateSimulationConfig();
        Require(DecayTiming.Resolve(eqCfg) == DecayTiming.LocalPolicy,
            $"Equilibrium preset {eqId} must keep local decay-block timing");
        SourceModel.Validate(eqCfg);
    }

    // Supported Revision=2 delayed row must also retain local policy instead of forcing legacy.
    var supportedCd = new ActivitySupport("migrated_cd109_eq", 2, "Cd109", 3.986e7, "RadioactiveDecay6.1.2");
    var cdNuclide = RadionuclideLibrary.GetById("Cd109")!;
    var supportedCfg = new SimulationConfig
    {
        Source = "Cd109",
        Nuclide = cdNuclide,
        NuclideMixture = new() { new(cdNuclide, 37, supportedCd) },
        DecayTimingMode = DecayTimingMode.Automatic
    };
    Require(DecayTiming.Resolve(supportedCfg) == DecayTiming.LocalPolicy,
        "Migrated equilibrium support must keep local decay-block policy");

    // Provenance text checks for Cd-109/Bi-207/Zr-89 legacy coincidence-summing caveat and Sr-85 short-window warning.
    var advVm = new MainViewModel();
    foreach (var delayedId in new[] { "Cd109", "Bi207", "Zr89" })
    {
        advVm.SelectedNuclide = RadionuclideLibrary.GetById(delayedId)!;
        Require(advVm.DecayTimingSummary.Contains("not a strict energy-deposition time gate") &&
                advVm.DecayTimingSummary.Contains("overstates prompt+delayed coincidence summing"),
            $"Legacy provenance caveat missing for {delayedId}: {advVm.DecayTimingSummary}");
    }
    advVm.SelectedNuclide = RadionuclideLibrary.GetById("Sr85")!;
    advVm.CoincidenceWindowMicroseconds = 1.0;
    Require(advVm.DecayTimingSummary.Contains("Rb85[514.0]") && advVm.DecayTimingSummary.Contains("1.015 µs"),
        $"Short-window Sr-85 advisory missing: {advVm.DecayTimingSummary}");

    Require(DecayTiming.FormatLateDecayWarning(null) == null, "Empty diagnostics must not emit late-decay warning");
    var fakeMeta = new SpectrumMetadata
    {
        CoincidenceWindowSeconds = 1e-6,
        TimingDiagnostics = new TimingDiagnostics { LateDecays = new() { ["Rb85[514.00650]"] = 2443 } }
    };
    string? lateWarn = DecayTiming.FormatLateDecayWarning(fakeMeta);
    Require(lateWarn != null && lateWarn.Contains("Rb85[514.00650]") && lateWarn.Contains("1 µs"),
        $"Late decay formatter did not describe gated states: {lateWarn}");
}

if (args.Contains("--native"))
{
    using var service = new Geant4SimulationService();
    var longLived = await service.RunSimulationAsync(For(RadionuclideLibrary.GetById("K40")!, 3000));
    Require(longLived.Metadata.TimingPolicy == DecayTiming.LocalPolicy && longLived.Metadata.TimingDiagnostics!.RootDecays == 3000,
        "Long-lived source roots must decay conditioned at the local origin");
    Require(longLived.Metadata.TimingDiagnostics!.MaximumAcceptedDecayTimeSeconds == 0,
        "Primordial waiting time must never enter the local response clock");

    var bi214 = Nuclide("Bi214", 83, 214, 1194);
    var po214 = Nuclide("Po214", 84, 214, .00016346);
    var bi212 = Nuclide("Bi212", 83, 212, 3633);
    var timed214 = await service.RunSimulationAsync(For(bi214, 12000));
    Fraction(timed214, "Po214", .00016346, 10e-6);
    var shortConfig = For(bi212, 12000); shortConfig.CoincidenceWindowSeconds = 1e-7;
    var timed212 = await service.RunSimulationAsync(shortConfig);
    Fraction(timed212, "Po212", 2.943e-7, 1e-7);
    var widerConfig = For(bi212, 12000); widerConfig.CoincidenceWindowSeconds = 1e-6;
    var wider212 = await service.RunSimulationAsync(widerConfig);
    Fraction(wider212, "Po212", 2.943e-7, 1e-6);
    long shortAccepted = Count(timed212.Metadata.TimingDiagnostics!.DescendantDecays, "Po212");
    long widerAccepted = Count(wider212.Metadata.TimingDiagnostics!.DescendantDecays, "Po212");
    Require(widerAccepted > shortAccepted + 4000, "Widening the same delayed-decay fixture did not measurably change acceptance");
    Console.WriteLine($"PASS same-source timing effect: Po-212 accepted decays at 0.1/1 µs = {shortAccepted}/{widerAccepted}.");

    var promptConfig = For(RadionuclideLibrary.GetById("Co60")!, 12000);
    var prompt = await service.RunSimulationAsync(promptConfig);
    promptConfig.CoincidenceWindowSeconds = .001;
    var promptWide = await service.RunSimulationAsync(promptConfig);
    Require(prompt.RawCounts.SequenceEqual(promptWide.RawCounts), "The prompt Co-60 fixture is not saturated at the default 10 µs window");
    long sumPeak = prompt.RawCounts.Select((count, index) => (count, energy: (index + .5) * prompt.KeVPerChannel)).Where(p => p.energy > 2490 && p.energy < 2520).Sum(p => p.count);
    Require(sumPeak > 0, "Co-60 sum-region fixture did not produce any counts");
    Console.WriteLine($"PASS prompt Co-60: 10/1000 µs raw spectra identical; {sumPeak} counts in 2490–2520 keV sum region (not a background-subtracted peak area).");

    var supported = new ActivitySupport("bi214_po214_ownership_fixture", 2, "Bi214", 1194, "RadioactiveDecay6.1.2");
    var ownedConfig = For(bi214, 12000);
    ownedConfig.NuclideMixture = new() { new(bi214, 100, supported), new(po214, 100, supported) };
    var owned = await service.RunSimulationAsync(ownedConfig);
    var ownership = owned.Metadata.TimingDiagnostics!;
    Require(Count(ownership.DescendantDecays, "Po214") == 0 && Count(ownership.LateDecays, "Po214") == 0 &&
        Count(ownership.IndependentlyOwnedDecays, "Po214") > 4000,
        "A separately sampled Po-214 population cannot also decay in its Bi-214 ancestor block");
    var intrinsic = For(RadionuclideLibrary.GetById("Am241")!, 1000);
    intrinsic.MaxEnergyKeV = 7000; intrinsic.Channels = 8192;
    intrinsic.RecordTrajectories = true; intrinsic.MaxRecordedTrajectories = 20;
    double window = intrinsic.WindowThicknessMm >= 0 ? intrinsic.WindowThicknessMm : intrinsic.CasingThicknessMm;
    intrinsic.SourceZMm = -(intrinsic.DetectorLengthMm / 2 + intrinsic.ReflectorThicknessMm + window + intrinsic.StandoffDistanceMm);
    intrinsic.Encapsulation.Enabled = false;
    var fullRecoil = await service.RunSimulationAsync(intrinsic);
    intrinsic.DecayTimingMode = DecayTimingMode.LegacyDelayedResponse;
    var oldRecoil = await service.RunSimulationAsync(intrinsic);
    Require(Mean(fullRecoil) > 5600 && Mean(fullRecoil) < 5650, "Contained response must include the full approximately 5637.82 keV decay energy");
    // A prompt in-flight IT can hand recoil energy to the next Np track. Account for the whole recoil lineage per event.
    var recoilDeposits = fullRecoil.Trajectories!.Select(e => e.Tracks.Where(t => t.Particle.StartsWith("Np237"))
        .Sum(t => t.Steps.Sum(s => s.EdepKeV))).ToList();
    Require(recoilDeposits.Count >= 15 && recoilDeposits.All(edep => edep > 50),
        "Recorded Np recoil tracks must actually deposit energy before reaching the nuclear boundary");
    Require(Count(fullRecoil.Metadata.TimingDiagnostics!.BoundaryDecays, "Np237") > 900,
        "Np-237 must reach its decay boundary after transport");
    Console.WriteLine($"PASS internal alpha/recoil transport: local mean {Mean(fullRecoil):F2} vs legacy {Mean(oldRecoil):F2} keV; recorded recoil lineages deposit {recoilDeposits.Min():F2}–{recoilDeposits.Max():F2} keV.");

    var flight = new SimulationConfig { EmissionMode = SourceEmissionMode.DiscreteLines, Threads = 1, TotalEvents = 2000,
        CoincidenceWindowSeconds = 1e-16, DiscreteLines = new() { new(661.657, 1) } };
    var gated = await service.RunSimulationAsync(flight);
    Require(gated.RawCounts.Sum() == 0 && gated.Metadata.PrimaryPhotonHistories!.Sum(p => p.Histories) == 2000,
        "A tiny photon window must gate detection while preserving emission accounting");
    Require(gated.Metadata.TimingDiagnostics!.LateTracks + gated.Metadata.TimingDiagnostics.RejectedDepositSteps > 0,
        "Rejected late transport must be observable");
    flight.DecayTimingMode = DecayTimingMode.LegacyDelayedResponse;
    var ungated = await service.RunSimulationAsync(flight);
    Require(ungated.RawCounts.Sum() > 0, "Explicit legacy photon behavior remains available");

    var delayedPeakChecks = new (string Id, int Events, double[] RequiredPeakKeVs)[]
    {
        ("Cs137", 5000, new[] { 661.657 }),
        ("Mo99",  5000, new[] { 140.51 }),
        ("Sn113", 5000, new[] { 391.70 }),
        ("Ce144", 5000, new[] { 133.52 }),
        ("Cd109", 10000, new[] { 88.03 }),
        ("Bi207", 8000, new[] { 569.70, 1063.66 }),
        ("Zr89",  8000, new[] { 909.15 }),
        ("Hf181", 8000, new[] { 482.18, 133.02 }),
        ("Ga67",  8000, new[] { 93.31, 184.58 }),
        ("Cs136", 8000, new[] { 818.51, 1048.07 })
    };
    foreach (var chk in delayedPeakChecks)
    {
        var calibration = For(RadionuclideLibrary.GetById(chk.Id)!, chk.Events);
        var spectrum = await service.RunSimulationAsync(calibration);
        Require(spectrum.Metadata.TimingPolicy == DecayTiming.LegacyPolicy,
            "Delayed-isomer source must resolve to legacy policy: " + chk.Id);
        foreach (double energy in chk.RequiredPeakKeVs)
        {
            double tol = Math.Max(5.0, energy * 0.04);
            long roiCounts = spectrum.RawCounts
                .Where((n, ch) => Math.Abs((ch + .5) * spectrum.KeVPerChannel - energy) <= tol)
                .Sum();
            Require(roiCounts > 25, $"Delayed-isomer photopeak lost for {chk.Id} at {energy:F2} keV (counts={roiCounts})");
        }
    }
    // Verify extended equilibrium series presets (u238_eq_extended_main_branches w/ Th234 & th232_eq_extended_main_branches)
    // still execute strictly under local_decay_block_v1 without regression.
    var eqRunVm = new MainViewModel();
    foreach (var eqId in new[] { ExtendedDecaySeries.UraniumId, ExtendedDecaySeries.ThoriumId })
    {
        eqRunVm.ApplyCocktailPresetById(eqId);
        var eqCfg = eqRunVm.CreateSimulationConfig(totalEvents: 5000, threads: 4);
        var eqSpec = await service.RunSimulationAsync(eqCfg);
        Require(eqSpec.Metadata.TimingPolicy == DecayTiming.LocalPolicy &&
                eqSpec.Metadata.TimingDiagnostics!.RootDecays == 5000,
            $"Extended equilibrium preset {eqId} must run strictly under local_decay_block_v1");
    }

    // Verify microsecond-scale Sr-85 (Rb-85[514.0] T1/2 = 1.015 us) survives 10 us window, attenuates at 1 us,
    // and surfaces non-empty LateDecays warning.
    var sr85 = RadionuclideLibrary.GetById("Sr85")!;
    var sr85DefaultCfg = For(sr85, 8000);
    var sr85ShortCfg = For(sr85, 8000);
    sr85ShortCfg.CoincidenceWindowSeconds = 1.0e-6;
    var sr85Default = await service.RunSimulationAsync(sr85DefaultCfg);
    var sr85Short = await service.RunSimulationAsync(sr85ShortCfg);
    long sr85Peak10 = sr85Default.RawCounts.Where((n, ch) => Math.Abs((ch + .5) * sr85Default.KeVPerChannel - 514.01) <= 25.0).Sum();
    long sr85Peak1 = sr85Short.RawCounts.Where((n, ch) => Math.Abs((ch + .5) * sr85Short.KeVPerChannel - 514.01) <= 25.0).Sum();
    Require(sr85Peak10 > 500 && sr85Peak1 < sr85Peak10 * 0.72,
        $"Expected Sr-85 514 keV attenuation at 1 us vs 10 us (1us={sr85Peak1}, 10us={sr85Peak10})");
    Require(Count(sr85Short.Metadata.TimingDiagnostics!.LateDecays, "Rb85[514.00650]") > 2500 &&
            DecayTiming.FormatLateDecayWarning(sr85Short.Metadata)?.Contains("Rb85[514.00650]") == true,
        "Short-window Sr-85 run must report Rb85[514.00650] in TimingDiagnostics.LateDecays warning");

    int audited = 0;
    foreach (var n in RadionuclideLibrary.All.Where(n => n.SourceType == NuclideSourceType.RadioactiveIon && !DecayTiming.DelayedResponseIds.Contains(n.Id)))
    {
        var spectrum = await service.RunSimulationAsync(For(n, 200));
        Require(spectrum.Metadata.TimingPolicy == DecayTiming.LocalPolicy && spectrum.Metadata.TimingDiagnostics!.RootDecays == 200,
            "Catalog root/timing audit: " + n.Id);
        Require(spectrum.Metadata.TimingDiagnostics!.MaximumScoredTimeSeconds < 10e-6, "Scoring-window audit: " + n.Id);
        audited++;
    }
    Console.WriteLine($"PASS {audited} physical catalog roots under local timing; {DecayTiming.DelayedResponseIds.Length} delayed-isomer entries retain legacy compatibility, plus equilibrium & Sr-85 window checks.");

    // Native isomer decay, PrimaryNuclideHistories resolution, FEPE normalization, and fail-fast validation.
    var isomerChecks = new (string Id, string Geant4Key, int Events, double[] RequiredPeakKeVs, double? ForbiddenPeakKeV)[]
    {
        ("In116m", "In116[127.26700]", 8000, new[] { 416.9, 1097.3, 1293.6 }, 0.033),
        ("Te123m", "Te123[247.45000]", 8000, new[] { 159.0 }, 0.15),
        ("Kr81m", "Kr81[190.64000]", 8000, new[] { 190.64 }, 140.93),
        ("Tc99m", "Tc99[142.68360]", 8000, new[] { 140.51 }, null),
        ("Ag110m", "Ag110[117.59000]", 8000, new[] { 657.76, 884.68 }, null),
        ("Pa234m", "Pa234[73.92000X]", 25000, new[] { 1001.026 }, null)
    };
    foreach (var chk in isomerChecks)
    {
        var nuclide = RadionuclideLibrary.GetById(chk.Id)!;
        var cfg = For(nuclide, chk.Events);
        cfg.MaxEnergyKeV = Math.Max(2000, nuclide.DefaultMaxEnergyKeV);
        cfg.RecordDecayPhotons = true;
        var spec = await service.RunSimulationAsync(cfg);
        Require(spec.Metadata.PrimaryNuclideHistories.GetValueOrDefault(chk.Geant4Key) == chk.Events,
            $"{chk.Id}: expected PrimaryNuclideHistories[{chk.Geant4Key}] == {chk.Events}, got {string.Join(", ", spec.Metadata.PrimaryNuclideHistories.Select(kv => kv.Key + "=" + kv.Value))}");
        Require(spec.TryGetPrimaryNuclideHistories(nuclide, out long resolvedH) && resolvedH == chk.Events,
            $"{chk.Id}: McaSpectrum.TryGetPrimaryNuclideHistories failed to resolve {chk.Geant4Key}");
        if (chk.ForbiddenPeakKeV.HasValue)
        {
            long badPhotons = spec.Metadata.DecayPhotons!
                .Where(p => Math.Abs(p.EnergyKeV - chk.ForbiddenPeakKeV.Value) < 0.05)
                .Sum(p => p.Photons);
            Require(badPhotons == 0, $"{chk.Id}: emitted {badPhotons} bogus IT photons at {chk.ForbiddenPeakKeV.Value} keV");
        }
        foreach (double peak in chk.RequiredPeakKeVs)
        {
            long emitted = spec.Metadata.DecayPhotons!.Where(p => Math.Abs(p.EnergyKeV - peak) < 0.25).Sum(p => p.Photons);
            Require(emitted > 20, $"{chk.Id}: missing decay photons at {peak} keV (emitted={emitted})");
            long chCounts = spec.RawCounts.Where((c, ch) => Math.Abs((ch + 0.5) * spec.KeVPerChannel - peak) < 4.0).Sum();
            Require(chCounts > 5, $"{chk.Id}: missing detector photopeak counts near {peak} keV");
        }

        var checkPeak = chk.RequiredPeakKeVs[^1];
        var roi = spec.CalculateRoiByEnergy(checkPeak - 25.0, checkPeak + 25.0, useSmeared: false);
        spec.EvaluateRoiFepe(roi);
        Require(roi.ExpectedPhotonsEmitted > 0 && roi.Efficiency.Kind != EfficiencyKind.Unavailable,
            $"{chk.Id}: FEPE normalization failed at {checkPeak} keV ({roi.FepeUnavailableReason})");
    }

    // Mixture run combining isomers (In116m + Te123m + Pa234m + Pa234) verifies native resolution + C# FEPE + ExpectedLines
    var inIso = RadionuclideLibrary.GetById("In116m")!;
    var teIso = RadionuclideLibrary.GetById("Te123m")!;
    var paIso = RadionuclideLibrary.GetById("Pa234m")!;
    var paGs = RadionuclideLibrary.GetById("Pa234")!;
    var mixCfg = For(inIso, 8000);
    mixCfg.NuclideMixture = new() { new(inIso, 30), new(teIso, 30), new(paIso, 30), new(paGs, 10) };
    var mixSpec = await service.RunSimulationAsync(mixCfg);
    Require(mixSpec.Metadata.PrimaryNuclideHistories.Values.Sum() == 8000, "Isomer mixture lost histories");
    foreach (var (n, key) in new[] { (inIso, "In116[127.26700]"), (teIso, "Te123[247.45000]"), (paIso, "Pa234[73.92000X]"), (paGs, "Pa234") })
    {
        long expected = mixSpec.Metadata.PrimaryNuclideHistories.GetValueOrDefault(key);
        Require(expected > 400 && mixSpec.TryGetPrimaryNuclideHistories(n, out long got) && got == expected,
            $"Mixture lookup mismatch for {n.Id} ({key}): expected={expected}");
    }
    var mixRoiIn = mixSpec.CalculateRoiByEnergy(1270, 1315, useSmeared: false);
    mixSpec.EvaluateRoiFepe(mixRoiIn);
    Require(mixRoiIn.ExpectedPhotonsEmitted > 0 && mixRoiIn.Efficiency.Kind != EfficiencyKind.Unavailable,
        "Isomer mixture FEPE failed for In116m 1293.6 keV peak");

    // Verify native worker fails loudly when given mismatched isomer energy, missing isomer_energy_kev, or missing floating base.
    var badInJson = JsonSerializer.Deserialize<NuclideDefinition>(JsonSerializer.Serialize(inIso))!;
    badInJson.IsomerEnergyKeV = 127.3;
    var badLevelJson = JsonSerializer.Deserialize<NuclideDefinition>(JsonSerializer.Serialize(inIso))!;
    badLevelJson.IsomerEnergyKeV = 0.0;
    var badFloatJson = JsonSerializer.Deserialize<NuclideDefinition>(JsonSerializer.Serialize(paIso))!;
    badFloatJson.FloatLevelBase = null;
    foreach (var (label, badNuclide) in new[] { ("mismatched 127.3 keV", badInJson), ("isomer_level without energy", badLevelJson), ("Pa234m missing +X", badFloatJson) })
    {
        bool rejectedBad = false;
        try { await service.RunSimulationAsync(For(badNuclide, 50)); }
        catch (InvalidOperationException) { rejectedBad = true; }
        Require(rejectedBad, $"Native worker silently accepted invalid isomer ({label}) instead of failing loudly");
    }
    Console.WriteLine("PASS all 6 isomers (In116m, Te123m, Kr81m, Tc99m, Ag110m, Pa234m): native decays, PrimaryNuclideHistories, FEPE, and fail-fast validation.");
}
Console.WriteLine("PASS timing selection, historical migration, snapshots and continuation identity.");

static NuclideDefinition Nuclide(string id, int z, int a, double halfLife) => new()
{ Id = id, Name = id, Z = z, A = a, SourceType = NuclideSourceType.RadioactiveIon, HalfLifeSeconds = halfLife };
static SimulationConfig For(NuclideDefinition nuclide, long events = 1000) => new()
{ Nuclide = nuclide, Source = nuclide.Id, TotalEvents = events, Threads = 1, Channels = 4096, MaxEnergyKeV = 4000, Seed = 24680 };
// Geant4 names excited states Po214[...]; their prompt IT decays are not ground-state Po-214 alpha decays.
static long Count(Dictionary<string, long> values, string groundState) => values.GetValueOrDefault(groundState);
static double Mean(McaSpectrum spectrum) => spectrum.RawCounts.Select((n, i) => n * (i + .5) * spectrum.KeVPerChannel).Sum() / spectrum.RawCounts.Sum();
static void Fraction(McaSpectrum spectrum, string isotope, double halfLife, double window)
{
    var diagnostics = spectrum.Metadata.TimingDiagnostics!;
    long accepted = Count(diagnostics.DescendantDecays, isotope), late = Count(diagnostics.LateDecays, isotope);
    long total = accepted + late;
    double probability = 1 - Math.Exp(-Math.Log(2) * window / halfLife);
    Require(total > 6000 && accepted > 0 && late > 0 &&
        Math.Abs(accepted - total * probability) < 6 * Math.Sqrt(total * probability * (1 - probability)),
        $"Sampled {isotope} time distribution: {accepted}/{total}, expected {probability:P3}");
    Require(diagnostics.MaximumAcceptedDecayTimeSeconds < window && diagnostics.MaximumScoredTimeSeconds < window,
        "Accepted decay/scoring time exceeds the configured half-open window");
    Console.WriteLine($"PASS {isotope}: {accepted}/{total} in-window decays ({accepted / (double)total:P3}); exponential expectation {probability:P3}.");
}
static void Require(bool value, string message) { if (!value) throw new Exception(message); }
