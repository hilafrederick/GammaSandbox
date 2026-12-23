using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reflection;
using System.Diagnostics;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

var vm = new MainViewModel();
vm.ApplyCocktailPresetById("th232_eq_gamma_roots");
Require(vm.ActiveNuclides.Count == 3, "Thorium must select three physical roots");
Near(vm.TotalCocktailActivityKBq, 235.94, "Thorium root activity");
Near(vm.ActiveNuclides.Single(n => n.Nuclide.Id == "Tl208").ActivityKBq, 35.94, "Tl branch activity");
vm.CoolingTimeMinutes = 60;
var clock = vm.ActiveAcquisitionClock;
Near(clock.InitialRate, 235940, "Supporting Th inventory after one hour cooling", 1e-6);
var tl = vm.ActiveNuclides.Single(n => n.Nuclide.Id == "Tl208");
Require(tl.Nuclide.HalfLifeSeconds < 200 && tl.ActivityHalfLifeSeconds > 1e17,
    "Physical decay lifetime must remain separate from inventory evolution");
Near(tl.CurrentActivityKBq, 35.94, "Supported Tl after cooling");
var independentTl = new SourceNuclideItem(tl.Nuclide, 35.94);
independentTl.UpdateTiming(60, 60);
Require(independentTl.CurrentActivityKBq < .001, "Independent Tl must still deplete");
Near(clock.Duration(0, 10000) + clock.Duration(10000, 90000), clock.Duration(0, 100000), "Batch exposure equivalence");

var config = vm.CreateSimulationConfig(totalEvents: 12000, threads: 1);
Require(config.NuclideMixture.All(n => n.Support != null), "Run snapshots lost support provenance");
var signature = SourceModel.Signature(config);
config.TotalEvents = 3; config.Seed = 123; config.AcquisitionHistoryOffset = 100;
Require(SourceModel.Signature(config) == signature, "Batch size/seed/offset must not change source identity");
config.CoincidenceWindowSeconds *= 2;
Require(SourceModel.Signature(config) != signature, "Timing changes must change source identity");
var snapshot = vm.CreateConfigurationSnapshot();
var snapshotJson = JsonNode.Parse(JsonSerializer.Serialize(snapshot))!;
snapshotJson["SelectedCocktailPresetIndex"] = 4; // Stable ID must win over an obsolete positional index.
var roundTrip = snapshotJson.Deserialize<ExperimentSetupSnapshot>()!;
var rowRoundTrip = JsonSerializer.Deserialize<SourceNuclideItem>(JsonSerializer.Serialize(tl))!;
Require(rowRoundTrip.Support == tl.Support, "Direct source-row JSON persistence lost support");
vm.ApplyCocktailPresetById("environmental_mix");
vm.ApplyConfigurationSnapshot(roundTrip);
Require(vm.ActiveNuclides.All(n => n.Support == tl.Support), "Snapshot/persistence lost supported model");
Require(!vm.CreateConfigurationSnapshot().HasSpectrumAffectingChanges(snapshot), "Restored source must preserve simulation meaning");
Require(vm.SelectedCocktailPresetIndex == 2, "Stable preset ID must survive index changes");
snapshotJson.AsObject().Remove("SelectedCocktailPresetId");
snapshotJson["SelectedCocktailPresetIndex"] = 2;
int rootIndex = 0;
foreach (var root in snapshotJson["ActiveNuclides"]!.AsArray())
{
    root!.AsObject().Remove("Support");
    root["ActivityKBq"] = new[] { 20.0, 30.0, 15.0 }[rootIndex++];
}
var historical = new MainViewModel();
historical.ApplyConfigurationSnapshot(snapshotJson.Deserialize<ExperimentSetupSnapshot>()!);
Require(historical.SelectedCocktailPresetIndex == -1 && historical.ActiveNuclides.All(n => n.Support == null) &&
    historical.ActiveNuclides.Sum(n => n.ActivityKBq) == 65, "Legacy mixtures must retain their independent activities");

vm.SelectedNuclide = RadionuclideLibrary.GetById("U238_series")!;
Require(vm.ActiveNuclides.Select(n => n.Nuclide.Id).SequenceEqual(new[] { "Ra226", "Pb214", "Bi214" }),
    "U-series alias must select the explicitly scoped radium inventory");
