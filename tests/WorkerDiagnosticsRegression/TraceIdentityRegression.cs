using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

internal static partial class Program
{
    private static readonly JsonSerializerOptions LegacyOptions = new() { PropertyNameCaseInsensitive = true };

    private static async Task CheckTraceIdentity(string worker, string legacy, string exporter, string evidence)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        Directory.CreateDirectory(evidence);
        string stagedWorker = Path.Combine(AppContext.BaseDirectory, "g4_worker_nai.exe");
        var vm = new MainViewModel
        {
            SourceGeometry = "cylinder_vial",
            ContainerWallMm = 1,
            VialOuterRadiusMm = 11,
            VialHeightMm = 50,
            VialFillVolumeMl = .22,
            DetectorRadiusMm = 38.1,
            DetectorLengthMm = 76.2,
            DetectorYMm = 50,
            HistoriesToTrace = 8,
            Threads = 1
        };
        var config = vm.CreateSimulationConfig(731, 8, recordTrajectories: true, maxTrajectories: 8, threads: 1);
        config.RestorePrngAfterRun = true;

        try
        {
            using var service = new Geant4SimulationService();
            File.Copy(worker, stagedWorker, overwrite: false);
            try
            {
                CheckWorkerPath(service, stagedWorker);
                var completed = await service.RunSimulationWithEventsAsync(config, token);
                var batch = completed.TraceBatch ?? throw new InvalidOperationException("Missing native trace batch");
                Require(batch.Identity.WorldIdentity.CanProduceMatch, "Worker geometry identity missing");
                Require(batch.Events.Length == completed.Spectrum.Trajectories!.Count, "Batch lost raw events");
                Require(batch.Events.Any(evt => evt.NativeEventId == 0), "Missing native event zero");
                Require(batch.Events[0].Tracks[0].TrackId == completed.Spectrum.Trajectories![0].Tracks[0].TrackId,
                    "Original track ID lost");

                var reference = await ExportScene(config, exporter, evidence, token);
                Require(reference.CompareWith(batch.Identity.WorldIdentity).IsMatched, "Managed comparison rejected independently built world");
                CheckIdentityVariants(batch, reference);

                await vm.RunTrajectorySimulationAsync(append: false);
                Require(vm.RecordedEvents.Batches.Length == 1 && vm.RecordedEvents.Batches[0].Identity.WorldIdentity.CanProduceMatch,
                    vm.StatusText);
                var first = vm.RecordedEvents.Batches[0];
                var selectedEvent = vm.Trajectories[1];
                vm.SelectedTrajectoryEvent = selectedEvent;
                await vm.RunTrajectorySimulationAsync(append: true);
                Require(vm.RecordedEvents.Batches.Length == 2 && vm.RecordedEvents.Batches[0] == first &&
                    ReferenceEquals(vm.SelectedTrajectoryEvent, selectedEvent), vm.StatusText);
                var second = vm.RecordedEvents.Batches[1];
                Require(first.Identity.BatchId != second.Identity.BatchId &&
                    second.Identity.SequenceNumber > first.Identity.SequenceNumber &&
                    second.Events[0].NativeEventId == 0 &&
                    second.Events[0].DisplayEventId > first.Events[^1].DisplayEventId &&
                    vm.RawTrajectories.Count == first.Events.Length + second.Events.Length,
                    "Append relabeled native event zero or lost batch identity");
                Require(reference.CompareWith(second.Identity.WorldIdentity).IsMatched &&
                    vm.EventGeometryStatus.Contains("Native event #0") && !vm.ClassicOverlay.CanRenderAnyEvents,
                    "Classic must preserve raw inspection and suppress unverified overlay");
                var snapshot = vm.RecordedEvents;
                vm.AppearanceMode = AppAppearanceMode.Dark;
                vm.ColorSettings.BackgroundColor = Avalonia.Media.Color.Parse("#FF334455");
                Require(vm.RecordedEvents.CacheKey == snapshot.CacheKey &&
                    vm.RecordedEvents.Batches[0].Identity.WorldIdentity == first.Identity.WorldIdentity,
                    "Appearance change affected recorded identity");
                Console.WriteLine($"Completed VM Trace and Append. Two distinct batches retain native event 0 and {vm.RawTrajectories.Count} raw events.");

                vm.HistoriesToTrace = 4096;
                var cancelled = vm.RunTrajectorySimulationAsync(append: true);
                vm.StopTrajectorySimulation();
                await cancelled.WaitAsync(token);
                Require(ReferenceEquals(vm.RecordedEvents, snapshot) && vm.StatusText.Contains("stopped by user"),
                    "Cancelling Append changed the completed batches or selected event");
                Console.WriteLine("Cancelled VM Append preserved both completed batches and their identities.");

                vm.HistoriesToTrace = 8;
                var delivery = new TraceDeliveryContext();
                var priorContext = SynchronizationContext.Current;
                Task lateAppend;
                try
                {
                    SynchronizationContext.SetSynchronizationContext(delivery);
                    lateAppend = vm.RunTrajectorySimulationAsync(append: true);
                }
                finally { SynchronizationContext.SetSynchronizationContext(priorContext); }
                var (resume, state) = await delivery.Completion.Task.WaitAsync(token);
                Require(vm.IsTracingTrajectories && !lateAppend.IsCompleted && ReferenceEquals(vm.RecordedEvents, snapshot),
                    "The result changed displayed events before its queued delivery");
                vm.StopTrajectorySimulation();
                resume(state);
                await lateAppend.WaitAsync(token);
                Require(ReferenceEquals(vm.RecordedEvents, snapshot) && vm.SelectedTrajectoryEvent == selectedEvent &&
                    vm.StatusText.Contains("stopped by user"), "A completed Append delivered after Stop replaced the snapshot");
                Console.WriteLine("Stopped a native Append after worker completion and before its queued UI delivery. The earlier snapshot and selection survived.");

                var metadata = JsonSerializer.SerializeToNode(completed.Spectrum.Metadata)!.AsObject();
                metadata.Remove("DetectorConfiguration");
                metadata["geometryIdentity"] = MakeIdentityNode(batch.Identity.WorldIdentity);
                Require(metadata.Deserialize<SpectrumMetadata>(LegacyOptions)?.TotalEvents == config.TotalEvents,
                    "Legacy metadata model rejected new geometry field");
                var fakeFrames = Path.Combine(evidence, "managed-protocol-fixture.json");
                File.WriteAllText(fakeFrames, JsonSerializer.Serialize(new
                {
                    Metadata = metadata,
                    Raw = Convert.ToBase64String(new byte[config.Channels * sizeof(long)]),
                    Trajectories = completed.Spectrum.Trajectories
                }));
            }
            finally
            {
                service.ShutdownDaemon();
                vm.DisposeSimulationService();
                File.Delete(stagedWorker);
            }

            File.Copy(legacy, stagedWorker, overwrite: false);
            try
            {
                using var oldWorkerService = new Geant4SimulationService();
                CheckWorkerPath(oldWorkerService, stagedWorker);
                var legacyResult = await oldWorkerService.RunSimulationWithEventsAsync(config, token);
                Require(legacyResult.TraceBatch is { Identity.WorldIdentity.Coverage: GeometryCoverageStatus.Unknown }
                    && legacyResult.TraceBatch.Events.Length == config.TotalEvents, "Legacy trace lost inspectable events");
                Console.WriteLine("Stage 02 worker was read by the Stage 02A service with explicitly unknown geometry and complete raw events.");
            }
            finally { File.Delete(stagedWorker); }

            File.Copy(Environment.ProcessPath!, stagedWorker, overwrite: false);
            try
            {
                Environment.SetEnvironmentVariable("GS_TEST_TRACE_FRAMES", Path.Combine(evidence, "managed-protocol-fixture.json"));
                using var fake = new Geant4SimulationService();
                CheckWorkerPath(fake, stagedWorker);
                try
                {
                    await fake.RunSimulationWithEventsAsync(config, token);
                    throw new InvalidOperationException("Aborted result published");
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

                var noIdentity = await fake.RunSimulationWithEventsAsync(config, token);
                Require(noIdentity.TraceBatch?.Identity is { SequenceNumber: 1, WorldIdentity.Coverage: GeometryCoverageStatus.Unknown },
                    "Next completed legacy result inherited an aborted geometry fingerprint");
                var malformed = await fake.RunSimulationWithEventsAsync(config, token);
                Require(malformed.TraceBatch?.Identity is { SequenceNumber: 2, WorldIdentity.Coverage: GeometryCoverageStatus.Unknown },
                    "Malformed optional metadata contaminated the completed batch");
                try
                {
                    await fake.RunSimulationWithEventsAsync(config, token);
                    throw new InvalidOperationException("Partial frame was accepted");
                }
                catch (WorkerProcessException ex)
                {
                    Require(ex.Phase == "trajectory reception", ex.Message);
                    if (ex.ReportPath != null) File.Delete(ex.ReportPath);
                }
                Console.WriteLine("Aborted and short trajectory frames publish no batch. Legacy and malformed results retain independent unknown identity.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("GS_TEST_TRACE_FRAMES", null);
                File.Delete(stagedWorker);
            }
        }
        finally { vm.DisposeSimulationService(); }
    }

    private sealed class TraceDeliveryContext : SynchronizationContext
    {
        internal TaskCompletionSource<(SendOrPostCallback Callback, object? State)> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Post(SendOrPostCallback callback, object? state) => Completion.TrySetResult((callback, state));
    }

    private static void CheckWorkerPath(Geant4SimulationService service, string expected)
    {
        var actual = service.DiscoverEngine().WorkerExePath;
        Require(Path.GetFullPath(actual) == Path.GetFullPath(expected), $"Unexpected worker path {actual}");
        Console.WriteLine($"Worker {actual} SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(actual)))}");
    }

    private static async Task<ConstructedWorldIdentity> ExportScene(SimulationConfig config, string helper, string evidence,
        CancellationToken cancellationToken)
    {
        var request = Path.Combine(evidence, "managed-export-request.json");
        var directory = Path.Combine(evidence, "managed-export");
        var scope = SceneScopeId.ForMain();
        await File.WriteAllBytesAsync(request,
            GeometryExportRequest.Serialize(config, new SceneRevisionId(scope, 1), Guid.NewGuid(), MeshDetailPolicy.Standard),
            cancellationToken);
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, RedirectStandardError = true };
        start.ArgumentList.Add(request);
        start.ArgumentList.Add(directory);
        using var process = Process.Start(start)!;
        var diagnostics = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        Require(process.ExitCode == 0, "Exporter failed " + await diagnostics);
        using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(directory, "manifest.json"), cancellationToken));
        var root = manifest.RootElement;
        Require(root.GetProperty("physicalCoverage").GetString() == "complete", "Exporter physical coverage incomplete");
        return new ConstructedWorldIdentity(root.GetProperty("descriptorVersion").GetInt32(),
            root.GetProperty("physicalDigest").GetString()!, root.GetProperty("geometryBuild").GetString()!,
            root.GetProperty("toolkitVersion").GetString()!, GeometryCoverageStatus.Complete, ImmutableArray<string>.Empty);
    }

    private static JsonObject MakeIdentityNode(ConstructedWorldIdentity identity) => new()
    {
        ["descriptorVersion"] = identity.DescriptorVersion, ["physicalDigest"] = identity.PhysicalDigest,
        ["geometryBuild"] = identity.GeometryBuildId, ["toolkitVersion"] = identity.ToolkitVersion, ["coverage"] = "complete"
    };

    private static void CheckIdentityVariants(ImmutableEventBatch batch, ConstructedWorldIdentity reference)
    {
        ConstructedWorldIdentity world = batch.Identity.WorldIdentity;
        var same = SceneAvailabilityStatus.NativePreview(reference);
        var current = batch.Identity;
        var changed = current with { BatchId = "incorrect-pair", WorldIdentity = world with { PhysicalDigest = new string('F', 64) } };
        var legacy = current with { BatchId = "legacy", WorldIdentity = ConstructedWorldIdentity.Unknown() };
        var incompatible = current with { BatchId = "incompatible", WorldIdentity = world with { GeometryBuildId = "changed" } };
        var partial = current with { BatchId = "partial", WorldIdentity = world with { Coverage = GeometryCoverageStatus.Partial } };
        var mixed = SceneTrustEvaluator.EvaluateEventOverlay(same, [current, changed, legacy, incompatible, partial]);
        Require(mixed.MatchedBatchCount == 1 && mixed.ExcludedBatchCount == 4 && mixed.RawInspectionAvailable &&
            mixed.EligibleBatchIds.SetEquals([current.BatchId]), "Stale pair or bad batch association qualified");
        var collision = SceneTrustEvaluator.EvaluateEventOverlay(same, [current, changed with { BatchId = current.BatchId }]);
        Require(!collision.CanRenderAnyEvents && collision.RawInspectionAvailable, "Ambiguous batch ID qualified");
        Require(!SceneTrustEvaluator.EvaluateEventOverlay(SceneAvailabilityStatus.Stale(SceneSourceKind.NativeExport),
            [current]).CanRenderAnyEvents, "Stale scene qualified");
        Require(!SceneTrustEvaluator.EvaluateEventOverlay(same, [current], isPureGeometryPreview: true).CanRenderAnyEvents,
            "Geometry-only preview qualified for production tracks");
        var metadata = new JsonObject { ["geometryIdentity"] = MakeIdentityNode(world) };
        Require(RunGeometryIdentity.Read(JsonSerializer.SerializeToElement(metadata)).CompareWith(reference).IsMatched,
            "Valid identity failed to parse");
        ((JsonObject)metadata["geometryIdentity"]!)["descriptorVersion"] = 99;
        Require(!RunGeometryIdentity.Read(JsonSerializer.SerializeToElement(metadata)).CanProduceMatch,
            "Unsupported descriptor version qualified");
        using var duplicate = JsonDocument.Parse("{\"geometryIdentity\": null,\"geometryIdentity\":" + MakeIdentityNode(world).ToJsonString() + "}");
        Require(!RunGeometryIdentity.Read(duplicate.RootElement).CanProduceMatch, "Duplicate identity qualified");
        Console.WriteLine("Matching native pair passed. Stale, incompatible, legacy, partial and wrong-batch pairings suppressed while raw inspection stayed available.");
    }

    private static int FakeTraceWorker(string fixturePath)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(fixturePath));
        var source = fixture.RootElement;
        int runs = 0;
        Console.WriteLine("DAEMON_READY");
        while (Console.ReadLine() is { } command)
        {
            if (command == "EXIT") return 0;
            if (command.StartsWith("CONFIG ", StringComparison.Ordinal)) Console.WriteLine("OK:CONFIG");
            if (!command.StartsWith("RUN ", StringComparison.Ordinal)) continue;
            ++runs;
            var metadata = JsonNode.Parse(source.GetProperty("Metadata").GetRawText())!.AsObject();
            if (runs == 2) metadata.Remove("geometryIdentity");
            if (runs == 3) metadata["geometryIdentity"] = "invalid";
            var json = metadata.ToJsonString();
            Console.WriteLine($"FRAME_SPECTRUM:{Encoding.UTF8.GetByteCount(json)}");
            Console.WriteLine(json);
            Console.WriteLine(source.GetProperty("Raw").GetString());
            if (runs == 1) { Console.WriteLine("RUN_ABORTED"); continue; }
            string events = source.GetProperty("Trajectories").GetRawText();
            Console.WriteLine($"FRAME_TRAJECTORIES:{Encoding.UTF8.GetByteCount(events)}");
            if (runs == 4) { Console.WriteLine("["); return 42; }
            Console.WriteLine(events);
            Console.WriteLine("FRAME_END");
        }
        return 0;
    }
}
