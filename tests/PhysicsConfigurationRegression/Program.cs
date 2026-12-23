using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
void Reject(Action action, string message) { try { action(); } catch (ArgumentException) { return; } throw new Exception(message); }
const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
var defaults = PhysicsConfiguration.Default;
defaults.Validate();
Require(defaults.Constructor == EmConstructor.StandardOption4 && defaults.GammaCutMm == .1 && defaults.ElectronCutMm == .1 && defaults.PositronCutMm == .1, "Baseline changed");
foreach (var constructor in Enum.GetValues<EmConstructor>())
{
    var p = defaults with { Constructor = constructor };
    p.Validate();
    Require(JsonSerializer.Deserialize<PhysicsConfiguration>(JsonSerializer.Serialize(p)) == p, "Configuration JSON round trip");
}
foreach (double v in new[] { 0, -1, double.Epsilon, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1001 })
    foreach (var p in new[] { defaults with { GammaCutMm = v }, defaults with { ElectronCutMm = v }, defaults with { PositronCutMm = v } })
        Reject(p.Validate, "Invalid range cut accepted");
Reject((defaults with { Constructor = (EmConstructor)99 }).Validate, "Unknown constructor accepted");
Reject((defaults with { Rayleigh = (ProcessOverride)99 }).Validate, "Unknown override accepted");
Reject((defaults with { Constructor = EmConstructor.StandardOption1, Rayleigh = ProcessOverride.Enabled }).Validate, "Unsupported Rayleigh accepted");
Reject((defaults with { Fluorescence = ProcessOverride.Disabled, Auger = ProcessOverride.Enabled }).Validate, "Ineffective Auger accepted");
var vm = new MainViewModel();
Require(vm.Physics == defaults, "Opening settings changed physics");
foreach (var property in new[] { nameof(vm.IsRunning), nameof(vm.IsContinuousAcquiring), nameof(vm.IsTracingTrajectories) })
{
    typeof(MainViewModel).GetProperty(property)!.SetValue(vm, true);
    bool blocked = false;
    try { vm.Physics = defaults with { GammaCutMm = .2 }; } catch (InvalidOperationException) { blocked = true; }
    Require(blocked && vm.Physics == defaults, "Physics editing not frozen: " + property);
    typeof(MainViewModel).GetProperty(property)!.SetValue(vm, false);
}
vm.Physics = defaults with { GammaCutMm = .2 };
Require(vm.CreateSimulationConfig().Physics == vm.Physics, "VM config lost physics");
vm.ResetPhysicsDefaults(); Require(vm.Physics == defaults, "Reset failed");
McaSpectrum Synthetic(PhysicsConfiguration p) => new(new SimulationResult {
    Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 1000, Physics = new PhysicsProvenance { Requested = p, Effective = new() { Geant4Version = "test" } } },
    EdepRaw = new long[64]
}, 0, 0, 0);
var old = Synthetic(defaults);
Reject(() => old.Accumulate(Synthetic(defaults with { GammaCutMm = .2 })), "Mixed physics accumulated");
typeof(MainViewModel).GetProperty(nameof(vm.CurrentSpectrum))!.SetValue(vm, old);
var original = old.Metadata.Physics;
var proposed = vm.CreateConfigurationWorkingCopy();
proposed.Physics = defaults with { Constructor = EmConstructor.Penelope };
Require(vm.PreviewDirectPhysicsChange(proposed.Physics) is { MarksSpectrumStale: true, ClearsSpectrum: false } &&
    vm.PrepareConfiguration(proposed).Impact is { ClearsSpectrum: true, MarksSpectrumStale: false } &&
    ReferenceEquals(vm.CurrentSpectrum, old) && old.Metadata.Physics == original,
    "Preview must distinguish direct physics invalidation from a transactional clear and preserve applied provenance");
vm.Physics = defaults with { Constructor = EmConstructor.Penelope };
Require(ReferenceEquals(old, vm.CurrentSpectrum) && vm.IsSpectrumStale && !vm.CanContinue && old.Metadata.Physics == original, "Physics edit changed old spectrum or allowed continuation");
Require(vm.GenerateSpectrumCsv().Contains("Standard EM Option 4"), "Export used GUI physics instead of spectrum provenance");
Require(JsonSerializer.Deserialize<SpectrumMetadata>(JsonSerializer.Serialize(old.Metadata))!.Physics == original, "Metadata persistence failed");
Require(defaults.CorrelatedGamma && !defaults.IsExperimental, "Default CorrelatedGamma must be true and non-experimental");
var offCorr = defaults with { CorrelatedGamma = false };
Require(offCorr.IsExperimental && JsonSerializer.Deserialize<PhysicsConfiguration>(JsonSerializer.Serialize(offCorr)) == offCorr,
    "CorrelatedGamma=false must mark configuration experimental and round-trip via JSON");
