using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

Near(EquilibriumPhotonLibrary.Thorium.SelectedYield, 1.51760947, "Audited Th selected photon yield");
Near(EquilibriumPhotonLibrary.Radium.SelectedYield, 1.38192, "Audited Ra selected photon yield");
var vm = new MainViewModel();
vm.ApplyDiscreteLinesPresetById("th232_eq_photon_lines_5");
Require(vm.IsDiscreteLinesMode && vm.DiscreteLines.Count == 5 && vm.IsParentPhotonNormalization, "Th preset selection");
Near(vm.DiscreteLines[4].Intensity, .3594 * .99755, "Tl branch factor applied once");
Near(vm.EffectiveEmissionRate, 151760.947, "100 kBq parent photon rate", 1e-7);
Near(vm.ActiveAcquisitionClock.Duration(0, 100000), 100000 / 151760.947, "Photon history exposure", 1e-9);
vm.PhotonParentActivityKBq = 200;
Near(vm.EffectiveEmissionRate, 303521.894, "Scaled parent rate", 1e-7);
vm.PhotonNormalizationIndex = 0; vm.EffectiveEmissionRate = 2500;
Near(vm.ActiveAcquisitionClock.InitialRate, 2500, "Direct photon rate");
Require(vm.CurrentPhotonSource!.Normalization == PhotonNormalization.EmittedPhotonRate, "Direct normalization provenance");
var directSignature = SourceModel.Signature(vm.CreateSimulationConfig());
vm.PhotonNormalizationIndex = 1;
Require(SourceModel.Signature(vm.CreateSimulationConfig()) != directSignature, "Normalization must change continuation identity");
var parentConfig = vm.CreateSimulationConfig();
var parentSignature = SourceModel.Signature(parentConfig);
parentConfig.EffectiveEmissionRate = 123;
Require(SourceModel.Signature(parentConfig) == parentSignature, "Unused direct rate must not identify a parent-normalized source");

var locked = new MainViewModel(); locked.ApplyDiscreteLinesPresetById(EquilibriumPhotonLibrary.Thorium.Id);
var lockedSettings = locked.CurrentPhotonSource;
typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsContinuousAcquiring))!.SetValue(locked, true);
try
{
    locked.PhotonNormalizationIndex = 0; locked.PhotonParentActivityKBq = 50;
    locked.DiscreteLines[0].Intensity = 99;
    locked.ApplyDiscreteLinesPresetById(EquilibriumPhotonLibrary.Radium.Id);
    Require(locked.CurrentPhotonSource == lockedSettings && locked.DiscreteLines[0].Intensity == .4326,
        "Acquisition must freeze photon normalization, activity, lines and preset selection");
}
finally { typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsContinuousAcquiring))!.SetValue(locked, false); }

var snapshot = vm.CreateConfigurationSnapshot();
var json = JsonNode.Parse(JsonSerializer.Serialize(snapshot))!;
json["SelectedDiscretePresetIndex"] = 0;
var restored = new MainViewModel(); restored.ApplyConfigurationSnapshot(json.Deserialize<ExperimentSetupSnapshot>()!);
Require(restored.SelectedDiscretePresetIndex == 5 && restored.CurrentPhotonSource == vm.CurrentPhotonSource,
    "Stable photon ID and normalization snapshot round trip");
Require(!restored.CreateConfigurationSnapshot().HasSpectrumAffectingChanges(snapshot), "Snapshot changed source meaning");
restored.SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
var inactiveCopy = new MainViewModel(); inactiveCopy.ApplyConfigurationSnapshot(restored.CreateConfigurationSnapshot());
inactiveCopy.SelectedEmissionMode = SourceEmissionMode.DiscreteLines;
Require(inactiveCopy.CurrentPhotonSource == vm.CurrentPhotonSource, "An inactive photon tab must preserve normalization across save/cancel");
restored.DiscreteLines[0].Intensity *= 2;
Require(!restored.HasEvaluatedPhotonPreset && restored.PhotonNormalizationIndex == 0,
    "Edited weights must drop absolute normalization and evaluation claims");
SourceModel.Validate(restored.CreateSimulationConfig());
var invalid = vm.CreateSimulationConfig(); invalid.DiscreteLines[0] = new(238.632, 99);
bool rejected = false;
try { SourceModel.Validate(invalid); } catch (ArgumentException) { rejected = true; }
Require(rejected, "Direct callers cannot normalize arbitrary weights as evaluated absolute yields");
vm.ApplyDiscreteLinesPresetById("ra226_eq_lower_photon_lines_7");
vm.PhotonParentActivityKBq = 100;
vm.CoolingTimeMinutes = 5.049e10 / 60;
Near(vm.EffectiveEmissionRate, 69096, "Radium parent half-life cooling", 1e-7);
var ageClock = vm.ActiveAcquisitionClock;
double expectedDuringParentHalfLife = 69096 * 5.049e10 / Math.Log(2) * .5;
Near(ageClock.ExpectedDuring(0, 5.049e10) / expectedDuringParentHalfLife, 1, "Common parent photon evolution");
vm.PhotonNormalizationIndex = 0;
Near(vm.ActiveAcquisitionClock.RateAtTime(5.049e10), vm.EffectiveEmissionRate, "Direct rate stays constant");