Near(vm.TotalCocktailActivityKBq, 300 * Math.Pow(.5, 3600 / 5.049e10), "Supported radium activity after cooling", 1e-7);
vm.SelectedNuclide = RadionuclideLibrary.GetById("Th232_series")!;
Require(vm.ActiveNuclides.All(n => n.Support?.PresetId == "th232_eq_gamma_roots"), "Thorium alias routing");
bool rejected = false;
try { SourceModel.Validate(new SimulationConfig { Nuclide = RadionuclideLibrary.GetById("Th232_series")! }); }
catch (ArgumentException) { rejected = true; }
Require(rejected, "Direct service callers must not turn a series into a parent ion");

if (args.Contains("--native"))
{
    using var service = new Geant4SimulationService();
    await RejectNative(service, """{"source":{"source_mode":"radioactive_decay","isotope":"Th232_series","z":90,"a":232}}""", "Series aliases");
    await RejectNative(service, """{"source":{"source_model_version":999}}""", "Unsupported source model");
    await RejectNative(service, JsonSerializer.Serialize(new
    {
        source = new { source_model_version = 2, source_signature = new string('A', 64), source_mode = "radioactive_decay",
            evolve_activity = true, nuclides = new[] { new { name = "Tl208", z = 81, a = 208, activity_kBq = 35.94,
                activity_model = "supported_equilibrium", activity_half_life_s = 4.43e17 } } }
    }), "explicit parent");
    var earlyConfig = vm.CreateSimulationConfig(totalEvents: 12000, threads: 1);
    earlyConfig.Seed = 12345;
    var early = await service.RunSimulationAsync(earlyConfig);
    var lateConfig = vm.CreateSimulationConfig(totalEvents: 12000, threads: 1,
        acquisitionHistoryOffset: 849384000); // One hour of selected-root exposure.
    lateConfig.Seed = 12345;
    var late = await service.RunSimulationAsync(lateConfig);
    Require(early.Metadata.Source.Contains("Th-232 Equilibrium"), "Spectrum provenance must name its inventory, not the highlighted nuclide");
    var template = (McaSpectrum)typeof(MainViewModel).GetMethod("CreateEmptySpectrumTemplate", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(vm, new object[] { early })!;
    Require(template.Metadata.SourceSignature == early.Metadata.SourceSignature, "Continuous spectrum lost source provenance");
    template.Accumulate(early);
    Require(early.Metadata.SourceModelVersion == SourceModel.Version && early.Metadata.TransportPolicy == "full_transport" &&
        early.Metadata.TimingPolicy == DecayTiming.Resolve(earlyConfig), "Missing effective source-policy metadata");
    foreach (var (prefix, probability) in new[] { ("Ac228", 1 / 2.3594), ("Pb212", 1 / 2.3594), ("Tl208", .3594 / 2.3594) })
    {
        long Count(McaSpectrum s) => s.Metadata.PrimaryNuclideHistories.Where(p => p.Key.StartsWith(prefix)).Sum(p => p.Value);
        double tolerance = 6 * Math.Sqrt(12000 * probability * (1 - probability));
        Require(Math.Abs(Count(early) - 12000 * probability) < tolerance, $"Early root fraction: {prefix}");
        Require(Math.Abs(Count(late) - 12000 * probability) < tolerance, $"Supported root fraction after one hour: {prefix}");
    }
    Near(early.LiveTimeSeconds, late.LiveTimeSeconds, "Native/managed late-batch exposure", 1e-5);
    foreach (double energy in new[] { 238.63, 583.19, 911.20, 968.97, 2614.51 })
        Require(early.RawCounts.Where((count, channel) => Math.Abs((channel + .5) * early.KeVPerChannel - energy) < 5).Sum() > 0,
            $"Missing major thorium spectral region: {energy}");

    string checkpoint = Path.Combine(Path.GetTempPath(), $"series-regression-{Guid.NewGuid():N}.rndm");
    try
    {
        var first = vm.CreateSimulationConfig(totalEvents: 200, threads: 1);
        first.Seed = 4321; first.SaveEngineStatusPath = checkpoint;
        var split = await service.RunSimulationAsync(first);
        var second = vm.CreateSimulationConfig(totalEvents: 400, threads: 1, acquisitionHistoryOffset: 200);
        second.RestoreEngineStatusPath = checkpoint;
        split.Accumulate(await service.RunSimulationAsync(second));
        var fullConfig = vm.CreateSimulationConfig(totalEvents: 600, threads: 1); fullConfig.Seed = 4321;
        var full = await service.RunSimulationAsync(fullConfig);
        Require(full.RawCounts.SequenceEqual(split.RawCounts), "Supported source checkpoint/batch equivalence");
        second.CoincidenceWindowSeconds *= 2;
        bool mismatched = false;
        try { await service.RunSimulationAsync(second); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("source/timing")) { mismatched = true; }
        Require(mismatched, "Checkpoint must reject changed source/timing model");
    }
    finally
    {
        File.Delete(checkpoint); File.Delete(checkpoint + ".physics.json"); File.Delete(checkpoint + ".source.json");
    }
    Console.WriteLine($"Native thorium roots, early/aged fractions, five spectral regions and checkpoint equivalence passed; 12k histories: {early.Metadata.ElapsedSeconds:F3}s.");
    vm.ApplyCocktailPresetById("ra226_eq_lower_gamma_roots");
    var radium = await service.RunSimulationAsync(vm.CreateSimulationConfig(totalEvents: 12000, threads: 1));
    foreach (var prefix in new[] { "Ra226", "Pb214", "Bi214" })
    {
        long count = radium.Metadata.PrimaryNuclideHistories.Where(p => p.Key.StartsWith(prefix)).Sum(p => p.Value);
        Require(Math.Abs(count - 4000) < 6 * Math.Sqrt(12000 * 2.0 / 9), $"Radium lower-chain root fraction: {prefix}");
    }
    foreach (double energy in new[] { 186.21, 295.22, 351.93, 609.32, 1120.29, 1764.49, 2204.07 })
        Require(radium.RawCounts.Where((count, channel) => Math.Abs((channel + .5) * radium.KeVPerChannel - energy) < 5).Sum() > 0,
            $"Missing major radium spectral region: {energy}");
    Console.WriteLine("Native radium equal root fractions and seven major spectral regions passed.");
    var acquisition = new MainViewModel { TotalEvents = 200, Threads = 1 };
    acquisition.ApplyCocktailPresetById("th232_eq_gamma_roots");
    try
    {
        await acquisition.RunSimulationAsync(false);
        Require(acquisition.CurrentSpectrum?.TotalSimulatedHistories == 200, "Initial UI batch: " + acquisition.StatusText);
        await acquisition.RunSimulationAsync(true);
        Require(acquisition.CurrentSpectrum?.TotalSimulatedHistories == 400, "UI checkpoint continuation: " + acquisition.StatusText);
        Require(acquisition.GenerateSpectrumJson().Contains("supported_equilibrium") || acquisition.GenerateSpectrumJson().Contains("ParentNuclideId"),
            "Export must retain supported-parent provenance");
    }
    finally { acquisition.DeleteSharedEngineStatus(); }
    Console.WriteLine("UI batch/continue checkpoint provenance and supported-source export passed.");
}
Console.WriteLine("Supported cooling, activity clocks, source identity, snapshot persistence, series routing and independent depletion passed.");

static void Require(bool value, string message) { if (!value) throw new Exception(message); }
static void Near(double actual, double expected, string message, double tolerance = 1e-9) =>
    Require(Math.Abs(actual - expected) <= tolerance, $"{message}: {actual:G17} vs {expected:G17}");

static async Task RejectNative(Geant4SimulationService service, string configuration, string expectedError)
{
    string path = Path.Combine(Path.GetTempPath(), $"series-invalid-{Guid.NewGuid():N}.json");
    try
    {
        await File.WriteAllTextAsync(path, configuration);
        var engine = service.DiscoverEngine();
        var start = new ProcessStartInfo(engine.WorkerExePath) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = engine.EngineDir };
        start.ArgumentList.Add("--config"); start.ArgumentList.Add(path);
        typeof(Geant4SimulationService).GetMethod("ConfigureGeant4Environment", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(System.Collections.Generic.IDictionary<string, string?>), typeof(EngineEnvironment) }, null)!
            .Invoke(null, new object[] { start.Environment, engine });
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string output = await stdout + await stderr;
        Require(process.ExitCode != 0 && output.Contains(expectedError), "Native configuration was not rejected: " + output);
    }
    finally { File.Delete(path); }
}