const string legacyProvenanceJson = """
{"requested":{"constructor":"standard_option4","gammaCutMm":0.1,"electronCutMm":0.1,"positronCutMm":0.1,"fluorescence":"default","auger":"default","rayleigh":"default","bremsstrahlung":"default"},"effective":{"geant4Version":"Geant4 version Name: geant4-11-04-patch-03","constructorName":"G4EmStandard_opt4","gammaCutMm":0.1,"electronCutMm":0.1,"positronCutMm":0.1,"fluorescence":true,"augerParameter":true,"auger":true,"deexcitationIgnoreCut":true,"rayleigh":true,"electronBremsstrahlung":true,"positronBremsstrahlung":true,"gammaGeneralProcess":true}}
""";
var legacyProvenance = JsonSerializer.Deserialize<PhysicsProvenance>(legacyProvenanceJson)!;
Require(legacyProvenance.Effective.CorrelatedGamma == null,
    "Historical provenance without correlatedGamma must NOT falsely claim effective.correlatedGamma == true");
Require(legacyProvenance.Summary.Contains("unrecorded") && !legacyProvenance.Summary.Contains("correlatedGamma=true"),
    "Historical provenance summary must explicitly report unrecorded historical correlation");
var legacySpectrum = new McaSpectrum(new SimulationResult
{
    Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 1000, Physics = legacyProvenance },
    EdepRaw = new long[64]
}, 0, 0, 0);
var legacyVm = new MainViewModel();
typeof(MainViewModel).GetProperty(nameof(legacyVm.CurrentSpectrum))!.SetValue(legacyVm, legacySpectrum);
Require(legacyVm.IsSpectrumStale && !legacyVm.CanContinue,
    "Historical spectrum recorded without correlatedGamma provenance must be marked stale when correlatedGamma=true");

var stream = new MainViewModel();
typeof(MainViewModel).GetProperty(nameof(vm.CurrentSpectrum))!.SetValue(stream, old);
var queue = typeof(MainViewModel).GetField("_incomingBatchQueue", Private)!.GetValue(stream)!;
var itemType = typeof(MainViewModel).GetNestedType("QueuedBatchItem", BindingFlags.NonPublic)!;
queue.GetType().GetMethod("Enqueue")!.Invoke(queue, new[] { Activator.CreateInstance(itemType, new object?[] { Synthetic(defaults with { GammaCutMm = .2 }), null }) });
bool mixedStreamRejected = false;
try { typeof(MainViewModel).GetMethod("DrainStreamTick", Private)!.Invoke(stream, new object[] { .033 }); }
catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException) { mixedStreamRejected = true; }
Require(mixedStreamRejected && old.TotalSimulatedHistories == 0, "Continuous consumer mixed physics before rejecting the batch");

Console.WriteLine("PASS managed validation, serialization, immutable provenance, settings freeze, stale spectrum and reporting.");
if (!args.Contains("--native")) return;

