using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace CustomMaterialsRegression;

internal static class Program
{
    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FAIL] {message}");
            Console.ResetColor();
            Environment.Exit(1);
        }
    }

    private static void Main(string[] args)
    {
        Console.WriteLine("==================================================");
        Console.WriteLine("Starting Custom Materials & Composition Regression");
        Console.WriteLine("==================================================");

        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();

        // ----------------------------------------------------
        // Test 1: Periodic Table Registry
        // ----------------------------------------------------
        Console.WriteLine("Test 1: Periodic Table Registry (H to U)...");
        Require(PeriodicTable.Elements.Count == 92, $"Periodic table should have 92 elements, but had {PeriodicTable.Elements.Count}");
        Require(PeriodicTable.Elements[0].Symbol == "H", "Element 1 should be H");
        Require(PeriodicTable.Elements[0].Z == 1, "H atomic number should be 1");
        Require(PeriodicTable.Elements[91].Symbol == "U", "Element 92 should be U");
        Require(PeriodicTable.Elements[91].Z == 92, "U atomic number should be 92");

        Require(PeriodicTable.TryGetElement("fe", out var fe) && fe.Z == 26, "Fe lookup should succeed case-insensitively");
        Require(PeriodicTable.TryGetElement("Pb", out var pb) && pb.Z == 82, "Pb lookup should succeed");
        Require(!PeriodicTable.TryGetElement("Xx", out _), "Invalid element lookup should fail gracefully");
        Console.WriteLine("  ✓ Periodic table registry verified.");

        // ----------------------------------------------------
        // Test 2: CustomMaterialDefinition Data Model & Normalization
        // ----------------------------------------------------
        Console.WriteLine("Test 2: CustomMaterialDefinition & Auto-Normalization...");
        var mat = new CustomMaterialDefinition("Test_Alloy", "Test Alloy", 8.2, "Shielding");
        Require(mat.Elements.Count == 0, "Initial elements should be empty");
        Require(mat.TotalFractionPercent == 0.0, "Initial sum should be 0");
        Require(!mat.IsNormalized, "Empty material should not be normalized");

        mat.AddElement(new MaterialElementFraction("Fe", 60.0));
        mat.AddElement(new MaterialElementFraction("Ni", 20.0));
        Require(Math.Abs(mat.TotalFractionPercent - 80.0) < 1e-4, "Sum should be 80%");
        Require(!mat.IsNormalized, "Sum 80% should not be normalized");
        Require(mat.TotalFractionDisplay.Contains("Click Normalize"), "TotalFractionDisplay should indicate not normalized");

        mat.AutoNormalize();
        Require(mat.IsNormalized, "Material should be normalized after AutoNormalize()");
        Require(Math.Abs(mat.TotalFractionPercent - 100.0) < 0.05, "Sum should be ~100% after normalization");
        Require(mat.TotalFractionDisplay.Contains("✓"), "TotalFractionDisplay should show checkmark when normalized");
        Require(Math.Abs(mat.Elements[0].MassFractionPercent - 75.0) < 0.1, "Fe fraction should be scaled to 75%");
        Require(Math.Abs(mat.Elements[1].MassFractionPercent - 25.0) < 0.1, "Ni fraction should be scaled to 25%");

        // Test Clone isolation
        var cloned = mat.Clone();
        Require(cloned.Id == mat.Id && cloned.Name == mat.Name && cloned.Elements.Count == 2, "Clone should match source");
        cloned.Elements[0].MassFractionPercent = 50.0;
        Require(Math.Abs(mat.Elements[0].MassFractionPercent - 75.0) < 0.1, "Mutating clone element should not mutate source");
        Console.WriteLine("  ✓ Data model and auto-normalization verified.");

        // ----------------------------------------------------
        // Test 3: DetectorLibrary Registration & Material Resolution
        // ----------------------------------------------------
        Console.WriteLine("Test 3: DetectorLibrary Registration & Validation...");
        var customScint = new CustomMaterialDefinition("Custom_Scint_Plastic", "Plastic Poly-Scint", 1.05, "Scintillator/Crystal");
        customScint.AddElement(new MaterialElementFraction("C", 90.0));
        customScint.AddElement(new MaterialElementFraction("H", 10.0));
        DetectorLibrary.RegisterCustomMaterial(customScint);

        Require(DetectorLibrary.TryGetMaterial("Custom_Scint_Plastic", out var matInfo), "TryGetMaterial should find registered custom material by ID");
        Require(matInfo.Scintillator == true, "Material in Scintillator/Crystal category should have Scintillator=true");
        Require(Math.Abs(matInfo.Density - 1.05) < 1e-4, "Density should match custom definition");

        Require(DetectorLibrary.TryGetMaterial("Plastic Poly-Scint", out _), "TryGetMaterial should find registered custom material by Name");
        var resolved = DetectorLibrary.GetMaterial("Custom_Scint_Plastic");
        Require(resolved != null && resolved.Label == "Plastic Poly-Scint", "GetMaterial should resolve custom material");

        // Strict validation regression: ensure invalid/typo material is still rejected
        var invalidConfig = new SimulationConfig { DetectorMaterial = "invalid_typo_mat" };
        bool caught = false;
        try
        {
            DetectorValidation.Validate(invalidConfig);
        }
        catch (ArgumentException)
        {
            caught = true;
        }
        Require(caught, "DetectorValidation must reject unregistered typo material");

        // Custom config validation: valid custom material is accepted
        var validConfig = new SimulationConfig
        {
            DetectorMaterial = "Custom_Scint_Plastic",
            CustomMaterials = new List<CustomMaterialDefinition> { customScint }
        };
        DetectorValidation.Validate(validConfig);
        Console.WriteLine("  ✓ DetectorLibrary registration and validation verified.");

        // ----------------------------------------------------
        // Test 4: MainViewModel State & Material Actions
        // ----------------------------------------------------
        Console.WriteLine("Test 4: MainViewModel Custom Material Actions & Selection...");
        var vm = new MainViewModel();
        Require(vm.CustomMaterials.Count >= 5, "MainViewModel should initialize with default custom library");
        Require(vm.SelectedCustomMaterial != null, "SelectedCustomMaterial should be initialized");

        int initialCount = vm.CustomMaterials.Count;
        vm.AddCustomMaterial();
        Require(vm.CustomMaterials.Count == initialCount + 1, "AddCustomMaterial should increment collection count");
        Require(vm.SelectedCustomMaterial != null, "Newly added material should become SelectedCustomMaterial");
        var newMat = vm.SelectedCustomMaterial!;

        // Add element
        int elCount = newMat.Elements.Count;
        vm.AddElementToCustomMaterial();
        Require(newMat.Elements.Count == elCount + 1, "AddElementToCustomMaterial should add an element");

        // Normalize
        vm.NormalizeCustomMaterial();
        Require(newMat.IsNormalized, "NormalizeCustomMaterial should normalize fractions to 100%");
        Require(vm.IsSelectedCustomMaterialNormalized, "ViewModel should reflect normalization status");

        // Duplicate
        vm.DuplicateCustomMaterial();
        Require(vm.CustomMaterials.Count == initialCount + 2, "DuplicateCustomMaterial should create clone in collection");
        Require(vm.SelectedCustomMaterial != null && vm.SelectedCustomMaterial.Name.Contains("(Copy)"), "Duplicated material should be selected and named with (Copy)");

        // Delete
        var toDelete = vm.SelectedCustomMaterial!;
        vm.DeleteCustomMaterial();
        Require(!vm.CustomMaterials.Contains(toDelete), "DeleteCustomMaterial should remove item from collection");
        Require(vm.CustomMaterials.Count == initialCount + 1, "Collection count should decrease by 1");
        Require(vm.SelectedCustomMaterial != null, "Adjacent material should become selected");
        Console.WriteLine("  ✓ MainViewModel actions verified.");

        // ----------------------------------------------------
        // Test 5: Categorized Dropdowns & Selection Adapters
        // ----------------------------------------------------
        Console.WriteLine("Test 5: Dropdown Options & Selected Adapters...");
        // Detector crystal dropdown
        var detOptions = vm.AvailableDetectorMaterialOptions;
        Require(detOptions.Any(o => o.IsHeader && o.Name.Contains("Standard")), "Options must have Standard header");
        Require(detOptions.Any(o => o.IsHeader && o.Name.Contains("Custom")), "Options must have Custom header");
        Require(detOptions.Any(o => !o.IsHeader && o.IsCustom), "Options must contain custom materials");

        // Switch to custom material
        var customOpt = detOptions.First(o => !o.IsHeader && o.IsCustom);
        vm.SelectedDetectorMaterialItem = customOpt;
        Require(vm.DetectorMaterial == customOpt.Id, "Setting SelectedDetectorMaterialItem should update DetectorMaterial");
        Require(vm.SelectedDetectorMaterialItem?.Id == customOpt.Id, "SelectedDetectorMaterialItem should match selected ID");

        // Shield material dropdown
        var shieldOptions = vm.AvailableShieldMaterialOptions;
        Require(shieldOptions.Any(o => !o.IsHeader && o.Id == "G4_Pb"), "Shield options should include G4_Pb");
        vm.EnvironmentShieldMaterial = "Custom_StainlessSteel_304";
        Require(vm.SelectedShieldMaterialItem?.Id == "Custom_StainlessSteel_304", "SelectedShieldMaterialItem should reflect updated material");

        // Matrix material dropdown
        var matrixOptions = vm.AvailableMatrixMaterialOptions;
        Require(matrixOptions.Any(o => !o.IsHeader && o.Id == "G4_WATER"), "Matrix options should include G4_WATER");
        vm.MatrixMaterial = "Custom_Soil_Sediment";
        Require(vm.SelectedMatrixMaterialItem?.Id == "Custom_Soil_Sediment", "SelectedMatrixMaterialItem should reflect updated matrix");
        Console.WriteLine("  ✓ Dropdown options and adapters verified.");

        // ----------------------------------------------------
        // Test 6: Transactional Snapshotting & Isolation
        // ----------------------------------------------------
        Console.WriteLine("Test 6: Transactional Snapshotting & Working Copy Isolation...");
        var liveVm = new MainViewModel();
        int liveCustomCount = liveVm.CustomMaterials.Count;
        string liveShieldMat = liveVm.EnvironmentShieldMaterial;

        var workingVm = liveVm.CreateConfigurationWorkingCopy();
        Require(workingVm.CustomMaterials.Count == liveCustomCount, "Working copy should have cloned custom materials");

        // Mutate working copy
        workingVm.AddCustomMaterial();
        workingVm.EnvironmentShieldMaterial = "G4_W";
        Require(liveVm.CustomMaterials.Count == liveCustomCount, "Mutating working copy must not alter live ViewModel");
        Require(liveVm.EnvironmentShieldMaterial == liveShieldMat, "Mutating working copy shield material must not alter live ViewModel");

        // Commit working copy
        liveVm.CommitConfigurationFromWorkingCopy(workingVm);
        Require(liveVm.CustomMaterials.Count == liveCustomCount + 1, "Committing working copy must transfer added custom material");
        Require(liveVm.EnvironmentShieldMaterial == "G4_W", "Committing working copy must transfer environment shield material");
        Console.WriteLine("  ✓ Transactional snapshotting and isolation verified.");

        // ----------------------------------------------------
        // Test 7: SimulationConfig Serialization
        // ----------------------------------------------------
        Console.WriteLine("Test 7: SimulationConfig JSON Serialization...");
        var simConfig = liveVm.CreateSimulationConfig(1234, 1000);
        Require(simConfig.CustomMaterials != null && simConfig.CustomMaterials.Count > 0, "SimulationConfig must contain custom materials");
        Require(simConfig.Environment.ShieldMaterial == "G4_W", "EnvironmentConfig must contain shield material");

        string json = JsonSerializer.Serialize(simConfig);
        Require(json.Contains("custom_materials"), "Serialized JSON must include 'custom_materials'");
        Require(json.Contains("shield_material"), "Serialized JSON must include 'shield_material'");
        Require(json.Contains("mass_fraction") || json.Contains("massFractionPercent"), "Serialized JSON must include elemental mass fractions");
        Console.WriteLine("  ✓ SimulationConfig serialization verified.");

        // ----------------------------------------------------
        // Test 8: End-to-End Simulation with Custom Material (Stainless Steel 304)
        // ----------------------------------------------------
        Console.WriteLine("Test 8: End-to-End Simulation with Custom Material (Stainless Steel 304)...");
        var customVm = new MainViewModel();
        customVm.DetectorMaterial = "Custom_StainlessSteel_304";
        customVm.DetectorDensityGcm3 = 8.00;
        customVm.TotalEvents = 1000;
        customVm.Threads = 2;

        var simService = new GammaSandbox.Services.Geant4SimulationService();
        var customRunConfig = customVm.CreateSimulationConfig(42, 1000);
        Require(customRunConfig.DetectorMaterial == "Custom_StainlessSteel_304", "Detector material must be Custom_StainlessSteel_304");
        Require(customRunConfig.CustomMaterials.Any(m => m.Id == "Custom_StainlessSteel_304"), "CustomMaterials must contain Custom_StainlessSteel_304");

        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
        var spectrum = simService.RunSimulationAsync(customRunConfig, cts.Token).GetAwaiter().GetResult();
        Require(spectrum != null, "Spectrum should be generated");
        Require(spectrum!.TotalSimulatedHistories == 1000, "Should have simulated 1000 histories");
        Console.WriteLine($"  ✓ End-to-end simulation completed successfully! Scored counts = {spectrum.RawCounts.Sum()}, Histories = {spectrum.TotalSimulatedHistories}");

        // ----------------------------------------------------
        // Test 9: Physical Source Encapsulation Presets & Serialization
        // ----------------------------------------------------
        Console.WriteLine("Test 9: Source Encapsulation Presets, Orientation & IPC Serialization...");
        var encPresets = EncapsulationPresetLibrary.Presets;
        Require(encPresets.Count == 7, $"Expected 7 presets in library (bare + 5 standard forms + Type M foils), but found {encPresets.Count}");
        Require(encPresets[0].Id == "bare" && !encPresets[0].Enabled, "Preset 0 must be unencapsulated bare source");
        Require(encPresets[1].Id == "acrylic_coin_well" && encPresets[1].BodyDiameterMm == 25.4 && encPresets[1].BodyThicknessMm == 3.18, "Preset 1 must be 1\" Acrylic coin");
        Require(encPresets[2].Id == "plastic_capsule" && encPresets[2].BodyThicknessMm == 6.35, "Preset 2 must be 1\" heavy duty plastic capsule");
        Require(encPresets[3].Id == "thin_window_ring" && encPresets[3].BodyMaterial == "G4_Al", "Preset 3 must be 1\" thin window ring mount");
        Require(encPresets[4].Id == "solid_substrate_mount" && encPresets[4].BackingMaterial == "Stainless Steel", "Preset 4 must be 1\" solid substrate mount");
        Require(encPresets[5].Id == "planchet_smear" && encPresets[5].BodyDiameterMm == 50.8, "Preset 5 must be 2\" planchet filter paper smear");

        var encVm = new MainViewModel();
        Require(encVm.EncapsulationPresets.Count == 7, "ViewModel should expose all 7 presets");
        Require(!encVm.EncapsulationEnabled, "Default encapsulation should be disabled (bare)");

        // Apply Preset 1: Standard 1" Acrylic Coin
        encVm.SelectedEncapsulationPresetIndex = 1;
        Require(encVm.EncapsulationEnabled, "Acrylic coin preset must enable encapsulation");
        Require(encVm.EncapsulationBodyMaterial == "G4_PLEXIGLASS", "Body material should be G4_PLEXIGLASS");
        Require(Math.Abs(encVm.EncapsulationWindowThicknessMm - 0.38) < 1e-4, "Window thickness should be 0.38 mm");
        Require(encVm.EncapsulationPlugMaterial == "Epoxy", "Plug material should be Epoxy");
        Require(Math.Abs(encVm.EncapsulationActiveDiameterMm - 5.0) < 1e-4, "Active diameter should be 5.0 mm");
        Require(!encVm.EncapsulationInverted, "Default orientation should be normal (not inverted)");

        // In-place parameter editing updates summary badge to indicate modified specs
        Require(!encVm.IsEncapsulationEdited, "IsEncapsulationEdited should be false upon preset selection");
        string originalBadge = encVm.EncapsulationSummaryBadge;
        encVm.EncapsulationBodyDiameterMm = 30.0;
        Require(encVm.IsEncapsulationEdited, "Editing encapsulation dimension must mark IsEncapsulationEdited == true");
        Require(encVm.EncapsulationSummaryBadge.Contains("(Modified)"), $"Badge '{encVm.EncapsulationSummaryBadge}' should indicate (Modified)");
        encVm.ResetActiveEncapsulationPresetToDefaults();
        Require(!encVm.IsEncapsulationEdited, "ResetActiveEncapsulationPresetToDefaults must clear modified flag");
        Require(encVm.EncapsulationSummaryBadge == originalBadge, "Badge should revert to preset badge after reset");

        // Container wall material adapter test
        var wallOptions = encVm.AvailableContainerWallMaterialOptions;
        Require(wallOptions.Any(o => o.Id == "G4_POLYETHYLENE"), "Wall options must include G4_POLYETHYLENE");
        encVm.ContainerWallMaterial = "G4_Pyrex_Glass";
        Require(encVm.SelectedContainerWallMaterialItem?.Id == "G4_Pyrex_Glass", "SelectedContainerWallMaterialItem should reflect updated material");

        // Transactional working copy test with encapsulation
        var encWorkingCopy = encVm.CreateConfigurationWorkingCopy();
        Require(encWorkingCopy.EncapsulationEnabled, "Working copy should have EncapsulationEnabled = true");
        Require(encWorkingCopy.SelectedEncapsulationPresetIndex == 1, "Working copy should preserve preset index");
        Require(encWorkingCopy.ContainerWallMaterial == "G4_Pyrex_Glass", "Working copy should preserve ContainerWallMaterial");

        // Invert orientation on working copy
        encWorkingCopy.EncapsulationInverted = true;
        encVm.CommitConfigurationFromWorkingCopy(encWorkingCopy);
        Require(encVm.EncapsulationInverted, "Committed ViewModel should reflect inverted orientation");

        // IPC Daemon Config serialization test
        var encSimConfig = encVm.CreateSimulationConfig(999, 1000);
        Require(encSimConfig.Encapsulation.Enabled, "SimulationConfig Encapsulation.Enabled must be true");
        Require(encSimConfig.Encapsulation.Inverted, "SimulationConfig Encapsulation.Inverted must be true");
        Require(encSimConfig.Matrix.ContainerWallMaterial == "G4_Pyrex_Glass", "SimulationConfig ContainerWallMaterial must be G4_Pyrex_Glass");

        string encJson = JsonSerializer.Serialize(encSimConfig);
        Require(encJson.Contains("\"encapsulation\""), "JSON payload must contain 'encapsulation'");
        Require(encJson.Contains("\"body_material\"") || encJson.Contains("\"bodyMaterial\""), "JSON payload must contain 'body_material'");
        Require(encJson.Contains("\"container_wall_material\"") || encJson.Contains("\"containerWallMaterial\""), "JSON payload must contain 'container_wall_material'");
        Console.WriteLine("  ✓ Presets, orientation, and serialization verified.");

        // ----------------------------------------------------
        // Test 10: End-to-End Simulation with Standard 1" Acrylic Coin
        // ----------------------------------------------------
        Console.WriteLine("Test 10: End-to-End Simulation with Standard 1\" Acrylic Coin Check Source...");
        var coinVm = new MainViewModel();
        var cs137 = coinVm.Nuclides.FirstOrDefault(n => n.Id == "Cs-137") ?? coinVm.SelectedNuclide;
        coinVm.SelectedNuclide = cs137;
        coinVm.StandoffDistanceMm = 15.0; // 15 mm standoff from front window
        coinVm.SelectedEncapsulationPresetIndex = 1; // Standard 1" Acrylic Coin (Epoxy Well)
        coinVm.EncapsulationInverted = false;
        coinVm.TotalEvents = 2000;
        coinVm.Threads = 2;

        var coinRunConfigNormal = coinVm.CreateSimulationConfig(101, 2000);
        Require(coinRunConfigNormal.Encapsulation.Enabled, "Config must have encapsulation enabled");
        Require(!coinRunConfigNormal.Encapsulation.Inverted, "Config must be in normal orientation");

        using var ctsCoinNormal = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
        var normalSpectrum = simService.RunSimulationAsync(coinRunConfigNormal, ctsCoinNormal.Token).GetAwaiter().GetResult();
        Require(normalSpectrum != null, "Normal coin spectrum should be generated");
        Require(normalSpectrum!.TotalSimulatedHistories == 2000, "Should have simulated 2000 histories");
        long normalCounts = normalSpectrum.RawCounts.Sum();
        Require(normalCounts > 0, "Normal orientation should detect counts");
        Console.WriteLine($"  ✓ Normal orientation run completed: counts = {normalCounts}, histories = {normalSpectrum.TotalSimulatedHistories}");

        // Now run inverted orientation (backing & epoxy facing detector window)
        coinVm.EncapsulationInverted = true;
        var coinRunConfigInverted = coinVm.CreateSimulationConfig(101, 2000);
        Require(coinRunConfigInverted.Encapsulation.Inverted, "Config must be inverted");

        using var ctsCoinInverted = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
        var invertedSpectrum = simService.RunSimulationAsync(coinRunConfigInverted, ctsCoinInverted.Token).GetAwaiter().GetResult();
        Require(invertedSpectrum != null, "Inverted coin spectrum should be generated");
        Require(invertedSpectrum!.TotalSimulatedHistories == 2000, "Should have simulated 2000 histories");
        long invertedCounts = invertedSpectrum.RawCounts.Sum();
        Require(invertedCounts > 0, "Inverted orientation should detect counts");
        Console.WriteLine($"  ✓ Inverted orientation run completed: counts = {invertedCounts}, histories = {invertedSpectrum.TotalSimulatedHistories}");

        // ----------------------------------------------------
        // Test 11: Decoupled Environment (Lead Castle + Counting Room Bench)
        // ----------------------------------------------------
        Console.WriteLine("\nTest 11: Decoupled Environment Geometry (Lead Castle on Counting Bench & Concrete Room)...");
        var envVm = new MainViewModel();
        envVm.ShieldEnclosureMode = "lead_castle";
        envVm.SurroundingsMode = "counting_room";
        Require(envVm.IsShieldEnclosure, "envVm must have IsShieldEnclosure == true");
        Require(envVm.IsCountingRoom, "envVm must have IsCountingRoom == true");
        Require(envVm.ShieldingSummaryBadge.Contains("Lead Castle") && envVm.ShieldingSummaryBadge.Contains("Room"),
            $"ShieldingSummaryBadge must reflect both: {envVm.ShieldingSummaryBadge}");

        var envRunConfig = envVm.CreateSimulationConfig(777, 1000);
        Require(envRunConfig.Environment.ShieldEnclosure == "lead_castle", "Environment.ShieldEnclosure must be lead_castle");
        Require(envRunConfig.Environment.Surroundings == "counting_room", "Environment.Surroundings must be counting_room");

        Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT", "1");
        string? auditOutput = null;
        Action<string> auditHandler = line => {
            if (line.Contains("GEOMETRY_AUDIT")) auditOutput = line;
        };
        simService.LogReceived += auditHandler;

        try
        {
            using var ctsEnv = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
            var envSpectrum = simService.RunSimulationAsync(envRunConfig, ctsEnv.Token).GetAwaiter().GetResult();
            Require(envSpectrum != null, "Environment run spectrum must not be null");
            Require(envSpectrum!.TotalSimulatedHistories == 1000, "Should have simulated 1000 histories");
            Require(auditOutput != null, "GEOMETRY_AUDIT output must be emitted");
            Require(auditOutput!.Contains("\"overlap\":false"), $"Geometry audit must show no overlap when castle and room bench are both placed! Output: {auditOutput}");
            Console.WriteLine($"  ✓ Decoupled castle + counting room simulation passed with zero geometry overlaps! Counts = {envSpectrum.RawCounts.Sum()}");

            static (double minX, double maxX, double minZ, double maxZ) GetVolumeWorldExtents(JsonDocument doc, string pvName)
            {
                foreach (var v in doc.RootElement.GetProperty("volumes").EnumerateArray())
                {
                    if (v.GetProperty("name").GetString() == pvName)
                    {
                        var b = v.GetProperty("bounds_mm");
                        var p = v.GetProperty("position_mm");
                        return (
                            p[0].GetDouble() + b[0].GetDouble(),
                            p[0].GetDouble() + b[1].GetDouble(),
                            p[2].GetDouble() + b[4].GetDouble(),
                            p[2].GetDouble() + b[5].GetDouble());
                    }
                }
                throw new Exception($"Volume '{pvName}' not found in GEOMETRY_AUDIT.");
            }

            static JsonDocument ParseAuditDoc(string line)
            {
                const string marker = "GEOMETRY_AUDIT ";
                int idx = line.IndexOf(marker, StringComparison.Ordinal);
                if (idx < 0) throw new Exception($"Missing GEOMETRY_AUDIT prefix: {line}");
                return JsonDocument.Parse(line[(idx + marker.Length)..]);
            }

            // Sub-test 11b: Verify CavityHeightMm, TableHeightMm, and CeilingHeightM rebuild resident C++ geometry cleanly
            envVm.EnvironmentCavityHeightMm = 240.0;
            envVm.EnvironmentTableHeightMm = 750.0;
            envVm.EnvironmentCeilingHeightM = 3.6;
            envVm.EnvironmentRoomDistanceM = 2.0;

            auditOutput = null;
            using var ctsA = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
            var specA = simService.RunSimulationAsync(envVm.CreateSimulationConfig(778, 200), ctsA.Token).GetAwaiter().GetResult();
            Require(specA != null && auditOutput != null, "Run 11b-A must rebuild geometry and emit GEOMETRY_AUDIT");
            using (var docA = ParseAuditDoc(auditOutput!))
            {
                Require(!docA.RootElement.GetProperty("overlap").GetBoolean(), "Run 11b-A must have zero overlaps");
                var leadA = GetVolumeWorldExtents(docA, "LeadShield_Barrel_Phys");
                var tableA = GetVolumeWorldExtents(docA, "Table_Phys");
                var floorA = GetVolumeWorldExtents(docA, "RoomFloor_Phys");
                var ceilA = GetVolumeWorldExtents(docA, "RoomCeiling_Phys");
                var wallEA = GetVolumeWorldExtents(docA, "RoomWallE_Phys");
                Require(Math.Abs((leadA.maxZ - leadA.minZ) - 240.0) < 0.1, $"Expected 240 mm cavity barrel height, got {leadA.maxZ - leadA.minZ}");
                Require(Math.Abs((tableA.maxZ - floorA.maxZ) - 750.0) < 0.1, $"Expected 750 mm table height above floor, got {tableA.maxZ - floorA.maxZ}");
                Require(Math.Abs((ceilA.minZ - floorA.maxZ) - 3600.0) < 0.1, $"Expected 3600 mm floor-to-ceiling height, got {ceilA.minZ - floorA.maxZ}");
                Require(Math.Abs(wallEA.minX - 2000.0) < 0.1, $"Expected 2000 mm wall inner face, got {wallEA.minX}");
            }

            envVm.EnvironmentCavityHeightMm = 620.0;
            envVm.EnvironmentTableHeightMm = 1250.0;
            envVm.EnvironmentCeilingHeightM = 6.2;

            auditOutput = null;
            using var ctsB = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
            var specB = simService.RunSimulationAsync(envVm.CreateSimulationConfig(779, 200), ctsB.Token).GetAwaiter().GetResult();
            Require(specB != null && auditOutput != null, "Run 11b-B must detect CavityHeight/TableHeight/CeilingHeight changes and rebuild geometry");
            using (var docB = ParseAuditDoc(auditOutput!))
            {
                Require(!docB.RootElement.GetProperty("overlap").GetBoolean(), "Run 11b-B must have zero overlaps");
                var leadB = GetVolumeWorldExtents(docB, "LeadShield_Barrel_Phys");
                var tableB = GetVolumeWorldExtents(docB, "Table_Phys");
                var floorB = GetVolumeWorldExtents(docB, "RoomFloor_Phys");
                var ceilB = GetVolumeWorldExtents(docB, "RoomCeiling_Phys");
                var wallEB = GetVolumeWorldExtents(docB, "RoomWallE_Phys");
                Require(Math.Abs((leadB.maxZ - leadB.minZ) - 620.0) < 0.1, $"Expected 620 mm cavity barrel height, got {leadB.maxZ - leadB.minZ}");
                Require(Math.Abs((tableB.maxZ - floorB.maxZ) - 1250.0) < 0.1, $"Expected 1250 mm table height above floor, got {tableB.maxZ - floorB.maxZ}");
                Require(Math.Abs((ceilB.minZ - floorB.maxZ) - 6200.0) < 0.1, $"Expected 6200 mm floor-to-ceiling height, got {ceilB.minZ - floorB.maxZ}");
                Require(Math.Abs(wallEB.minX - 2000.0) < 0.1, $"Wall inner face must stay 2000 mm when table/ceiling heights change, got {wallEB.minX}");
            }
            Console.WriteLine("  ✓ CavityHeightMm (240 vs 620 mm), TableHeightMm (750 vs 1250 mm), and CeilingHeightM (3.6 vs 6.2 m) physically verified in Geant4 with zero overlaps!");
        }
        finally
        {
            simService.LogReceived -= auditHandler;
            Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT", null);
        }

        ResidentMaterialChecks.Run();

        Console.WriteLine("\n==================================================");
        Console.WriteLine("ALL CUSTOM MATERIALS REGRESSION TESTS PASSED! ✓");
        Console.WriteLine("==================================================");
    }
}
