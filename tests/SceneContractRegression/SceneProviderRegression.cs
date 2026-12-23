using System.Collections.Concurrent;
using System.Threading.Channels;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static class SceneProviderRegression
{
    private sealed class ControlledTransport(NativeGeometryScene template) : IGeometryExportTransport
    {
        public record Call(PreparedGeometryExport Request, CancellationToken Token, TaskCompletionSource<NativeGeometryScene> Result);
        public readonly Channel<Call> Calls = Channel.CreateUnbounded<Call>();
        public string? Stamp = "initial";
        public GeometryExporterLocation? Locate() => Stamp is { } stamp ? new("mock", "", "", stamp) : null;

        public Task<NativeGeometryScene> ExportAsync(GeometryExporterLocation location, PreparedGeometryExport request, CancellationToken cancellation)
        {
            var result = new TaskCompletionSource<NativeGeometryScene>(TaskCreationOptions.RunContinuationsAsynchronously);
            Require(Calls.Writer.TryWrite(new(request, cancellation, result)), "Mock queue closed.");
            return result.Task;
        }

        public void Complete(Call call, bool partial = false)
        {
            var scene = template with
            {
                MeshKey = GeometryMeshCacheKey.Create(call.Request.Preview.Digest, call.Request.Detail,
                    template.MeshKey.ExporterVersion, template.Identity.GeometryBuildId, template.Identity.ToolkitVersion,
                    nativeInputDigest: call.Request.NativeInputDigest),
                NativeInputDigest = call.Request.NativeInputDigest,
                Status = partial
                    ? SceneAvailabilityStatus.Partial(SceneSourceKind.NativeExport, "Mock missing mesh.", "matrix")
                    : template.Status
            };
            call.Result.SetResult(scene);
        }

        public Task<Call> Take() => Calls.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class Owner : IDisposable
    {
        private readonly ConcurrentQueue<Action> _pending = new();
        public readonly List<GeometrySceneUpdate> Updates = [];
        public GeometrySceneSubscription Scene { get; }

        public Owner(GeometrySceneService service, bool draft = false, TimeSpan? delay = null)
        {
            Scene = new(service, draft ? SceneScopeId.ForDraft() : SceneScopeId.ForMain(Guid.NewGuid().ToString("N")),
                _pending.Enqueue, Updates.Add, delay);
        }

        public void Drain()
        {
            while (_pending.TryDequeue(out var action)) action();
        }

        public GeometrySceneUpdate Current { get { Drain(); return Updates[^1]; } }

        public void Dispose() => Scene.Dispose();
    }

    public static async Task Run(string helper, string worker, string evidence)
    {
        helper = Path.GetFullPath(helper);
        worker = Path.GetFullPath(worker);
        Directory.CreateDirectory(evidence);
        var vm = Vial();
        var config = vm.CreateSimulationConfig(731, 1000, threads: 1);
        var request = Prepare(config);
        var transport = new GeometryExporterProcess(helper);
        var location = transport.Locate() ?? throw new IOException($"Missing {helper} runtime.");
        Require(new GeometryExporterProcess().Locate()?.Executable == helper, "Development helper discovery chose a different executable");
        var service = new GeometrySceneService(transport);
        var watch = Stopwatch.StartNew();
        var native = await service.GetAsync(request, default).ConfigureAwait(false);
        var cold = watch.Elapsed.TotalMilliseconds;
        var warm = new List<double>();
        for (int count = 0; count < 10; count++)
        {
            var same = Prepare(config);
            watch.Restart();
            Require(ReferenceEquals(await service.GetAsync(same, default).ConfigureAwait(false), native), "Warm request did not share the immutable package");
            warm.Add(watch.Elapsed.TotalMilliseconds);
        }
        Require(service.Metrics is { Exports: 1, CacheHits: 10 }, service.Metrics.ToString());
        Console.WriteLine($"Exporter {helper} SHA-256 {Hash(helper)}");
        Console.WriteLine($"Format 1 / build {native.Identity.GeometryBuildId} / {native.Identity.ToolkitVersion}");
        Console.WriteLine($"Cold {cold:F2} ms. Warm ms [{string.Join(", ", warm.Select(ms => ms.ToString("F2")))}]. {service.Metrics}");
        Require(native.Status.State == SceneTrustState.NativePreview, native.Status.Reason);
        var sample = native.Placements.Single(p => p.PartId == "matrix");
        Near(sample.Descriptor.GetProperty("shape").GetProperty("heightMm").GetDouble(), .70, "native physical vial");
        Near(native.EmissionRegions[0].GetProperty("heightMm").GetDouble(), .70, "native sampled vial extent");
        Near(request.Preview.ResolvedDimensions!.Source.EffectiveVialFillHeight.ValueMm, .70, "local vial");
        Near(SourceDisplayDimensions.From(vm).FillHeight, .70, "Classic rendering vial");
        vm.MatrixFillHeightMm = .1;
        Near(SourceDisplayDimensions.From(vm).FillHeight, .5, "Classic native vial floor");
        vm.MatrixFillHeightMm = 15;
        Near(SourceDisplayDimensions.From(vm).FillHeight, 15, "Classic normal vial fill");
        var detailed = await service.GetAsync(Prepare(config, MeshDetailPolicy.High), default).ConfigureAwait(false);
        Require(detailed.Identity.CompareWith(native.Identity).IsMatched && detailed.MeshKey != native.MeshKey, "Detail confused identity");
        Console.WriteLine("0.70 mm local, Classic and native vial, 0.50 mm floor, 15 mm normal fill. Mesh detail changes only cache identity.");

        await CheckMalformedPackage(location, request, evidence).ConfigureAwait(false);
        await CheckScheduling(native, config).ConfigureAwait(false);
        await CheckCache(native, config).ConfigureAwait(false);
        await CheckRealProcessFailures(config, worker, evidence, native).ConfigureAwait(false);
        vm.DisposeSimulationService();
    }

    private static async Task CheckMalformedPackage(GeometryExporterLocation location, PreparedGeometryExport request, string evidence)
    {
        string folder = Path.Combine(evidence, "vial-native");
        string input = Path.Combine(evidence, "vial-request.json");
        File.WriteAllBytes(input, request.Json);
        var start = new ProcessStartInfo(location.Executable) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(input);
        start.ArgumentList.Add(folder);
        Geant4SimulationService.ConfigureGeant4Environment(start.Environment, location.RuntimeDirectory, location.DataDirectory);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        Require(process.ExitCode == 0, "Could not collect raw fixture package.");

        string test = Path.Combine(evidence, "negative");
        Directory.CreateDirectory(test);
        string manifest = Path.Combine(test, "manifest.json");
        string meshes = Path.Combine(test, "meshes.bin");
        string original = File.ReadAllText(Path.Combine(folder, "manifest.json"));
        byte[] bytes = File.ReadAllBytes(Path.Combine(folder, "meshes.bin"));
        void Mutate(string name, Action<JsonNode> mutation)
        {
            var json = JsonNode.Parse(original)!;
            mutation(json);
            File.WriteAllText(manifest, json.ToJsonString());
            Reject(name);
        }
        void Reject(string label)
        {
            try { GeometryPackageReader.Read(test, request, default); }
            catch (InvalidDataException ex)
            {
                Console.WriteLine($"Rejected {label}. {ex.Message}");
                return;
            }
            throw new InvalidOperationException($"Reader accepted {label}");
        }

        File.WriteAllBytes(meshes, bytes);
        Mutate("unsupported schema", json => json["schemaVersion"] = 2);
        Mutate("unsupported exporter", json => json["exporterVersion"] = "2");
        Mutate("wrong request ID", json => json["requestId"] = Guid.NewGuid().ToString("N"));
        Mutate("wrong native input digest", json => json["nativeInputDigest"] = new string('A', 64));
        Mutate("wrong constructed digest", json => json["physicalDigest"] = new string('B', 64));
        Mutate("wrong units", json => json["angleUnit"] = "deg");
        Mutate("wrong transform convention", json => json["transformConvention"] = "transposed");
        Mutate("incorrect world placement", json => json["descriptor"]!["placements"]![2]!["worldTransform"]!["translationMm"]![0] = .125);
        Mutate("oversized placement count", json => json["placementCount"] = 1_000_000);
        Mutate("oversized vertex count", json => json["meshes"]![0]!["vertices"]!["count"] = int.MaxValue);
        Mutate("unaligned offset", json => json["meshes"]![0]!["triangles"]!["offsetBytes"] = 7);
        Mutate("inconsistent coverage", json => json["coverage"] = "partial");

        File.WriteAllText(manifest, original[..100]);
        Reject("truncated manifest");
        File.WriteAllText(manifest, original.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1"));
        Reject("duplicate key");
        using (var oversized = File.Create(manifest)) oversized.SetLength(32 * 1024 * 1024 + 1);
        Reject("oversized manifest");
        File.WriteAllText(manifest, original);
        File.WriteAllBytes(meshes, bytes[..^1]);
        Reject("truncated binary");
        var wrong = bytes.ToArray();
        BitConverter.GetBytes(float.NaN).CopyTo(wrong, 0);
        File.WriteAllBytes(meshes, wrong);
        Reject("nonfinite mesh coordinate");
        int indexOffset = JsonNode.Parse(original)!["meshes"]![0]!["triangles"]!["offsetBytes"]!.GetValue<int>();
        BitConverter.GetBytes(uint.MaxValue).CopyTo(wrong, indexOffset);
        Array.Copy(bytes, wrong, 4);
        File.WriteAllBytes(meshes, wrong);
        Reject("out-of-range index");
        File.Delete(meshes);
        File.Delete(manifest);
        Directory.Delete(test);
    }

    private static async Task CheckScheduling(NativeGeometryScene native, SimulationConfig a)
    {
        var mock = new ControlledTransport(native);
        var service = new GeometrySceneService(mock);
        using var main = new Owner(service);
        using var partner = new Owner(service);
        using var draft = new Owner(service, draft: true, delay: TimeSpan.Zero);
        var b = Vial(51).CreateSimulationConfig();
        var c = Vial(52).CreateSimulationConfig();

        var first = main.Scene.SubmitAsync(a);
        var firstCall = await mock.Take().ConfigureAwait(false);
        var secondConsumer = partner.Scene.SubmitAsync(a);
        await Eventually(() => service.Metrics.Coalesced == 1).ConfigureAwait(false);
        // Closing a consumer must leave the shared A job alive. Main then submits B.
        partner.Scene.Dispose();
        await secondConsumer.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(!firstCall.Token.IsCancellationRequested, "Shared work was cancelled by a closing consumer");
        var second = main.Scene.SubmitAsync(b);
        var secondCall = await mock.Take().ConfigureAwait(false);
        Require(firstCall.Token.IsCancellationRequested, "Superseded request was not cancelled");
        mock.Complete(secondCall);
        await second.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        mock.Complete(firstCall);
        await first.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(main.Current.NativeScene?.MeshKey.RequestDigest == secondCall.Request.Preview.Digest, "Reversed response replaced B");
        partner.Drain();
        Require(partner.Updates.All(u => u.NativeScene is null), "Disposed viewport accepted a queued result");

        var returning = main.Scene.SubmitAsync(a);
        ControlledTransport.Call newA;
        try { newA = await mock.Take().ConfigureAwait(false); }
        catch (TimeoutException ex) { throw new InvalidOperationException($"Return A: {returning.Status} {main.Current.Status} {service.Metrics}", ex); }
        Require(newA.Request.RequestId != firstCall.Request.RequestId, "Cancelled A reused its old response");
        mock.Complete(newA);
        await returning.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(main.Current.Status.State == SceneTrustState.NativePreview &&
            main.Current.NativeScene?.MeshKey.RequestDigest == newA.Request.Preview.Digest, "A to B to A failed");

        Console.WriteLine("A, B and returning A delivered.");
        var lastCommitted = main.Scene.LastReadyCommitted;
        var failed = main.Scene.SubmitAsync(Vial(78).CreateSimulationConfig());
        (await mock.Take().ConfigureAwait(false)).Result.SetException(new IOException("Injected export interruption."));
        await failed.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(main.Current is { Status.State: SceneTrustState.Failed, NativeScene: null, LocalPreview: not null } &&
            ReferenceEquals(main.Scene.LastReadyCommitted, lastCommitted), "Failed request replaced the last validated committed scene");
        var recovered = main.Scene.SubmitAsync(a);
        await recovered.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(ReferenceEquals(main.Current.NativeScene, lastCommitted), "Returning after failure did not recover the exact committed cache");
        var pending = draft.Scene.SubmitAsync(c);
        var draftCall = await mock.Take().ConfigureAwait(false);
        Require(draft.Current is { Status.State: SceneTrustState.Pending, LocalPreview: not null }, "Pending draft lacks local preview");
        draft.Scene.Supersede(showStatus: true);
        Require(draft.Current is { Status.State: SceneTrustState.Stale, NativeScene: null }, "Superseded scene remained eligible");
        draft.Scene.Dispose();
        mock.Complete(draftCall, partial: true);
        await pending.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(draft.Current.NativeScene is null && main.Current.NativeScene is not null, "Draft cancel affected committed scene");

        Console.WriteLine("Draft cancellation verified.");
        using var typing = new Owner(service, draft: true, delay: TimeSpan.FromMilliseconds(180));
        var edits = Enumerable.Range(0, 14).Select(i => typing.Scene.SubmitAsync(Vial(60 + i).CreateSimulationConfig())).ToArray();
        var last = await mock.Take().ConfigureAwait(false);
        Near(last.Request.Preview.Input.Detector.WorldPositionMm.Y, 73, "debounced draft");
        mock.Complete(last, partial: true);
        await Task.WhenAll(edits).WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(typing.Current.Status.State == SceneTrustState.Partial && mock.Calls.Reader.Count == 0, "Rapid edits exported intermediate states");
        _ = typing.Scene.SubmitAsync(null, "Unparsed number");
        Require(typing.Current.Status.State == SceneTrustState.Invalid && typing.Current.NativeScene is null, "Invalid draft retained native scene");

        var matching = EventBatchIdentity.CreateUnknown(1, 1) with { WorldIdentity = native.Identity };
        Require(SceneTrustEvaluator.EvaluateEventOverlay(native.Status, [matching]).CanRenderAnyEvents, "Native run failed to match");
        Require(!SceneTrustEvaluator.EvaluateEventOverlay(native.Status, [matching], isPureGeometryPreview: true).CanRenderAnyEvents,
            "Draft was eligible for events");
        var wrong = matching with { WorldIdentity = matching.WorldIdentity with { PhysicalDigest = new string('F', 64) } };
        Require(SceneTrustEvaluator.EvaluateEventOverlay(native.Status, [wrong]).EffectiveState == SceneTrustState.Unmatched, "Wrong world matched");
        Require(!SceneTrustEvaluator.EvaluateEventOverlay(SceneAvailabilityStatus.Stale(SceneSourceKind.NativeExport), [matching]).CanRenderAnyEvents,
            "Stale native scene matched");
        Console.WriteLine($"Reversed completion, A→B→A, independent draft cancellation, disposal, pending/stale/partial/invalid, 14 edits→1 export, compatible and wrong runs. {service.Metrics}");
    }

    private static async Task CheckCache(NativeGeometryScene native, SimulationConfig a)
    {
        var mock = new ControlledTransport(native);
        var service = new GeometrySceneService(mock, cacheCount: 1, cacheBytes: native.CacheBytes);
        var request = Prepare(a);
        async Task<NativeGeometryScene> Export(PreparedGeometryExport item)
        {
            var task = service.GetAsync(item, default);
            mock.Complete(await mock.Take().ConfigureAwait(false));
            return await task.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        }

        var first = await Export(request).ConfigureAwait(false);
        mock.Stamp = null;
        Require(ReferenceEquals(await service.GetAsync(Prepare(a), default).ConfigureAwait(false), first), "Cached native scene lost during helper outage");
        using var offline = new Owner(service, draft: true, delay: TimeSpan.Zero);
        await offline.Scene.SubmitAsync(Vial(55).CreateSimulationConfig()).WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        Require(offline.Current is { Status.State: SceneTrustState.Unavailable, LocalPreview: not null, NativeScene: null },
            "Offline draft was unavailable or inherited different geometry");

        mock.Stamp = "different-runtime";
        var rebuilt = await Export(request).ConfigureAwait(false);
        Require(!ReferenceEquals(rebuilt, first), "Different native runtime passed cache compatibility unchecked");
        // Both raw vial inputs clamp to the same Stage 01 height. They still need different cache entries.
        var low = Vial();
        low.MatrixFillHeightMm = .1;
        var alternate = Vial();
        alternate.MatrixFillHeightMm = .2;
        var rawA = Prepare(low.CreateSimulationConfig());
        var rawB = Prepare(alternate.CreateSimulationConfig());
        Require(rawA.Preview.Digest == rawB.Preview.Digest && rawA.NativeInputDigest != rawB.NativeInputDigest, "Raw-input collision fixture");
        await Export(rawA).ConfigureAwait(false);
        await Export(rawB).ConfigureAwait(false);
        Require(service.Metrics is { CachedScenes: 1, Exports: 4, CacheHits: 1 }, service.Metrics.ToString());
        Console.WriteLine($"Offline exact hit, uncached offline local draft, runtime invalidation, same normalized digest with distinct native inputs and bounded LRU. {service.Metrics}");
    }

    public static int FakeExporter()
    {
        var mode = Environment.GetEnvironmentVariable("GS_TEST_SCENE_PROCESS");
        if (mode == "stall")
        {
            Console.WriteLine(Environment.ProcessId);
            File.WriteAllText(Environment.GetEnvironmentVariable("GS_TEST_SCENE_PID")!, Environment.ProcessId.ToString());
            Thread.Sleep(30_000);
        }
        // Both streams exceed a pipe buffer.
        for (int i = 0; i < 256; i++)
        {
            Console.Out.WriteLine(new string('o', 1024));
            Console.Error.WriteLine(new string('e', 1024));
        }
        Console.Error.WriteLine("Synthetic exporter crash");
        return 17;
    }

    private static async Task CheckRealProcessFailures(SimulationConfig a, string worker, string evidence, NativeGeometryScene native)
    {
        string staged = Path.Combine(AppContext.BaseDirectory, "g4_worker_nai.exe");
        string pidFile = Path.Combine(evidence, "terminated-helper.pid");
        string reference = Path.Combine(evidence, "reference.rndm");
        string concurrent = Path.Combine(evidence, "concurrent.rndm");
        var tempBefore = Directory.EnumerateDirectories(Path.GetTempPath(), "GammaSandbox-Geometry-*").ToHashSet();
        var environment = new ProcessStartInfo().Environment;
        Geant4SimulationService.ConfigureGeant4Environment(environment,
            Path.Combine(Geant4SimulationService.Geant4InstallPath, "bin"), Geant4SimulationService.Geant4DataPath);
        foreach (var (key, value) in environment.Where(entry => entry.Key.Equals("PATH", StringComparison.OrdinalIgnoreCase) || entry.Key.StartsWith("G4")))
            Environment.SetEnvironmentVariable(key, value);
        var process = new GeometryExporterProcess(Environment.ProcessPath!);
        using var owner = new Owner(new GeometrySceneService(process, TimeSpan.FromSeconds(1)), draft: true, delay: TimeSpan.Zero);
        File.Copy(worker, staged, overwrite: false);
        try
        {
            async Task<McaSpectrum> Acquire(string checkpoint)
            {
                var config = Vial().CreateSimulationConfig(731, 50_000, threads: 1);
                config.SaveEngineStatusPath = checkpoint;
                using var acquisition = new Geant4SimulationService();
                Require(acquisition.DiscoverEngine().WorkerExePath == staged && Hash(staged) == Hash(worker), "Wrong acquisition worker");
                return await acquisition.RunSimulationAsync(config).WaitAsync(TimeSpan.FromSeconds(40)).ConfigureAwait(false);
            }

            var baseline = await Acquire(reference).ConfigureAwait(false);
            Environment.SetEnvironmentVariable("GS_TEST_SCENE_PROCESS", "stall");
            Environment.SetEnvironmentVariable("GS_TEST_SCENE_PID", pidFile);
            var acquisitionTask = Acquire(concurrent);
            var failingDraft = owner.Scene.SubmitAsync(Vial(72).CreateSimulationConfig());
            await Eventually(() => File.Exists(pidFile), TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Require(!acquisitionTask.IsCompleted, "Acquisition finished before fault injection could overlap it");
            await failingDraft.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Require(owner.Current is { Status.State: SceneTrustState.Failed, LocalPreview: not null, NativeScene: null } &&
                owner.Current.Status.Reason.Contains("exceeded"), "Timeout did not retain local draft");
            int pid = int.Parse(File.ReadAllText(pidFile));
            Require(!Process.GetProcesses().Any(candidate => candidate.Id == pid), "Timed out helper survived");
            var result = await acquisitionTask.ConfigureAwait(false);
            Require(baseline.RawCounts.SequenceEqual(result.RawCounts), "Concurrent draft export changed MCA bins");
            Require(File.ReadAllBytes(reference).SequenceEqual(File.ReadAllBytes(concurrent)), "Concurrent export changed PRNG checkpoint");
            foreach (string suffix in new[] { ".physics.json", ".source.json" })
                Require(File.ReadAllBytes(reference + suffix).SequenceEqual(File.ReadAllBytes(concurrent + suffix)), $"Checkpoint {suffix} changed");
            Console.WriteLine($"Concurrent 50,000-history MCA. Worker SHA-256 {Hash(worker)}. Same bins, checkpoint {Hash(concurrent)} and sidecars. Killed helper PID {pid}.");

            using (var traced = new Geant4SimulationService())
            {
                var config = Vial().CreateSimulationConfig(731, 8, recordTrajectories: true, maxTrajectories: 8, threads: 1);
                var run = await traced.RunSimulationWithEventsAsync(config).WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
                var batch = run.TraceBatch ?? throw new InvalidOperationException("Real worker omitted the completed trace batch.");
                Require(SceneTrustEvaluator.EvaluateEventOverlay(native.Status, [batch.Identity]).CanRenderAnyEvents,
                    "Real Stage 02A batch identity did not match the managed native scene");
                Require(!SceneTrustEvaluator.EvaluateEventOverlay(SceneAvailabilityStatus.DraftPreview("Local"), [batch.Identity])
                    .CanRenderAnyEvents, "Real batch was eligible on the local preview");
                Console.WriteLine($"Independently built Stage 02A trace matched {batch.Events.Length} events to the current native scene.");
            }

            Environment.SetEnvironmentVariable("GS_TEST_SCENE_PROCESS", "crash");
            var crashService = new GeometrySceneService(process);
            using var crash = new Owner(crashService);
            await crash.Scene.SubmitAsync(a).WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
            Require(crash.Current.Status is { State: SceneTrustState.Failed } &&
                crash.Current.Status.Reason.StartsWith("Geometry exporter exited with code 17") &&
                crash.Current.Status.Reason.Contains("Synthetic exporter crash") &&
                crashService.Metrics is { Exports: 1, Failures: 1, CachedScenes: 0 },
                "Noisy crash failed to preserve diagnostics or poisoned cache.");
            Require(Directory.EnumerateDirectories(Path.GetTempPath(), "GammaSandbox-Geometry-*").All(tempBefore.Contains),
                "An interrupted exporter left a temporary directory");
            Console.WriteLine($"Crash reported after draining >256 KiB on both pipes. No retry, orphan or leaked request directory. {crashService.Metrics}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GS_TEST_SCENE_PROCESS", null);
            Environment.SetEnvironmentVariable("GS_TEST_SCENE_PID", null);
            File.Delete(staged);
        }
    }

    internal static MainViewModel Vial(double y = 50) => new()
    {
        SourceGeometry = "cylinder_vial", ContainerWallMm = 1, VialOuterRadiusMm = 11, VialHeightMm = 50,
        VialFillVolumeMl = .22, DetectorRadiusMm = 38.1, DetectorLengthMm = 76.2, DetectorYMm = y, Threads = 1
    };

    private static PreparedGeometryExport Prepare(SimulationConfig config, MeshDetailPolicy? detail = null)
    {
        var scope = SceneScopeId.ForMain();
        var revision = new SceneRevisionId(scope, 1);
        return PreparedGeometryExport.Create(SceneSnapshotAdapter.CreateGeometryRequest(config, scope, revision), config,
            detail ?? MeshDetailPolicy.Standard);
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static async Task Eventually(Func<bool> condition, TimeSpan? limit = null)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Require(clock.Elapsed < (limit ?? TimeSpan.FromSeconds(4)), "Condition timed out");
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    internal static void Near(double actual, double expected, string label) =>
        Require(Math.Abs(actual - expected) < 1e-6, $"{label}: expected {expected}, observed {actual}");

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