using var service = new Geant4SimulationService();
var fixtureDirectory = Directory.CreateTempSubdirectory("gamma-physics-regression-");
async Task<(int Code, string Error, SimulationResult? Result)> NativeJson(string? configuration, params string[] cliArguments)
{
    var engine = service.DiscoverEngine();
    string configPath = Path.Combine(fixtureDirectory.FullName, "fixture.json");
    string outputPath = Path.Combine(fixtureDirectory.FullName, "spectrum.json");
    if (configuration != null)
    {
        var root = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(configuration)!;
        root["output"] = JsonSerializer.SerializeToElement(outputPath);
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(root));
    }
    if (File.Exists(outputPath)) File.Delete(outputPath);
    var psi = new ProcessStartInfo(engine.WorkerExePath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = engine.EngineDir };
    if (configuration != null) { psi.ArgumentList.Add("--config"); psi.ArgumentList.Add(configPath); }
    foreach (string argument in cliArguments) psi.ArgumentList.Add(argument);
    psi.ArgumentList.Add("--output"); psi.ArgumentList.Add(outputPath);
    typeof(Geant4SimulationService).GetMethod("ConfigureGeant4Environment", BindingFlags.Static | BindingFlags.NonPublic,
        null, new[] { typeof(System.Collections.Generic.IDictionary<string, string?>), typeof(EngineEnvironment) }, null)!
        .Invoke(null, new object[] { psi.Environment, engine });
    using var process = Process.Start(psi)!;
    var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    string error = await stderr; _ = await stdout;
    return (process.ExitCode, error, File.Exists(outputPath) ? JsonSerializer.Deserialize<SimulationResult>(await File.ReadAllTextAsync(outputPath)) : null);
}
// Exercise the executable's CLI, including replacement of a loaded metastable inventory.
string priorSource = JsonSerializer.Serialize(new
{
    source = new
    {
        source_mode = "radioactive_decay", type = "ion", isotope = "In116m", z = 49, a = 116,
        isomer_level = 1, isomer_energy_kev = 127.267, evolve_activity = true,
        source_model_version = SourceModel.Version, source_signature = new string('A', 64),
        timing_policy = DecayTiming.LegacyPolicy,
        nuclides = new[] { new { name = "In116m", z = 49, a = 116, isomer_level = 1, isomer_energy_kev = 127.267 } }
    }
});
foreach (string? configuration in new string?[] { null, priorSource })
foreach (string source in new[] { "mono", "cs137", "cascade", "Cs137", "co60", "Co60" })
{
    var run = await NativeJson(configuration, "--source", source, "--energy", "100", "--events", "128",
        "--threads", "1", "--seed", "4321", "--max-trajectories", "0");
    Require(run.Code == 0 && run.Result != null, $"CLI source {source} failed: {run.Error}");
    var metadata = run.Result!.Metadata;
    Require(metadata.SourceSignature == "", "CLI override retained another source's signature");
    if (source == "mono")
    {
        Require(metadata.Source == "mono" && metadata.PrimaryNuclideHistories.Count == 0 &&
            metadata.PrimaryPhotonHistories is { Count: 1 } photons && photons[0].EnergyKeV == 100 && photons[0].Histories == 128,
            "CLI mono must generate exactly one requested-energy photon per history");
    }
    else
    {
        string expected = source.Equals("cs137", StringComparison.OrdinalIgnoreCase) ? "Cs137" : "Co60";
        Require(metadata.Source == expected && metadata.PrimaryNuclideHistories.Count == 1 &&
            metadata.PrimaryNuclideHistories.GetValueOrDefault(expected) == 128 &&
            metadata.PrimaryPhotonHistories is { Count: 0 },
            $"CLI {source} must generate the requested ground-state radioactive ion");
    }
}
var energyFirst = await NativeJson(null, "--energy", "250", "--source", "mono", "--events", "16", "--threads", "1");
Require(energyFirst.Code == 0 && energyFirst.Result?.Metadata.PrimaryPhotonHistories is { Count: 1 } earlierEnergy &&
    earlierEnergy[0].EnergyKeV == 250 && earlierEnergy[0].Histories == 16, "CLI --energy must work before --source");
