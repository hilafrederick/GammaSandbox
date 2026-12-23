using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace CustomMaterialsRegression;

internal static class ResidentMaterialChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static int Pid(Geant4SimulationService service) =>
        ((Process)typeof(Geant4SimulationService).GetField("_daemonProcess", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!).Id;

    private static SimulationConfig Config(double energy, long histories)
    {
        var config = new MainViewModel().CreateSimulationConfig(4321, histories, threads: 1);
        config.EmissionMode = SourceEmissionMode.DiscreteLines;
        config.DiscreteLines = new() { new(energy, 1, "Material regression") };
        config.RecordTrajectories = false;
        config.RecordPulses = true;
        return config;
    }

    private static McaSpectrum Transport(Geant4SimulationService service, SimulationConfig config)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        return service.RunSimulationAsync(config, timeout.Token).GetAwaiter().GetResult();
    }

    private static void RejectContinuation(Geant4SimulationService service, SimulationConfig config)
    {
        int pid = Pid(service);
        string? checkpoint = service.LastCommittedPrngB64;
        bool rejected = false;
        config.PreservePrngState = true;
        try { Transport(service, config); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("material", StringComparison.OrdinalIgnoreCase)) { rejected = true; }
        finally { config.PreservePrngState = false; }
        Check(rejected && Pid(service) == pid && service.LastCommittedPrngB64 == checkpoint,
            "Material continuation must be rejected without changing the worker or committed checkpoint");
    }

    private static McaSpectrum ChangedRun(Geant4SimulationService resident, SimulationConfig config, McaSpectrum previous, string label)
    {
        int previousPid = Pid(resident);
        var changed = Transport(resident, config);
        Check(Pid(resident) != previousPid, label + ": service did not restart the stale material worker");
        using var fresh = new Geant4SimulationService();
        var expected = Transport(fresh, config);
        Check(changed.RawCounts.SequenceEqual(expected.RawCounts) && changed.SmearedCounts.SequenceEqual(expected.SmearedCounts),
            label + ": edited spectrum differs from a fresh worker");
        Check(changed.Pulses != null && expected.Pulses != null &&
            changed.Pulses.SelectMany(p => p).SequenceEqual(expected.Pulses.SelectMany(p => p)), label + ": pulse histories differ from a fresh worker");
        Check(!changed.RawCounts.SequenceEqual(previous.RawCounts), label + ": edit did not change the spectrum");
        Console.WriteLine($"  PASS {label}: {previous.TotalScoredEvents} -> {changed.TotalScoredEvents} scored; exact fresh-worker equality.");
        return changed;
    }

    public static void Run()
    {
        Console.WriteLine("Test 12: Resident material edits, worker identity and checkpoint isolation...");
        using (var resident = new Geant4SimulationService())
        {
            var config = Config(60, 5000);
            var material = new CustomMaterialDefinition("Custom_CacheAudit", "Cache audit", 2, "General",
                new[] { new MaterialElementFraction("C", 100) });
            config.CustomMaterials = new() { material };
            config.DetectorMaterial = material.Id;
            config.DetectorDensityGcm3 = 2;
            var carbon = Transport(resident, config);
            int initialPid = Pid(resident);
            Check(Transport(resident, config).RawCounts.SequenceEqual(carbon.RawCounts) && Pid(resident) == initialPid,
                "Unchanged custom definitions must reuse the worker and reproduce the seed");

            // Mutate the same objects, so a stored reference cannot masquerade as a snapshot.
            material.DensityGcm3 = config.DetectorDensityGcm3 = 11.34;
            RejectContinuation(resident, config);
            var denseCarbon = ChangedRun(resident, config, carbon, "Custom density only");
            material.Elements[0].ElementSymbol = "Pb";
            var lead = ChangedRun(resident, config, denseCarbon, "Custom element only (carbon to lead)");
            Check(!lead.RawCounts.SequenceEqual(carbon.RawCounts), "Carbon-to-lead audit reproducer remained unchanged");

            material.Elements[0].ElementSymbol = "C";
            material.Elements[0].MassFractionPercent = 50;
            material.AddElement(new MaterialElementFraction("Pb", 50));
            var mixture = ChangedRun(resident, config, lead, "Custom composition");
            material.Elements[0].MassFractionPercent = 10;
            material.Elements[1].MassFractionPercent = 90;
            ChangedRun(resident, config, mixture, "Custom fractions only");

            material.Elements.Clear(); material.AddElement(new MaterialElementFraction("C", 100));
            material.DensityGcm3 = config.DetectorDensityGcm3 = 2;
            Check(Transport(resident, config).RawCounts.SequenceEqual(carbon.RawCounts), "Returning to carbon did not restore the original seeded spectrum");
            Check(carbon.Metadata.DetectorConfiguration!.CustomMaterials[0].DensityGcm3 == 2 &&
                carbon.Metadata.DetectorConfiguration.CustomMaterials[0].Elements[0].ElementSymbol == "C",
                "Later material edits rewrote historical detector provenance");
        }

        using (var resident = new Geant4SimulationService())
        {
            var config = Config(662, 20000);
            config.Scintillator.PmtDensityGcm3 = .1;
            var low = Transport(resident, config);
            int pid = Pid(resident);
            Check(Transport(resident, config).RawCounts.SequenceEqual(low.RawCounts) && Pid(resident) == pid,
                "Unchanged PMT density must reuse the worker");
            config.Scintillator.PmtDensityGcm3 = 10;
            RejectContinuation(resident, config);
            ChangedRun(resident, config, low, "PMT density 0.1 to 10");
            config.Scintillator.PmtDensityGcm3 = .1;
            Check(Transport(resident, config).RawCounts.SequenceEqual(low.RawCounts), "Returning PMT density did not restore the original spectrum");
        }
        CheckNativeBoundary();
    }

    private static string NativeConfig(double pmtDensity, string? element = null, double density = 2, long seed = 4321) =>
        JsonSerializer.Serialize(new
        {
            run = new { events = element == null ? 20000 : 5000, threads = 1, seed },
            detector = new { material = element == null ? "G4_SODIUM_IODIDE" : "Custom_NativeCacheAudit",
                density_g_cm3 = element == null ? 3.67 : density, scintillator = new { pmt_density_g_cm3 = pmtDensity } },
            source = new { source_mode = "discrete_lines", type = "discrete", energy_kev = element == null ? 662 : 60, standoff_distance_mm = 10 },
            custom_materials = element == null ? null : new[] { new { id = "Custom_NativeCacheAudit", name = "Native cache audit",
                density_g_cm3 = density, elements = new[] { new { symbol = element, mass_fraction = 1.0 } } } },
            record_trajectories = new { enabled = false, max_events = 0 }
        });

    // Drive the native protocol directly: managed restarts must not mask a native cache defect.
    private static void CheckNativeBoundary()
    {
        using (var worker = new NativeWorker())
        using (var fresh = new NativeWorker())
        {
            Check(worker.Configure(NativeConfig(.1)) == "OK:CONFIG", "Native PMT initialization failed");
            var low = worker.Run();
            Check(worker.Configure(NativeConfig(10)) == "OK:CONFIG", "Native PMT reinitialization failed");
            var changed = worker.Run();
            Check(fresh.Configure(NativeConfig(10)) == "OK:CONFIG", "Fresh native PMT initialization failed");
            var expected = fresh.Run();
            Check(!low.Counts.SequenceEqual(changed.Counts) && changed.Counts.SequenceEqual(expected.Counts) && changed.Prng == expected.Prng,
                "Native PMT cache did not match fresh transport and RNG state");
            Check(worker.Configure(NativeConfig(.1)) == "OK:CONFIG", "Native PMT restoration failed");
            var restored = worker.Run();
            Check(restored.Counts.SequenceEqual(low.Counts) && restored.Prng == low.Prng, "Native PMT density variant cache did not restore correctly");
        }
        using (var worker = new NativeWorker())
        using (var control = new NativeWorker())
        {
            string carbon = NativeConfig(.6, "C");
            Check(worker.Configure(carbon) == "OK:CONFIG" && control.Configure(carbon) == "OK:CONFIG", "Native custom initialization failed");
            worker.Run(); control.Run();
            string rejection = worker.Configure(NativeConfig(.6, "Pb", 11.34, seed: 9876));
            Check(rejection.StartsWith("ERROR:") && rejection.Contains("fresh worker"), "Native accepted a stale custom ID redefinition");
            var afterRejection = worker.Run(); var uninterrupted = control.Run();
            Check(afterRejection.Counts.SequenceEqual(uninterrupted.Counts) && afterRejection.Prng == uninterrupted.Prng,
                "Rejected native material edit changed geometry or advanced/reset RNG state");
        }
        Console.WriteLine("  PASS direct native PMT reinitialization, custom-definition rejection and unchanged RNG after rejection.");
    }

    private sealed class NativeWorker : IDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _stderr;
        public NativeWorker()
        {
            using var discovery = new Geant4SimulationService();
            var engine = discovery.DiscoverEngine();
            var start = new ProcessStartInfo(engine.WorkerExePath) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = engine.EngineDir };
            start.ArgumentList.Add("--daemon"); start.ArgumentList.Add("--threads"); start.ArgumentList.Add("1");
            typeof(Geant4SimulationService).GetMethod("ConfigureGeant4Environment", BindingFlags.Static | BindingFlags.NonPublic,
                    null, new[] { typeof(IDictionary<string, string?>), typeof(EngineEnvironment) }, null)!
                .Invoke(null, new object[] { start.Environment, engine });
            _process = Process.Start(start)!;
            _stderr = _process.StandardError.ReadToEndAsync();
            while (ReadLine() != "DAEMON_READY") { }
        }
        private string ReadLine() => _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult()
            ?? throw new Exception("Native worker closed stdout: " + _stderr.GetAwaiter().GetResult());
        public string Configure(string json)
        {
            _process.StandardInput.WriteLine("CONFIG " + json); _process.StandardInput.Flush();
            while (true) { string line = ReadLine(); if (line == "OK:CONFIG" || line.StartsWith("ERROR:")) return line; }
        }
        public (long[] Counts, string Prng) Run()
        {
            _process.StandardInput.WriteLine("RUN"); _process.StandardInput.Flush();
            long[]? counts = null; string? prng = null;
            while (true)
            {
                string line = ReadLine();
                if (line.StartsWith("ERROR:")) throw new Exception(line);
                if (line.StartsWith("FRAME_SPECTRUM:"))
                {
                    ReadLine(); // Metadata is covered by the managed transport checks.
                    byte[] bytes = Convert.FromBase64String(ReadLine());
                    counts = new long[bytes.Length / sizeof(long)]; Buffer.BlockCopy(bytes, 0, counts, 0, bytes.Length);
                }
                else if (line.StartsWith("FRAME_PRNG:")) prng = line.Substring(11);
                else if (line == "FRAME_END") return (counts ?? throw new Exception("Missing native spectrum"), prng ?? throw new Exception("Missing native RNG state"));
            }
        }
        public void Dispose()
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.WriteLine("EXIT"); _process.StandardInput.Flush();
                if (!_process.WaitForExit(5000)) _process.Kill();
            }
            _process.Dispose();
        }
    }
}
