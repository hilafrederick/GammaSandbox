using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace SetupTemplateRegression;

internal static class Program
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }

    private static void AssertClose(double expected, double actual, string message, double tol = 1e-6)
    {
        if (Math.Abs(expected - actual) > tol)
            throw new InvalidOperationException($"ASSERTION FAILED ({message}): expected {expected}, got {actual}");
    }

    private static TException ExpectException<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException ex) { return ex; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }

    private static MainViewModel CreateWorkingCopy() => new(isWorkingCopy: true);

    private static readonly (string FileName, SetupTemplateScope Scope)[] StarterModels =
    {
        ("detector-nai.gsx.json", SetupTemplateScope.Detector),
        ("source-cs137.gsx.json", SetupTemplateScope.Source),
        ("environment-shield.gsx.json", SetupTemplateScope.Environment)
    };

    private static void ExportStarterModels(SetupTemplateService service, string directory)
    {
        var detector = CreateWorkingCopy();
        detector.DetectorRadiusMm = 35;
        WriteStarter(detector, 0, "70 mm NaI(Tl) detector", "A cylindrical NaI(Tl) crystal with a 70 mm diameter.");

        var source = CreateWorkingCopy();
        source.SelectedNuclideIndex = source.Nuclides.ToList().FindIndex(n => n.Id == "Cs137");
        source.ActivityKBq = 18.5;
        source.StandoffDistanceMm = 25;
        WriteStarter(source, 1, "Cs-137 check source", "An 18.5 kBq Cs-137 disk source placed 25 mm from the detector.");

        var environment = CreateWorkingCopy();
        environment.SelectedEnvironmentPresetIndex = 0;
        var material = MakeMaterial("example_borated_polyethylene", "Example borated polyethylene",
            1.05, "C", 82, "H", 13, "Shielding");
        material.AddElement(new MaterialElementFraction("B", 5));
        environment.CustomMaterials.Add(material);
        environment.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "example_shield_panel",
            Name = "Offset shield panel",
            Shape = EnvironmentObjectShapes.Box,
            MaterialId = material.Id,
            SizeXMm = 20,
            SizeYMm = 120,
            SizeZMm = 160,
            XMm = 160,
            ZMm = 20,
            ColorHex = "#0F766E"
        });
        WriteStarter(environment, 2, "Open-air setup with a shield panel",
            "An offset shield panel made from a bundled example borated polyethylene composition.");

        void WriteStarter(MainViewModel vm, int index, string name, string description)
        {
            var (fileName, scope) = StarterModels[index];
            var doc = service.CreateFromViewModel(vm, scope, name, description, "GammaSandbox",
                new[] { "example", scope.ToString().ToLowerInvariant() }, Path.GetFileNameWithoutExtension(
                    Path.GetFileNameWithoutExtension(fileName)));
            service.SaveToFile(doc, Path.Combine(directory, fileName));
        }
    }

    private static void TestShippedStarterModels(SetupTemplateService service, string tempDir)
    {
        string examples = Path.Combine(AppContext.BaseDirectory, "data", "examples");
        Assert(File.Exists(Path.Combine(examples, "USER_MODELS.md")), "User model guide must be copied to build output");
        string library = Path.Combine(tempDir, "starter-models");
        foreach (var (fileName, scope) in StarterModels)
        {
            string json = File.ReadAllText(Path.Combine(examples, fileName));
            var document = service.Deserialize(json, allowLegacyDetectorJson: false);
            Assert(document.Scope == scope && document.Author == "GammaSandbox", $"Incorrect metadata for {fileName}");
            var imported = service.ImportToLibrary(json, library);
            var vm = CreateWorkingCopy();
            var loaded = service.LoadLibraryFile(imported.FilePath, library);
            var result = vm.ApplySetupTemplate(loaded);
            Assert(result.Succeeded, $"Starter model {fileName} failed to apply: {result.ErrorMessage}");
            switch (scope)
            {
                case SetupTemplateScope.Detector:
                    AssertClose(35, vm.DetectorRadiusMm, "Starter detector radius");
                    break;
                case SetupTemplateScope.Source:
                    AssertClose(18.5, vm.ActivityKBq, "Starter source activity");
                    Assert(vm.SelectedNuclide.Id == "Cs137", "Starter source must select Cs-137");
                    AssertClose(25, vm.StandoffDistanceMm, "Starter source standoff");
                    break;
                case SetupTemplateScope.Environment:
                    var panel = vm.EnvironmentCustomObjects.Single();
                    Assert(panel.Shape == EnvironmentObjectShapes.Box &&
                           vm.CustomMaterials.Single(m => m.Id == panel.MaterialId).Elements.Count == 3,
                        "Starter environment must include a box and its bundled material");
                    AssertClose(160, panel.XMm, "Starter shield panel position");
                    break;
            }
        }
        Console.WriteLine("Shipped user model guide and all three starter models verified.");
    }

    private static CustomMaterialDefinition MakeMaterial(
        string id,
        string name,
        double densityGcm3,
        string symbol1,
        double frac1,
        string? symbol2 = null,
        double frac2 = 0,
        string category = "Custom Alloys")
    {
        var mat = new CustomMaterialDefinition
        {
            Id = id,
            Name = name,
            DensityGcm3 = densityGcm3,
            Category = category
        };
        mat.Elements.Add(new MaterialElementFraction { ElementSymbol = symbol1, MassFractionPercent = frac1 });
        if (!string.IsNullOrEmpty(symbol2))
            mat.Elements.Add(new MaterialElementFraction { ElementSymbol = symbol2, MassFractionPercent = frac2 });
        return mat;
    }

    private static void TestFullSetupRoundTrip(SetupTemplateService service)
    {
        var sourceVm = CreateWorkingCopy();
        var customCrystal = MakeMaterial("custom_cs_nai_doped", "Custom Thallium NaI Test", 3.69, "Na", 15.34, "I", 84.66, "Custom Scintillators");
        sourceVm.CustomMaterials.Add(customCrystal);

        // Source configuration (Radioactive decay with custom nuclide, activity, timing, vial container)
        sourceVm.SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
        sourceVm.SelectedNuclideIndex = 0; // First nuclide (not default Co-60 index 1)
        sourceVm.ActivityKBq = 123.45;
        sourceVm.CoolingTimeMinutes = 18.5;
        sourceVm.LiveTimeSeconds = 240.0;
        sourceVm.SourceGeometry = "cylinder_vial";
        sourceVm.VialOuterRadiusMm = 14.0;
        sourceVm.VialHeightMm = 50.0;
        sourceVm.MatrixFillHeightMm = 32.0;
        sourceVm.StandoffDistanceMm = 35.0;
        sourceVm.SourceXMm = 2.5;
        sourceVm.SourceYMm = -1.5;

        // Detector configuration referencing custom material
        sourceVm.DetectorMaterial = customCrystal.Id;
        sourceVm.DetectorDensityGcm3 = customCrystal.DensityGcm3;
        sourceVm.DetectorRadiusMm = 28.0;
        sourceVm.DetectorLengthMm = 65.0;
        sourceVm.WindowMaterial = "G4_Be";
        sourceVm.WindowThicknessMm = 0.6;
        sourceVm.CoeffA = 1.25;
        sourceVm.CoeffB = 2.75;
        sourceVm.CoeffC = 0.004;

        // Environment configuration
        sourceVm.ShieldEnclosureMode = "lead_castle";
        sourceVm.EnvironmentLeadThicknessMm = 45.0;
        sourceVm.EnvironmentCavityRadiusMm = 95.0;
        sourceVm.EnvironmentCavityHeightMm = 240.0;
        sourceVm.IsGradedShieldEnabled = true;
        sourceVm.EnvironmentTinThicknessMm = 1.8;
        sourceVm.EnvironmentCopperThicknessMm = 1.1;

        // Acquisition & MCA
        sourceVm.EffectiveEmissionRate = 1500.0;
        sourceVm.TotalEvents = 250_000;
        sourceVm.BatchIncrementModeIndex = 1;
        sourceVm.BatchIncrementValue = 15.0m;
        sourceVm.Channels = 2048;
        sourceVm.MaxEnergyKeV = 2500.0;
        sourceVm.Seed = 987654;
        sourceVm.RoiBackgroundWidthChannels = 6;

        // Physics & Decay timing
        sourceVm.Physics = new PhysicsConfiguration
        {
            Constructor = EmConstructor.Penelope,
            GammaCutMm = 0.25,
            ElectronCutMm = 0.25,
            PositronCutMm = 0.25,
            Fluorescence = ProcessOverride.Enabled,
            Auger = ProcessOverride.Enabled,
            Rayleigh = ProcessOverride.Enabled
        };
        sourceVm.DecayTimingModeIndex = (int)DecayTimingMode.LegacyDelayedResponse;
        sourceVm.CoincidenceWindowMicroseconds = 4.5;

        var preErrors = sourceVm.ValidateConfiguration();
        Assert(preErrors.Count == 0, "Donor FullSetup VM must validate cleanly: " + string.Join("; ", preErrors.Select(e => e.Message)));

        var originalSnapshot = sourceVm.CreateConfigurationSnapshot();
        var exported = sourceVm.ExportSetupTemplate(
            SetupTemplateScope.FullSetup,
            "Full Lab Castle Benchmark",
            "Complete setup round-trip check",
            "IntegrationTest",
            new[] { "benchmark", "lead-castle" });

        Assert(exported.Schema == SetupTemplateDocument.CurrentSchemaId, "Unexpected Schema ID");
        Assert(exported.SchemaVersion == SetupTemplateDocument.CurrentSchemaVersion, "Unexpected SchemaVersion");
        Assert(exported.Scope == SetupTemplateScope.FullSetup, "Scope should be FullSetup");
        Assert(exported.Source != null && exported.Detector != null && exported.Environment != null &&
               exported.Acquisition != null && exported.Physics != null,
               "FullSetup must include all sections");

        string json = service.Serialize(exported);
        var reloaded = service.Deserialize(json, allowLegacyDetectorJson: false);

        // Mutate a completely separate live target VM first
        var targetVm = new MainViewModel();
        targetVm.CustomMaterials.Add(MakeMaterial("unrelated_workspace_mat", "Unrelated", 2.2, "C", 100.0));
        targetVm.Channels = 4096;
        targetVm.MaxEnergyKeV = 4000.0;
        targetVm.Seed = 111;
        targetVm.StandoffDistanceMm = 80.0;
        targetVm.ActivityKBq = 5.0;
        targetVm.LiveTimeSeconds = 12.0;

        bool geometryFired = false;
        targetVm.GeometryChanged += () => geometryFired = true;

        var applyResult = targetVm.ApplySetupTemplate(reloaded);
        Assert(applyResult.Succeeded, "FullSetup apply should succeed: " + applyResult.ErrorMessage);
        Assert(geometryFired, "GeometryChanged should fire after committing different geometry");
        Assert(targetVm.CustomMaterials.All(m => m.Id != "unrelated_workspace_mat"),
            "FullSetup default ReplaceWorkspace mode should restore exact saved custom materials");
        Assert(targetVm.CustomMaterials.Any(m => m.Id == customCrystal.Id),
            "FullSetup should restore bundled custom crystal");

        var roundTrippedSnapshot = targetVm.CreateConfigurationSnapshot();
        Assert(!roundTrippedSnapshot.HasAnyChanges(originalSnapshot),
            "FullSetup round-tripped snapshot should match original without differences");
        AssertClose(123.45, targetVm.ActivityKBq, "ActivityKBq");
        AssertClose(240.0, targetVm.LiveTimeSeconds, "LiveTimeSeconds");
        Assert(targetVm.SelectedNuclide.Id == sourceVm.SelectedNuclide.Id, "SelectedNuclide.Id");
        AssertClose(4.5, targetVm.CoincidenceWindowMicroseconds, "CoincidenceWindowMicroseconds");
        Assert(targetVm.Physics.Constructor == EmConstructor.Penelope, "Physics constructor");
        Assert(targetVm.DetectorMaterial == customCrystal.Id, "DetectorMaterial");
    }

    private static void TestScopedTemplateIsolation(SetupTemplateService service)
    {
        // Build baseline live VM
        var baseVm = new MainViewModel();
        baseVm.StandoffDistanceMm = 25.0;
        baseVm.DetectorRadiusMm = 38.1;
        baseVm.DetectorLengthMm = 76.2;
        baseVm.ShieldEnclosureMode = "none";
        baseVm.TotalEvents = 50_000;
        baseVm.Channels = 1024;
        baseVm.MaxEnergyKeV = 2000.0;
        baseVm.Seed = 42;
        baseVm.Physics = PhysicsConfiguration.Default;
        baseVm.DecayTimingModeIndex = (int)DecayTimingMode.Automatic;

        // 1. Source scope
        {
            var vm = CreateWorkingCopy();
            vm.ApplyConfigurationSnapshot(baseVm.CreateConfigurationSnapshot());

            var srcDonor = CreateWorkingCopy();
            srcDonor.SelectedEmissionMode = SourceEmissionMode.DiscreteLines;
            srcDonor.DiscreteLines.Clear();
            srcDonor.DiscreteLines.Add(new DiscreteLineItem(511.0, 0.5, "Annihilation"));
            srcDonor.DiscreteLines.Add(new DiscreteLineItem(1274.5, 1.0, "Na-22"));
            srcDonor.StandoffDistanceMm = 62.0;

            var tpl = service.Deserialize(service.Serialize(srcDonor.ExportSetupTemplate(SetupTemplateScope.Source, "Na22 Discrete @ 62mm")), false);
            using (var jdoc = JsonDocument.Parse(service.Serialize(tpl)))
            {
                Assert(jdoc.RootElement.TryGetProperty("Source", out _), "Source template JSON must contain Source");
                Assert(!jdoc.RootElement.TryGetProperty("Detector", out _), "Source template JSON must omit Detector");
                Assert(!jdoc.RootElement.TryGetProperty("Environment", out _), "Source template JSON must omit Environment");
            }

            var before = vm.CreateConfigurationSnapshot();
            var res = vm.ApplySetupTemplate(tpl);
            Assert(res.Succeeded, "Source scoped apply failed: " + res.ErrorMessage);
            var after = vm.CreateConfigurationSnapshot();

            Assert(after.SelectedEmissionMode == SourceEmissionMode.DiscreteLines, "Source mode updated");
            AssertClose(62.0, after.StandoffDistanceMm, "StandoffDistanceMm updated");
            Assert(after.DiscreteLines.Count == 2, "DiscreteLines updated");
            AssertClose(before.DetectorRadiusMm, after.DetectorRadiusMm, "Detector unchanged");
            Assert(before.ShieldEnclosureMode == after.ShieldEnclosureMode, "Environment unchanged");
            Assert(before.Channels == after.Channels && before.Seed == after.Seed, "Acquisition unchanged");
            Assert(before.Physics == after.Physics && before.DecayTimingMode == after.DecayTimingMode, "Physics unchanged");
        }

        // 2. Detector scope
        {
            var vm = CreateWorkingCopy();
            vm.ApplyConfigurationSnapshot(baseVm.CreateConfigurationSnapshot());

            var detDonor = CreateWorkingCopy();
            detDonor.DetectorRadiusMm = 19.05;
            detDonor.DetectorLengthMm = 38.1;
            detDonor.DetectorZMm = -15.0;
            detDonor.CoeffA = 3.2;

            var tpl = detDonor.ExportSetupTemplate(SetupTemplateScope.Detector, "1.5x1.5 Detector");
            var before = vm.CreateConfigurationSnapshot();
            var res = vm.ApplySetupTemplate(tpl);
            Assert(res.Succeeded, "Detector scoped apply failed: " + res.ErrorMessage);
            var after = vm.CreateConfigurationSnapshot();

            AssertClose(19.05, after.DetectorRadiusMm, "DetectorRadiusMm updated");
            AssertClose(38.1, after.DetectorLengthMm, "DetectorLengthMm updated");
            AssertClose(-15.0, after.DetectorZMm, "DetectorZMm updated");
            AssertClose(3.2, after.CoeffA, "CoeffA updated");
            AssertClose(before.StandoffDistanceMm, after.StandoffDistanceMm, "Source unchanged");
            Assert(before.TotalEvents == after.TotalEvents, "Acquisition unchanged");
            Assert(before.Physics == after.Physics, "Physics unchanged");
        }

        // 3. Environment scope
        {
            var vm = CreateWorkingCopy();
            vm.ApplyConfigurationSnapshot(baseVm.CreateConfigurationSnapshot());

            var envDonor = CreateWorkingCopy();
            envDonor.ShieldEnclosureMode = "lead_castle";
            envDonor.EnvironmentLeadThicknessMm = 50.0;
            envDonor.EnvironmentCavityRadiusMm = 110.0;
            envDonor.EnvironmentCavityHeightMm = 260.0;

            var tpl = envDonor.ExportSetupTemplate(SetupTemplateScope.Environment, "50mm Lead Castle");
            var before = vm.CreateConfigurationSnapshot();
            var res = vm.ApplySetupTemplate(tpl);
            Assert(res.Succeeded, "Environment scoped apply failed: " + res.ErrorMessage);
            var after = vm.CreateConfigurationSnapshot();

            Assert(after.ShieldEnclosureMode == "lead_castle", "Environment mode updated");
            AssertClose(50.0, after.EnvironmentLeadThicknessMm, "Lead thickness updated");
            AssertClose(before.DetectorRadiusMm, after.DetectorRadiusMm, "Detector unchanged");
            AssertClose(before.StandoffDistanceMm, after.StandoffDistanceMm, "Source unchanged");
        }

        // 4. Acquisition scope
        {
            var vm = CreateWorkingCopy();
            vm.ApplyConfigurationSnapshot(baseVm.CreateConfigurationSnapshot());

            var acqDonor = CreateWorkingCopy();
            acqDonor.Channels = 4096;
            acqDonor.MaxEnergyKeV = 3500.0;
            acqDonor.TotalEvents = 500_000;
            acqDonor.EffectiveEmissionRate = 2500.0;
            acqDonor.Seed = 7777;
            acqDonor.RoiBackgroundWidthChannels = 8;

            var tpl = acqDonor.ExportSetupTemplate(SetupTemplateScope.Acquisition, "4k High-Res MCA");
            var before = vm.CreateConfigurationSnapshot();
            var res = vm.ApplySetupTemplate(tpl);
            Assert(res.Succeeded, "Acquisition scoped apply failed: " + res.ErrorMessage);
            var after = vm.CreateConfigurationSnapshot();

            Assert(after.Channels == 4096 && after.Seed == 7777 && after.TotalEvents == 500_000, "Acquisition updated");
            AssertClose(3500.0, after.MaxEnergyKeV, "MaxEnergyKeV updated");
            Assert(before.Physics == after.Physics, "Physics unchanged");
            AssertClose(before.DetectorRadiusMm, after.DetectorRadiusMm, "Detector unchanged");
        }

        // 5. Physics scope
        {
            var vm = CreateWorkingCopy();
            vm.ApplyConfigurationSnapshot(baseVm.CreateConfigurationSnapshot());

            var phyDonor = CreateWorkingCopy();
            phyDonor.Physics = new PhysicsConfiguration
            {
                Constructor = EmConstructor.Livermore,
                GammaCutMm = 0.05,
                ElectronCutMm = 0.05,
                PositronCutMm = 0.05,
                Fluorescence = ProcessOverride.Enabled,
                Auger = ProcessOverride.Enabled,
                Rayleigh = ProcessOverride.Enabled
            };
            phyDonor.DecayTimingModeIndex = (int)DecayTimingMode.LocalDecayBlock;
            phyDonor.CoincidenceWindowMicroseconds = 1.5;

            var tpl = phyDonor.ExportSetupTemplate(SetupTemplateScope.Physics, "Livermore Coincidence");
            var before = vm.CreateConfigurationSnapshot();
            var res = vm.ApplySetupTemplate(tpl);
            Assert(res.Succeeded, "Physics scoped apply failed: " + res.ErrorMessage);
            var after = vm.CreateConfigurationSnapshot();

            Assert(after.Physics.Constructor == EmConstructor.Livermore, "Physics constructor updated");
            Assert(after.DecayTimingMode == DecayTimingMode.LocalDecayBlock, "DecayTimingMode updated");
            AssertClose(1.5, after.CoincidenceWindowMicroseconds, "Coincidence window updated");
            Assert(before.Channels == after.Channels && before.TotalEvents == after.TotalEvents, "Acquisition unchanged");
            AssertClose(before.StandoffDistanceMm, after.StandoffDistanceMm, "Source unchanged");
        }

        // 6. Materials scope
        {
            var vm = CreateWorkingCopy();
            vm.ApplyConfigurationSnapshot(baseVm.CreateConfigurationSnapshot());
            var extraMat = MakeMaterial("custom_borated_pe", "Borated Polyethylene", 0.94, "C", 61.2, "H", 8.8);
            extraMat.Elements.Add(new MaterialElementFraction { ElementSymbol = "B", MassFractionPercent = 30.0 });

            var matDonor = CreateWorkingCopy();
            matDonor.CustomMaterials.Add(extraMat);
            var tpl = matDonor.ExportSetupTemplate(SetupTemplateScope.Materials, "Shielding Polymers Pack");

            var before = vm.CreateConfigurationSnapshot();
            var res = vm.ApplySetupTemplate(tpl);
            Assert(res.Succeeded, "Materials scoped apply failed: " + res.ErrorMessage);
            var after = vm.CreateConfigurationSnapshot();

            Assert(after.CustomMaterials.Any(m => m.Id == "custom_borated_pe"), "Materials template should merge new custom material");
            AssertClose(before.DetectorRadiusMm, after.DetectorRadiusMm, "Detector unchanged by Materials template");
            Assert(before.Channels == after.Channels, "Acquisition unchanged by Materials template");
        }
    }

    private static void TestCustomMaterialBundling(SetupTemplateService service)
    {
        var vm = CreateWorkingCopy();
        var detMat = MakeMaterial("mat_det_only", "Detector Crystal Mat", 5.05, "La", 70.0, "Br", 30.0, "Custom Scintillators");
        // Unnormalized fractions (10 and 30 -> normalizes to 25% and 75%)
        var envMat = MakeMaterial("mat_env_name_ref", "Environment Shield Alloy", 11.1, "Pb", 10.0, "Sb", 30.0, "Custom Shielding");
        var unusedMat = MakeMaterial("mat_unused", "Unused Spare", 2.0, "Al", 100.0);

        vm.CustomMaterials.Add(detMat);
        vm.CustomMaterials.Add(envMat);
        vm.CustomMaterials.Add(unusedMat);

        // Detector references detMat by Id; Environment references envMat by Name!
        vm.DetectorMaterial = detMat.Id;
        vm.DetectorDensityGcm3 = detMat.DensityGcm3;
        vm.ShieldEnclosureMode = "lead_castle";
        vm.EnvironmentShieldMaterial = envMat.Name;
        vm.EnvironmentCavityRadiusMm = 100.0;
        vm.EnvironmentCavityHeightMm = 240.0;

        var detTpl = vm.ExportSetupTemplate(SetupTemplateScope.Detector, "Det Mat Bundling");
        Assert(detTpl.CustomMaterials.Count == 1 && detTpl.CustomMaterials[0].Id == detMat.Id,
            "Detector template must bundle ONLY the custom material referenced by Detector");

        var envTpl = vm.ExportSetupTemplate(SetupTemplateScope.Environment, "Env Mat Bundling");
        Assert(envTpl.CustomMaterials.Count == 1 && envTpl.CustomMaterials[0].Id == envMat.Id,
            "Environment template must match custom material referenced by Name");
        Assert(envTpl.CustomMaterials[0].IsNormalized, "Bundled cloned material must auto-normalize");
        AssertClose(25.0, envTpl.CustomMaterials[0].Elements[0].MassFractionPercent, "Normalized Pb fraction", 1e-4);

        var acqTpl = vm.ExportSetupTemplate(SetupTemplateScope.Acquisition, "Acq No Mats");
        Assert(acqTpl.CustomMaterials.Count == 0, "Acquisition template must bundle zero custom materials");

        var phyTpl = vm.ExportSetupTemplate(SetupTemplateScope.Physics, "Phy No Mats");
        Assert(phyTpl.CustomMaterials.Count == 0, "Physics template must bundle zero custom materials");

        // Test unnormalized input with AutoNormalizeMaterials=false rejected cleanly
        var unnormDoc = envTpl.Clone();
        unnormDoc.CustomMaterials[0].Elements[0].MassFractionPercent = 10.0;
        unnormDoc.CustomMaterials[0].Elements[1].MassFractionPercent = 30.0;
        var unnormTarget = CreateWorkingCopy();
        var strictFail = service.ApplyToViewModel(unnormTarget, unnormDoc, new SetupTemplateApplyOptions
        {
            AutoNormalizeMaterials = false
        });
        Assert(!strictFail.Succeeded, "Unnormalized material must fail when AutoNormalizeMaterials=false");
    }

    private static void TestConflictAnalysisAndAllResolutions(SetupTemplateService service)
    {
        // Build template containing:
        //  1) shared_mat (differs from target workspace)
        //  2) identical_mat (identical to target workspace)
        //  3) brand_new_mat (new to target workspace)
        var donorVm = CreateWorkingCopy();
        var donorShared = MakeMaterial("shared_mat", "Incoming Alloy V2", 9.4, "Pb", 85.0, "Sn", 15.0);
        var identicalMat = MakeMaterial("identical_mat", "Identical Mat", 2.7, "Al", 100.0);
        var brandNewMat = MakeMaterial("brand_new_mat", "New Window Alloy", 4.5, "Ti", 100.0);

        donorVm.CustomMaterials.Add(donorShared);
        donorVm.CustomMaterials.Add(identicalMat);
        donorVm.CustomMaterials.Add(brandNewMat);
        donorVm.DetectorMaterial = "G4_SODIUM_IODIDE";
        // Reference conflicting material by Name inside WindowMaterial and another field using brandNewMat by Id
        donorVm.WindowMaterial = donorShared.Name;
        donorVm.WellLinerMaterial = brandNewMat.Id;
        donorVm.OpticalWindowMaterial = identicalMat.Id;
        donorVm.Topology = "well_type";

        var tpl = donorVm.ExportSetupTemplate(SetupTemplateScope.Detector, "Well Assembly With Custom Alloys");

        static MainViewModel MakeTargetWorkspace(out CustomMaterialDefinition existingShared)
        {
            var target = new MainViewModel();
            existingShared = MakeMaterial("shared_mat", "Workspace Alloy V1", 7.8, "Fe", 100.0);
            target.CustomMaterials.Add(existingShared);
            target.CustomMaterials.Add(MakeMaterial("identical_mat", "Identical Mat", 2.7, "Al", 100.0));
            return target;
        }

        // Analyze conflicts
        {
            var target = MakeTargetWorkspace(out _);
            var analysis = target.AnalyzeTemplateMaterialConflicts(tpl);
            Assert(analysis.IdenticalMaterials.Count == 1 && analysis.IdenticalMaterials[0].Id == "identical_mat",
                "Expected 1 identical material");
            Assert(analysis.NewMaterials.Count == 1 && analysis.NewMaterials[0].Id == "brand_new_mat",
                "Expected 1 new material");
            Assert(analysis.HasConflicts && analysis.Conflicts.Count == 1 && analysis.Conflicts[0].MaterialId == "shared_mat",
                "Expected 1 conflict on shared_mat");
            Assert(analysis.Conflicts[0].Differences.Count >= 2, "Expected difference details");
        }

        // 1. Abort strategy -> zero mutations
        {
            var target = MakeTargetWorkspace(out var existing);
            bool fired = false;
            target.GeometryChanged += () => fired = true;
            var beforeSnap = target.CreateConfigurationSnapshot();

            var res = target.ApplySetupTemplate(tpl, new SetupTemplateApplyOptions
            {
                ConflictResolution = MaterialConflictResolution.Abort
            });

            Assert(!res.Succeeded && res.AbortedDueToMaterialConflicts, "Abort must return conflict failure");
            Assert(res.UnresolvedConflicts.Count == 1 && res.UnresolvedConflicts[0].MaterialId == "shared_mat",
                "UnresolvedConflicts must include shared_mat");
            Assert(!fired, "Abort must not fire GeometryChanged");
            Assert(!target.CreateConfigurationSnapshot().HasAnyChanges(beforeSnap), "Abort must leave VM unchanged");
            Assert(target.CustomMaterials.All(m => m.Id != "brand_new_mat"), "Abort must not add partial materials");
            AssertClose(7.8, existing.DensityGcm3, "Workspace material density untouched");
        }

        // 2. KeepExisting strategy -> keeps workspace shared_mat, rewrites incoming Name ref ("Incoming Alloy V2") to "shared_mat"
        {
            var target = MakeTargetWorkspace(out _);
            var res = target.ApplySetupTemplate(tpl, new SetupTemplateApplyOptions
            {
                ConflictResolution = MaterialConflictResolution.KeepExisting
            });

            Assert(res.Succeeded, "KeepExisting apply should succeed: " + res.ErrorMessage);
            var kept = target.CustomMaterials.Single(m => m.Id == "shared_mat");
            AssertClose(7.8, kept.DensityGcm3, "KeepExisting preserved workspace density");
            Assert(target.CustomMaterials.Any(m => m.Id == "brand_new_mat"), "New material added");
            Assert(target.WindowMaterial == "shared_mat",
                "KeepExisting should rewrite incoming material Name ref to kept ID 'shared_mat'");
            Assert(target.ValidateConfiguration().Count == 0, "Resulting VM must pass validation");
        }

        // 3. OverwriteExisting strategy -> replaces workspace shared_mat with incoming 9.4 g/cm3 definition
        {
            var target = MakeTargetWorkspace(out _);
            var res = target.ApplySetupTemplate(tpl, new SetupTemplateApplyOptions
            {
                ConflictResolution = MaterialConflictResolution.OverwriteExisting
            });

            Assert(res.Succeeded, "OverwriteExisting apply should succeed: " + res.ErrorMessage);
            var updated = target.CustomMaterials.Single(m => m.Id == "shared_mat");
            AssertClose(9.4, updated.DensityGcm3, "OverwriteExisting updated density");
            Assert(updated.Name == "Incoming Alloy V2", "OverwriteExisting updated name");
            Assert(target.ValidateConfiguration().Count == 0, "Resulting VM must pass validation");
        }

        // 4. ImportAsCopy strategy -> preserves existing shared_mat AND creates unique copy + rewrites Detector.WindowMaterial
        {
            var target = MakeTargetWorkspace(out _);
            var res = target.ApplySetupTemplate(tpl, new SetupTemplateApplyOptions
            {
                ConflictResolution = MaterialConflictResolution.ImportAsCopy
            });

            Assert(res.Succeeded, "ImportAsCopy apply should succeed: " + res.ErrorMessage);
            var original = target.CustomMaterials.Single(m => m.Id == "shared_mat");
            AssertClose(7.8, original.DensityGcm3, "ImportAsCopy preserved original shared_mat");
            Assert(res.RemappedMaterialIds.TryGetValue("shared_mat", out string? copiedId) &&
                   copiedId != "shared_mat", "RemappedMaterialIds must contain new ID");

            var copy = target.CustomMaterials.Single(m => m.Id == copiedId);
            AssertClose(9.4, copy.DensityGcm3, "Copied material carries incoming density");
            Assert(copy.Name != original.Name && copy.Name.Contains("(Imported)", StringComparison.Ordinal),
                "Copied material has unique display name");
            Assert(target.WindowMaterial == copiedId,
                "Detector.WindowMaterial must be rewritten to copied material ID");
            Assert(target.WellLinerMaterial == "brand_new_mat", "Non-conflicting material ref remains unchanged");
            Assert(target.ValidateConfiguration().Count == 0, "Resulting VM must pass validation");
        }

        // 5. FullSetup with explicit MergeWithWorkspace preserves unrelated workspace materials and resolves conflicts
        {
            var fullTpl = donorVm.ExportSetupTemplate(SetupTemplateScope.FullSetup, "Full Merge Check");
            var target = MakeTargetWorkspace(out _);
            target.CustomMaterials.Add(MakeMaterial("local_only_mat", "Local Only", 3.3, "Si", 100.0));

            var res = target.ApplySetupTemplate(fullTpl, new SetupTemplateApplyOptions
            {
                MaterialMergeMode = TemplateMaterialMergeMode.MergeWithWorkspace,
                PerMaterialResolutions = new Dictionary<string, MaterialConflictResolution>(StringComparer.OrdinalIgnoreCase)
                {
                    ["shared_mat"] = MaterialConflictResolution.ImportAsCopy
                }
            });

            Assert(res.Succeeded, "FullSetup merge with PerMaterialResolutions failed: " + res.ErrorMessage);
            Assert(target.CustomMaterials.Any(m => m.Id == "local_only_mat"),
                "MergeWithWorkspace must keep unrelated local workspace custom material");
            Assert(target.CustomMaterials.Any(m => m.Id == "shared_mat_imported"),
                "PerMaterialResolutions ImportAsCopy must create shared_mat_imported");
        }

        // 6. ConflictResolver callback with Source-scoped custom material remapping
        {
            var srcDonor = CreateWorkingCopy();
            var srcMatrix = MakeMaterial("shared_mat", "Incoming Brine Matrix", 1.18, "H", 10.5, "O", 89.5);
            srcDonor.CustomMaterials.Add(srcMatrix);
            srcDonor.SourceGeometry = "cylinder_vial";
            srcDonor.MatrixMaterial = srcMatrix.Id;
            srcDonor.EncapsulationEnabled = true;
            srcDonor.EncapsulationPlugMaterial = srcMatrix.Name;

            var srcTpl = srcDonor.ExportSetupTemplate(SetupTemplateScope.Source, "Brine Vial Source");
            Assert(srcTpl.CustomMaterials.Count == 1 && srcTpl.CustomMaterials[0].Id == "shared_mat",
                "Source template should bundle Source custom material");

            var target = MakeTargetWorkspace(out _);
            bool resolverInvoked = false;
            var res = target.ApplySetupTemplate(srcTpl, new SetupTemplateApplyOptions
            {
                ConflictResolver = conflict =>
                {
                    resolverInvoked = conflict.MaterialId == "shared_mat";
                    return MaterialConflictResolution.ImportAsCopy;
                }
            });

            Assert(res.Succeeded && resolverInvoked, "ConflictResolver Source apply failed: " + res.ErrorMessage);
            Assert(res.RemappedMaterialIds.TryGetValue("shared_mat", out string? copiedId),
                "Expected remapped ID for Source conflict");
            Assert(target.MatrixMaterial == copiedId, "Source MatrixMaterial must remap to copied ID");
            Assert(target.EncapsulationPlugMaterial == copiedId, "Source EncapsulationPlugMaterial (by Name) must remap to copied ID");
            Assert(target.ValidateConfiguration().Count == 0, "Resulting Source VM must pass validation");
        }
    }

    private static void TestAppLibraryPersistenceAndFileIo(SetupTemplateService service, string tempDir)
    {
        string libDir = Path.Combine(tempDir, "library");
        string exportFile = Path.Combine(tempDir, "shared", "exported-template.json");

        var vm = CreateWorkingCopy();
        vm.TotalEvents = 123_456;
        vm.Channels = 2048;
        var (acqSaved, acqPath) = vm.SaveSetupTemplateToLibrary(
            SetupTemplateScope.Acquisition,
            "Quick 2k Run",
            "Fast test run",
            "Tester",
            new[] { "fast", "2k" },
            libDir);

        Assert(File.Exists(acqPath), "Saved template file missing on disk");

        vm.DetectorRadiusMm = 30.0;
        var (detSaved, _) = vm.SaveSetupTemplateToLibrary(
            SetupTemplateScope.Detector,
            "60mm Crystal",
            templatesDirectory: libDir);

        vm.Physics = new PhysicsConfiguration { Constructor = EmConstructor.Livermore };
        var (fullSaved, _) = vm.SaveSetupTemplateToLibrary(
            SetupTemplateScope.FullSetup,
            "Full Benchmark",
            templatesDirectory: libDir);

        // Add corrupt & unrelated JSON files to verify listing resilience
        File.WriteAllText(Path.Combine(libDir, "corrupt.json"), "{ not valid json !!!");
        File.WriteAllText(Path.Combine(libDir, "unrelated.json"), "{\"hello\":\"world\"}");

        var all = service.ListTemplates(templatesDirectory: libDir);
        Assert(all.Count == 3, $"Expected 3 valid templates despite corrupt files, found {all.Count}");

        var onlyDetector = service.ListTemplates(SetupTemplateScope.Detector, libDir);
        Assert(onlyDetector.Count == 1 && onlyDetector[0].Id == detSaved.Id,
            "Scope filter should return only Detector template");

        var loaded = service.LoadFromLibrary(acqSaved.Id, libDir);
        Assert(loaded.Acquisition != null && loaded.Acquisition.TotalEvents == 123_456,
            "Loaded library template preserves acquisition events");

        var renamed = service.RenameInLibrary(detSaved.Id, "Renamed 60mm Crystal", "Updated notes", libDir);
        Assert(renamed.Name == "Renamed 60mm Crystal" && renamed.Description == "Updated notes",
            "RenameInLibrary updated metadata");
        Assert(service.LoadFromLibrary(detSaved.Id, libDir).Name == "Renamed 60mm Crystal",
            "Renamed metadata persisted on disk");

        Assert(service.DeleteFromLibrary(fullSaved.Id, libDir), "DeleteFromLibrary should return true");
        Assert(!service.DeleteFromLibrary("non_existent_id", libDir), "Deleting missing ID should return false");
        Assert(service.ListTemplates(templatesDirectory: libDir).Count == 2,
            "ListTemplates after delete should return 2 items");

        // Arbitrary file async round-trip
        service.SaveToFileAsync(loaded, exportFile).GetAwaiter().GetResult();
        var fromFile = service.LoadFromFileAsync(exportFile).GetAwaiter().GetResult();
        Assert(fromFile.Name == loaded.Name && fromFile.Id == loaded.Id &&
               fromFile.Acquisition?.Channels == 2048,
               "SaveToFileAsync / LoadFromFileAsync round-trip mismatch");
    }

    private static void TestNestedLibraryDiscoveryAndIdentity(SetupTemplateService service, string tempDir)
    {
        string root = Path.Combine(tempDir, "nested");
        string firstPath = Path.Combine(root, "first", "detector.json");
        string secondPath = Path.Combine(root, "second", "deeper", "detector.gsx.json");
        var vm = CreateWorkingCopy();
        var first = service.CreateFromViewModel(vm, SetupTemplateScope.Detector, "Shared detector", templateId: "shared-id");
        var second = first.Clone();
        second.Detector!.DetectorRadiusMm = 48.0;
        service.SaveToFile(first, firstPath);
        service.SaveToFile(second, secondPath);
        string firstJson = File.ReadAllText(firstPath);
        string secondJson = File.ReadAllText(secondPath);

        string malformed = Path.Combine(root, "first", "bad.gsx.json");
        string unsupported = Path.Combine(root, "second", "future.json");
        string missingVersion = Path.Combine(root, "second", "missing-version.json");
        string invalidLists = Path.Combine(root, "first", "invalid-lists.json");
        string unreadable = Path.Combine(root, "second", "locked.json");
        File.WriteAllText(malformed, "{ bad");
        var future = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(firstJson)!;
        future["SchemaVersion"] = JsonSerializer.SerializeToElement(999);
        File.WriteAllText(unsupported, JsonSerializer.Serialize(future));
        future.Remove("SchemaVersion");
        File.WriteAllText(missingVersion, JsonSerializer.Serialize(future));
        future["SchemaVersion"] = JsonSerializer.SerializeToElement(1);
        future["CustomMaterials"] = JsonSerializer.SerializeToElement<object?>(null);
        File.WriteAllText(invalidLists, JsonSerializer.Serialize(future));
        File.WriteAllText(unreadable, firstJson);
        SetupTemplateLibraryListing listing;
        using (File.Open(unreadable, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            listing = service.ScanLibrary(root);
        File.Delete(unreadable);

        Assert(listing.Templates.Select(t => t.FilePath).ToHashSet().SetEquals(new[] { firstPath, secondPath }),
            "Recursive discovery should keep both valid templates visible");
        var issues = listing.Issues.ToDictionary(i => i.FilePath, i => i.Reason);
        Assert(issues.Count == 5 && issues[malformed].Contains("Invalid JSON") &&
               issues[unsupported].Contains("999") && issues[missingVersion].Contains("both Schema and SchemaVersion") &&
               issues[invalidLists].Contains("Custom materials must be a list") &&
               !string.IsNullOrWhiteSpace(issues[unreadable]),
            "Scan should report full paths and reasons for malformed, unsupported, and unreadable files");
        ExpectException<InvalidDataException>(() => service.ImportToLibrary(File.ReadAllText(malformed), root));
        ExpectException<InvalidDataException>(() => service.ImportToLibrary(File.ReadAllText(unsupported), root));
        Assert(Directory.GetFiles(root).Length == 0, "Invalid imports must leave the library unchanged");

        foreach (Action idOnlyAction in new Action[]
        {
            () => service.LoadFromLibrary(first.Id, root),
            () => service.RenameInLibrary(first.Id, "Ambiguous", templatesDirectory: root),
            () => service.DeleteFromLibrary(first.Id, root),
            () => service.SaveToLibrary(first, root)
        })
        {
            var ex = ExpectException<InvalidOperationException>(idOnlyAction);
            Assert(ex.Message.Contains("ambiguous") && ex.Message.Contains(firstPath) && ex.Message.Contains(secondPath),
                "ID-only operations must identify every ambiguous match");
        }
        var (imported, importedPath) = service.ImportToLibrary(secondJson, root);
        Assert(imported.Id != second.Id && File.Exists(importedPath) &&
               File.ReadAllText(firstPath) == firstJson && File.ReadAllText(secondPath) == secondJson,
            "Importing a duplicate ID should save a new library file and preserve both existing files");

        service.RenameLibraryFile(secondPath, "Renamed nested detector", templatesDirectory: root);
        Assert(service.LoadLibraryFile(secondPath, root).Name == "Renamed nested detector" &&
               File.ReadAllText(firstPath) == firstJson,
            "Path-based rename must save back to the selected nested file");
        service.DeleteLibraryFile(secondPath, root);
        Assert(!File.Exists(secondPath) && File.ReadAllText(firstPath) == firstJson,
            "Path-based delete must leave the other duplicate intact");
        ExpectException<FileNotFoundException>(() => service.LoadLibraryFile(secondPath, root));
        ExpectException<FileNotFoundException>(() => service.RenameLibraryFile(secondPath, "Missing", templatesDirectory: root));
        ExpectException<FileNotFoundException>(() => service.DeleteLibraryFile(secondPath, root));
        ExpectException<ArgumentException>(() => service.LoadLibraryFile(Path.Combine(root, "..", "outside.json"), root));
    }

    private static void TestInvalidRejectionAndTransactionalRollback(SetupTemplateService service)
    {
        // Unsupported version / bad schema / missing required section
        string badVersionJson = """
        {
          "Schema": "gammasandbox.setup_template",
          "SchemaVersion": 99,
          "Name": "Future Version",
          "Scope": "Acquisition"
        }
        """;
        bool threw = false;
        try { service.Deserialize(badVersionJson); }
        catch (InvalidDataException) { threw = true; }
        Assert(threw, "Unsupported SchemaVersion 99 must throw InvalidDataException");

        string badSchemaJson = """
        {
          "Schema": "other.app.schema",
          "SchemaVersion": 1,
          "Name": "Wrong App",
          "Scope": "Acquisition"
        }
        """;
        threw = false;
        try { service.Deserialize(badSchemaJson); }
        catch (InvalidDataException) { threw = true; }
        Assert(threw, "Unknown Schema must throw InvalidDataException");

        string missingSectionJson = """
        {
          "Schema": "gammasandbox.setup_template",
          "SchemaVersion": 1,
          "Name": "Missing Detector Body",
          "Scope": "Detector"
        }
        """;
        threw = false;
        try { service.Deserialize(missingSectionJson); }
        catch (InvalidDataException) { threw = true; }
        Assert(threw, "Missing required section must throw InvalidDataException");

        // Invalid geometry/parameters inside valid schema -> transactional rollback on live VM & working copy
        var badGeometryDoc = service.CreateFromViewModel(CreateWorkingCopy(), SetupTemplateScope.Detector, "Bad Zero Crystal");
        badGeometryDoc.Detector!.DetectorRadiusMm = -10.0;

        var liveVm = new MainViewModel();
        bool geometryChangedFired = false;
        liveVm.GeometryChanged += () => geometryChangedFired = true;
        var liveBefore = liveVm.CreateConfigurationSnapshot();

        var liveResult = liveVm.ApplySetupTemplate(badGeometryDoc);
        Assert(!liveResult.Succeeded && liveResult.ValidationErrors.Count > 0,
            "Invalid detector radius template must fail configuration validation");
        Assert(!geometryChangedFired, "Failed template apply must not raise GeometryChanged");
        Assert(!liveVm.CreateConfigurationSnapshot().HasAnyChanges(liveBefore),
            "Failed template apply must leave live VM untouched");

        var dialogWorkingCopy = liveVm.CreateConfigurationWorkingCopy();
        var wcBefore = dialogWorkingCopy.CreateConfigurationSnapshot();
        var wcResult = dialogWorkingCopy.ApplySetupTemplate(badGeometryDoc);
        Assert(!wcResult.Succeeded, "Failed template apply on working copy must fail cleanly");
        Assert(!dialogWorkingCopy.CreateConfigurationSnapshot().HasAnyChanges(wcBefore),
            "Failed template apply must leave working copy untouched");
    }

    private static void TestLegacyDetectorJsonCompatibility(SetupTemplateService service, string tempDir)
    {
        var donorVm = CreateWorkingCopy();
        var customWindow = MakeMaterial("legacy_window_mat", "Legacy Beryllium Foil", 1.85, "Be", 100.0);
        donorVm.CustomMaterials.Add(customWindow);
        donorVm.SelectedDetectorPresetId = "hpge-bulletized";
        donorVm.DetectorRadiusMm = 32.5;
        donorVm.DetectorLengthMm = 70.0;
        donorVm.WindowMaterial = customWindow.Id;
        donorVm.WindowThicknessMm = 0.75;
        donorVm.DetectorZMm = -12.0;
        donorVm.CoeffA = 0.85;
        donorVm.CoeffB = 0.04;
        donorVm.CoeffC = 0.0;

        string legacyJson = donorVm.SaveDetectorConfiguration();
        string legacyPath = Path.Combine(tempDir, "legacy_detector.json");
        File.WriteAllText(legacyPath, legacyJson);

        // Existing DetectorConfigurationPersistence contract still loads identically
        var directLegacy = DetectorConfigurationPersistence.Load(legacyJson);
        AssertClose(32.5, directLegacy.DetectorRadiusMm, "DetectorConfigurationPersistence direct load");

        // SetupTemplateService auto-imports legacy detector.json as a Detector-scoped template
        var importedTemplate = service.LoadFromFile(legacyPath, allowLegacyDetectorJson: true);
        Assert(importedTemplate.Scope == SetupTemplateScope.Detector, "Legacy import scope should be Detector");
        Assert(importedTemplate.Detector != null, "Legacy import must populate Detector section");
        AssertClose(32.5, importedTemplate.Detector!.DetectorRadiusMm, "Legacy import radius");
        AssertClose(70.0, importedTemplate.Detector.DetectorLengthMm, "Legacy import length");
        AssertClose(-12.0, importedTemplate.Detector.DetectorZMm, "Legacy import DetectorZMm");
        Assert(importedTemplate.Detector.WindowMaterial == customWindow.Id, "Legacy import preserves WindowMaterial");
        Assert(importedTemplate.CustomMaterials.Any(m => m.Id == customWindow.Id),
            "Legacy import bundles referenced CustomMaterialDefinition");

        // Strict mode rejects legacy format when allowLegacyDetectorJson=false
        bool strictThrew = false;
        try { service.Deserialize(legacyJson, allowLegacyDetectorJson: false); }
        catch (InvalidDataException) { strictThrew = true; }
        Assert(strictThrew, "Deserialize with allowLegacyDetectorJson=false should reject legacy format");

        string legacyLibrary = Path.Combine(tempDir, "legacy-library");
        Directory.CreateDirectory(legacyLibrary);
        string legacyInLibrary = Path.Combine(legacyLibrary, "detector.json");
        File.Copy(legacyPath, legacyInLibrary);
        var legacyListing = service.ScanLibrary(legacyLibrary);
        Assert(legacyListing.Templates.Count == 0 && legacyListing.Issues.Single().FilePath == legacyInLibrary &&
               legacyListing.Issues.Single().Reason.Contains("Import to Library"),
            "Legacy detector files should require explicit import");
        var (converted, convertedPath) = service.ImportToLibrary(legacyJson, legacyLibrary);
        var versioned = service.LoadFromFile(convertedPath, allowLegacyDetectorJson: false);
        Assert(convertedPath.EndsWith(".gsx.json") && versioned.Id == converted.Id &&
               versioned.Scope == SetupTemplateScope.Detector && File.ReadAllText(legacyInLibrary) == legacyJson,
            "Explicit legacy import must save a separate versioned Detector template");

        // Applying imported template onto clean VM succeeds and leaves non-detector sections alone
        var targetVm = new MainViewModel();
        targetVm.TotalEvents = 88_888;
        var res = targetVm.LoadSetupTemplateFromFile(legacyPath);
        Assert(res.Succeeded, "Applying legacy detector.json failed: " + res.ErrorMessage);
        AssertClose(32.5, targetVm.DetectorRadiusMm, "Target detector radius applied from legacy detector.json");
        Assert(targetVm.TotalEvents == 88_888, "Non-detector setting preserved after legacy detector.json apply");
        Assert(targetVm.CustomMaterials.Any(m => m.Id == customWindow.Id),
            "Custom material from legacy detector.json merged into workspace");
    }

    private static void TestEnvironmentSetupFitting(SetupTemplateService service)
    {
        var setups = service.LoadMeasurementStarters();
        Assert(setups.Count == 4 && setups.All(doc => doc.Scope == SetupTemplateScope.Environment
            && doc.Environment?.FitToAssembly != null && doc.Source == null && doc.Detector == null
            && doc.Acquisition == null && doc.Physics == null), "Shipped environment setups must contain only an adaptive Environment section");

        var profiles = new[]
        {
            (Detector: "nai-2x2", Source: "point_disk", Mode: SourceEmissionMode.RadioactiveDecay, Standoff: 0.5, Tilt: 0.0, Azimuth: 0.0),
            (Detector: "hpge-bulletized", Source: "cylinder_vial", Mode: SourceEmissionMode.DiscreteLines, Standoff: 30.0, Tilt: 48.0, Azimuth: 123.0),
            (Detector: "hpge-bulletized", Source: "point_disk", Mode: SourceEmissionMode.HistogramSpectrum, Standoff: 210.0, Tilt: 76.0, Azimuth: 247.0)
        };
        foreach (var profile in profiles)
        foreach (var setup in setups)
        {
            var vm = CreateWorkingCopy();
            vm.SelectedDetectorPresetId = profile.Detector;
            vm.DetectorXMm = 17;
            vm.DetectorYMm = -32;
            vm.DetectorZMm = 28;
            vm.DetectorTiltThetaDeg = profile.Tilt;
            vm.DetectorAzimuthPhiDeg = profile.Azimuth;
            vm.SelectedNuclideIndex = vm.Nuclides.ToList().FindIndex(n => n.Id == "Eu152");
            vm.SelectedEmissionMode = profile.Mode;
            vm.SourceGeometry = profile.Source;
            vm.SourceXMm = 8;
            vm.SourceYMm = -4;
            vm.SourceTiltThetaDeg = profile.Source == "cylinder_vial" ? 29 : 0;
            vm.SourceAzimuthPhiDeg = 38;
            vm.StandoffDistanceMm = profile.Standoff;
            vm.Threads = Math.Min(2, vm.MaxProcessors);
            vm.MaxEnergyKeV = 4100;
            vm.TotalEvents = 31_000;
            vm.Seed = 7739;
            vm.EmConstructorIndex = 1;

            var before = vm.ExportSetupTemplate(SetupTemplateScope.FullSetup, "Active experiment");
            var (mergeResult, snapshot) = service.ApplyToSnapshot(vm.CreateConfigurationSnapshot(), setup);
            var applied = vm.ApplySetupTemplate(service.Deserialize(service.Serialize(setup)));
            Assert(mergeResult.Succeeded && applied.Succeeded && snapshot != null &&
                !snapshot.HasAnyChanges(vm.CreateConfigurationSnapshot()), $"{setup.Name} must fit the same geometry on snapshot and template apply: {applied.ErrorMessage}");
            var after = vm.ExportSetupTemplate(SetupTemplateScope.FullSetup, "Active experiment");
            bool isPlate = setup.Id is "attenuation-plate" or "low-energy-filter";
            bool expectedAdjustment = isPlate && profile.Standoff == 0.5;
            Assert((applied.AdjustedSourceStandoffMm != null) == expectedAdjustment,
                $"{setup.Name} must increase standoff only when clearance requires it");
            if (expectedAdjustment)
            {
                double minimumStandoff = setup.Id == "attenuation-plate" ? 12.1 : 2.6;
                AssertClose(minimumStandoff, vm.StandoffDistanceMm, "Exactly the required plate clearance");
                before.Source!.StandoffDistanceMm = vm.StandoffDistanceMm;
            }
            if (setup.Environment!.FitToAssembly == EnvironmentSetupLayout.LeadBrickCave)
            {
                AssertClose(0, vm.DetectorTiltThetaDeg, "Selecting the brick cave must reset the detector upright");
                before.Detector!.DetectorTiltThetaDeg = 0;
            }
            Assert(Same(before.Source, after.Source) && Same(before.Detector, after.Detector)
                && Same(before.Acquisition, after.Acquisition) && Same(before.Physics, after.Physics),
                $"{setup.Name} must preserve the active experiment outside its allowed standoff adjustment");
            Assert(EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
                $"{setup.Name} overlaps the {profile.Detector} / {profile.Source} assembly at tilt {profile.Tilt}");
            if (setup.Id == "lead-brick-cave" && profile.Standoff == 210)
                Assert(vm.EnvironmentCustomObjects.Count > 18, "A long coaxial detector and standoff must gain brick courses");
            if (setup.Id == "attenuation-plate" && profile.Standoff == 210)
            {
                vm.EnvironmentCustomObjects.Single(obj => obj.Id == "attenuation_aperture").IsEnabled = true;
                Assert(EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
                    "The optional aperture must clear the plate and detector when the active source gap can fit it");
            }
        }

        var blocked = CreateWorkingCopy();
        blocked.SelectedDetectorPresetId = "nai-well-3x3";
        blocked.SourceInWell = true;
        Reject("attenuation-plate", "well");
        Reject("low-energy-filter", "well");
        AssertInteractiveClash(blocked, "attenuation-plate", "well");
        AssertInteractiveClash(blocked, "low-energy-filter", "well");
        blocked.SourceGeometry = "marinelli";
        blocked.MarinelliOuterRadiusMm = 100;
        Reject("attenuation-plate", "overlaps");
        Reject("low-energy-filter", "overlaps");
        AssertInteractiveClash(blocked, "attenuation-plate", "overlaps");
        AssertInteractiveClash(blocked, "low-energy-filter", "overlaps");
        Reject("lead-brick-cave", "150 × 150 mm");

        void Reject(string id, string reason)
        {
            var clean = blocked.CreateConfigurationWorkingCopy();
            var before = clean.CreateConfigurationSnapshot();
            var result = clean.ApplySetupTemplate(setups.Single(setup => setup.Id == id));
            Assert(!result.Succeeded && result.ErrorMessage?.Contains(reason, StringComparison.OrdinalIgnoreCase) == true
                && !clean.CreateConfigurationSnapshot().HasAnyChanges(before),
                $"{id} strict apply must reject the incompatible geometry without mutating the experiment: {result.ErrorMessage}");
        }

        void AssertInteractiveClash(MainViewModel targetVm, string id, string expectedReason)
        {
            var probe = targetVm.CreateConfigurationWorkingCopy();
            double initialStandoff = probe.StandoffDistanceMm;
            var result = probe.ApplySetupTemplate(
                setups.Single(setup => setup.Id == id),
                new SetupTemplateApplyOptions { AllowGeometryWarnings = true });
            Assert(result.Succeeded && Math.Abs(probe.StandoffDistanceMm - initialStandoff) < 1e-6,
                $"{id} interactive clash apply must place without shifting Marinelli/well standoff: {result.ErrorMessage}");
            var summary = probe.GetGeometryWarningSummary();
            Assert(summary.HasGeometryWarning && summary.SummaryMessage.Contains(expectedReason, StringComparison.OrdinalIgnoreCase)
                && probe.ValidateConfiguration().Any(i => i.Section == SetupSection.Environment),
                $"{id} interactive apply must surface a live geometry clash warning and keep Save/Run blocked: {summary.SummaryMessage}");
        }

        static bool Same<T>(T before, T after) => JsonNode.DeepEquals(
            JsonSerializer.SerializeToNode(before), JsonSerializer.SerializeToNode(after));
    }

    private static void TestComposedEnvironmentRoundTrip(SetupTemplateService service)
    {
        var vm = CreateWorkingCopy();
        vm.SelectedEnvironmentPresetIndex = 1;
        vm.StandoffDistanceMm = 220;
        var backscatter = service.LoadMeasurementStarters().Single(template => template.Id == "backscatter-block");
        Assert(vm.ApplySetupTemplate(backscatter).Succeeded && vm.EnvironmentPresetId == "lead_shield" && vm.EnvironmentCavityHeightMm > 350,
            "Applying an adaptive accessory template must retain and expand the active castle");
        var document = service.Deserialize(service.Serialize(vm.ExportSetupTemplate(SetupTemplateScope.FullSetup, "Castle and backscatter")));
        var restored = CreateWorkingCopy();
        Assert(restored.ApplySetupTemplate(document).Succeeded && restored.SelectedEnvironmentAccessory.Id == "backscatter-block"
            && !restored.CreateConfigurationSnapshot().HasAnyChanges(vm.CreateConfigurationSnapshot()),
            "A full template must round-trip both selections and their fitted dimensions");

        var legacy = vm.ExportSetupTemplate(SetupTemplateScope.Environment, "Legacy single accessory");
        legacy.Environment!.EnvironmentPresetId = "backscatter-block";
        legacy.Environment.Accessory = null;
        legacy.Environment.ShieldEnclosureMode = "none";
        legacy.Environment.SelectedEnvironmentPresetIndex = 4;
        foreach (var obj in legacy.Environment.CustomObjects) obj.IsAccessoryObject = false;
        Assert(restored.ApplySetupTemplate(legacy).Succeeded && restored.EnvironmentPresetId == "bare"
            && restored.SelectedEnvironmentAccessory.Id == "backscatter-block" && restored.EnvironmentCustomObjects.Single().IsAccessoryObject,
            "Templates from the combined preset selector must restore their insert as an independent accessory");
    }

    private static void TestThreadClamping(SetupTemplateService service)
    {
        var snapshotTarget = CreateWorkingCopy();
        var templateTarget = new MainViewModel();
        var template = service.CreateFromViewModel(snapshotTarget, SetupTemplateScope.Acquisition, "Acquisition threads");
        int maxThreads = templateTarget.MaxProcessors;

        foreach (var (requested, expected) in new[] { (0, 1), (int.MaxValue, maxThreads), (Math.Min(2, maxThreads), Math.Min(2, maxThreads)) })
        {
            template.Acquisition!.Threads = requested;
            var (result, snapshot) = service.ApplyToSnapshot(snapshotTarget.CreateConfigurationSnapshot(), template);
            Assert(result.Succeeded && snapshot?.Threads == requested, $"Template must carry the requested thread count {requested}");
            snapshotTarget.ApplyConfigurationSnapshot(snapshot!);
            Assert(snapshotTarget.Threads == expected && snapshotTarget.SelectedThreadOption?.Threads == expected,
                $"Applying a snapshot with {requested} threads must select {expected} threads");

            var applied = templateTarget.ApplySetupTemplate(template);
            Assert(applied.Succeeded && templateTarget.Threads == expected && templateTarget.SelectedThreadOption?.Threads == expected,
                $"Applying a template with {requested} threads must select {expected} threads");
        }
    }

    private static void TestDisposableReview(SetupTemplateService service)
    {
        var live = new MainViewModel();
        var before = live.CreateConfigurationSnapshot();
        var donor = live.CreateConfigurationWorkingCopy();
        donor.Seed++;
        var file = service.CreateFromViewModel(donor, SetupTemplateScope.Acquisition, "Review");
        var draft = live.CreateConfigurationWorkingCopy();
        var guard = live.CaptureReviewGuard();
        var result = draft.ApplySetupTemplate(file, new SetupTemplateApplyOptions { CommitChanges = false });
        var prepared = live.PrepareConfiguration(draft);
        Assert(result.Succeeded && draft.Seed == donor.Seed && prepared.Impact is { Changes.Spectrum: true } &&
            guard() && !before.HasAnyChanges(live.CreateConfigurationSnapshot()),
            "Preparing a file for review must mutate only the disposable draft");
        live.IsTracingTrajectories = true;
        live.IsTracingTrajectories = false;
        Assert(!guard(), "A completed job during template review must invalidate the decision");
        live.DisposeSimulationService();
    }

    public static int Main(string[] args)
    {
        var service = new SetupTemplateService();
        if (args is ["--export-starter-models", var directory])
        {
            ExportStarterModels(service, directory);
            return 0;
        }
        string tempDir = Path.Combine(Path.GetTempPath(), "GammaSandbox_SetupTemplateTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            TestFullSetupRoundTrip(service);
            TestDisposableReview(service);
            TestThreadClamping(service);
            TestEnvironmentSetupFitting(service);
            TestComposedEnvironmentRoundTrip(service);
            TestScopedTemplateIsolation(service);
            TestCustomMaterialBundling(service);
            TestConflictAnalysisAndAllResolutions(service);
            TestAppLibraryPersistenceAndFileIo(service, tempDir);
            TestNestedLibraryDiscoveryAndIdentity(service, tempDir);
            TestInvalidRejectionAndTransactionalRollback(service);
            TestLegacyDetectorJsonCompatibility(service, tempDir);
            TestShippedStarterModels(service, tempDir);

            Console.WriteLine("SetupTemplateRegression: ALL TESTS PASSED");
            return 0;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore best-effort cleanup failures in temp folder.
            }
        }
    }
}