foreach (string invalidEnergy in new[] { "0", "-1", "NaN", "inf" })
{
    var invalid = await NativeJson(null, "--source", "mono", "--energy", invalidEnergy);
    Require(invalid.Code != 0 && invalid.Result == null && invalid.Error.Contains("positive and finite"), "Invalid CLI photon energy accepted");
}
var unknownSource = await NativeJson(null, "--source", "unknown");
Require(unknownSource.Code != 0 && unknownSource.Result == null && unknownSource.Error.Contains("Unsupported --source"), "Unknown CLI source silently accepted");
var localCs137 = await NativeJson("""{"source":{"source_mode":"radioactive_decay","type":"ion","timing_policy":"local_decay_block_v1"}}""", "--source", "cs137");
Require(localCs137.Code != 0 && localCs137.Result == null && localCs137.Error.Contains("legacy timing"), "CLI bypassed Cs-137 timing compatibility");
var photonDiagnostic = await NativeJson("""{"source":{"source_mode":"radioactive_decay","type":"ion","timing_policy":"local_decay_block_v1","record_decay_photons":true}}""", "--source", "mono");
Require(photonDiagnostic.Code != 0 && photonDiagnostic.Result == null && photonDiagnostic.Error.Contains("Decay-photon diagnostics"), "CLI accepted radioactive diagnostics for a photon source");
Console.WriteLine("PASS native CLI photon/ion identities, source replacement, provenance and validation.");
var legacy = await NativeJson("""
{"run":{"events":20000,"threads":1,"seed":4321},"source":{"source_mode":"discrete_lines","type":"discrete","energy_kev":60},"record_trajectories":{"enabled":false,"max_events":0}}
""");
Require(legacy.Code == 0 && legacy.Result != null, "Native baseline fixture failed: " + legacy.Error);
var legacyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(",", legacy.Result!.EdepRaw))));
Require(legacyHash == "1F81B90438CB1E55607CD25030630F82F4D16D2C87541C7DA86DD6FE0D58654E", "Default differs from measured pre-change 11.4.3 histogram");
foreach (string invalid in new[] { "{\"constructor\":\"unknown\"}", "{\"gammaCutMm\":-1}", "{\"electronCutMm\":\"NaN\"}", "{\"constructor\":\"standard_option2\",\"rayleigh\":\"enabled\"}", "{\"fluorescence\":\"disabled\",\"auger\":\"enabled\"}", "{\"correlatedGamma\":\"true\"}", "{\"correlatedGamma\":1}", "{\"unimplemented\":true}" })
{
    var bad = await NativeJson("{\"physics\":" + invalid + "}");
    Require(bad.Code != 0 && bad.Result == null && bad.Error.Contains("ERROR"), "Native invalid physics fell back or was silently accepted: " + invalid);
}
var fakeCheckpoint = Path.Combine(fixtureDirectory.FullName, "foreign.rndm");
await File.WriteAllTextAsync(fakeCheckpoint, "not a valid random-engine state");
await File.WriteAllTextAsync(fakeCheckpoint + ".physics.json", JsonSerializer.Serialize(new PhysicsProvenance { Requested = defaults, Effective = new() { Geant4Version = "foreign version" } }));
var foreign = await NativeJson(JsonSerializer.Serialize(new { run = new { restore_engine_status = fakeCheckpoint } }));
Require(foreign.Code != 0 && foreign.Result == null && foreign.Error.Contains("Geant4 version is incompatible"), "Native accepted a checkpoint from another Geant4 version");
string currentG4Version = (await NativeJson("""{"run":{"events":1,"threads":1}}""")).Result!.Metadata.Physics!.Effective.Geant4Version;
await File.WriteAllTextAsync(fakeCheckpoint + ".physics.json", legacyProvenanceJson.Replace("Geant4 version Name: geant4-11-04-patch-03", currentG4Version));
await File.WriteAllTextAsync(fakeCheckpoint + ".source.json", "\"\"");
foreach (bool reqCorr in new[] { true, false })
{
    var legacyRestore = await NativeJson(JsonSerializer.Serialize(new { physics = new { correlatedGamma = reqCorr }, run = new { restore_engine_status = fakeCheckpoint } }));
    Require(legacyRestore.Code != 0 && legacyRestore.Result == null && legacyRestore.Error.Contains("correlatedGamma"),
        $"Native must reject historical checkpoint lacking correlatedGamma provenance (requested={reqCorr})");
    bool svcRejected = false;
    try
    {
        var checkMethod = typeof(Geant4SimulationService).GetMethod("ValidateCheckpointPhysics", Private)!;
        checkMethod.Invoke(service, new object?[] { fakeCheckpoint, defaults with { CorrelatedGamma = reqCorr }, null });
    }
    catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { svcRejected = true; }
    Require(svcRejected, $"Managed service must reject historical checkpoint lacking correlatedGamma provenance (requested={reqCorr})");
}
fixtureDirectory.Delete(true);
Console.WriteLine("PASS measured pre-change histogram identity and native validation without fallback.");
int Pid() => ((Process)typeof(Geant4SimulationService).GetField("_daemonProcess", Private)!.GetValue(service)!).Id;
SimulationConfig Config(PhysicsConfiguration physics, long events = 1000, double energy = 60, bool tracks = false) => new() {
    Physics = physics, Threads = 1, TotalEvents = events, Channels = 2048, MaxEnergyKeV = energy > 1000 ? 4000 : 100,
    Seed = 4321, EmissionMode = SourceEmissionMode.DiscreteLines, MonoEnergyKeV = energy,
    DiscreteLines = new() { new() { EnergyKeV = energy, Intensity = 1 } },
    RecordTrajectories = tracks, MaxRecordedTrajectories = tracks ? (int)events : 0,
    // Transport assertions use RawCounts; use a valid constant 1 keV response for managed validation.
    ResolutionCoeffA = .001, ResolutionCoeffB = 0, ResolutionCoeffC = 0
};
var first = await service.RunSimulationAsync(Config(defaults));
var e = first.Metadata.Physics!.Effective;
Require(e.Geant4Version.Contains("11-04-patch-03") && e.Fluorescence && e.Auger && e.AugerParameter && e.DeexcitationIgnoreCut && e.Rayleigh && e.ElectronBremsstrahlung && e.PositronBremsstrahlung && e.GammaGeneralProcess && e.CorrelatedGamma == true && e.MaxTwoJ >= 8 && first.Metadata.Physics.ConstructorDefaults?.CorrelatedGamma == false, "Native baseline differs");
int firstPid = Pid();
var repeat = await service.RunSimulationAsync(Config(defaults));
Require(Pid() == firstPid && first.RawCounts.SequenceEqual(repeat.RawCounts), "Same config reuse or determinism failed");
var corrOffRun = await service.RunSimulationAsync(Config(defaults with { CorrelatedGamma = false }));
Require(Pid() != firstPid && corrOffRun.Metadata.Physics!.Effective.CorrelatedGamma == false && corrOffRun.Metadata.Physics.ConstructorDefaults?.CorrelatedGamma == false,
    "Disabling CorrelatedGamma must recycle worker and report effective.correlatedGamma=false");
