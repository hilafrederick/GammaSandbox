using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

int events = int.Parse(Option("--events", "100000"));
int repetitions = int.Parse(Option("--repetitions", "5"));
int[] threadCounts = Option("--threads", "1,4").Split(',').Select(int.Parse).ToArray();
bool profile = args.Contains("--profile");
if (events <= 0 || repetitions <= 0 || threadCounts.Any(t => t <= 0))
    throw new ArgumentException("Events, repetitions, and thread counts must be positive.");
string output = Path.GetFullPath(Option("--output", "decay-series-benchmark.json"));
var rows = new List<object>();
using var service = new Geant4SimulationService();
var vm = new MainViewModel();
var cases = new[] { "th232_eq_gamma_roots", "ra226_eq_lower_gamma_roots", "th232_eq_photon_lines_5", "ra226_eq_lower_photon_lines_7" };
if (args.Contains("--radioactive-only")) cases = cases.Take(2).ToArray();
foreach (int threads in threadCounts)
foreach (string source in cases)
{
    if (source.Contains("photon")) vm.ApplyDiscreteLinesPresetById(source);
    else vm.ApplyCocktailPresetById(source);
    var config = vm.CreateSimulationConfig(totalEvents: 1000, threads: threads);
    config.Channels = 4096; config.MaxEnergyKeV = 4000;
    config.RecordTrajectories = false;
    config.ResolutionCoeffA = .001; config.ResolutionCoeffB = 0; config.ResolutionCoeffC = 0;
    config.Seed = 4321;
    await service.RunSimulationAsync(config); // Resident-worker/source warmup excluded from results.
    config.TotalEvents = events; config.ProfileTransport = profile;
    for (int repeat = 0; repeat < repetitions; repeat++)
    {
        config.Seed = 4321 + repeat;
        var timer = Stopwatch.StartNew();
        var spectrum = await service.RunSimulationAsync(config);
        timer.Stop();
        if (profile && spectrum.Metadata.TransportProfile == null)
            throw new InvalidOperationException("Worker did not return the requested transport profile.");
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(spectrum.RawCounts)));
        rows.Add(new { source, threads, repeat, seed = config.Seed, events, profile,
            nativeSeconds = spectrum.Metadata.ElapsedSeconds, wallSeconds = timer.Elapsed.TotalSeconds,
            counts = spectrum.RawCounts.Sum(), rawSha256 = hash, sourceSignature = spectrum.Metadata.SourceSignature,
            detector = new { config.DetectorPresetId, config.DetectorMaterial, config.DetectorRadiusMm, config.DetectorLengthMm,
                config.CasingThicknessMm, config.WindowThicknessMm, config.WindowMaterial, config.ReflectorThicknessMm },
            sourceGeometry = new { config.SourceGeometry, config.SourceDiskRadiusMm, config.StandoffDistanceMm,
                config.SourceXMm, config.SourceYMm, config.SourceZMm, config.Encapsulation },
            roots = spectrum.Metadata.PrimaryNuclideHistories, photons = spectrum.Metadata.PrimaryPhotonHistories,
            timing = spectrum.Metadata.TimingDiagnostics, transportProfile = spectrum.Metadata.TransportProfile,
            physics = spectrum.Metadata.Physics });
        Console.WriteLine($"{source}, {threads} threads, repeat {repeat}: native {spectrum.Metadata.ElapsedSeconds:F4}s, wall {timer.Elapsed.TotalSeconds:F4}s, hits {spectrum.RawCounts.Sum()}");
    }
}
var worker = Path.GetFullPath("GammaSandbox/native/g4_worker_nai/build/Release/g4_worker_nai.exe");
var data = Path.Combine(Geant4SimulationService.Geant4DataPath, "RadioactiveDecay6.1.2");
var hashes = new Dictionary<string, string>();
foreach (string file in new[] { "z89.a228", "z82.a212", "z81.a208", "z88.a226", "z82.a214", "z83.a214", "z84.a214", "z84.a212" })
    hashes[file] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(data, file))));
var result = new { utc = DateTime.UtcNow, machine = Environment.MachineName,
    cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"), logicalProcessors = Environment.ProcessorCount,
    workerSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(worker))), radioactiveData = data, dataSha256 = hashes,
    geometry = "NaI cylindrical 76.2 x 76.2 mm; point disk radius 2.5 mm at 10 mm standoff in air; bare source (encapsulation disabled); 4096 channels / 4000 keV; default EM/cuts; full transport; local timing 10 us; trajectories off",
    rows };
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(output);
string Option(string flag, string fallback) { int index = Array.IndexOf(args, flag); return index < 0 ? fallback : args[index + 1]; }