var flat = SpectrumBinsPresetLibrary.Presets.Single(p => p.Id == "white_continuum");
Require(flat.Bins.Select(b => (b.EMinKeV, b.EMaxKeV)).SequenceEqual(new[] {
    (50.0, 300.0), (300.0, 600.0), (600.0, 900.0), (900.0, 1200.0), (1200.0, 1500.0) }),
    "Flat continuum bin boundaries changed");
double totalFlatWeight = flat.Bins.Sum(b => b.Weight);
foreach (var bin in flat.Bins)
    Near(bin.Weight / totalFlatWeight / (bin.EMaxKeV - bin.EMinKeV), 1.0 / 1450,
        "Flat continuum probability density must be constant across unequal-width bins", 1e-15);
var flatVm = new MainViewModel { SelectedEmissionMode = SourceEmissionMode.HistogramSpectrum };
flatVm.SelectedSpectrumPresetIndex = flatVm.SpectrumBinPresets.ToList().FindIndex(p => p.Id == flat.Id);
var flatSnapshot = JsonSerializer.Deserialize<ExperimentSetupSnapshot>(JsonSerializer.Serialize(flatVm.CreateConfigurationSnapshot()))!;
var flatRestored = new MainViewModel(); flatRestored.ApplyConfigurationSnapshot(flatSnapshot);
Require(flatRestored.SpectrumBins.Select(b => b.Weight).SequenceEqual(flat.Bins.Select(b => b.Weight)),
    "Flat continuum preset weights changed during settings round trip");
string uniformSignature = SourceModel.Signature(flatRestored.CreateSimulationConfig());
// Previously saved spectra/configurations retain their explicit old bin weights.
for (int i = 0; i < flatSnapshot.SpectrumBins.Count; i++)
    flatSnapshot.SpectrumBins[i] = flatSnapshot.SpectrumBins[i] with { Weight = 10 };
flatRestored.ApplyConfigurationSnapshot(flatSnapshot);
Require(flatRestored.SpectrumBins.All(b => b.Weight == 10), "Loading silently rewrote historical bin weights");
Require(SourceModel.Signature(flatRestored.CreateSimulationConfig()) != uniformSignature,
    "Corrected continuum must have a different acquisition source signature");
Console.WriteLine("PASS flat continuum density, preserved boundaries, settings persistence and historical source identity.");

var paste = new MainViewModel();
paste.ApplyDiscreteLinesPresetById(EquilibriumPhotonLibrary.Thorium.Id);
var evaluated = paste.CurrentPhotonSource;
var referenceLines = paste.DiscreteLines.ToArray();
double initialAxis = paste.MaxEnergyKeV;
foreach (string malformed in new[] { "9000, 1\n9001, bad", "NaN,1", "1000,Infinity", "-1,2", "1000,0", "10,,label", "1.7e308,1", "# empty" })
{
    paste.DiscreteLinesTextInput = malformed;
    paste.ApplyDiscreteLinesFromText();
    Require(paste.DiscreteLines.SequenceEqual(referenceLines) && paste.CurrentPhotonSource == evaluated &&
        paste.MaxEnergyKeV == initialAxis, "Rejected lines changed the evaluated list or maximum: " + malformed);
}
paste.FormatDiscreteLinesAsText();
paste.ApplyDiscreteLinesFromText();
Require(paste.CurrentPhotonSource == evaluated && paste.IsParentPhotonNormalization, "Formatting changed evaluated yields or energies");
paste.SelectedEmissionMode = SourceEmissionMode.HistogramSpectrum;
var referenceBins = paste.SpectrumBins.ToArray();
initialAxis = paste.MaxEnergyKeV;
foreach (string malformed in new[] { "0,9000,1\n10,9,3", "2,3,-1", "-10,10,1", "0,10,NaN", "0,10,0", "0,,10,2", "3,4,2,extra" })
{
    paste.SpectrumBinsTextInput = malformed;
    paste.ApplySpectrumBinsFromText();
    Require(paste.SpectrumBins.SequenceEqual(referenceBins) && paste.MaxEnergyKeV == initialAxis,
        "Rejected bins changed the existing rows or maximum: " + malformed);
}
paste.SpectrumBinsTextInput = "0, 1.23456789, 0.00012345678\n1.23456789, 5, 0";
paste.ApplySpectrumBinsFromText();
paste.ApplySpectrumBinsFromText();
Require(paste.SpectrumBins.Count == 2 && paste.SpectrumBins[0].EMaxKeV == 1.23456789 &&
    paste.SpectrumBins[0].Weight == 0.00012345678 && paste.SpectrumBins[1].Weight == 0,
    "Round-tripping bins lost precision or zero-weight rows");
Console.WriteLine("PASS all-or-nothing line/bin paste, malformed bounds, zero totals, precise evaluated yields and bin round trip.");