int corrOffPid = Pid();
var corrRestoredRun = await service.RunSimulationAsync(Config(defaults));
Require(Pid() != corrOffPid && corrRestoredRun.Metadata.Physics!.Effective.CorrelatedGamma == true && corrRestoredRun.RawCounts.SequenceEqual(first.RawCounts),
    "Restoring CorrelatedGamma=true must recycle worker cleanly");
foreach (var constructor in Enum.GetValues<EmConstructor>())
{
    var p = defaults with { Constructor = constructor };
    var spectrum = await service.RunSimulationAsync(Config(p));
    var effective = spectrum.Metadata.Physics!.Effective;
    var resolved = spectrum.Metadata.Physics.ConstructorDefaults!;
    bool low = constructor is not (EmConstructor.StandardOption1 or EmConstructor.StandardOption2);
    Require(spectrum.Metadata.Physics.Requested == p && effective.Fluorescence && effective.Rayleigh == low && effective.Auger && effective.AugerParameter && effective.DeexcitationIgnoreCut, "Constructor defaults wrong: " + constructor);
    Require(effective.ConstructorName == p.NativeConstructorName, "Native constructor identity aliased: " + constructor);
    Require(resolved.Fluorescence && resolved.Auger && resolved.DeexcitationIgnoreCut && resolved.Rayleigh == low && resolved.ElectronBremsstrahlung && resolved.PositronBremsstrahlung, "Resolved constructor defaults missing: " + constructor);
    int pid = Pid();
    var off = p with { Fluorescence = ProcessOverride.Disabled, Auger = ProcessOverride.Disabled, Rayleigh = ProcessOverride.Disabled, Bremsstrahlung = ProcessOverride.Disabled, GammaCutMm = .2, ElectronCutMm = .3, PositronCutMm = .4 };
    var disabled = await service.RunSimulationAsync(Config(off, tracks: true));
    var d = disabled.Metadata.Physics!.Effective;
    Require(Pid() != pid && !d.Fluorescence && !d.AugerParameter && !d.Auger && !d.Rayleigh && !d.ElectronBremsstrahlung && !d.PositronBremsstrahlung && d.DeexcitationIgnoreCut && d.GammaCutMm == .2 && d.ElectronCutMm == .3 && d.PositronCutMm == .4, "Native overrides/cuts not applied: " + constructor);
    Require(disabled.Metadata.Physics.ConstructorDefaults == resolved, "Override changed constructor-default provenance: " + constructor);
    int offPid = Pid();
    var restored = await service.RunSimulationAsync(Config(p));
    Require(Pid() != offPid && restored.Metadata.Physics == spectrum.Metadata.Physics && restored.RawCounts.SequenceEqual(spectrum.RawCounts), "Override leaked after restart: " + constructor);
    var enabled = p with { Fluorescence = ProcessOverride.Enabled, Auger = ProcessOverride.Enabled, Bremsstrahlung = ProcessOverride.Enabled, Rayleigh = low ? ProcessOverride.Enabled : ProcessOverride.ConstructorDefault };
    var on = (await service.RunSimulationAsync(Config(enabled))).Metadata.Physics!.Effective;
    Require(on.Fluorescence && on.Auger && on.ElectronBremsstrahlung && on.PositronBremsstrahlung && on.Rayleigh == low, "Native enabled flags failed: " + constructor);
    Console.WriteLine($"PASS native {constructor}: defaults, explicit disable/enable, cuts, restart and restoration.");
}

var fluorescenceOnlyOff = await service.RunSimulationAsync(Config(defaults with { Fluorescence = ProcessOverride.Disabled }));
var relaxationOff = fluorescenceOnlyOff.Metadata.Physics!.Effective;
Require(!relaxationOff.Fluorescence && !relaxationOff.Auger && relaxationOff.AugerParameter && relaxationOff.DeexcitationIgnoreCut, "Fluorescence override changed cut policy or misreported Auger activity");

