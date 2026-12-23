using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

internal static partial class Program
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly MethodInfo Run = typeof(Geant4SimulationService).GetMethod("RunDaemonSimulationCoreAsync", Private)!;
    private static readonly MethodInfo Ensure = typeof(Geant4SimulationService).GetMethod("EnsureDaemonProcessAsync", Private)!;
    private static readonly MethodInfo RecordFailure = typeof(MainViewModel).GetMethod("RecordWorkerFailure", Private)!;
    private static readonly FieldInfo ProcessField = typeof(Geant4SimulationService).GetField("_daemonProcess", Private)!;
    private static readonly FieldInfo ChannelField = typeof(Geant4SimulationService).GetField("_daemonChannel", Private)!;
    private const int AccessViolation = unchecked((int)0xC0000005);

    [STAThread]
    private static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--daemon")
        {
            if (Environment.GetEnvironmentVariable("GS_TEST_TRACE_FRAMES") is { Length: > 0 } fixture)
                return FakeTraceWorker(fixture);
            return FakeWorker(Path.GetFileName(Environment.ProcessPath) == "g4_worker_nai.exe"
                ? Environment.GetEnvironmentVariable("GAMMASANDBOX_TEST_BURST") == "1" ? 110 : 106
                : int.Parse(args[2]));
        }
        try
        {
            if (args is ["--trace-identity", var worker, var legacy, var exporter, var evidence])
            {
                await CheckTraceIdentity(worker, legacy, exporter, evidence);
                return 0;
            }
            if (args is ["--gui-stage6", var output]) { CheckLogWorkspace(output); return 0; }
            CheckLogBuffer();
            if (args is ["--buffer"]) return 0;
            await CheckLaunchFailure();
            await CheckFailure(101, "initialization", 42);
            await CheckFailure(102, "geometry configuration", 0);
            await CheckFailure(103, "simulation", OperatingSystem.IsWindows() ? AccessViolation : 5);
            await CheckFailure(104, "spectrum reception", 42);
            await CheckFailure(106, "geometry configuration", null);
            await CheckFailure(109, "trajectory reception", 42);
            await CheckCancellation(105, reusable: false);
            await CheckCancellation(107, reusable: true);
            await CheckViewModelOperations();
            if (Array.IndexOf(args, "--native-smoke") >= 0) await CheckNativeSmoke();
            Console.WriteLine("Worker diagnostics regression passed: startup/config/run/payload failures, bounded tails, reports, recovery and cancellation.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static EngineEnvironment Engine() => new()
    {
        WorkerExePath = Environment.ProcessPath!, EngineDir = AppContext.BaseDirectory,
        DataDir = Path.Combine(AppContext.BaseDirectory, "fake-geant4-data")
    };

    private static SimulationConfig Config(int mode)
    {
        var config = new SimulationConfig
        {
            Threads = mode, TotalEvents = 10, Seed = 731, EmissionMode = SourceEmissionMode.DiscreteLines,
            Environment = new EnvironmentConfig { Surroundings = "counting_room", RoomDistanceM = 1.8 }
        };
        config.AcquisitionClock = AcquisitionClock.Create(config.EmissionMode, null, 37, 0, 10000, null);
        return config;
    }

    private static async Task<McaSpectrum> RunWorker(Geant4SimulationService service, SimulationConfig config, CancellationToken token = default)
        => (await ((Task<(McaSpectrum Spectrum, ImmutableEventBatch? TraceBatch)>)Run.Invoke(service,
            new object?[] { config, Engine(), null, config.AcquisitionClock,
                config.Seed, new { source_mode = "discrete_lines" }, token })!).WaitAsync(TimeSpan.FromSeconds(15))).Spectrum;

    private static async Task CheckFailure(int mode, string phase, int? exitCode)
    {
        using var service = new Geant4SimulationService();
        service.SetCommittedPrngB64("committed-checkpoint");
        string? nativeError = null;
        service.WorkerMessage += (line, source, severity) =>
        {
            if (source == WorkerLogSource.Stdout && severity == WorkerLogSeverity.Error) nativeError = line;
        };
        WorkerProcessException failure;
        try { await RunWorker(service, Config(mode)); throw new Exception("Expected controlled worker failure"); }
        catch (WorkerProcessException ex) { failure = ex; }
        try
        {
            Require(failure.Phase == phase && failure.ExitCode == exitCode, $"{mode}: wrong phase/exit: {failure.Message}");
            Require(failure.ReportPath != null && File.Exists(failure.ReportPath), "Failure must save a persistent report");
            var vm = new MainViewModel();
            RecordFailure.Invoke(vm, new object[] { "Controlled worker", failure });
            var latest = vm.LatestWorkerFailure!;
            Require(latest.Phase == phase && latest.ExitCode == exitCode && latest.CanOpenReport &&
                latest.ReportPath == failure.ReportPath && latest.Summary.Contains(failure.ReportPath!) &&
                latest.Summary.Contains(phase) && latest.Heading.Contains("exit ") == (exitCode != null),
                "The failure view lost structured fields or invented an exit code");
            if (exitCode is int code)
                Require(latest.Heading.Contains($"exit {code} (0x{unchecked((uint)code):X8})"),
                    "Exit codes including zero must be visible in signed decimal and unsigned hexadecimal");
            if (exitCode == AccessViolation)
                Require(failure.Message.Contains("0xC0000005"), "Windows status must be rendered as unsigned hexadecimal");
            Require(ProcessField.GetValue(service) == null && ChannelField.GetValue(service) == null,
                "Failed worker and channel must be discarded");
            Require(service.LastCommittedPrngB64 == "committed-checkpoint", "Crash cleanup must retain the last committed checkpoint");

            using var json = JsonDocument.Parse(File.ReadAllText(failure.ReportPath!));
            var report = json.RootElement;
            Require(report.GetProperty("Seed").GetInt64() == 731 && report.GetProperty("Threads").GetInt32() == mode,
                "Report must retain the actual seed and threads");
            Require(report.GetProperty("Configuration").GetRawText().Contains("counting_room"), "Report lost the environment configuration");
            Require(report.GetProperty("RecentStandardError").GetArrayLength() > 0, "stderr must survive the exit/EOF race");
            if (mode == 103)
            {
                Require(report.GetProperty("RecentOutput").GetArrayLength() == 256 && new FileInfo(failure.ReportPath!).Length < 1_000_000,
                    "Verbose and oversized output must have bounded storage");
                Require(report.GetProperty("RecentStandardError")[0].GetString()!.Contains("early diagnostic"),
                    "Progress output must not evict the separate stderr tail");
                Require(report.GetProperty("WorkerConfiguration").GetProperty("run").GetProperty("seed").GetInt64() == 731,
                    "Report must include the exact worker CONFIG payload");
            }
            if (mode == 106)
                Require(nativeError == "ERROR: deliberate CONFIG rejection" &&
                    report.GetProperty("Exception").GetString()!.Contains("deliberate CONFIG rejection"),
                    "Protocol errors must preserve the native reason");

            // A fresh launch after failure must communicate, without consuming stale frames.
            await ((Task)Ensure.Invoke(service, new object?[] { Engine(), 108, CancellationToken.None, null, null })!)
                .WaitAsync(TimeSpan.FromSeconds(10));
            var process = (System.Diagnostics.Process)ProcessField.GetValue(service)!;
            var channel = (System.Threading.Channels.Channel<string>)ChannelField.GetValue(service)!;
            await process.StandardInput.WriteLineAsync("PING");
            await process.StandardInput.FlushAsync();
            Require(await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)) == "PONG",
                "Fresh worker did not recover cleanly");
            vm.StatusText = "Ready.";
            vm.ClearSpectrum();
            Require(ReferenceEquals(vm.LatestWorkerFailure, latest) && File.Exists(failure.ReportPath),
                "Recovery and clearing results must preserve the failure and its local report");
            vm.DisposeSimulationService();
            Console.WriteLine($"Passed {phase} failure ({mode}), report and fresh-worker recovery.");
        }
        finally
        {
            // Only remove the exact report generated by this controlled test.
            if (failure.ReportPath != null) File.Delete(failure.ReportPath);
        }
    }

    private static async Task CheckCancellation(int mode, bool reusable)
    {
        using var service = new Geant4SimulationService();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        int reports = 0;
        service.LogReceived += line =>
        {
            if (line.Contains("CANCEL_READY")) cancellation.Cancel();
            if (line.Contains("Crash report:")) Interlocked.Increment(ref reports);
        };
        try { await RunWorker(service, Config(mode), cancellation.Token); throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException ex)
        {
            var vm = new MainViewModel();
            RecordFailure.Invoke(vm, new object[] { "Cancelled worker", ex });
            Require(!vm.HasWorkerFailure, "Intentional cancellation must not populate the failure view");
            vm.DisposeSimulationService();
        }
        Require(reports == 0, "User cancellation must not be reported as a worker crash");
        Require((ProcessField.GetValue(service) != null) == reusable,
            "CONFIG cancellation must discard the worker; cooperative RUN abort may reuse it");
        Console.WriteLine($"Passed cancellation mode {mode} without false crash reporting.");
    }

    private static async Task CheckLaunchFailure()
    {
        using var service = new Geant4SimulationService();
        var engine = Engine();
        engine.WorkerExePath = Path.Combine(AppContext.BaseDirectory, "missing-worker-" + Guid.NewGuid().ToString("N") + ".exe");
        WorkerProcessException failure;
        try
        {
            await (Task)Ensure.Invoke(service, new object?[] { engine, 1, CancellationToken.None, "{}", 731L })!;
            throw new Exception("Expected worker launch failure");
        }
        catch (WorkerProcessException ex) { failure = ex; }
        try
        {
            Require(failure.Phase == "initialization" && failure.ExitCode == null && failure.ReportPath != null,
                "Unstarted processes must retain the launch error without inventing an exit code");
            Require(failure.InnerException is System.ComponentModel.Win32Exception && File.Exists(failure.ReportPath),
                "Launch error and persistent report were lost");
            Require(ProcessField.GetValue(service) == null && ChannelField.GetValue(service) == null,
                "Unstarted process must be cleaned up");
            Console.WriteLine("Passed missing-executable launch failure and cleanup.");
        }
        finally { if (failure.ReportPath != null) File.Delete(failure.ReportPath); }
    }

    private static async Task CheckNativeSmoke()
    {
        foreach (bool room in new[] { false, true })
        {
            using var service = new Geant4SimulationService();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var config = new SimulationConfig
            {
                TotalEvents = 10, Threads = 1, Seed = 731, RecordTrajectories = false,
                Environment = new EnvironmentConfig { Surroundings = room ? "counting_room" : "open_atmosphere" }
            };
            var spectrum = await service.RunSimulationAsync(config, cancellation.Token);
            Require(spectrum.Metadata.TotalEvents == 10, "Native smoke test lost histories");
            Console.WriteLine($"Passed native one-thread/10-history {(room ? "concrete-room" : "bare-environment")} smoke test.");
        }
    }

    private static async Task CheckViewModelOperations()
    {
        // Let normal engine discovery find this test apphost beside the test DLL.
        // Never replace an existing binary. Remove only the copy we created.
        string path = Path.Combine(AppContext.BaseDirectory, "g4_worker_nai.exe");
        File.Copy(Environment.ProcessPath!, path, overwrite: false);
        try
        {
            var vm = new MainViewModel { TotalEvents = 10 };
            try
            {
                using var service = new Geant4SimulationService();
                Require(service.DiscoverEngine().WorkerExePath == path, "Expected the isolated rejecting worker");
                await Check("MCA acquisition", () => vm.RunSimulationAsync());
                await Check("3D trace", () => vm.RunTrajectorySimulationAsync(append: false));
                await Check("Continuous acquisition", vm.ToggleContinuousAcquisitionAsync);

                async Task Check(string operation, Func<Task> start)
                {
                    var previous = vm.LatestWorkerFailure;
                    long operationId = vm.WorkerLog.CurrentOperation;
                    await start().WaitAsync(TimeSpan.FromSeconds(15));
                    var failure = vm.LatestWorkerFailure;
                    try
                    {
                        Require(vm.WorkerLog.CurrentOperation == operationId + 1 && failure != null &&
                            !ReferenceEquals(previous, failure) && failure.Operation == operation &&
                            failure.Phase == "geometry configuration" && failure.Reason.Contains("deliberate CONFIG rejection") &&
                            failure.CanOpenReport && File.Exists(failure.ReportPath) && !vm.IsSimulationBusy,
                            $"{operation}: worker failure did not reach the view model ({vm.StatusText})");
                        if (operation == "Continuous acquisition")
                            Require(vm.StatusText.Contains("failed") && vm.SummaryText == failure!.Summary,
                                "Continuous finalization must not present a worker failure as a successful stop");
                    }
                    finally
                    {
                        if (!ReferenceEquals(previous, failure) && failure?.ReportPath != null) File.Delete(failure.ReportPath);
                    }
                }
            }
            finally { vm.DisposeSimulationService(); }
            Console.WriteLine("Passed real batch, trace and streaming view-model failure routes.");
        }
        finally { File.Delete(path); }
    }

    private static int FakeWorker(int mode)
    {
        if (mode == 101) { Console.Error.WriteLine("startup diagnostic"); return 42; }
        Console.WriteLine("DAEMON_READY");
        while (Console.ReadLine() is string command)
        {
            if (command == "EXIT") return 0;
            if (command == "PING") { Console.WriteLine("PONG"); continue; }
            if (command.StartsWith("CONFIG ", StringComparison.Ordinal))
            {
                if (mode == 102) { Console.Error.WriteLine("configuration diagnostic"); return 0; }
                if (mode == 105) { Console.WriteLine("CANCEL_READY"); continue; }
                if (mode == 106) { Console.Error.WriteLine("native rejection diagnostic"); Console.WriteLine("ERROR: deliberate CONFIG rejection"); continue; }
                Console.WriteLine("OK:CONFIG");
            }
            if (command.StartsWith("RUN ", StringComparison.Ordinal))
            {
                if (mode == 103)
                {
                    Console.Error.WriteLine("early diagnostic before progress flood");
                    for (int i = 0; i < 600; i++) Console.WriteLine("diagnostic " + i + new string('x', 4096));
                    Console.Error.WriteLine("final native diagnostic");
                    Environment.Exit(AccessViolation);
                }
                if (mode == 104) { Console.Error.WriteLine("truncated spectrum diagnostic"); Console.WriteLine("FRAME_SPECTRUM:"); return 42; }
                if (mode == 109) { Console.Error.WriteLine("truncated trajectory diagnostic"); Console.WriteLine("FRAME_TRAJECTORIES:"); return 42; }
                if (mode == 107) Console.WriteLine("CANCEL_READY");
                if (mode == 110)
                {
                    Console.Error.WriteLine("worker diagnostic without severity");
                    Console.WriteLine("first calibration message");
                    Console.WriteLine("next CALIBRATION message");
                    Console.WriteLine(new string('x', 32768) + " end of a long line");
                    for (int i = 0; i < 100; i++) Console.WriteLine($"worker output {i}");
                }
            }
            if (mode == 110 && command == "BURST")
            {
                for (int i = 0; i < 12500; i++) Console.WriteLine($"diagnostic {i}  |  simulated progress");
                Console.WriteLine("burst complete");
            }
            if (mode == 110 && command == "FAIL") return 42;
            if (command == "ABORT") Console.WriteLine("RUN_ABORTED");
        }
        return 0;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