if (args.Contains("--native"))
{
    using var service = new Geant4SimulationService();
    foreach (var definition in new[] { EquilibriumPhotonLibrary.Thorium, EquilibriumPhotonLibrary.Radium })
    {
        vm.CoolingTimeMinutes = 0; vm.ApplyDiscreteLinesPresetById(definition.Id);
        var config = vm.CreateSimulationConfig(totalEvents: 30000, threads: 4);
        config.Seed = 98765;
        var spectrum = await service.RunSimulationAsync(config);
        Require(spectrum.Metadata.PrimaryPhotonHistories!.Sum(p => p.Histories) == 30000, "Exactly one emitted photon per history");
        Require(spectrum.Metadata.PhotonSource == config.PhotonSource && spectrum.Metadata.PhotonEvaluation == definition,
            "Spectrum must preserve absolute evaluation and normalization");
        foreach (var line in definition.Lines)
        {
            double probability = line.PhotonsPerParentDecay / definition.SelectedYield;
            long count = spectrum.RecordedPhotonsAtEnergy(line.EnergyKeV)!.Value;
            Require(Math.Abs(count - 30000 * probability) < 6 * Math.Sqrt(30000 * probability * (1 - probability)),
                $"Emitted line sampling: {line.EmitterId} {line.EnergyKeV}");
            var roi = new RoiRecord { LowerEnergyKeV = line.EnergyKeV - .25, UpperEnergyKeV = line.EnergyKeV + .25, NetCounts = 10, NetCountsUncertainty = Math.Sqrt(10) };
            spectrum.EvaluateRoiFepe(roi);
            // 1120.287 - 511 = 609.287 keV: its single-escape peak overlaps the 609.312 keV ROI.
            if (definition.Id == EquilibriumPhotonLibrary.Radium.Id && Math.Abs(line.EnergyKeV - 609.312) < .001)
            {
                Require(!roi.HasIsolatedGammaLine, "Overlapping escape line must keep the conservative FEPE exclusion");
                continue;
            }
            Require(roi.HasIsolatedGammaLine, "Isolated independent line ROI");
            Near(roi.ExpectedPhotonsEmitted, count, "FEPE uses measured emitted denominator");
            Near(roi.IsolatedGammaYield, probability, "Sampling probability remains distinct from absolute yield");
        }
        Near(spectrum.LiveTimeSeconds, 30000 / (100000 * definition.SelectedYield), "Parent-normalized exposure", 1e-9);
        var template = (McaSpectrum)typeof(MainViewModel).GetMethod("CreateEmptySpectrumTemplate", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, new object[] { spectrum })!;
        template.Metadata.TotalEvents = 15000;
        Require(template.RecordedPhotonsAtEnergy(definition.Lines[0].EnergyKeV) == null, "Partial playback must not report full-batch denominators");
        template.Metadata.TotalEvents = 0;
        template.Accumulate(spectrum);
        Require(template.Metadata.PrimaryPhotonHistories!.Sum(p => p.Histories) == 30000 && template.Metadata.PhotonSource == config.PhotonSource,
            "Continuous template and accumulation emission provenance");
        var metadata = JsonSerializer.Deserialize<SpectrumMetadata>(JsonSerializer.Serialize(spectrum.Metadata))!;
        Require(metadata.PhotonSource == config.PhotonSource && metadata.PhotonEvaluation!.Lines.Count == definition.Lines.Count,
            "Exported photon provenance must round trip");
        Console.WriteLine($"PASS {definition.Id}: 30k emitted fractions, exact denominators, exposure and provenance; {spectrum.Metadata.ElapsedSeconds:F3}s.");
    }
    var acquisition = new MainViewModel { TotalEvents = 200, Threads = 1 };
    acquisition.ApplyDiscreteLinesPresetById(EquilibriumPhotonLibrary.Thorium.Id);
    try
    {
        await acquisition.RunSimulationAsync(false); await acquisition.RunSimulationAsync(true);
        Require(acquisition.CurrentSpectrum?.TotalSimulatedHistories == 400, "Photon UI batch continuation: " + acquisition.StatusText);
        Require(acquisition.SummaryText.Contains("Photon emission rate:"), "Photon summaries must use photon-rate units");
        Require(acquisition.CurrentSpectrum!.Metadata.PrimaryPhotonHistories!.Sum(p => p.Histories) == 400, "Accumulated photon accounting");
        acquisition.RefreshExpectedEmissionLines();
        foreach (var expected in acquisition.ExpectedEmissionLines)
            Near(expected.EmittedPhotons, acquisition.CurrentSpectrum.RecordedPhotonsAtEnergy(expected.EnergyKeV)!.Value,
                "Refreshed expected-line table must retain measured emission counts");
        Require(acquisition.GenerateSpectrumJson().Contains("PhotonsPerEmitterDecay"), "Export absolute yields and citations");
    }
    finally { acquisition.DeleteSharedEngineStatus(); }
}
Console.WriteLine("PASS evaluated yields, absolute/direct normalization, cooling, source identity, snapshots and edit demotion.");

static void Require(bool value, string message) { if (!value) throw new Exception(message); }
static void Near(double actual, double expected, string message, double tolerance = 1e-9) =>
    Require(Math.Abs(actual - expected) <= tolerance, $"{message}: {actual:G17} vs {expected:G17}");