var checkpoint = Path.Combine(Path.GetTempPath(), $"physics-{Guid.NewGuid():N}.rndm");
try
{
    var save = Config(defaults); save.SaveEngineStatusPath = checkpoint;
    await service.RunSimulationAsync(save);
    Require(File.Exists(checkpoint + ".physics.json"), "Checkpoint provenance missing");
    var restore = Config(defaults); restore.RestoreEngineStatusPath = checkpoint;
    await service.RunSimulationAsync(restore);
    var mismatch = Config(defaults with { GammaCutMm = .2 }); mismatch.RestoreEngineStatusPath = checkpoint;
    bool rejected = false;
    try { await service.RunSimulationAsync(mismatch); } catch (InvalidOperationException) { rejected = true; }
    Require(rejected, "Checkpoint reused with changed physics");
    File.Delete(checkpoint + ".physics.json");
    rejected = false;
    try { await service.RunSimulationAsync(restore); } catch (InvalidOperationException) { rejected = true; }
    Require(rejected, "Unknown checkpoint physics accepted");
}
finally { File.Delete(checkpoint); File.Delete(checkpoint + ".physics.json"); }

var concurrent = Config(defaults, 1000000);
using (var cancellation = new CancellationTokenSource())
{
    var running = service.RunSimulationAsync(concurrent, cancellation.Token);
    bool rejected = false;
    try { await service.RunSimulationAsync(Config(defaults with { GammaCutMm = .2 })); } catch (InvalidOperationException) { rejected = true; }
    cancellation.Cancel();
    try { await running; } catch (OperationCanceledException) { }
    Require(rejected, "Service allowed physics replacement during an active acquisition");
}

var disabledPhysics = defaults with { Rayleigh = ProcessOverride.Disabled, Bremsstrahlung = ProcessOverride.Disabled, Auger = ProcessOverride.Disabled };
var beforeGeometry = await service.RunSimulationAsync(Config(disabledPhysics));
var geometry = Config(disabledPhysics); geometry.DetectorMaterial = "G4_Ge"; geometry.DetectorDensityGcm3 = 5.323;
int geometryPid = Pid();
var afterGeometry = await service.RunSimulationAsync(geometry);
Require(Pid() == geometryPid && afterGeometry.Metadata.Physics == beforeGeometry.Metadata.Physics, "Geometry/material reinitialization lost physics overrides");
var multiThread = Config(disabledPhysics, 2000, 3000, tracks: true); multiThread.Threads = 2;
var multiResult = await service.RunSimulationAsync(multiThread);
Require(!multiResult.Metadata.Physics!.Effective.Rayleigh && !multiResult.Metadata.Physics.Effective.ElectronBremsstrahlung &&
    !multiResult.Trajectories!.SelectMany(t => t.Tracks).SelectMany(t => t.Steps).Any(s => s.Process is "eBrem" or "Rayl"), "Overrides failed in multi-thread workers");

using (var warm = new Geant4SimulationService())
{
    warm.StartBackgroundWarmup();
    var p = defaults with { Constructor = EmConstructor.Penelope, GammaCutMm = .25 };
    var result = await warm.RunSimulationAsync(Config(p));
    Require(result.Metadata.Physics!.Requested == p && result.Metadata.Physics.Effective.GammaCutMm == .25, "Warmup physics leaked");
}

