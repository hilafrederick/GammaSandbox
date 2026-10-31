using System.Text.Json;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

var vm = new MainViewModel();
foreach (var preset in ExtendedDecaySeries.Presets)
{
    vm.ApplyCocktailPresetById(preset.Id);
    Require(vm.ActiveNuclides.Count == preset.Components.Count && vm.ActiveNuclides.All(n => n.Support == preset.Support), "Resolved extended inventory");
    Require(vm.ActiveNuclides.All(n => n.Nuclide.Id != "Po212" && n.Nuclide.Id != "Po214"), "Bi-Po descendants cannot also be sampled roots");
    double total = preset.Components.Sum(c => c.ActivityKBq);
    Near(vm.TotalCocktailActivityKBq, total, "Sampled root activity");
    vm.CoolingTimeMinutes = 60;
    Near(vm.TotalCocktailActivityKBq, total * Math.Pow(.5, 3600 / preset.Support!.ParentHalfLifeSeconds), "Supported cooling");
    var config = vm.CreateSimulationConfig(totalEvents: 50000, threads: 4);
    SourceModel.Validate(config);
    config.DecayTimingMode = DecayTimingMode.LegacyDelayedResponse;
    bool invalidTiming = false; try { SourceModel.Validate(config); } catch (ArgumentException) { invalidTiming = true; }
    Require(invalidTiming, "Extended inventories must reject legacy recursion/double counting");
    config.DecayTimingMode = DecayTimingMode.Automatic;
    Require(DecayTiming.Resolve(config) == DecayTiming.LocalPolicy, "Extended sources require local ownership");
    var copy = new MainViewModel(); copy.ApplyConfigurationSnapshot(vm.CreateConfigurationSnapshot());
    Require(SourceModel.Signature(copy.CreateSimulationConfig()) == SourceModel.Signature(config), "Extended state/identity snapshot round trip");
    vm.CoolingTimeMinutes = 0;
}
Require(NuclideCocktailPresetLibrary.Presets[2].Id == "th232_eq_gamma_roots" &&
    NuclideCocktailPresetLibrary.Presets[3].Id == "ra226_eq_lower_gamma_roots", "Existing preset indices changed");
Near(RadionuclideLibrary.GetById("Pa234m").DiscreteLines.Single().Yield, .00847, "Sub-one-percent gamma yield uses percent units");
Near(RadionuclideLibrary.GetById("Rn222").HalfLifeSeconds, 330238.1, "Rn-222 half-life pinned to the installed RDM file");
var floating = RadionuclideLibrary.GetById("Pa234m");
Require(floating.FloatLevelBase == "X" && floating.IsomerEnergyKeV == 73.92, "Metastable floating-state identity");
var prior = vm.CreateConfigurationSnapshot();
bool rejected = false;
try { vm.ApplyCocktailPreset(new() { Components = new() { ("nonexistent_isotope", 100) } }); }
catch (ArgumentException) { rejected = true; }
Require(rejected && !vm.CreateConfigurationSnapshot().HasAnyChanges(prior), "Missing preset components must fail transactionally before fallback/mutation");
var state = new SimulationConfig { Nuclide = floating, Source = floating.Id };
string stateSignature = SourceModel.Signature(state);
Require(SourceModel.Signature(new SimulationConfig { Source = "Pa234m" }) == stateSignature,
    "Name-only single sources must resolve the same physical state identity");
var changed = JsonSerializer.Deserialize<NuclideDefinition>(JsonSerializer.Serialize(floating))!;
changed.FloatLevelBase = null; state.Nuclide = changed;
Require(SourceModel.Signature(state) != stateSignature, "Floating level must identify single-nuclide continuation");
changed.FloatLevelBase = "invalid";
rejected = false; try { SourceModel.Validate(state); } catch (ArgumentException) { rejected = true; }
Require(rejected, "Invalid floating-level flag rejected");
rejected = false; try { SourceModel.Validate(new SimulationConfig { Source = "nonexistent_isotope" }); } catch (ArgumentException) { rejected = true; }
Require(rejected, "Unknown single-source IDs must not silently simulate the first catalog nuclide");

