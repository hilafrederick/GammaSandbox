using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static class Program
{
    private static int _passed;
    private static readonly List<string> _failures = [];

    private static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("GS_TEST_SCENE_PROCESS") is not null && args.Length == 2)
            return SceneProviderRegression.FakeExporter();
        if (args is ["--provider-gui", var screenshots])
        {
            SceneProviderHostRegression.Run(screenshots);
            return 0;
        }
        if (args is ["--qualify-orbit", var orbitOutput, var orbitSize, var orbitSteps,
                var warmSeconds, var sampleSeconds, var repeats])
        {
            GpuViewportRegression.QualifyOrbit(orbitOutput, orbitSize, int.Parse(orbitSteps),
                int.Parse(warmSeconds), int.Parse(sampleSeconds), int.Parse(repeats));
            return 0;
        }
        if (args is ["--qualify-zoom", var zoomOutput])
        {
            GpuViewportRegression.QualifySchematicZoom(zoomOutput);
            return 0;
        }
        if (args is ["--viewport-input"])
        {
            GpuViewportRegression.CheckViewportInput();
            return 0;
        }
        if (args is ["--phase1-startup", var p1Output])
        {
            Phase1StartupRegression.RunAll(p1Output);
            return 0;
        }
        if (args is ["--phase1-case", var p1Case, var p1CaseOutput])
        {
            Phase1StartupRegression.RunCase(p1Case, p1CaseOutput);
            return 0;
        }
        if (args is ["--phase2-verify", var p2Output])
        {
            Phase2StyleBackendRegression.RunAll(p2Output);
            return 0;
        }
        if (args is ["--phase2-case", var p2Case, var p2CaseOutput])
        {
            Phase2StyleBackendRegression.RunCase(p2Case, p2CaseOutput);
            return 0;
        }
        if (args is ["--phase3-verify", var p3Output])
        {
            Phase3SolidShadedRegression.RunAll(p3Output);
            return 0;
        }
        if (args is ["--phase3-case", var p3Case, var p3CaseOutput])
        {
            Phase3SolidShadedRegression.RunCase(p3Case, p3CaseOutput);
            return 0;
        }
        if (args is ["--phase4-verify", var p4Output])
        {
            Phase4OpacityRegression.RunAll(p4Output);
            return 0;
        }
        if (args is ["--phase4-case", var p4Case, var p4CaseOutput])
        {
            Phase4OpacityRegression.RunCase(p4Case, p4CaseOutput);
            return 0;
        }
        if (args is [var gpuMode, var gpuOutput] &&
            gpuMode is "--gpu-verify" or "--gpu-fallback" or "--gpu-bench" or "--gpu-bench-native" or "--gpu-stress" or "--gpu-catalogue"
                or "--gpu-traces" or "--gpu-traces-bench" or "--gpu-traces-bench-native")
        {
            GpuViewportRegression.Run(gpuMode, gpuOutput);
            return 0;
        }
        if (args is ["--provider", var helper, var worker, var evidence])
        {
            SceneProviderRegression.Run(helper, worker, evidence).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--schematic-model", var exporterPath, var modelOutput])
        {
            SchematicModelRegression.Run(exporterPath, modelOutput).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--section-audit", var auditExporter, var auditOutput])
        {
            SectionAuditRegression.Run(auditExporter, auditOutput).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--section-audit-gui", var guiExporter, var guiOutput])
        {
            SectionAuditRegression.RunGui(guiExporter, guiOutput);
            return 0;
        }
        if (args is ["--vector-schematic", var vectorExporter, var vectorOutput])
        {
            SectionAuditRegression.RunVectorGui(vectorExporter, vectorOutput);
            return 0;
        }
        if (args is ["--stage09-integration", var s9Exporter, var s9Worker, var s9Output])
        {
            Stage09IntegrationRegression.Run(s9Exporter, s9Worker, s9Output);
            return 0;
        }
        if (args is ["--qualify-hosts", var hostExporter, var hostWorker, var hostOutput])
        {
            Stage09IntegrationRegression.Run(hostExporter, hostWorker, hostOutput, qualification: true);
            return 0;
        }
        Console.WriteLine("=== GammaSandbox Stage 01 SceneContractRegression ===");

        RunTest("1. MainViewModel vs SimulationConfig parity across all 20 presets", TestPresetParity);
        RunTest("2. Read-only immutability & worker payload preservation", TestReadOnlyImmutabilityAndPayloadParity);
        RunTest("3. Zero mutable VM or Avalonia UI references across snapshot object graphs", TestNoMutableReferencesAcrossThreads);
        RunTest("4. Entrance-window -1 sentinel, explicit 0.0, coaxial 0.1 mm floor & invalid negative", TestEntranceWindowSentinel);
        RunTest("5. Scientific fixture: 0.70 mm vial, Y=50 mm offset crystal, no second UI clamp", TestScientificVialAndOffsetFixture);
        RunTest("6. Source offsets inside rotated detector (CLHEP/Geant4 transform parity)", TestSourceOffsetsInsideRotatedDetector);
        RunTest("7. Atmosphere normalization (air vs vacuum/void/vacuum_chamber)", TestAtmosphereNormalization);
        RunTest("8. Tilted Type M composite foil inversion & zero-thickness emission plane", TestTiltedCompositeFoilInversion);
        RunTest("9. Hollow custom objects & EventDisplay3DControl forwarding parity", TestHollowCustomObjectsAndForwarding);
        RunTest("10. Semantic assembly IDs, PhysicalVolume vs Assembly vs ZeroThicknessAnnotation", TestAssemblyIdsAndSemanticParts);
        RunTest("11. Selection, appearance, layer, camera changes & coalescing (0 geometry builds)", TestSelectionAppearanceCameraCoalescing);
        RunTest("12. Independent MainWorkspace vs ExperimentSetupDraft scopes", TestIndependentMainAndDraftScopes);
        RunTest("13. Immutable EventDataSnapshot, non-interaction events & EventId=0 vs AllEvents", TestEventSnapshotAndCompoundIdentity);
        RunTest("14. Three-key separation (request digest vs physical identity vs mesh detail) & trust states", TestThreeKeySeparationAndTrustStates);
        RunTest("15. Canonical hashing edge cases (signed zero, NaN/Infinity rejection)", TestCanonicalHashingEdgeCases);

        Console.WriteLine();
        Console.WriteLine($"Summary: {_passed} passed, {_failures.Count} failed.");
        if (_failures.Count > 0)
        {
            foreach (var f in _failures)
                Console.Error.WriteLine("FAIL: " + f);
            return 1;
        }

        return 0;
    }

    private static void RunTest(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failures.Add($"{name}: {ex.Message}");
            Console.Error.WriteLine($"[FAIL] {name}\n  {ex}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertNear(double actual, double expected, double tol, string label)
    {
        if (!double.IsFinite(actual) || Math.Abs(actual - expected) > tol)
            throw new InvalidOperationException($"{label}: expected {expected:G17}, actual {actual:G17} (tol {tol:G4})");
    }

    private static void AssertVecNear(Vec3D actual, Vec3D expected, double tol, string label)
    {
        AssertNear(actual.X, expected.X, tol, label + ".X");
        AssertNear(actual.Y, expected.Y, tol, label + ".Y");
        AssertNear(actual.Z, expected.Z, tol, label + ".Z");
    }

    // -------------------------------------------------------------------------
    // 1. Parity across all 20 built-in detector presets
    // -------------------------------------------------------------------------
    private static void TestPresetParity()
    {
        var vm = new MainViewModel();
        var mainScope = SceneScopeId.ForMain("parity");
        int presetCount = MainViewModel.Presets.Count;
        Assert(presetCount == 20, $"Expected 20 detector presets, found {presetCount}");

        var seenDigests = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < presetCount; i++)
        {
            vm.SelectedPresetIndex = i;
            var rev = new SceneRevisionId(mainScope, i + 1);
            var reqFromVm = SceneSnapshotAdapter.CreateGeometryRequest(vm, mainScope, rev);
            var reqFromCfg = SceneSnapshotAdapter.CreateGeometryRequest(
                vm.CreateSimulationConfig(), mainScope, rev, DetectorSchematicControl.SourceLabel(vm));

            Assert(reqFromVm.IsValid, $"Preset[{i}] '{MainViewModel.Presets[i].Id}' invalid: {string.Join("; ", reqFromVm.ValidationIssues)}");
            Assert(reqFromCfg.IsValid, $"Preset[{i}] config request invalid");
            Assert(reqFromVm.Digest == reqFromCfg.Digest, $"Preset[{i}] VM vs SimulationConfig digest mismatch");
            Assert(reqFromVm.SemanticParts.Length == reqFromCfg.SemanticParts.Length, $"Preset[{i}] semantic part count mismatch");
            Assert(reqFromVm.SemanticParts.Select(p => p.PartKey).SequenceEqual(reqFromCfg.SemanticParts.Select(p => p.PartKey)),
                $"Preset[{i}] semantic part key order mismatch");
            Assert(reqFromVm.SourceMarker == reqFromCfg.SourceMarker, $"Preset[{i}] source marker mismatch");
            seenDigests.Add(reqFromVm.Digest.Value);
        }

        Assert(seenDigests.Count == presetCount, $"Expected {presetCount} distinct digests across presets, got {seenDigests.Count}");
    }

    // -------------------------------------------------------------------------
    // 2. Read-only immutability & worker payload preservation
    // -------------------------------------------------------------------------
    private static void TestReadOnlyImmutabilityAndPayloadParity()
    {
        var vm = new MainViewModel();
        vm.DetectorYMm = 50.0;
        vm.WindowThicknessMm = -1.0;
        vm.SelectedSourceGeometryIndex = 1; // cylinder_vial
        vm.VialDiameterMm = 22.0;
        vm.VialHeightMm = 50.0;
        vm.ContainerWallMm = 1.0;
        vm.MatrixFillHeightMm = 0.70;
        vm.StandoffDistanceMm = 10.0;

        var beforeConfig = vm.CreateSimulationConfig();
        string beforeDetectorJson = Geant4SimulationService.DetectorPayload(beforeConfig).ToJsonString();
        string beforeEnvJson = JsonSerializer.Serialize(Geant4SimulationService.BuildEnvironmentPayload(beforeConfig));
        string beforeSnapshotJson = JsonSerializer.Serialize(vm.CreateConfigurationSnapshot());
        double beforeWindowProp = vm.WindowThicknessMm;
        double beforeFillProp = vm.MatrixFillHeightMm;
        int beforeTrajectoryCount = vm.RawTrajectories.Count;

        var mainScope = SceneScopeId.ForMain();
        var draftScope = SceneScopeId.ForDraft("setup-dialog");
        var reqMain = SceneSnapshotAdapter.CreateGeometryRequest(vm, mainScope, new SceneRevisionId(mainScope, 1));
        var reqDraft = SceneSnapshotAdapter.CreateGeometryRequest(vm, draftScope, new SceneRevisionId(draftScope, 1));
        var appearance = SceneSnapshotAdapter.CreateAppearanceSnapshot(vm);
        var layers = SceneSnapshotAdapter.CreateMain3DLayerSnapshot(vm);
        var selection = SceneSnapshotAdapter.CreateSelectionSnapshot("crystal", null, EventSelectionKey.AllEvents);
        var events = SceneSnapshotAdapter.CreateEventSnapshot(vm, 1);

        var frame = new ViewportFrameState(
            ViewportHostId.Main3D(mainScope),
            Camera3DState.Default,
            Camera2DState.Default,
            selection,
            appearance,
            layers);
        var meshKey = GeometryMeshCacheKey.Create(reqMain.Digest, MeshDetailPolicy.Standard, "1.0", "build-1", "11.4.3");
        _ = frame.ComputeKeys(reqMain.Digest, meshKey, events.CacheKey);

        var afterConfig = vm.CreateSimulationConfig();
        string afterDetectorJson = Geant4SimulationService.DetectorPayload(afterConfig).ToJsonString();
        string afterEnvJson = JsonSerializer.Serialize(Geant4SimulationService.BuildEnvironmentPayload(afterConfig));
        string afterSnapshotJson = JsonSerializer.Serialize(vm.CreateConfigurationSnapshot());

        Assert(beforeDetectorJson == afterDetectorJson, "DetectorPayload changed after scene snapshot creation");
        Assert(beforeEnvJson == afterEnvJson, "BuildEnvironmentPayload changed after scene snapshot creation");
        Assert(beforeSnapshotJson == afterSnapshotJson, "MainViewModel configuration snapshot mutated");
        AssertNear(vm.WindowThicknessMm, beforeWindowProp, 0.0, "WindowThicknessMm mutated");
        AssertNear(vm.MatrixFillHeightMm, beforeFillProp, 0.0, "MatrixFillHeightMm mutated");
        Assert(vm.RawTrajectories.Count == beforeTrajectoryCount, "RawTrajectories mutated");
        Assert(reqMain.Digest == reqDraft.Digest, "Identical physical inputs in main and draft should share digest");
    }

    // -------------------------------------------------------------------------
    // 3. Zero mutable ViewModel / Avalonia UI object references across render threads
    // -------------------------------------------------------------------------
    private static void TestNoMutableReferencesAcrossThreads()
    {
        var vm = new MainViewModel();
        vm.SelectedSourceGeometryIndex = 0;
        int typeMIndex = EncapsulationPresetLibrary.Presets.ToList().FindIndex(p => p.Id == "ez_type_m_foil_disk");
        vm.SelectedEncapsulationPresetIndex = typeMIndex;
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "hb-thread-test",
            Name = "Thread Test Shield",
            IsEnabled = true,
            Shape = EnvironmentObjectShapes.HollowBox,
            MaterialId = "G4_Pb",
            OuterSizeXMm = 120,
            OuterSizeYMm = 120,
            OuterSizeZMm = 120,
            WallThicknessMm = 10,
            OpenEnds = EnvironmentObjectOpenEnds.ZEnds,
            XMm = 0,
            YMm = 0,
            ZMm = 0
        });

        var rawEvents = new List<EventTrajectory>
        {
            new()
            {
                EventId = 0,
                TotalEdepKeV = 661.657,
                Tracks =
                [
                    new TrackTrajectory
                    {
                        TrackId = 1,
                        ParentId = 0,
                        Particle = "gamma",
                        InitialEnergyKeV = 661.657,
                        Steps =
                        [
                            new TrajectoryStep { X = 0, Y = 0, Z = 50, EdepKeV = 0, Process = "init", Volume = "World" },
                            new TrajectoryStep { X = 1, Y = 2, Z = 30, EdepKeV = 661.657, Process = "phot", Volume = "Crystal_Phys" }
                        ]
                    }
                ]
            }
        };

        var scope = SceneScopeId.ForMain("thread-safety");
        var rev = new SceneRevisionId(scope, 7);
        var req = SceneSnapshotAdapter.CreateGeometryRequest(vm, scope, rev);
        var worldId = new ConstructedWorldIdentity(
            SceneContractVersions.WorldDescriptorVersion,
            "AABBCCDD00112233445566778899AABB",
            "g4_worker_nai-build-1",
            "11.4.3",
            GeometryCoverageStatus.Complete,
            ImmutableArray<string>.Empty);
        var meshKey = GeometryMeshCacheKey.Create(req.Digest, MeshDetailPolicy.Standard, "exporter-1", worldId.GeometryBuildId, worldId.ToolkitVersion);
        var batchId = new EventBatchIdentity("batch-1", 1, 0, 1, worldId, DateTimeOffset.UtcNow);
        var events = EventSnapshotBuilder.FromSingleBatch(1, rawEvents, batchId);
        var appearance = SceneSnapshotAdapter.CreateAppearanceSnapshot(vm);
        var layers = SceneSnapshotAdapter.CreateMain3DLayerSnapshot(vm);
        var selection = SceneSnapshotAdapter.CreateSelectionSnapshot(
            "crystal",
            new ObjectPreview(vm.EnvironmentCustomObjects[0].Id, ImmutableHashSet<string>.Empty),
            EventSelectionKey.ForEvent(events.AllEvents[0]));
        var availability = SceneAvailabilityStatus.MatchedToRun(worldId);
        var frame = new ViewportFrameState(
            ViewportHostId.Main3D(scope), Camera3DState.Default, Camera2DState.Default,
            selection, appearance, layers);
        var keys = frame.ComputeKeys(req.Digest, meshKey, events.CacheKey);

        var forbiddenTypes = new Type[]
        {
            typeof(MainViewModel),
            typeof(SimulationConfig),
            typeof(EnvironmentConfig),
            typeof(EnvironmentCustomObject),
            typeof(CustomMaterialDefinition),
            typeof(EventDisplayColorSettings),
            typeof(EventTrajectory),
            typeof(TrackTrajectory),
            typeof(TrajectoryStep),
            typeof(DetectorPreset),
            typeof(Visual),
            typeof(Control),
            typeof(IBrush),
            typeof(IPen),
            typeof(Geometry)
        };

        AssertNoForbiddenObjects(req, forbiddenTypes, "GeometryRequest");
        AssertNoForbiddenObjects(events, forbiddenTypes, "EventDataSnapshot");
        AssertNoForbiddenObjects(frame, forbiddenTypes, "ViewportFrameState");
        AssertNoForbiddenObjects(keys, forbiddenTypes, "ViewportRenderKeys");
        AssertNoForbiddenObjects(availability, forbiddenTypes, "SceneAvailabilityStatus");
        AssertNoForbiddenObjects(meshKey, forbiddenTypes, "GeometryMeshCacheKey");
    }

    private static void AssertNoForbiddenObjects(object root, Type[] forbiddenTypes, string rootName)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(object Obj, string Path)>();
        stack.Push((root, rootName));

        while (stack.Count > 0)
        {
            var (obj, path) = stack.Pop();
            if (obj is null) continue;
            var type = obj.GetType();
            if (type.IsPrimitive || type == typeof(string) || type.IsEnum || type == typeof(decimal) || type == typeof(DateTimeOffset) || type == typeof(DateTime))
                continue;

            if (!type.IsValueType && !visited.Add(obj)) continue;

            foreach (var bad in forbiddenTypes)
            {
                if (bad.IsAssignableFrom(type))
                    throw new InvalidOperationException($"Forbidden mutable/UI type {type.FullName} reachable at {path}");
            }

            if (type.IsGenericType)
            {
                var def = type.GetGenericTypeDefinition();
                if (def == typeof(List<>) || def == typeof(Dictionary<,>) || def == typeof(HashSet<>) || def == typeof(ObservableCollection<>))
                    throw new InvalidOperationException($"Mutable collection {type.FullName} reachable at {path}");
            }

            if (type.IsArray && path != rootName)
            {
                // ImmutableArray<T> internally wraps a private T[] field named 'array'.
                if (!path.EndsWith(".array", StringComparison.Ordinal))
                    throw new InvalidOperationException($"Raw mutable array {type.FullName} reachable at {path}");
            }

            if (obj is IEnumerable enumerable)
            {
                int idx = 0;
                foreach (var item in enumerable)
                {
                    if (item is not null)
                        stack.Push((item, $"{path}[{idx}]"));
                    idx++;
                }
            }

            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.FieldType.IsPrimitive || field.FieldType == typeof(string) || field.FieldType.IsEnum) continue;
                var val = field.GetValue(obj);
                if (val is not null)
                    stack.Push((val, $"{path}.{field.Name}"));
            }
        }
    }

    // -------------------------------------------------------------------------
    // 4. Entrance-window -1 sentinel validation
    // -------------------------------------------------------------------------
    private static void TestEntranceWindowSentinel()
    {
        var scope = SceneScopeId.ForMain("window-sentinel");

        // Solid cylinder NaI: casing = 0.8 mm, reflector = 0.5 mm, L = 76.2 mm
        var vmSentinel = new MainViewModel { CasingThicknessMm = 0.8, ReflectorThicknessMm = 0.5, WindowThicknessMm = -1.0 };
        var vmExplicit08 = new MainViewModel { CasingThicknessMm = 0.8, ReflectorThicknessMm = 0.5, WindowThicknessMm = 0.8 };
        var vmExplicit00 = new MainViewModel { CasingThicknessMm = 0.8, ReflectorThicknessMm = 0.5, WindowThicknessMm = 0.0 };
        var vmInvalid = new MainViewModel { CasingThicknessMm = 0.8, ReflectorThicknessMm = 0.5, WindowThicknessMm = -0.5 };

        var reqSent = SceneSnapshotAdapter.CreateGeometryRequest(vmSentinel, scope, new SceneRevisionId(scope, 1));
        var req08 = SceneSnapshotAdapter.CreateGeometryRequest(vmExplicit08, scope, new SceneRevisionId(scope, 2));
        var req00 = SceneSnapshotAdapter.CreateGeometryRequest(vmExplicit00, scope, new SceneRevisionId(scope, 3));
        var reqInv = SceneSnapshotAdapter.CreateGeometryRequest(vmInvalid, scope, new SceneRevisionId(scope, 4));

        Assert(reqSent.IsValid, "WindowThicknessMm = -1 must be valid");
        Assert(reqSent.Input.Detector.UsedWindowSentinel, "UsedWindowSentinel should be true for -1");
        AssertNear(reqSent.Input.Detector.EffectiveWindowThicknessMm, 0.8, 1e-12, "Sentinel effective window");
        AssertNear(reqSent.ResolvedDimensions!.Detector.FrontWindowZMm, 38.1 + 0.5 + 0.8, 1e-12, "Sentinel FrontWindowZ");
        Assert(reqSent.Digest == req08.Digest, "Sentinel -1 (with casing 0.8) must have IDENTICAL digest to explicit 0.8");
        Assert(reqSent.FindPart("window") is { Dimensions.HeightMm: 0.8 }, "Sentinel -1 must emit 0.8 mm window part");

        Assert(req00.IsValid, "Explicit WindowThicknessMm = 0.0 must be valid");
        Assert(!req00.Input.Detector.UsedWindowSentinel, "UsedWindowSentinel must be false for 0.0");
        AssertNear(req00.Input.Detector.EffectiveWindowThicknessMm, 0.0, 1e-12, "Explicit 0.0 effective window");
        AssertNear(req00.ResolvedDimensions!.Detector.FrontWindowZMm, 38.1 + 0.5, 1e-12, "Explicit 0.0 FrontWindowZ");
        Assert(req00.FindPart("window") is null, "Explicit 0.0 non-coaxial must omit window part");
        Assert(req00.Digest != reqSent.Digest, "Explicit 0.0 must produce a DIFFERENT digest from -1 / 0.8");

        // Verify worker DetectorPayload matches resolved window for -1 and 0.0
        double payloadSent = Geant4SimulationService.DetectorPayload(vmSentinel.CreateSimulationConfig())["window_thickness_mm"]!.GetValue<double>();
        double payload00 = Geant4SimulationService.DetectorPayload(vmExplicit00.CreateSimulationConfig())["window_thickness_mm"]!.GetValue<double>();
        AssertNear(payloadSent, 0.8, 1e-12, "Worker DetectorPayload(-1)");
        AssertNear(payload00, 0.0, 1e-12, "Worker DetectorPayload(0.0)");

        Assert(!reqInv.IsValid && !reqInv.Digest.IsValid, "WindowThicknessMm = -0.5 must be rejected as invalid");
        Assert(reqInv.ValidationIssues.Any(i => i.Contains("window", StringComparison.OrdinalIgnoreCase)),
            "Invalid negative window issue message expected");

        // Coaxial HPGe: native clamps window to max(0.1 mm, fWindowThickness); -1 inherits casing
        var coaxBase = new MainViewModel();
        int hpgeIdx = MainViewModel.Presets.ToList().FindIndex(p => p.Topology == "coaxial");
        Assert(hpgeIdx >= 0, "Coaxial preset not found");
        coaxBase.SelectedPresetIndex = hpgeIdx;
        double coaxCasing = coaxBase.CasingThicknessMm;
        coaxBase.WindowThicknessMm = -1.0;
        var reqCoaxSent = SceneSnapshotAdapter.CreateGeometryRequest(coaxBase, scope, new SceneRevisionId(scope, 5));
        coaxBase.WindowThicknessMm = coaxCasing;
        var reqCoaxCasing = SceneSnapshotAdapter.CreateGeometryRequest(coaxBase, scope, new SceneRevisionId(scope, 6));
        coaxBase.WindowThicknessMm = 0.0;
        var reqCoax00 = SceneSnapshotAdapter.CreateGeometryRequest(coaxBase, scope, new SceneRevisionId(scope, 7));
        coaxBase.WindowThicknessMm = 0.1;
        var reqCoax01 = SceneSnapshotAdapter.CreateGeometryRequest(coaxBase, scope, new SceneRevisionId(scope, 8));

        AssertNear(reqCoaxSent.Input.Detector.EffectiveWindowThicknessMm, Math.Max(0.1, coaxCasing), 1e-12, "Coaxial -1 inherits casing");
        Assert(reqCoaxSent.Digest == reqCoaxCasing.Digest, "Coaxial -1 must match explicit casing digest");
        AssertNear(reqCoax00.Input.Detector.EffectiveWindowThicknessMm, 0.1, 1e-12, "Coaxial 0.0 native 0.1 mm floor");
        Assert(reqCoax00.Digest == reqCoax01.Digest, "Coaxial 0.0 must match explicit 0.1 mm digest");
    }

    // -------------------------------------------------------------------------
    // 5. Scientific accuracy fixture: 0.70 mm vial, Y=50 mm offset crystal, no second UI clamp
    // -------------------------------------------------------------------------
    private static void TestScientificVialAndOffsetFixture()
    {
        var vm = new MainViewModel
        {
            DetectorRadiusMm = 38.1,
            DetectorLengthMm = 76.2,
            ReflectorThicknessMm = 0.5,
            CasingThicknessMm = 0.8,
            WindowThicknessMm = 0.8,
            DetectorXMm = 0.0,
            DetectorYMm = 50.0,
            DetectorZMm = 0.0,
            StandoffDistanceMm = 10.0,
            SelectedSourceGeometryIndex = 1, // cylinder_vial
            VialDiameterMm = 22.0,
            VialHeightMm = 50.0,
            ContainerWallMm = 1.0,
            MatrixFillHeightMm = 0.70
        };

        var scope = SceneScopeId.ForMain("audit-fixture");
        var req = SceneSnapshotAdapter.CreateGeometryRequest(vm, scope, new SceneRevisionId(scope, 1));
        Assert(req.IsValid, "Audit fixture must be valid");

        var srcRes = req.ResolvedDimensions!.Source;

        // 0.70 mm preserved exactly without 1.0 mm UI clamp
        AssertNear(srcRes.EffectiveVialFillHeight.ValueMm, 0.70, 1e-12, "EffectiveVialFillHeight");
        Assert(srcRes.EffectiveVialFillHeight.IsResolved, "EffectiveVialFillHeight must be marked resolved");
        AssertNear(EffectiveDimensionGuard.ConsumeResolvedVialFillHeightMm(srcRes), 0.70, 1e-12, "ConsumeResolvedVialFillHeightMm");
        AssertNear(req.Input.Source.Vial!.FillHeightMm, 0.70, 1e-12, "Canonical vial fill height");

        // Verify EffectiveDimensionGuard refuses unresolved values (prevents second clamp bugs)
        bool threwOnUnresolved = false;
        try
        {
            _ = new EffectiveLengthMm(0.70, IsResolved: false).ConsumeExact();
        }
        catch (InvalidOperationException)
        {
            threwOnUnresolved = true;
        }
        Assert(threwOnUnresolved, "Unresolved EffectiveLengthMm.ConsumeExact() must throw");

        // FrontWindowZ = 38.1 + 0.5 + 0.8 = 39.4, standoff = 10 -> vial base Z = 49.4
        // wall = 1.0 -> matrix Z in [50.4, 51.1], center Z = 50.75, Y = 50.0
        var matrixPart = req.FindPart("matrix");
        Assert(matrixPart is not null, "Vial matrix part missing");
        Assert(matrixPart!.ElementKind == SceneElementKind.PhysicalVolume, "Matrix must be PhysicalVolume");
        Assert(matrixPart.Dimensions.DimensionsResolved, "Matrix DimensionsResolved must be true");
        AssertNear(matrixPart.Dimensions.HeightMm!.Value, 0.70, 1e-12, "Matrix part height");
        AssertNear(matrixPart.Dimensions.OuterRadiusMm!.Value, 10.0, 1e-12, "Matrix part radius");
        AssertVecNear(matrixPart.WorldTransform.TranslationMm, new Vec3D(0.0, 50.0, 50.75), 1e-12, "Matrix world center");

        var marker = req.SourceMarker!;
        Assert(marker.RegionKind == SourceEmissionRegionKind.VolumetricCylinder, "Marker kind must be VolumetricCylinder");
        Assert(marker.HasPhysicalSolid && !marker.IsZeroThicknessPlane, "Vial emission region is a physical solid");
        AssertNear(marker.RadiusMm, 10.0, 1e-12, "Marker radius");
        AssertNear(marker.AxialExtentMm, 0.70, 1e-12, "Marker axial extent");
        AssertVecNear(marker.CenterWorldMm, new Vec3D(0.0, 50.0, 50.75), 1e-12, "Marker world center");

        // Offset crystal at Y = 50 mm -> Y bounds [11.9, 88.1] mm
        var crystal = req.FindPart("crystal")!;
        AssertVecNear(crystal.WorldTransform.TranslationMm, new Vec3D(0.0, 50.0, 0.0), 1e-12, "Crystal world center");
        AssertNear(crystal.WorldBoundsMm.MinMm.Y, 50.0 - 38.1, 1e-12, "Crystal Y min");
        AssertNear(crystal.WorldBoundsMm.MaxMm.Y, 50.0 + 38.1, 1e-12, "Crystal Y max");

        // Native vial fill floor (0.50 mm) and ceiling (H - 2*wall = 48.0 mm)
        AssertNear(EffectiveDimensionGuard.ResolveVialFillHeightOnce(0.30, 50.0, 1.0).ValueMm, 0.50, 1e-12, "Vial 0.30 -> 0.50 native floor");
        AssertNear(EffectiveDimensionGuard.ResolveVialFillHeightOnce(0.50, 50.0, 1.0).ValueMm, 0.50, 1e-12, "Vial 0.50 -> 0.50");
        AssertNear(EffectiveDimensionGuard.ResolveVialFillHeightOnce(0.70, 50.0, 1.0).ValueMm, 0.70, 1e-12, "Vial 0.70 -> 0.70");
        AssertNear(EffectiveDimensionGuard.ResolveVialFillHeightOnce(25.0, 50.0, 1.0).ValueMm, 25.0, 1e-12, "Vial 25.0 -> 25.0");
        AssertNear(EffectiveDimensionGuard.ResolveVialFillHeightOnce(60.0, 50.0, 1.0).ValueMm, 48.0, 1e-12, "Vial 60.0 -> 48.0 cap");
    }

    // -------------------------------------------------------------------------
    // 6. Source offsets inside a rotated detector
    // -------------------------------------------------------------------------
    private static void TestSourceOffsetsInsideRotatedDetector()
    {
        var vm = new MainViewModel
        {
            DetectorXMm = 12.0,
            DetectorYMm = -18.0,
            DetectorZMm = 25.0,
            DetectorTiltThetaDeg = 35.0,
            DetectorAzimuthPhiDeg = 50.0,
            StandoffDistanceMm = 10.0,
            SourceXMm = 7.0,
            SourceYMm = -4.0,
            SourceZMm = 15.0,
            SourceTiltThetaDeg = 20.0,
            SourceAzimuthPhiDeg = 65.0,
            SourceDiskRadiusMm = 4.0
        };

        var scope = SceneScopeId.ForMain("rotated-detector");
        var req = SceneSnapshotAdapter.CreateGeometryRequest(vm, scope, new SceneRevisionId(scope, 1));
        Assert(req.IsValid, "Rotated detector request invalid");

        // Independent CLHEP/Geant4 math:
        // fDetRot = Rz(phi_det) * Ry(theta_det)
        // rotSrc  = Rz(phi_src) * Ry(theta_src)
        // localPos = (srcX, srcY, frontWindowZ + standoff + srcZ)
        // worldPos = detOffset + fDetRot * localPos
        // worldNormal = fDetRot * rotSrc * (0,0,1)
        double frontZ = 38.1 + 0.5 + 0.8;
        var detRot = Mat3D.Multiply(Mat3D.RotateZ(50.0 * Math.PI / 180.0), Mat3D.RotateY(35.0 * Math.PI / 180.0));
        var srcRot = Mat3D.Multiply(Mat3D.RotateZ(65.0 * Math.PI / 180.0), Mat3D.RotateY(20.0 * Math.PI / 180.0));
        var localPos = new Vec3D(7.0, -4.0, frontZ + 10.0 + 15.0);
        var expectedWorldPos = new Vec3D(12.0, -18.0, 25.0) + detRot.Transform(localPos);
        var expectedNormal = detRot.Transform(srcRot.Transform(Vec3D.UnitZ)).Normalized();

        var marker = req.SourceMarker!;
        Assert(marker.IsZeroThicknessPlane && !marker.HasPhysicalSolid, "Bare disk must be zero-thickness annotation");
        AssertVecNear(marker.CenterWorldMm, expectedWorldPos, 1e-12, "Rotated bare disk world center");
        AssertVecNear(marker.NormalWorld, expectedNormal, 1e-12, "Rotated bare disk world normal");

        // Every offset and angle must alter GeometryRequestDigest
        var baseDigest = req.Digest;
        void CheckDigestMutates(Action<MainViewModel> mutate, string fieldName)
        {
            var copy = new MainViewModel
            {
                DetectorXMm = 12.0, DetectorYMm = -18.0, DetectorZMm = 25.0,
                DetectorTiltThetaDeg = 35.0, DetectorAzimuthPhiDeg = 50.0,
                StandoffDistanceMm = 10.0,
                SourceXMm = 7.0, SourceYMm = -4.0, SourceZMm = 15.0,
                SourceTiltThetaDeg = 20.0, SourceAzimuthPhiDeg = 65.0,
                SourceDiskRadiusMm = 4.0
            };
            mutate(copy);
            var r2 = SceneSnapshotAdapter.CreateGeometryRequest(copy, scope, new SceneRevisionId(scope, 2));
            Assert(r2.Digest != baseDigest, $"Mutating {fieldName} did not alter GeometryRequestDigest");
        }

        CheckDigestMutates(v => v.DetectorXMm += 1.0, "DetectorXMm");
        CheckDigestMutates(v => v.DetectorYMm += 1.0, "DetectorYMm");
        CheckDigestMutates(v => v.DetectorZMm += 1.0, "DetectorZMm");
        CheckDigestMutates(v => v.DetectorTiltThetaDeg += 1.0, "DetectorTiltThetaDeg");
        CheckDigestMutates(v => v.DetectorAzimuthPhiDeg += 1.0, "DetectorAzimuthPhiDeg");
        CheckDigestMutates(v => v.SourceXMm += 1.0, "SourceXMm");
        CheckDigestMutates(v => v.SourceYMm += 1.0, "SourceYMm");
        CheckDigestMutates(v => v.SourceZMm += 1.0, "SourceZMm");
        CheckDigestMutates(v => v.SourceTiltThetaDeg += 1.0, "SourceTiltThetaDeg");
        CheckDigestMutates(v => v.SourceAzimuthPhiDeg += 1.0, "SourceAzimuthPhiDeg");
    }

    // -------------------------------------------------------------------------
    // 7. Atmosphere normalization
    // -------------------------------------------------------------------------
    private static void TestAtmosphereNormalization()
    {
        var scope = SceneScopeId.ForMain("atmosphere");

        var cfgAir = new MainViewModel().CreateSimulationConfig();
        cfgAir.Environment.Surroundings = "open_atmosphere";
        cfgAir.Environment.Atmosphere = "air";

        var cfgVac = new MainViewModel().CreateSimulationConfig();
        cfgVac.Environment.Surroundings = "open_atmosphere";
        cfgVac.Environment.Atmosphere = "vacuum";

        var cfgVoid = new MainViewModel().CreateSimulationConfig();
        cfgVoid.Environment.Surroundings = "open_atmosphere";
        cfgVoid.Environment.Atmosphere = "void";

        var cfgChamber = new MainViewModel().CreateSimulationConfig();
        cfgChamber.Environment.Surroundings = "vacuum_chamber";
        cfgChamber.Environment.Atmosphere = "air";

        var reqAir = SceneSnapshotAdapter.CreateGeometryRequest(cfgAir, scope, new SceneRevisionId(scope, 1));
        var reqVac = SceneSnapshotAdapter.CreateGeometryRequest(cfgVac, scope, new SceneRevisionId(scope, 2));
        var reqVoid = SceneSnapshotAdapter.CreateGeometryRequest(cfgVoid, scope, new SceneRevisionId(scope, 3));
        var reqChamber = SceneSnapshotAdapter.CreateGeometryRequest(cfgChamber, scope, new SceneRevisionId(scope, 4));

        Assert(reqAir.Input.Environment.CanonicalAtmosphere == "air" && reqAir.Input.Environment.AtmosphereMaterialKey == "G4_AIR",
            "Air atmosphere normalization mismatch");
        Assert(reqVac.Input.Environment.CanonicalAtmosphere == "vacuum" && reqVac.Input.Environment.AtmosphereMaterialKey == "G4_Galactic",
            "Vacuum atmosphere normalization mismatch");
        Assert(reqAir.Digest != reqVac.Digest, "Air and vacuum must have different GeometryRequestDigest");
        Assert(reqVac.Digest == reqVoid.Digest, "'void' alias must normalize identically to 'vacuum'");
        Assert(reqVac.Digest == reqChamber.Digest, "'vacuum_chamber' surroundings must normalize to vacuum");

        var vm = new MainViewModel();
        var frame = new ViewportFrameState(
            ViewportHostId.Main3D(scope), Camera3DState.Default, null, ViewportSelectionState.Empty,
            SceneSnapshotAdapter.CreateAppearanceSnapshot(vm), ViewportLayerState.DefaultMain3D);
        var kAir = frame.ComputeKeys(reqAir.Digest, null, EventDataCacheKey.Empty);
        var kVac = frame.ComputeKeys(reqVac.Digest, null, EventDataCacheKey.Empty);
        Assert(SceneChangeClassifier.Classify(kAir, kVac) == SceneInvalidationKind.Geometry,
            "Air -> Vacuum must classify as Geometry invalidation");
    }

    // -------------------------------------------------------------------------
    // 8. Tilted Type M composite foil inversion
    // -------------------------------------------------------------------------
    private static void TestTiltedCompositeFoilInversion()
    {
        int typeMIndex = EncapsulationPresetLibrary.Presets.ToList().FindIndex(p => p.Id == "ez_type_m_foil_disk");
        Assert(typeMIndex >= 0, "Type M foil preset not found");

        MainViewModel MakeFoilVm(bool inverted) => new()
        {
            DetectorXMm = 5.0,
            DetectorYMm = -7.0,
            DetectorZMm = 10.0,
            DetectorTiltThetaDeg = 25.0,
            DetectorAzimuthPhiDeg = 40.0,
            StandoffDistanceMm = 8.0,
            SourceXMm = 3.0,
            SourceYMm = -2.0,
            SourceZMm = 4.0,
            SourceTiltThetaDeg = 30.0,
            SourceAzimuthPhiDeg = 75.0,
            SelectedEncapsulationPresetIndex = typeMIndex,
            EncapsulationInverted = inverted
        };

        var scope = SceneScopeId.ForMain("foil");
        var vmNorm = MakeFoilVm(false);
        var vmInv = MakeFoilVm(true);
        var reqNormal = SceneSnapshotAdapter.CreateGeometryRequest(vmNorm, scope, new SceneRevisionId(scope, 1));
        var reqInverted = SceneSnapshotAdapter.CreateGeometryRequest(vmInv, scope, new SceneRevisionId(scope, 2));

        Assert(reqNormal.IsValid && reqInverted.IsValid, "Foil requests must be valid");
        Assert(reqNormal.Digest != reqInverted.Digest, "Inverting composite foil must change GeometryRequestDigest");

        var frame = new ViewportFrameState(
            ViewportHostId.Main3D(scope), Camera3DState.Default, null, ViewportSelectionState.Empty,
            SceneSnapshotAdapter.CreateAppearanceSnapshot(vmNorm), ViewportLayerState.DefaultMain3D);
        Assert(SceneChangeClassifier.Classify(
                frame.ComputeKeys(reqNormal.Digest, null, EventDataCacheKey.Empty),
                frame.ComputeKeys(reqInverted.Digest, null, EventDataCacheKey.Empty)) == SceneInvalidationKind.Geometry,
            "Foil inversion must classify as Geometry invalidation");

        // 4 physical foil strata summing to 0.3698 mm
        var foilLayers = reqNormal.SemanticParts.Where(p => p.PartKey.StartsWith("foil/", StringComparison.Ordinal)).ToList();
        Assert(foilLayers.Count == 4, $"Expected 4 physical foil layers, found {foilLayers.Count}");
        Assert(foilLayers.All(p => p.ElementKind == SceneElementKind.PhysicalVolume && p.HasPhysicalSolid && p.ParentAssemblyKey == "source"),
            "Every foil stratum must be a PhysicalVolume child of 'source'");
        AssertNear(foilLayers.Sum(p => p.Dimensions.HeightMm!.Value), 0.3698, 1e-12, "Total Type M foil thickness");

        // Zero-thickness active emission plane annotation
        var activePart = reqNormal.FindPart("active")!;
        Assert(activePart.ElementKind == SceneElementKind.ZeroThicknessAnnotation && !activePart.HasPhysicalSolid && activePart.IsZeroThickness,
            "Foil 'active' part must be ZeroThicknessAnnotation with HasPhysicalSolid=false");

        var mNorm = reqNormal.SourceMarker!;
        var mInv = reqInverted.SourceMarker!;
        Assert(mNorm.IsZeroThicknessPlane && !mNorm.HasPhysicalSolid && mNorm.AxialExtentMm == 0.0, "Normal foil marker must be zero-thickness plane");
        Assert(mInv.IsZeroThicknessPlane && !mInv.HasPhysicalSolid && mInv.AxialExtentMm == 0.0, "Inverted foil marker must be zero-thickness plane");
        AssertNear(mNorm.DistanceFromSourceFrontMm, 0.2794, 1e-12, "Normal foil emission plane from front");
        AssertNear(mInv.DistanceFromSourceFrontMm, 0.3698 - 0.2794, 1e-12, "Inverted foil emission plane from front (0.0904 mm)");
        Assert(!mNorm.IsInverted && mInv.IsInverted, "IsInverted flags mismatch");

        // Verify world position & normal against PrimaryGeneratorAction.cc:328-356
        double frontZ = 38.1 + 0.5 + 0.8;
        double tBody = 0.3698;
        double zCenter = frontZ + 8.0 + 4.0 + 0.5 * tBody;
        double zActiveInEnv = -0.5 * tBody + 0.2794; // +0.0945 mm

        var detOffset = new Vec3D(5.0, -7.0, 10.0);
        var detRot = Mat3D.Multiply(Mat3D.RotateZ(40.0 * Math.PI / 180.0), Mat3D.RotateY(25.0 * Math.PI / 180.0));
        var srcRot = Mat3D.Multiply(Mat3D.RotateZ(75.0 * Math.PI / 180.0), Mat3D.RotateY(30.0 * Math.PI / 180.0));
        var rotNorm = srcRot;
        var rotInv = Mat3D.Multiply(srcRot, Mat3D.RotateY(Math.PI));

        var localNorm = new Vec3D(3.0, -2.0, zCenter) + rotNorm.Transform(new Vec3D(0.0, 0.0, zActiveInEnv));
        var localInv = new Vec3D(3.0, -2.0, zCenter) + rotInv.Transform(new Vec3D(0.0, 0.0, zActiveInEnv));

        var expPosNorm = detOffset + detRot.Transform(localNorm);
        var expPosInv = detOffset + detRot.Transform(localInv);
        var expDirNorm = detRot.Transform(rotNorm.Transform(Vec3D.UnitZ)).Normalized();
        var expDirInv = detRot.Transform(rotInv.Transform(Vec3D.UnitZ)).Normalized();

        AssertVecNear(mNorm.CenterWorldMm, expPosNorm, 1e-12, "Normal tilted foil world center");
        AssertVecNear(mInv.CenterWorldMm, expPosInv, 1e-12, "Inverted tilted foil world center");
        AssertVecNear(mNorm.NormalWorld, expDirNorm, 1e-12, "Normal tilted foil emission normal");
        AssertVecNear(mInv.NormalWorld, expDirInv, 1e-12, "Inverted tilted foil emission normal");
        AssertNear(mNorm.NormalWorld.Dot(mInv.NormalWorld), -1.0, 1e-12, "Inverted normal must oppose normal");
    }

    // -------------------------------------------------------------------------
    // 9. Hollow custom objects & EventDisplay3DControl forwarding parity
    // -------------------------------------------------------------------------
    private static void TestHollowCustomObjectsAndForwarding()
    {
        var objects = new List<EnvironmentCustomObject>
        {
            new()
            {
                Id = "hb1", Name = "Lead Cavity", IsEnabled = true, Shape = EnvironmentObjectShapes.HollowBox,
                MaterialId = "G4_Pb", OuterSizeXMm = 120, OuterSizeYMm = 100, OuterSizeZMm = 140,
                WallThicknessMm = 12, OpenEnds = EnvironmentObjectOpenEnds.ZEnds,
                XMm = 40, YMm = -20, ZMm = 60, RotXDeg = 25, RotYDeg = -35, RotZDeg = 50, ColorHex = "#445566"
            },
            new()
            {
                Id = "tb1", Name = "Copper Tube", IsEnabled = true, Shape = EnvironmentObjectShapes.Tube,
                MaterialId = "G4_Cu", InnerRadiusMm = 18, OuterRadiusMm = 24, HeightMm = 90,
                StartPhiDeg = 15, DeltaPhiDeg = 270, XMm = -50, YMm = 30, ZMm = 20, RotXDeg = 10, RotYDeg = 45, RotZDeg = -20
            },
            new()
            {
                Id = "cn1", Name = "Collimator Cone", IsEnabled = true, Shape = EnvironmentObjectShapes.Cone,
                MaterialId = "G4_W", InnerRadiusBottomMm = 8, OuterRadiusBottomMm = 28,
                InnerRadiusTopMm = 4, OuterRadiusTopMm = 16, HeightMm = 50, StartPhiDeg = 0, DeltaPhiDeg = 360,
                XMm = 0, YMm = 0, ZMm = 100, RotXDeg = 0, RotYDeg = 15, RotZDeg = 30
            },
            new()
            {
                Id = "sp1", Name = "Hollow Sphere", IsEnabled = true, Shape = EnvironmentObjectShapes.Sphere,
                MaterialId = "G4_Al", InnerRadiusMm = 15, OuterRadiusMm = 25,
                StartPhiDeg = 0, DeltaPhiDeg = 360, XMm = 80, YMm = 15, ZMm = -10, RotXDeg = 5, RotYDeg = 10, RotZDeg = 15
            }
        };

        var vmObjCheck = new MainViewModel();
        foreach (var o in objects) vmObjCheck.EnvironmentCustomObjects.Add(o);
        Assert(EventDisplay3DControl.HasEnabledCustomObjects(vmObjCheck) == CustomObjectGeometry.HasEnabledObjects(objects),
            "HasEnabledCustomObjects forwarding parity mismatch");

        foreach (var obj in objects)
        {
            Assert(CustomObjectGeometry.HasRenderableShape(obj, out string err), $"Object {obj.Id} should be renderable: {err}");

            var mDirect = CustomObjectGeometry.BuildTransformMatrix(obj);
            var mFwd = EventDisplay3DControl.BuildCustomObjectTransformMatrix(obj);
            Assert(mDirect == mFwd, $"Transform matrix mismatch on {obj.Id}");

            bool okDirect = CustomObjectGeometry.TryComputeWorldAabb(obj, out var minD, out var maxD);
            bool okFwd = EventDisplay3DControl.TryComputeCustomObjectWorldAabb(obj, out var minF, out var maxF);
            Assert(okDirect && okFwd, $"AABB computation failed on {obj.Id}");
            Assert(minD == minF && maxD == maxF, $"AABB forwarding mismatch on {obj.Id}");

            var cDirect = CustomObjectGeometry.ResolveBaseColorArgb(obj.ColorHex, obj.MaterialId);
            var cFwd = EventDisplay3DControl.ResolveCustomObjectBaseColor(obj);
            Assert(cDirect.A == cFwd.A && cDirect.R == cFwd.R && cDirect.G == cFwd.G && cDirect.B == cFwd.B,
                $"Color forwarding mismatch on {obj.Id}");
        }

        // Physical changes on hollow_box (WallThicknessMm, OpenEnds) alter digest; cosmetic changes (ColorHex, Name) do NOT
        var scope = SceneScopeId.ForMain("hollow");
        var cfg1 = new MainViewModel().CreateSimulationConfig();
        cfg1.Environment.CustomObjects = objects.Select(o => o.Clone()).ToList();

        var cfgCosmetic = new MainViewModel().CreateSimulationConfig();
        cfgCosmetic.Environment.CustomObjects = objects.Select(o => o.Clone()).ToList();
        cfgCosmetic.Environment.CustomObjects[0].ColorHex = "#FF00AA";
        cfgCosmetic.Environment.CustomObjects[0].Name = "Renamed Cavity";

        var cfgWall = new MainViewModel().CreateSimulationConfig();
        cfgWall.Environment.CustomObjects = objects.Select(o => o.Clone()).ToList();
        cfgWall.Environment.CustomObjects[0].WallThicknessMm = 15.0;

        var cfgEnds = new MainViewModel().CreateSimulationConfig();
        cfgEnds.Environment.CustomObjects = objects.Select(o => o.Clone()).ToList();
        cfgEnds.Environment.CustomObjects[0].OpenEnds = EnvironmentObjectOpenEnds.None;

        var r1 = SceneSnapshotAdapter.CreateGeometryRequest(cfg1, scope, new SceneRevisionId(scope, 1));
        var rCosm = SceneSnapshotAdapter.CreateGeometryRequest(cfgCosmetic, scope, new SceneRevisionId(scope, 2));
        var rWall = SceneSnapshotAdapter.CreateGeometryRequest(cfgWall, scope, new SceneRevisionId(scope, 3));
        var rEnds = SceneSnapshotAdapter.CreateGeometryRequest(cfgEnds, scope, new SceneRevisionId(scope, 4));

        Assert(r1.IsValid && rCosm.IsValid && rWall.IsValid && rEnds.IsValid, "Valid custom object configs must succeed");
        Assert(r1.Digest == rCosm.Digest, "Cosmetic ColorHex/Name change must NOT change GeometryRequestDigest");
        Assert(r1.Digest != rWall.Digest, "HollowBox WallThicknessMm change MUST change GeometryRequestDigest");
        Assert(r1.Digest != rEnds.Digest, "HollowBox OpenEnds change MUST change GeometryRequestDigest");

        var app1 = SceneSnapshotAdapter.CreateAppearanceSnapshot(new EventDisplayColorSettings(), "Co-60", cfg1.Environment.CustomObjects);
        var appCosm = SceneSnapshotAdapter.CreateAppearanceSnapshot(new EventDisplayColorSettings(), "Co-60", cfgCosmetic.Environment.CustomObjects);
        var f1 = new ViewportFrameState(ViewportHostId.Main3D(scope), Camera3DState.Default, null, ViewportSelectionState.Empty, app1, ViewportLayerState.DefaultMain3D);
        var fCosm = f1 with { Appearance = appCosm };
        Assert(SceneChangeClassifier.Classify(
                f1.ComputeKeys(r1.Digest, null, EventDataCacheKey.Empty),
                fCosm.ComputeKeys(rCosm.Digest, null, EventDataCacheKey.Empty)) == SceneInvalidationKind.Appearance,
            "Custom object ColorHex/Name change must classify as Appearance-only invalidation");

        Assert(SceneChangeClassifier.ClassifyPropertyName(nameof(EnvironmentCustomObject.ColorHex), isFromCustomObject: true) == SceneInvalidationKind.Appearance,
            "Property classification for custom object ColorHex must be Appearance");
        Assert(SceneChangeClassifier.ClassifyPropertyName(nameof(EnvironmentCustomObject.WallThicknessMm), isFromCustomObject: true, isCustomObjectEnabled: true) == SceneInvalidationKind.Geometry,
            "Property classification for enabled custom object WallThicknessMm must be Geometry");
        Assert(SceneChangeClassifier.ClassifyPropertyName(nameof(EnvironmentCustomObject.WallThicknessMm), isFromCustomObject: true, isCustomObjectEnabled: false) == SceneInvalidationKind.None,
            "Property classification for disabled custom object WallThicknessMm must be None");

        // Invalid hollow_box (wall >= half outer size): invalid when enabled, ignored when disabled
        var cfgBadEnabled = new MainViewModel().CreateSimulationConfig();
        var badBox = objects[0].Clone();
        badBox.WallThicknessMm = 60.0; // >= OuterSizeYMm/2 (50)
        cfgBadEnabled.Environment.CustomObjects = [badBox];
        var rBadEn = SceneSnapshotAdapter.CreateGeometryRequest(cfgBadEnabled, scope, new SceneRevisionId(scope, 5));
        Assert(!rBadEn.IsValid, "Enabled invalid hollow_box must mark request invalid");

        var cfgBadDisabled = new MainViewModel().CreateSimulationConfig();
        var badBoxDis = badBox.Clone();
        badBoxDis.IsEnabled = false;
        cfgBadDisabled.Environment.CustomObjects = [badBoxDis];
        var rBadDis = SceneSnapshotAdapter.CreateGeometryRequest(cfgBadDisabled, scope, new SceneRevisionId(scope, 6));
        Assert(rBadDis.IsValid, "Disabled invalid custom object must not invalidate physical geometry");
        Assert(rBadDis.Input.Environment.EnabledCustomObjects.IsEmpty, "Disabled custom object must be excluded from canonical enabled list");
    }

    // -------------------------------------------------------------------------
    // 10. Assembly IDs & PhysicalVolume / Assembly / ZeroThicknessAnnotation
    // -------------------------------------------------------------------------
    private static void TestAssemblyIdsAndSemanticParts()
    {
        var scope = SceneScopeId.ForMain("assemblies");

        void ValidatePartTree(GeometryRequest req, string scenario)
        {
            Assert(req.IsValid, $"{scenario}: request invalid ({string.Join("; ", req.ValidationIssues)})");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var assemblies = req.SemanticParts
                .Where(p => p.ElementKind == SceneElementKind.Assembly)
                .Select(p => p.PartKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var part in req.SemanticParts)
            {
                Assert(keys.Add(part.PartKey), $"{scenario}: duplicate PartKey '{part.PartKey}'");
                if (part.ParentAssemblyKey is not null)
                    Assert(assemblies.Contains(part.ParentAssemblyKey),
                        $"{scenario}: part '{part.PartKey}' references unknown parent assembly '{part.ParentAssemblyKey}'");
                if (part.ElementKind == SceneElementKind.ZeroThicknessAnnotation)
                    Assert(!part.HasPhysicalSolid, $"{scenario}: ZeroThicknessAnnotation '{part.PartKey}' must have HasPhysicalSolid=false");
                if (part.IsSensitiveVolume)
                    Assert(part.ElementKind == SceneElementKind.PhysicalVolume && part.HasPhysicalSolid,
                        $"{scenario}: sensitive volume '{part.PartKey}' must be PhysicalVolume");
            }
            Assert(req.SemanticParts.Count(p => p.IsSensitiveVolume) == 1, $"{scenario}: expected exactly 1 sensitive volume");
        }

        // A. Solid cylinder + shield + room + custom object + bare disk
        var vmSolid = new MainViewModel();
        vmSolid.ShieldEnclosureMode = "graded_lead";
        vmSolid.EnvironmentLeadThicknessMm = 50.0;
        vmSolid.EnvironmentTinThicknessMm = 1.5;
        vmSolid.EnvironmentCopperThicknessMm = 1.0;
        vmSolid.SurroundingsMode = "counting_room";
        vmSolid.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "box-1", Name = "Block", IsEnabled = true, Shape = EnvironmentObjectShapes.Box,
            MaterialId = "G4_Pb", SizeXMm = 30, SizeYMm = 30, SizeZMm = 30, XMm = 60
        });
        var rSolid = SceneSnapshotAdapter.CreateGeometryRequest(vmSolid, scope, new SceneRevisionId(scope, 1));
        ValidatePartTree(rSolid, "Solid+Shield+Room+CustomObj");
        Assert(rSolid.FindPart("detector")!.ElementKind == SceneElementKind.Assembly, "detector must be Assembly");
        Assert(rSolid.FindPart("crystal")!.IsSensitiveVolume, "crystal must be sensitive");
        Assert(rSolid.FindPart("source")!.ElementKind == SceneElementKind.ZeroThicknessAnnotation, "bare source must be ZeroThicknessAnnotation");
        Assert(rSolid.FindPart("standoff")!.ElementKind == SceneElementKind.ZeroThicknessAnnotation, "standoff must be ZeroThicknessAnnotation");
        Assert(rSolid.FindPart("shield")!.ElementKind == SceneElementKind.Assembly, "shield must be Assembly");
        Assert(rSolid.FindPart("cavity") is { ElementKind: SceneElementKind.Assembly, HasPhysicalSolid: false, ParentAssemblyKey: "shield" },
            "cavity must be a void Assembly child of shield");
        Assert(rSolid.FindPart("inner") is { ElementKind: SceneElementKind.Assembly, HasPhysicalSolid: true, ParentAssemblyKey: "shield" },
            "inner Cu liner must be Assembly child of shield");
        Assert(rSolid.FindPart("liner") is { ElementKind: SceneElementKind.Assembly, HasPhysicalSolid: true, ParentAssemblyKey: "shield" },
            "intermediate Sn liner must be Assembly child of shield");
        Assert(rSolid.FindPart("room")!.ElementKind == SceneElementKind.Assembly, "room must be Assembly");
        Assert(rSolid.FindPart("bench")!.ElementKind == SceneElementKind.PhysicalVolume, "bench must be PhysicalVolume");
        Assert(rSolid.FindPart("object/box-1")!.ElementKind == SceneElementKind.PhysicalVolume, "custom object must be PhysicalVolume");

        // B. Well detector + Marinelli beaker
        var vmWell = new MainViewModel();
        int wellIdx = MainViewModel.Presets.ToList().FindIndex(p => p.Topology == "well_type");
        vmWell.SelectedPresetIndex = wellIdx;
        vmWell.SelectedSourceGeometryIndex = 2; // Marinelli
        var rWell = SceneSnapshotAdapter.CreateGeometryRequest(vmWell, scope, new SceneRevisionId(scope, 2));
        ValidatePartTree(rWell, "Well+Marinelli");
        Assert(rWell.FindPart("well")!.ElementKind == SceneElementKind.Assembly, "well must be Assembly");
        Assert(rWell.FindPart("matrix")!.ElementKind == SceneElementKind.Assembly, "Marinelli matrix must be Assembly");
        Assert(rWell.SourceMarker!.RegionKind == SourceEmissionRegionKind.VolumetricMarinelli, "Marinelli marker kind");

        // C. Coaxial HPGe + standard capsule
        var vmCoax = new MainViewModel();
        int coaxIdx = MainViewModel.Presets.ToList().FindIndex(p => p.Topology == "coaxial");
        vmCoax.SelectedPresetIndex = coaxIdx;
        vmCoax.SelectedEncapsulationPresetIndex = 1; // standard capsule
        var rCoax = SceneSnapshotAdapter.CreateGeometryRequest(vmCoax, scope, new SceneRevisionId(scope, 3));
        ValidatePartTree(rCoax, "Coaxial+Capsule");
        Assert(rCoax.FindPart("bore")!.ElementKind == SceneElementKind.Assembly, "coaxial bore must be Assembly");
        Assert(rCoax.FindPart("outer")!.ElementKind == SceneElementKind.PhysicalVolume, "coaxial outer dead layer must be PhysicalVolume");
        Assert(rCoax.FindPart("active")!.ElementKind == SceneElementKind.PhysicalVolume && rCoax.FindPart("active")!.HasPhysicalSolid,
            "standard capsule active core must be PhysicalVolume with solid");

        // D. Independent rectangular detector
        var vmRect = new MainViewModel();
        int rectIdx = MainViewModel.Presets.ToList().FindIndex(p => p.Shape == "rectangular");
        Assert(rectIdx >= 0, "Expected at least one rectangular preset");
        vmRect.SelectedPresetIndex = rectIdx;
        var rRect = SceneSnapshotAdapter.CreateGeometryRequest(vmRect, scope, new SceneRevisionId(scope, 4));
        ValidatePartTree(rRect, "RectangularIndependent");
        Assert(rRect.FindPart("crystal")!.ShapeKind == PartShapeKind.Box, "rectangular crystal must be Box");
    }

    // -------------------------------------------------------------------------
    // 11. Selection, appearance, layer, camera changes & coalescing (0 geometry builds)
    // -------------------------------------------------------------------------
    private static void TestSelectionAppearanceCameraCoalescing()
    {
        var vm = new MainViewModel();
        var scope = SceneScopeId.ForMain("coalesce");
        var host = ViewportHostId.Main3D(scope);
        var coalescer = new SceneInvalidationCoalescer();

        var req1 = SceneSnapshotAdapter.CreateGeometryRequest(vm, scope, new SceneRevisionId(scope, 1));
        var mesh1 = GeometryMeshCacheKey.Create(req1.Digest, MeshDetailPolicy.Standard, "1.0", "build-1", "11.4.3");
        var events1 = SceneSnapshotAdapter.CreateEventSnapshot(vm, 1);
        var frame1 = new ViewportFrameState(
            host, Camera3DState.Default, Camera2DState.Default, ViewportSelectionState.Empty,
            SceneSnapshotAdapter.CreateAppearanceSnapshot(vm), SceneSnapshotAdapter.CreateMain3DLayerSnapshot(vm));
        var keys1 = frame1.ComputeKeys(req1.Digest, mesh1, events1.CacheKey);

        // Prime baseline (1 initial geometry build)
        coalescer.NotifyKeys(keys1);
        var initBatch = coalescer.Flush();
        Assert(initBatch.RequiresGeometryBuild, "Initial frame should require geometry build");

        // 1) Duplicate identical notifications -> coalesced, 0 rebuilds
        Assert(coalescer.NotifyKeys(keys1) == SceneInvalidationKind.None, "Identical keys must classify as None");
        Assert(coalescer.NotifyKeys(keys1) == SceneInvalidationKind.None, "Repeated identical keys must classify as None");
        var dupBatch = coalescer.Flush();
        Assert(dupBatch.IsEmpty && dupBatch.DuplicateNotificationsSuppressed == 2, "Duplicate notifications must be suppressed");

        // 2) Camera-only change (orbit + zoom merged into 1 flush -> 0 geometry builds)
        var frameCamA = frame1 with { Camera3D = Camera3DState.Default with { YawRad = 0.25f, DistanceMm = 280f } };
        var frameCamB = frameCamA with { Camera3D = frameCamA.Camera3D! with { PitchRad = 0.6f, IsOrthographic = true } };
        var keysCamA = frameCamA.ComputeKeys(req1.Digest, mesh1, events1.CacheKey);
        var keysCamB = frameCamB.ComputeKeys(req1.Digest, mesh1, events1.CacheKey);
        Assert(keysCamB.GeometryDigest == keys1.GeometryDigest && keysCamB.MeshCacheKey == keys1.MeshCacheKey, "Camera must not alter geometry/mesh keys");
        Assert(keysCamB.CameraKey != keys1.CameraKey, "Camera key must change");
        coalescer.NotifyKeys(keysCamA);
        coalescer.NotifyKeys(keysCamB);
        var bCam = coalescer.Flush();
        Assert(bCam.Kinds == SceneInvalidationKind.Camera && bCam.RequiresRedrawOnly && !bCam.RequiresGeometryBuild && bCam.RawNotificationsMerged == 2,
            "Camera burst must merge into Camera-only redraw");

        // 3) Selection-only change -> 0 geometry builds
        var frameSel = frameCamB with
        {
            Selection = ViewportSelectionState.Empty with
            {
                SelectedPartKey = "crystal",
                SelectedEvent = new EventSelectionKey(false, "b1", 0, 0)
            }
        };
        var keysSel = frameSel.ComputeKeys(req1.Digest, mesh1, events1.CacheKey);
        Assert(keysSel.GeometryDigest == keys1.GeometryDigest && keysSel.MeshCacheKey == keys1.MeshCacheKey, "Selection must not alter geometry/mesh keys");
        Assert(keysSel.SelectionKey != keysCamB.SelectionKey, "Selection key must change");
        coalescer.NotifyKeys(keysSel);
        var bSel = coalescer.Flush();
        Assert(bSel.Kinds == SceneInvalidationKind.Selection && bSel.RequiresRedrawOnly && !bSel.RequiresGeometryBuild,
            "Selection must cause 0 geometry builds");

        // 4) Appearance-only change (theme preset, colors, opacity, track width) -> 0 geometry builds
        vm.ColorSettings.ApplyPreset(DisplayThemePreset.PaperJournal);
        vm.ColorSettings.CrystalColorHex = "#3388CC";
        vm.ColorSettings.GammaTrackThickness = 3.2;
        var frameApp = frameSel with { Appearance = SceneSnapshotAdapter.CreateAppearanceSnapshot(vm) };
        var keysApp = frameApp.ComputeKeys(req1.Digest, mesh1, events1.CacheKey);
        Assert(keysApp.GeometryDigest == keys1.GeometryDigest && keysApp.MeshCacheKey == keys1.MeshCacheKey, "Appearance must not alter geometry/mesh keys");
        Assert(keysApp.AppearanceKey != keysSel.AppearanceKey, "Appearance key must change");
        coalescer.NotifyKeys(keysApp);
        var bApp = coalescer.Flush();
        Assert(bApp.Kinds == SceneInvalidationKind.Appearance && bApp.RequiresRedrawOnly && !bApp.RequiresGeometryBuild,
            "Appearance must cause 0 geometry builds");

        // 5) Layer-only change -> 0 geometry builds
        var frameLay = frameApp with
        {
            Layers = frameApp.Layers with
            {
                ShowGammas = false,
                ShowShieldEnclosure = false,
                SchematicLayers = SchematicLayerFlags.Dimensions | SchematicLayerFlags.Labels
            }
        };
        var keysLay = frameLay.ComputeKeys(req1.Digest, mesh1, events1.CacheKey);
        Assert(keysLay.GeometryDigest == keys1.GeometryDigest && keysLay.MeshCacheKey == keys1.MeshCacheKey, "Layers must not alter geometry/mesh keys");
        Assert(keysLay.LayerKey != keysApp.LayerKey, "Layer key must change");
        coalescer.NotifyKeys(keysLay);
        var bLay = coalescer.Flush();
        Assert(bLay.Kinds == SceneInvalidationKind.Layers && bLay.RequiresRedrawOnly && !bLay.RequiresGeometryBuild,
            "Layers must cause 0 geometry builds");

        // 6) Non-physical run settings (seed, total events, acquisition progress) -> Geometry digest unchanged
        var cfgSeed = vm.CreateSimulationConfig();
        cfgSeed.Seed = 999999;
        cfgSeed.TotalEvents = 500000;
        var reqSeed = SceneSnapshotAdapter.CreateGeometryRequest(cfgSeed, scope, new SceneRevisionId(scope, 2));
        Assert(reqSeed.Digest == req1.Digest, "Seed and TotalEvents must NOT change GeometryRequestDigest");
        Assert(SceneChangeClassifier.ClassifyPropertyName("Seed") == SceneInvalidationKind.None, "Seed must classify as None");
        Assert(SceneChangeClassifier.ClassifyPropertyName("ProgressValue") == SceneInvalidationKind.None, "ProgressValue must classify as None");
        Assert(SceneChangeClassifier.ClassifyPropertyName("TotalEvents") == SceneInvalidationKind.None, "TotalEvents must classify as None");

        // A -> B -> A oscillation within one coalescing window cancels cleanly
        coalescer.NotifyKeys(keysApp);
        coalescer.NotifyKeys(keysLay);
        var bCancel = coalescer.Flush();
        Assert(bCancel.IsEmpty, "A -> B -> A within one coalescing window should cancel cleanly");

        // Total geometry builds across all view-only mutations MUST remain 1 (only the initial prime)
        var telBefore = coalescer.GetTelemetry();
        Assert(telBefore.GeometryBuildTriggers == 1, $"Expected exactly 1 geometry build before physical change, got {telBefore.GeometryBuildTriggers}");
        Assert(telBefore.CameraOnlyTriggers == 1 && telBefore.SelectionOnlyTriggers == 1 &&
               telBefore.AppearanceOnlyTriggers == 1 && telBefore.LayerOnlyTriggers == 1,
            "View-only trigger counters mismatch");
        Assert(telBefore.DuplicateNotificationsCoalesced >= 3, "Expected coalesced duplicates >= 3");

        // 7) Mesh detail change alone -> MeshDetail invalidation (not Geometry)
        var meshHigh = GeometryMeshCacheKey.Create(req1.Digest, MeshDetailPolicy.High, "1.0", "build-1", "11.4.3");
        var keysMesh = frameLay.ComputeKeys(req1.Digest, meshHigh, events1.CacheKey);
        coalescer.NotifyKeys(keysMesh);
        var bMesh = coalescer.Flush();
        Assert(bMesh.Kinds == SceneInvalidationKind.MeshDetail && bMesh.RequiresGeometryBuild,
            "MeshDetail change must trigger MeshDetail invalidation");

        // 8) Physical geometry change -> triggers 2nd geometry build
        vm.DetectorRadiusMm = 50.8;
        var reqPhys = SceneSnapshotAdapter.CreateGeometryRequest(vm, scope, new SceneRevisionId(scope, 3));
        var meshPhys = GeometryMeshCacheKey.Create(reqPhys.Digest, MeshDetailPolicy.High, "1.0", "build-1", "11.4.3");
        var keysPhys = frameLay.ComputeKeys(reqPhys.Digest, meshPhys, events1.CacheKey);
        coalescer.NotifyKeys(keysPhys);
        var bPhys = coalescer.Flush();
        Assert(bPhys.Kinds == SceneInvalidationKind.Geometry && bPhys.RequiresGeometryBuild, "Physical change must trigger Geometry rebuild");
        var telAfter = coalescer.GetTelemetry();
        Assert(telAfter.GeometryBuildTriggers == 2 && telAfter.MeshDetailTriggers == 1,
            $"Expected Geometry=2, MeshDetail=1; got Geometry={telAfter.GeometryBuildTriggers}, MeshDetail={telAfter.MeshDetailTriggers}");
    }

    // -------------------------------------------------------------------------
    // 12. Independent MainWorkspace vs ExperimentSetupDraft scopes
    // -------------------------------------------------------------------------
    private static void TestIndependentMainAndDraftScopes()
    {
        var mainVm = new MainViewModel();
        var draftVm = new MainViewModel();
        draftVm.ApplyConfigurationSnapshot(mainVm.CreateConfigurationSnapshot());

        var mainScope = SceneScopeId.ForMain("workspace");
        var draftScope = SceneScopeId.ForDraft("dialog-session-1");
        Assert(mainScope != draftScope && !mainScope.IsDraft && draftScope.IsDraft, "Scope identity mismatch");

        var reqMain1 = SceneSnapshotAdapter.CreateGeometryRequest(mainVm, mainScope, new SceneRevisionId(mainScope, 1));
        var reqDraft1 = SceneSnapshotAdapter.CreateGeometryRequest(draftVm, draftScope, new SceneRevisionId(draftScope, 1));
        Assert(reqMain1.Digest == reqDraft1.Digest, "Equal physical inputs across main and draft must share GeometryRequestDigest");

        var meshMain = GeometryMeshCacheKey.Create(reqMain1.Digest, MeshDetailPolicy.Standard, "1.0", "build-1", "11.4.3");
        var meshDraft = GeometryMeshCacheKey.Create(reqDraft1.Digest, MeshDetailPolicy.Standard, "1.0", "build-1", "11.4.3");
        Assert(meshMain == meshDraft, "Equal physical inputs across main and draft must share GeometryMeshCacheKey");

        // Mutate draft only + assign independent viewport cameras and selections
        draftVm.DetectorLengthMm = 101.6;
        var reqDraft2 = SceneSnapshotAdapter.CreateGeometryRequest(draftVm, draftScope, reqDraft1.Revision.Next());
        var reqMain2 = SceneSnapshotAdapter.CreateGeometryRequest(mainVm, mainScope, reqMain1.Revision.Next());

        Assert(reqDraft2.Revision.Supersedes(reqDraft1.Revision), "Draft revision must supersede prior draft revision");
        Assert(!reqDraft2.Revision.Supersedes(reqMain1.Revision), "Draft revision must NOT supersede main scope revision");
        Assert(reqDraft2.Digest != reqMain2.Digest, "Mutated draft must diverge from main digest");
        Assert(reqMain2.Digest == reqMain1.Digest, "Main workspace must remain untouched by draft edits");

        var mainFrame = new ViewportFrameState(
            ViewportHostId.Main3D(mainScope),
            Camera3DState.Default,
            null,
            new ViewportSelectionState("crystal", null, null, ImmutableHashSet<string>.Empty),
            SceneSnapshotAdapter.CreateAppearanceSnapshot(mainVm),
            ViewportLayerState.DefaultMain3D);

        var draft2DFrame = new ViewportFrameState(
            ViewportHostId.SetupDraft2D(draftScope),
            null,
            Camera2DState.Default with
            {
                ZoomFactor = 2.5,
                SectionPlane = new SectionPlaneSpec(SectionFrameMode.WorldSection, new Vec3D(0, 50, 0), Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 50.0)
            },
            new ViewportSelectionState("window", null, null, ImmutableHashSet<string>.Empty),
            SceneSnapshotAdapter.CreateAppearanceSnapshot(draftVm),
            ViewportLayerState.DefaultSetupDraft2D);

        Assert(mainFrame.Host != draft2DFrame.Host, "Viewport host IDs must be distinct");
        var kMain = mainFrame.ComputeKeys(reqMain2.Digest, meshMain, EventDataCacheKey.Empty);
        var kDraft = draft2DFrame.ComputeKeys(reqDraft2.Digest, null, EventDataCacheKey.Empty);
        Assert(kMain.CameraKey != kDraft.CameraKey, "Per-viewport camera keys must be independent");
        Assert(kMain.SelectionKey != kDraft.SelectionKey, "Per-viewport selection keys must be independent");
        Assert(kMain.LayerKey != kDraft.LayerKey, "Per-viewport layer keys must be independent");
    }

    // -------------------------------------------------------------------------
    // 13. Immutable EventDataSnapshot, non-interaction events & EventId=0 vs AllEvents
    // -------------------------------------------------------------------------
    private static void TestEventSnapshotAndCompoundIdentity()
    {
        var worldId = new ConstructedWorldIdentity(
            SceneContractVersions.WorldDescriptorVersion, "AAAA1111BBBB2222", "build-1", "11.4.3",
            GeometryCoverageStatus.Complete, ImmutableArray<string>.Empty);
        var b1Id = new EventBatchIdentity("run-1-batch-0", 1, 0, 2, worldId, DateTimeOffset.UtcNow);
        var b2Id = new EventBatchIdentity("run-1-batch-1", 2, 1000, 1, worldId, DateTimeOffset.UtcNow);

        var rawBatch1 = new List<EventTrajectory>
        {
            // Non-interaction event (EventId = 0, zero deposit)
            new()
            {
                EventId = 0,
                TotalEdepKeV = 0.0,
                Tracks =
                [
                    new TrackTrajectory
                    {
                        TrackId = 1, ParentId = 0, Particle = "gamma", InitialEnergyKeV = 661.657,
                        Steps =
                        [
                            new TrajectoryStep { X = 0, Y = 0, Z = 50, EdepKeV = 0, Process = "init", Volume = "World" },
                            new TrajectoryStep { X = 100, Y = 0, Z = 200, EdepKeV = 0, Process = "Transportation", Volume = "World" }
                        ]
                    }
                ]
            },
            // Interacting event (EventId = 1, 661.657 keV)
            new()
            {
                EventId = 1,
                TotalEdepKeV = 661.657,
                Tracks =
                [
                    new TrackTrajectory
                    {
                        TrackId = 1, ParentId = 0, Particle = "gamma", InitialEnergyKeV = 661.657,
                        Steps =
                        [
                            new TrajectoryStep { X = 0, Y = 0, Z = 50, EdepKeV = 0, Process = "init", Volume = "World" },
                            new TrajectoryStep { X = 2, Y = -1, Z = 10, EdepKeV = 661.657, Process = "phot", Volume = "Crystal_Phys" }
                        ]
                    }
                ]
            }
        };

        var snap1 = EventSnapshotBuilder.FromSingleBatch(1, rawBatch1, b1Id);
        Assert(snap1.AllEvents.Length == 2, "Both non-interacting and interacting events must be preserved");
        Assert(snap1.InteractingEventCount == 1, "InteractingEventCount should be 1");
        Assert(!snap1.Batches[0].Events[0].HasDetectorInteraction, "Event 0 must be preserved as non-interacting");
        Assert(snap1.Batches[0].Events[1].HasDetectorInteraction, "Event 1 must be interacting");
        AssertNear(snap1.Batches[0].Events[1].TotalEdepKeV, 661.657, 1e-9, "Event 1 keV deposit");
        Assert(snap1.Batches[0].Events[1].Tracks[0].Steps[0].Process == "init" &&
               snap1.Batches[0].Events[1].Tracks[0].Steps[1].Process == "phot", "Exact step order must be preserved");

        // Mutating original raw list must NOT affect immutable snapshot
        rawBatch1[1].Tracks[0].Steps[1].EdepKeV = 0.0;
        rawBatch1[1].TotalEdepKeV = 0.0;
        rawBatch1.Clear();
        Assert(snap1.AllEvents.Length == 2, "Snapshot mutated after raw list cleared");
        AssertNear(snap1.Batches[0].Events[1].TotalEdepKeV, 661.657, 1e-9, "Snapshot event energy mutated after raw edit");
        AssertNear(snap1.Batches[0].Events[1].Tracks[0].Steps[1].EdepKeV, 661.657, 1e-9, "Snapshot step energy mutated after raw edit");

        // Distinguish AllEvents from real EventId == 0
        var selAll = EventSelectionKey.AllEvents;
        var selZero = EventSelectionKey.ForEvent(snap1.Batches[0].Events[0]);
        Assert(selAll.IsAllEvents && !selZero.IsAllEvents, "AllEvents vs EventId=0 flag mismatch");
        Assert(selAll != selZero, "AllEvents must NOT equal EventId=0");
        Assert(selZero.NativeEventId == 0 && selZero.DisplayEventId == 0, "Real EventId == 0 must preserve 0");

        var vsAll = new ViewportSelectionState(null, null, selAll, ImmutableHashSet<string>.Empty);
        var vsZero = new ViewportSelectionState(null, null, selZero, ImmutableHashSet<string>.Empty);
        Assert(vsAll.ComputeKey() != vsZero.ComputeKey(), "SelectionCacheKey must distinguish AllEvents from EventId=0");

        // Multi-batch append preserves per-batch identity without colliding native EventId == 0
        var rawBatch2 = new List<EventTrajectory>
        {
            new()
            {
                EventId = 0,
                TotalEdepKeV = 120.5,
                Tracks = [new TrackTrajectory { TrackId = 1, ParentId = 0, Particle = "e-", Steps = [new TrajectoryStep { X = 1, Y = 1, Z = 1, EdepKeV = 120.5, Process = "eIoni", Volume = "Crystal_Phys" }] }]
            }
        };
        var snap2 = snap1.AppendBatch(rawBatch2, b2Id);
        Assert(snap2.Batches.Length == 2 && snap2.AllEvents.Length == 3, "Appended snapshot counts mismatch");
        Assert(snap2.CacheKey != snap1.CacheKey, "EventDataCacheKey must change on batch append");
        var keyB1E0 = EventSelectionKey.ForEvent(snap2.Batches[0].Events[0]);
        var keyB2E0 = EventSelectionKey.ForEvent(snap2.Batches[1].Events[0]);
        Assert(keyB1E0 != keyB2E0, "Compound EventSelectionKey must prevent EventId=0 collision across batches");
        Assert(snap2.Batches[1].Events[0].NativeEventId == 0 && snap2.Batches[1].Events[0].DisplayEventId == 2,
            "Appended batch must preserve NativeEventId=0 while assigning unique DisplayEventId=2");
    }

    // -------------------------------------------------------------------------
    // 14. Three-key separation test vectors & trust/availability states
    // -------------------------------------------------------------------------
    private static void TestThreeKeySeparationAndTrustStates()
    {
        var scopeMain = SceneScopeId.ForMain("vectors");
        var scopeDraft = SceneScopeId.ForDraft("vectors-draft");

        var vmBase = new MainViewModel
        {
            DetectorRadiusMm = 38.1, DetectorLengthMm = 76.2,
            ReflectorThicknessMm = 0.5, CasingThicknessMm = 0.8, WindowThicknessMm = -1.0,
            DetectorYMm = 50.0, StandoffDistanceMm = 10.0,
            SelectedSourceGeometryIndex = 1, VialDiameterMm = 22.0, VialHeightMm = 50.0,
            ContainerWallMm = 1.0, MatrixFillHeightMm = 0.70
        };

        var reqBase = SceneSnapshotAdapter.CreateGeometryRequest(vmBase, scopeMain, new SceneRevisionId(scopeMain, 1));
        var worldBase = new ConstructedWorldIdentity(
            SceneContractVersions.WorldDescriptorVersion,
            "7F4E2A91B0C3D5E6F1A2B3C4D5E6F7087F4E2A91B0C3D5E6F1A2B3C4D5E6F708",
            "g4_worker_nai-build-1",
            "11.4.3",
            GeometryCoverageStatus.Complete,
            ImmutableArray<string>.Empty);

        // Vector A: Camera / palette / seed / scope change -> all 3 keys identical
        var cfgSamePhys = vmBase.CreateSimulationConfig();
        cfgSamePhys.Seed = 424242;
        cfgSamePhys.TotalEvents = 250000;
        var reqSamePhys = SceneSnapshotAdapter.CreateGeometryRequest(cfgSamePhys, scopeDraft, new SceneRevisionId(scopeDraft, 99));

        var mesh48 = GeometryMeshCacheKey.Create(reqBase.Digest, MeshDetailPolicy.Standard, "exporter-1", worldBase.GeometryBuildId, worldBase.ToolkitVersion); // 48 steps
        var mesh96 = GeometryMeshCacheKey.Create(reqBase.Digest, MeshDetailPolicy.High, "exporter-1", worldBase.GeometryBuildId, worldBase.ToolkitVersion);     // 96 steps
        var mesh192 = GeometryMeshCacheKey.Create(reqBase.Digest, MeshDetailPolicy.Audit, "exporter-1", worldBase.GeometryBuildId, worldBase.ToolkitVersion);   // 192 steps
        var mesh48SamePhys = GeometryMeshCacheKey.Create(reqSamePhys.Digest, MeshDetailPolicy.Standard, "exporter-1", worldBase.GeometryBuildId, worldBase.ToolkitVersion);
        var meshNewExporter = GeometryMeshCacheKey.Create(reqBase.Digest, MeshDetailPolicy.High, "exporter-2", worldBase.GeometryBuildId, worldBase.ToolkitVersion);

        Assert(reqBase.Digest == reqSamePhys.Digest, "Vector A: request digest must be invariant to seed/events/scope");
        Assert(mesh48 == mesh48SamePhys, "Vector A: mesh cache key must be invariant to seed/events/scope");

        // Vector B: Mesh resolution 48 -> 96 -> 192 or exporter version alters mesh key ALONE
        Assert(mesh48 != mesh96 && mesh96 != mesh192 && mesh48 != mesh192,
            "Vector B: changing resolution (48/96/192) must change GeometryMeshCacheKey");
        Assert(mesh96 != meshNewExporter, "Vector B: changing exporter version must change GeometryMeshCacheKey");
        Assert(mesh48.RequestDigest == mesh96.RequestDigest && mesh96.RequestDigest == mesh192.RequestDigest,
            "Vector B: request digest must remain identical across mesh resolutions");
        // Physical world identity does not depend on MeshDetailPolicy at all
        Assert(worldBase.CompareWith(worldBase).IsMatched, "Vector B: physical world identity is resolution-independent");

        // Vector C: Physical change (0.70 mm -> 1.00 mm vial fill) alters request digest, physical identity, and mesh key
        var vmFill1 = new MainViewModel
        {
            DetectorRadiusMm = 38.1, DetectorLengthMm = 76.2,
            ReflectorThicknessMm = 0.5, CasingThicknessMm = 0.8, WindowThicknessMm = -1.0,
            DetectorYMm = 50.0, StandoffDistanceMm = 10.0,
            SelectedSourceGeometryIndex = 1, VialDiameterMm = 22.0, VialHeightMm = 50.0,
            ContainerWallMm = 1.0, MatrixFillHeightMm = 1.00
        };
        var reqFill1 = SceneSnapshotAdapter.CreateGeometryRequest(vmFill1, scopeMain, new SceneRevisionId(scopeMain, 2));
        var worldFill1 = worldBase with { PhysicalDigest = "9A1B2C3D4E5F60718293A4B5C6D7E8F99A1B2C3D4E5F60718293A4B5C6D7E8F9" };
        var meshFill1 = GeometryMeshCacheKey.Create(reqFill1.Digest, MeshDetailPolicy.High, "exporter-1", worldFill1.GeometryBuildId, worldFill1.ToolkitVersion);
        Assert(reqFill1.Digest != reqBase.Digest, "Vector C: physical change must alter request digest");
        Assert(!worldBase.CompareWith(worldFill1).IsMatched, "Vector C: physical change must alter physical world identity");
        Assert(meshFill1 != mesh96, "Vector C: physical change must alter mesh cache key");

        // Vector D: Explicit 0.0 mm window vs -1 sentinel (0.8 mm)
        var vmWin0 = new MainViewModel
        {
            DetectorRadiusMm = 38.1, DetectorLengthMm = 76.2,
            ReflectorThicknessMm = 0.5, CasingThicknessMm = 0.8, WindowThicknessMm = 0.0,
            DetectorYMm = 50.0, StandoffDistanceMm = 10.0,
            SelectedSourceGeometryIndex = 1, VialDiameterMm = 22.0, VialHeightMm = 50.0,
            ContainerWallMm = 1.0, MatrixFillHeightMm = 0.70
        };
        var reqWin0 = SceneSnapshotAdapter.CreateGeometryRequest(vmWin0, scopeMain, new SceneRevisionId(scopeMain, 3));
        var meshWin0 = GeometryMeshCacheKey.Create(reqWin0.Digest, MeshDetailPolicy.Standard, "exporter-1", worldBase.GeometryBuildId, worldBase.ToolkitVersion);
        Assert(reqWin0.Digest != reqBase.Digest && meshWin0 != mesh48, "Vector D: 0.0 mm window must diverge from -1 sentinel");

        // Print deterministic test vector table for Stage 01 evidence
        Console.WriteLine("  --- Deterministic Key Separation Test Vectors ---");
        Console.WriteLine($"  Base (0.70mm vial, win=-1, 48 seg):     req={reqBase.Digest.Value}  mesh={mesh48.Key}");
        Console.WriteLine($"  Same phys + draft/seed/palette (48):    req={reqSamePhys.Digest.Value}  mesh={mesh48SamePhys.Key}");
        Console.WriteLine($"  Resolution 96 seg (mesh key only):      req={reqBase.Digest.Value}  mesh={mesh96.Key}");
        Console.WriteLine($"  Resolution 192 seg (mesh key only):     req={reqBase.Digest.Value}  mesh={mesh192.Key}");
        Console.WriteLine($"  Exporter v2 at 96 seg (mesh key only):  req={reqBase.Digest.Value}  mesh={meshNewExporter.Key}");
        Console.WriteLine($"  Physical change (1.00mm fill, 96 seg):  req={reqFill1.Digest.Value}  mesh={meshFill1.Key}");
        Console.WriteLine($"  Physical change (win=0.0mm, 48 seg):    req={reqWin0.Digest.Value}  mesh={meshWin0.Key}");

        // Verify all 10 trust/availability states
        var stDraft = SceneAvailabilityStatus.DraftPreview("Draft preview");
        var stNative = SceneAvailabilityStatus.NativePreview(worldBase);
        var stMatched = SceneAvailabilityStatus.MatchedToRun(worldBase);
        var stPending = SceneAvailabilityStatus.Pending(SceneSourceKind.NativeExport);
        var stStale = SceneAvailabilityStatus.Stale(SceneSourceKind.NativeExport);
        var stPartial = SceneAvailabilityStatus.Partial(SceneSourceKind.NativeExport, "1 unsupported solid", "object/x");
        var stUnsup = SceneAvailabilityStatus.Unsupported(SceneSourceKind.NativeExport, "Unsupported solid", "object/x");
        var stUnknown = SceneAvailabilityStatus.UnknownIdentity(SceneSourceKind.NativeExport);
        var stUnmatched = SceneAvailabilityStatus.Unmatched(SceneSourceKind.NativeExport, "World mismatch", worldBase);
        var stFailed = SceneAvailabilityStatus.Failed("Worker exited");

        Assert(stDraft.State == SceneTrustState.DraftPreview && !stDraft.AllowsProductionEventOverlay && stDraft.RequiresVisibleStatusLabel, "DraftPreview check");
        Assert(stNative.State == SceneTrustState.NativePreview && !stNative.AllowsProductionEventOverlay && stNative.AllowsMeshSectionComparison, "NativePreview check");
        Assert(stMatched.State == SceneTrustState.MatchedToRun && stMatched.AllowsProductionEventOverlay && !stMatched.RequiresVisibleStatusLabel, "MatchedToRun check");
        Assert(stPending.State == SceneTrustState.Pending && !stPending.AllowsProductionEventOverlay && stPending.RequiresVisibleStatusLabel, "Pending check");
        Assert(stStale.State == SceneTrustState.Stale && !stStale.AllowsProductionEventOverlay && stStale.RequiresVisibleStatusLabel, "Stale check");
        Assert(stPartial.State == SceneTrustState.Partial && !stPartial.AllowsProductionEventOverlay && stPartial.RequiresVisibleStatusLabel, "Partial check");
        Assert(stUnsup.State == SceneTrustState.Unsupported && !stUnsup.AllowsProductionEventOverlay && stUnsup.RequiresVisibleStatusLabel, "Unsupported check");
        Assert(stUnknown.State == SceneTrustState.UnknownIdentity && !stUnknown.AllowsProductionEventOverlay && stUnknown.RequiresVisibleStatusLabel, "UnknownIdentity check");
        Assert(stUnmatched.State == SceneTrustState.Unmatched && !stUnmatched.AllowsProductionEventOverlay && stUnmatched.RequiresVisibleStatusLabel, "Unmatched check");
        Assert(stFailed.State == SceneTrustState.Failed && !stFailed.AllowsProductionEventOverlay && stFailed.RequiresVisibleStatusLabel, "Failed check");

        // ConstructedWorldIdentity.CompareWith checks
        Assert(worldBase.CompareWith(worldBase).Kind == WorldIdentityComparisonKind.Matched, "Matched world comparison");
        Assert(worldBase.CompareWith(worldFill1).Kind == WorldIdentityComparisonKind.PhysicalMismatch, "Physical mismatch comparison");
        Assert(worldBase.CompareWith(ConstructedWorldIdentity.Unknown()).Kind == WorldIdentityComparisonKind.UnknownIdentity, "Unknown world comparison");
        Assert(worldBase.CompareWith(worldBase with { Coverage = GeometryCoverageStatus.Partial }).Kind == WorldIdentityComparisonKind.UnsupportedCoverage, "Partial coverage comparison");
        Assert(worldBase.CompareWith(worldBase with { ToolkitVersion = "11.4.2" }).Kind == WorldIdentityComparisonKind.IncompatibleBuild, "Incompatible toolkit comparison");

        // Mixed-batch overlay evaluation: raw inspection always allowed; unmatched/unknown/incomplete excluded
        var bMatched = new EventBatchIdentity("b-match", 1, 0, 10, worldBase, DateTimeOffset.UtcNow);
        var bUnknown = EventBatchIdentity.CreateUnknown(2, 10, "b-unknown", "Legacy saved file");
        var bUnmatched = new EventBatchIdentity("b-unmatched", 3, 20, 10, worldFill1, DateTimeOffset.UtcNow);
        var bPartial = new EventBatchIdentity("b-partial", 4, 30, 10,
            worldBase with { Coverage = GeometryCoverageStatus.Partial, CoverageReasons = ImmutableArray.Create("Unsupported boolean") },
            DateTimeOffset.UtcNow);

        var evalMixed = SceneTrustEvaluator.EvaluateEventOverlay(stNative, [bMatched, bUnknown, bUnmatched, bPartial]);
        Assert(evalMixed.MatchedBatchCount == 1 && evalMixed.ExcludedBatchCount == 3, "Mixed-batch matched/excluded counts mismatch");
        Assert(evalMixed.EligibleBatchIds.Count == 1 && evalMixed.EligibleBatchIds.Contains("b-match"), "Only matched batch may be eligible");
        Assert(evalMixed.RawInspectionAvailable, "Raw event inspection must remain available when batches are excluded");
        Assert(evalMixed.ExclusionReasons.Length == 3, "Each excluded batch must record an explicit reason");

        // Unknown-only batch set -> UnknownIdentity + raw inspection allowed + 0 eligible
        var evalUnknown = SceneTrustEvaluator.EvaluateEventOverlay(stNative, [bUnknown]);
        Assert(evalUnknown.EffectiveState == SceneTrustState.UnknownIdentity && !evalUnknown.CanRenderAnyEvents && evalUnknown.RawInspectionAvailable,
            "Legacy unknown-identity events must be excluded with UnknownIdentity while preserving raw inspection");

        // Unmatched-only batch set -> Unmatched + raw inspection allowed + 0 eligible
        var evalUnmatched = SceneTrustEvaluator.EvaluateEventOverlay(stNative, [bUnmatched]);
        Assert(evalUnmatched.EffectiveState == SceneTrustState.Unmatched && !evalUnmatched.CanRenderAnyEvents && evalUnmatched.RawInspectionAvailable,
            "Unmatched events must be excluded while preserving raw inspection");

        // DraftPreview or Stale scene -> suppresses production overlay even for matched batch
        var evalDraft = SceneTrustEvaluator.EvaluateEventOverlay(stDraft, [bMatched]);
        Assert(evalDraft.EffectiveState == SceneTrustState.DraftPreview && !evalDraft.CanRenderAnyEvents && evalDraft.RawInspectionAvailable,
            "DraftPreview must never overlay production events");
        var evalStale = SceneTrustEvaluator.EvaluateEventOverlay(stStale, [bMatched]);
        Assert(evalStale.EffectiveState == SceneTrustState.Stale && !evalStale.CanRenderAnyEvents && evalStale.RawInspectionAvailable,
            "Stale scene must suppress production events");

        // Matched-only batch set on complete native scene -> MatchedToRun
        var evalMatched = SceneTrustEvaluator.EvaluateEventOverlay(stNative, [bMatched]);
        Assert(evalMatched.EffectiveState == SceneTrustState.MatchedToRun && evalMatched.CanRenderAnyEvents && evalMatched.ExcludedBatchCount == 0,
            "Matched-only batch set must evaluate to MatchedToRun");
    }

    // -------------------------------------------------------------------------
    // 15. Canonical hashing edge cases (signed zero, NaN/Infinity rejection)
    // -------------------------------------------------------------------------
    private static void TestCanonicalHashingEdgeCases()
    {
        var scope = SceneScopeId.ForMain("hash-edge");
        var cfgPosZero = new MainViewModel { DetectorXMm = +0.0, DetectorYMm = +0.0, DetectorZMm = +0.0, DetectorTiltThetaDeg = +0.0 }.CreateSimulationConfig();
        var cfgNegZero = new MainViewModel { DetectorXMm = -0.0, DetectorYMm = -0.0, DetectorZMm = -0.0, DetectorTiltThetaDeg = -0.0 }.CreateSimulationConfig();

        var rPos = SceneSnapshotAdapter.CreateGeometryRequest(cfgPosZero, scope, new SceneRevisionId(scope, 1));
        var rNeg = SceneSnapshotAdapter.CreateGeometryRequest(cfgNegZero, scope, new SceneRevisionId(scope, 2));
        Assert(rPos.IsValid && rNeg.IsValid, "Zero configs must be valid");
        Assert(rPos.Digest == rNeg.Digest, "Signed zeros -0.0 and +0.0 must hash identically");

        var cfgNan = new MainViewModel().CreateSimulationConfig();
        cfgNan.DetectorRadiusMm = double.NaN;
        var rNan = SceneSnapshotAdapter.CreateGeometryRequest(cfgNan, scope, new SceneRevisionId(scope, 3));
        Assert(!rNan.IsValid && !rNan.Digest.IsValid, "NaN geometry input must be rejected cleanly");

        var cfgInf = new MainViewModel().CreateSimulationConfig();
        cfgInf.StandoffDistanceMm = double.PositiveInfinity;
        var rInf = SceneSnapshotAdapter.CreateGeometryRequest(cfgInf, scope, new SceneRevisionId(scope, 4));
        Assert(!rInf.IsValid && !rInf.Digest.IsValid, "Infinity geometry input must be rejected cleanly");

        bool threwNan = false;
        using (var w = new CanonicalByteWriter("TEST_EDGE", 1))
        {
            try { w.WriteDouble(double.NaN); }
            catch (ArgumentException) { threwNan = true; }
        }
        Assert(threwNan, "CanonicalByteWriter.WriteDouble(NaN) must throw ArgumentException");
    }
}