var live = new MainViewModel { Threads = 1, SelectedEmissionMode = SourceEmissionMode.DiscreteLines, SelectedPlaybackRate = "Uncapped", TotalEvents = 1000 };
async Task Acquire(PhysicsConfiguration p)
{
    live.Physics = p;
    var acquisition = live.ToggleContinuousAcquisitionAsync();
    try {
        var timeout = Stopwatch.StartNew();
        while (live.CurrentSpectrum?.Metadata.Physics?.Requested != p || live.CurrentSpectrum.TotalSimulatedHistories == 0) {
            if (acquisition.IsCompleted || timeout.Elapsed > TimeSpan.FromSeconds(60)) throw new Exception("Continuous startup failed: " + live.StatusText);
            await Task.Delay(10);
        }
        bool blocked = false;
        try { live.Physics = defaults with { GammaCutMm = .7 }; } catch (InvalidOperationException) { blocked = true; }
        Require(blocked, "Live edit was accepted");
    } finally { live.StopSimulation(); await acquisition; }
    Require(live.CurrentSpectrum!.Metadata.Physics!.Requested == p, "Continuous mixed physics");
}
try { await Acquire(defaults); await Acquire(defaults with { Constructor = EmConstructor.Livermore, Rayleigh = ProcessOverride.Disabled }); }
finally { ((Geant4SimulationService)typeof(MainViewModel).GetField("_simulationService", Private)!.GetValue(live)!).Dispose(); }
Console.WriteLine("PASS native background warmup and continuous stop/change/restart.");
// Co-60 4+ -> 2+ -> 0+ angular correlation W(theta) verification via real MT g4_worker_nai runs (correlatedGamma=true vs false)
{
    var co60 = RadionuclideLibrary.GetById("Co60")!;
    int mtThreads = Math.Clamp(Environment.ProcessorCount, 2, 4);
    SimulationConfig Co60CorrConfig(bool correlated)
    {
        var cfg = new SimulationConfig
        {
            Nuclide = co60,
            Source = co60.Id,
            Physics = defaults with { CorrelatedGamma = correlated },
            TotalEvents = 30000,
            Threads = mtThreads,
            Channels = 4096,
            MaxEnergyKeV = 4000,
            Seed = 4321,
            DetectorRadiusMm = 25.4,
            DetectorLengthMm = 50.8,
            StandoffDistanceMm = 50.0,
            SourceDiskRadiusMm = 0.0,
            RecordTrajectories = true,
            MaxRecordedTrajectories = 30000,
            ResolutionCoeffA = .001, ResolutionCoeffB = 0, ResolutionCoeffC = 0
        };
        cfg.Encapsulation.Enabled = false;
        return cfg;
    }
    (long Pairs, long Axial, long Perp) MeasureCorrelation(McaSpectrum res)
    {
        long pairs = 0, axial = 0, perp = 0;
        foreach (var evt in res.Trajectories ?? Enumerable.Empty<EventTrajectory>())
        {
            TrackTrajectory? g1 = null, g2 = null;
            foreach (var trk in evt.Tracks)
            {
                if (trk.Particle != "gamma" || trk.Steps.Count < 2) continue;
                if (trk.InitialEnergyKeV is > 1170.0 and < 1176.0 && g1 == null) g1 = trk;
                else if (trk.InitialEnergyKeV is > 1329.0 and < 1335.0 && g2 == null) g2 = trk;
            }
            if (g1 == null || g2 == null) continue;
            var u1 = (x: g1.Steps[1].X - g1.Steps[0].X, y: g1.Steps[1].Y - g1.Steps[0].Y, z: g1.Steps[1].Z - g1.Steps[0].Z);
            var u2 = (x: g2.Steps[1].X - g2.Steps[0].X, y: g2.Steps[1].Y - g2.Steps[0].Y, z: g2.Steps[1].Z - g2.Steps[0].Z);
            double n1 = Math.Sqrt(u1.x * u1.x + u1.y * u1.y + u1.z * u1.z);
            double n2 = Math.Sqrt(u2.x * u2.x + u2.y * u2.y + u2.z * u2.z);
            if (n1 <= 1e-6 || n2 <= 1e-6) continue;
            double absCos = Math.Abs((u1.x * u2.x + u1.y * u2.y + u1.z * u2.z) / (n1 * n2));
            pairs++;
            if (absCos > 0.7) axial++;
            else if (absCos < 0.3) perp++;
        }
        return (pairs, axial, perp);
    }

    var onRes = await service.RunSimulationAsync(Co60CorrConfig(true));
    var offRes = await service.RunSimulationAsync(Co60CorrConfig(false));
    Require(onRes.Metadata.Physics!.Effective.CorrelatedGamma == true && offRes.Metadata.Physics!.Effective.CorrelatedGamma == false,
        "Co-60 native runs did not report expected effective.correlatedGamma states");
    var onStats = MeasureCorrelation(onRes);
    var offStats = MeasureCorrelation(offRes);
    double onRatio = (double)onStats.Axial / Math.Max(1, onStats.Perp);
    double offRatio = (double)offStats.Axial / Math.Max(1, offStats.Perp);
    double zOn = (onStats.Axial - onStats.Perp) / Math.Sqrt(Math.Max(1.0, onStats.Axial + onStats.Perp));
    double zOff = (offStats.Axial - offStats.Perp) / Math.Sqrt(Math.Max(1.0, offStats.Axial + offStats.Perp));
    Console.WriteLine($"CO60 W(theta) MT ({mtThreads}T): correlated={onStats.Axial}/{onStats.Perp} (pairs={onStats.Pairs}, ratio={onRatio:F4}, z={zOn:F2}); isotropic={offStats.Axial}/{offStats.Perp} (pairs={offStats.Pairs}, ratio={offRatio:F4}, z={zOff:F2})");
    Require(onStats.Pairs > 25000 && onRatio > 1.06 && zOn > 4.5,
        $"Co-60 correlatedGamma=true did not exhibit 4+ -> 2+ -> 0+ anisotropy (ratio={onRatio:F4}, z={zOn:F2})");
    Require(offStats.Pairs > 25000 && Math.Abs(zOff) < 3.0 && onRatio > offRatio + 0.05,
        $"Co-60 correlatedGamma=false control did not match isotropic emission vs correlated (on={onRatio:F4}, off={offRatio:F4}, zOff={zOff:F2})");
}

if (args.Contains("--skip-benchmarks")) { Console.WriteLine("PASS all physics configuration native regressions (benchmarks skipped)."); return; }