if (args.Contains("--native"))
{
    using var service = new Geant4SimulationService();
    foreach (var preset in ExtendedDecaySeries.Presets)
    {
        vm.ApplyCocktailPresetById(preset.Id);
        var config = vm.CreateSimulationConfig(totalEvents: 50000, threads: 4);
        config.Seed = 314159; config.RecordDecayPhotons = true;
        var spectrum = await service.RunSimulationAsync(config);
        Require(spectrum.Metadata.SourceModelVersion == 5 && spectrum.Metadata.TimingDiagnostics!.RootDecays == 50000, "Extended source protocol/root accounting");
        Require(spectrum.Metadata.DecayPhotons is { Count: > 0 }, "Before-transport emission diagnostics");
        foreach (var (id, activity) in preset.Components)
        {
            var n = RadionuclideLibrary.GetById(id);
            long count = Roots(spectrum, n);
            double probability = activity / preset.Components.Sum(c => c.ActivityKBq);
            Require(Math.Abs(count - 50000 * probability) <= 6 * Math.Sqrt(50000 * probability * (1 - probability)) + 2, "Root fraction: " + id);
        }
        if (preset.Id == ExtendedDecaySeries.ThoriumId)
        {
            long bi = Roots(spectrum, RadionuclideLibrary.GetById("Bi212"));
            Require(spectrum.Metadata.TimingDiagnostics!.DescendantDecays.GetValueOrDefault("Po212") > bi * .55,
                "Bi-212 must retain its prompt Po-212 alpha daughter");
            Require(spectrum.Metadata.TimingDiagnostics.IndependentlyOwnedDecays.GetValueOrDefault("Bi212") > 2000,
                "Pb-212 cannot also recursively decay independently sampled Bi-212");
            Emission(spectrum, 727.33, bi, .0665);
        }
        else
        {
            long pa = Roots(spectrum, floating);
            Require(pa > 2500, "Pa-234m (+X) source roots were not instantiated");
            Emission(spectrum, 1001.026, pa, .00847);
            Emission(spectrum, 63.30, Roots(spectrum, RadionuclideLibrary.GetById("Th234")), .0375);
            Emission(spectrum, 46.539, Roots(spectrum, RadionuclideLibrary.GetById("Pb210")), .04252);
            Require(spectrum.Metadata.TimingDiagnostics!.LateDecays.GetValueOrDefault("Po214") > 2000 &&
                spectrum.Metadata.TimingDiagnostics.DescendantDecays.GetValueOrDefault("Po214") > 20,
                "Po-214 must retain its sampled finite-window distribution");
        }
        Console.WriteLine($"PASS {preset.Id}: {config.TotalEvents} roots, before-transport yields and Bi-Po ownership; {spectrum.Metadata.ElapsedSeconds:F3}s.");
        // Diagnostic counters must not consume RNG or alter deposited-energy response.
        config.Threads = 1; config.TotalEvents = 1500; config.RecordDecayPhotons = false;
        var off = await service.RunSimulationAsync(config);
        config.RecordDecayPhotons = true;
        var on = await service.RunSimulationAsync(config);
        Require(off.RawCounts.SequenceEqual(on.RawCounts) && off.Metadata.DecayPhotons == null && on.Metadata.DecayPhotons != null,
            "Emission instrumentation must preserve exact single-thread transport");
        long photonsBefore = on.Metadata.DecayPhotons!.Sum(p => p.Photons);
        off.MergeTimingDiagnostics(on); off.MergeTimingDiagnostics(on);
        Require(off.Metadata.DecayPhotons!.Sum(p => p.Photons) == 2 * photonsBefore &&
            on.Metadata.DecayPhotons!.Sum(p => p.Photons) == photonsBefore, "Diagnostic accumulation must not alias the source batch");
        Require(JsonSerializer.Deserialize<SpectrumMetadata>(JsonSerializer.Serialize(on.Metadata))!.DecayPhotons!.Sum(p => p.Photons) == photonsBefore,
            "Emission diagnostic export round trip");
    }
}
Console.WriteLine("PASS extended inventory identities, supported cooling, snapshots, missing-root rejection and floating-state validation.");

static long Roots(McaSpectrum spectrum, NuclideDefinition n) => spectrum.Metadata.PrimaryNuclideHistories
    .Where(p => n.IsomerEnergyKeV > 0 ? p.Key.StartsWith(n.Id.Replace("m", "") + "[") && p.Key.Contains("X") : p.Key == n.Id).Sum(p => p.Value);
static void Emission(McaSpectrum spectrum, double energy, long roots, double yield)
{
    long photons = spectrum.Metadata.DecayPhotons!.Where(p => Math.Abs(p.EnergyKeV - energy) < .12).Sum(p => p.Photons);
    double expected = roots * yield;
    Require(photons > 0 && Math.Abs(photons - expected) < 6 * Math.Sqrt(expected) + .05 * expected,
        $"Emission {energy} keV: {photons}, expected {expected:F2} from {roots} roots");
    Console.WriteLine($"  {energy:F3} keV: {photons}/{roots} source photons per root; expected {yield:P3}.");
}
static void Near(double actual, double expected, string message) => Require(Math.Abs(actual - expected) < 1e-7, message);
static void Require(bool value, string message) { if (!value) throw new Exception(message); }