// Feature-specific photon fixtures: NaI photoelectric fluorescence at 60 keV,
// low-energy coherent scattering, and bremsstrahlung from transported 3 MeV photo/Compton electrons.
foreach (var (label, energy, changed) in new[] {
    ("fluorescence", 60.0, defaults with { Fluorescence = ProcessOverride.Disabled, Auger = ProcessOverride.Disabled }),
    ("coherent", 30.0, defaults with { Rayleigh = ProcessOverride.Disabled }),
    ("bremsstrahlung", 3000.0, defaults with { Bremsstrahlung = ProcessOverride.Disabled }) })
{
    const int events = 100000;
    var baseline = await service.RunSimulationAsync(Config(defaults, events, energy));
    var variation = await service.RunSimulationAsync(Config(changed, events, energy));
    var trace = await service.RunSimulationAsync(Config(defaults, 2000, energy, tracks: true));
    var traceOff = await service.RunSimulationAsync(Config(changed, 2000, energy, tracks: true));
    var steps = trace.Trajectories!.SelectMany(t => t.Tracks).SelectMany(t => t.Steps).ToList();
    var offSteps = traceOff.Trajectories!.SelectMany(t => t.Tracks).SelectMany(t => t.Steps).ToList();
    string process = label == "coherent" ? "Rayl" : "eBrem";
    if (label != "fluorescence") {
        Require(steps.Any(s => s.Process == process) && !offSteps.Any(s => s.Process == process), "Fixture did not exercise switch: " + label);
    } else {
        long Escape(McaSpectrum s) => s.RawCounts.Select((n, i) => (n, energy: i * s.KeVPerChannel)).Where(x => x.energy > 25 && x.energy < 35).Sum(x => x.n);
        double diff = Escape(baseline) - Escape(variation);
        Require(diff > 5 * Math.Sqrt(Escape(baseline) + Escape(variation) + 1), "Fluorescence escape comparison not significant");
        Console.WriteLine($"Fluorescence escape region 25–35 keV: {Escape(baseline)}/{Escape(variation)} counts; difference / sqrt(sum) = {diff / Math.Sqrt(Escape(baseline) + Escape(variation)):F2}.");
    }
    long l1 = baseline.RawCounts.Zip(variation.RawCounts).Sum(x => Math.Abs(x.First - x.Second));
    Console.WriteLine($"BENCH {label}: {events} histories, 1 thread, seed 4321, {energy} keV photons, NaI 76.2x76.2 mm, cuts 0.1 mm; native seconds baseline={baseline.Metadata.ElapsedSeconds:F4}, override={variation.Metadata.ElapsedSeconds:F4}; hits={baseline.RawCounts.Sum()}/{variation.RawCounts.Sum()}, histogram L1={l1}; trace {process} steps={steps.Count(s => s.Process == process)}/{offSteps.Count(s => s.Process == process)}");
}
var augerOn = await service.RunSimulationAsync(Config(defaults, 2000, 60, tracks: true));
var augerOff = await service.RunSimulationAsync(Config(defaults with { Auger = ProcessOverride.Disabled }, 2000, 60, tracks: true));
int LowElectrons(McaSpectrum s) => s.Trajectories!.SelectMany(t => t.Tracks).Count(t => t.Particle == "e-" && t.InitialEnergyKeV < 5);
Require(LowElectrons(augerOn) > LowElectrons(augerOff) + 50, "Auger fixture did not change low-energy secondary electrons");
Console.WriteLine($"AUGER 2000 histories, 60 keV, electron tracks <5 keV enabled/disabled={LowElectrons(augerOn)}/{LowElectrons(augerOff)}");

var comparisonBaseline = await service.RunSimulationAsync(Config(defaults, 100000));
foreach (var constructor in Enum.GetValues<EmConstructor>())
{
    var times = new List<double>();
    McaSpectrum? sample = null;
    for (int trial = 0; trial < 3; trial++) {
        sample = await service.RunSimulationAsync(Config(defaults with { Constructor = constructor }, 100000));
        times.Add(sample.Metadata.ElapsedSeconds);
    }
    var ordered = times.Order().ToArray();
    long l1 = comparisonBaseline.RawCounts.Zip(sample!.RawCounts).Sum(x => Math.Abs(x.First - x.Second));
    Console.WriteLine($"CONSTRUCTOR {constructor}: 100000 histories, 60 keV, seed 4321, 1 thread, cuts 0.1 mm; native seconds median={ordered[1]:F4}, range={ordered[0]:F4}..{ordered[2]:F4}; hits={sample.RawCounts.Sum()}, baseline={comparisonBaseline.RawCounts.Sum()}, histogram L1={l1}");
}
Console.WriteLine("PASS all physics configuration native regressions and feature benchmarks.");
