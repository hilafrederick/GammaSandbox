using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

internal static class PresetCatalogRegression
{
    private static readonly string[] CatalogFiles =
    {
        "detectors.json", "environments.json", "containers.json", "encapsulations.json", "source_presets.json"
    };

    internal static void Run(bool verifyNative)
    {
        // Ordinary first access in this process. No Avalonia setup or view model is needed.
        var detectors = MainViewModel.Presets;
        var sources = NuclideCocktailPresetLibrary.Presets;
        Require(PresetCatalogs.Diagnostics.Count == 0, string.Join(Environment.NewLine, PresetCatalogs.Diagnostics));
        var builtIns = PresetCatalogSet.CreateDefaults();
        for (int i = 0; i < detectors.Count; i++)
        {
            var expected = builtIns.Detectors[i];
            var actual = detectors[i];
            Require(Bits(expected.RadiusMm) == Bits(actual.RadiusMm) && Bits(expected.LengthMm) == Bits(actual.LengthMm) &&
                    Bits(expected.CoeffA) == Bits(actual.CoeffA) && Bits(expected.CoeffB) == Bits(actual.CoeffB) &&
                    Bits(expected.CoeffC) == Bits(actual.CoeffC) && expected.DimensionsLabel == actual.DimensionsLabel &&
                    Bits(expected.CalculateFwhmKeV()) == Bits(actual.CalculateFwhmKeV()),
                $"Detector '{actual.Id}' lost geometry or resolution precision.");
        }
        Require(sources.Any(p => p.Id == ExtendedDecaySeries.UraniumId) && EquilibriumPhotonLibrary.Thorium.Lines.Count == 5,
            "Source-series presets must be present on first access.");
        var environments = EnvironmentPresetLibrary.Presets;
        Require(environments.Select(p => p.Id).SequenceEqual(new[] { "bare", "lead_shield", "counting_room", "lead_brick_cave" }) &&
                environments.Select(p => p.DefaultDetectorTiltDeg).SequenceEqual(new[] { 0d, 0d, 90d, 0d }) &&
                EnvironmentAccessoryLibrary.Options.Select(p => p.Id).SequenceEqual(new[] { "none", "attenuation-plate", "low-energy-filter", "backscatter-block" }) &&
                environments[1].Name == "Lead Shield Castle (Cylindrical, Pb / Sn / Cu)" && builtIns.Environments.Presets.Count == 3,
            "Enclosures must retain the original catalog indices, with the cave and independent accessory catalog available.");

        string root = Path.Combine(Path.GetTempPath(), "GammaSandbox-preset-regression-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string builtInFiles = Path.Combine(root, "built-ins");
            builtIns.WriteFiles(builtInFiles);
            foreach (string file in CatalogFiles)
            {
                Require(JsonNode.DeepEquals(Read(Path.Combine(PresetCatalogs.DirectoryPath, file)), Read(Path.Combine(builtInFiles, file))),
                    $"Shipped {file} must contain exactly the stored, expanded C# values in their original order.");
            }
            var shipped = Probe(Path.Combine(root, "shipped"), copyCatalogs: true, verifyNative: verifyNative);
            var fallback = Probe(Path.Combine(root, "fallback"), copyCatalogs: false, verifyNative: verifyNative);
            Require(shipped["Diagnostics"]!.AsArray().Count == 0 && fallback["Diagnostics"]!.AsArray().Count == 5,
                "Fresh processes must diagnose missing files and load shipped catalogs without warnings.");
            Require(JsonNode.DeepEquals(shipped["Configurations"], fallback["Configurations"]),
                "Applying every shipped preset through MainViewModel must match the complete C# fallback configuration.");
            if (verifyNative)
            {
                Require(JsonNode.DeepEquals(shipped["RawSpectra"], fallback["RawSpectra"]),
                    "Shipped catalogs and C# defaults must produce identical fixed-seed native spectra.");
                Console.WriteLine("Current-worker fixed-seed NaI and HPGe spectra matched between JSON and C# catalogs.");
            }

            string editedProcess = Path.Combine(root, "edited");
            var edited = Probe(editedProcess, copyCatalogs: true, catalogs =>
            {
                string detectorsFile = Path.Combine(catalogs, "detectors.json");
                var detector = Read(detectorsFile);
                detector["Data"]![0]!["WindowThicknessMm"] = -1;
                detector["Data"]![0]!["RadiusMm"] = 39.123456789012345;
                string json = detector.ToJsonString().Replace("\"RadiusMm\"", "\"radiusmm\"", StringComparison.Ordinal);
                File.WriteAllText(detectorsFile, "// Comments and a trailing comma are supported.\n" + json.Insert(json.Length - 1, ","));
                Edit(catalogs, "containers.json", d => d["Data"]![0]!["MatrixDensityGcm3"] = 0.0023);
                Edit(catalogs, "encapsulations.json", d => d["Data"]![0]!["BodyDiameterMm"] = 26.4);
                Edit(catalogs, "environments.json", d => d["Data"]!["Presets"]![0]!["CavityHeightMm"] = 351.25);
                Edit(catalogs, "source_presets.json", d => d["Data"]!["SpectrumBins"]![0]!["Bins"]![0]!["Weight"] = 1.000000001);
            });
            Require(edited["Diagnostics"]!.AsArray().Count == 0 && edited["FirstWindowThicknessMm"]!.GetValue<double>() == -1 &&
                    Bits(edited["FirstRadiusMm"]!.GetValue<double>()) == Bits(39.123456789012345),
                $"Static access must prefer edited app catalogs with a valid -1 sentinel and full precision. {edited["Diagnostics"]}");
            foreach (string key in new[] { "Detector", "Container", "Encapsulation", "Environment", "Histogram" })
                Require(!JsonNode.DeepEquals(shipped["Configurations"]![key], edited["Configurations"]![key]),
                    $"Edits to {key} must reach the normal configuration entry point.");

            string faults = Path.Combine(root, "faults");
            Directory.CreateDirectory(faults);
            foreach (string file in CatalogFiles) File.Copy(Path.Combine(builtInFiles, file), Path.Combine(faults, file));
            foreach (var (file, mutate, reason) in new (string, Action<string>, string)[]
            {
                ("detectors.json", d => Edit(d, "detectors.json", n => n["Data"]![0]!["RadiusMm"] = -1), "RadiusMm"),
                ("environments.json", d => Edit(d, "environments.json", n => n["Data"]!["Presets"]![1]!["Id"] = "BARE"), "duplicate ID"),
                ("containers.json", d => File.WriteAllText(Path.Combine(d, "containers.json"), "{ broken"), "invalid"),
                ("encapsulations.json", d => File.Delete(Path.Combine(d, "encapsulations.json")), "encapsulations.json"),
                ("source_presets.json", d => Edit(d, "source_presets.json", n =>
                    n["Data"]!["Cocktails"]![0]!["Components"]![0]!["NuclideId"] = "Invented"), "NuclideId"),
                ("source_presets.json", d => Edit(d, "source_presets.json", n => n["Data"]!["PhotonLines"] = null), "PhotonLines"),
                ("detectors.json", d => Edit(d, "detectors.json", n => n["Data"]![0]!.AsObject().Remove("LengthMm")), "LengthMm"),
                ("detectors.json", d => Edit(d, "detectors.json", n => n["SchemaVersion"] = 99), "SchemaVersion")
            })
            {
                mutate(faults);
                var result = PresetCatalogSet.Load(faults);
                var diagnostic = result.Diagnostics.Single();
                Require(diagnostic.FilePath == Path.Combine(faults, file) &&
                        diagnostic.ToString().Contains(reason, StringComparison.OrdinalIgnoreCase),
                    $"Expected an actionable diagnostic from {file}: {diagnostic}");
                string rewritten = Path.Combine(root, "rewritten");
                result.WriteFiles(rewritten);
                foreach (string catalog in CatalogFiles)
                    Require(JsonNode.DeepEquals(Read(Path.Combine(builtInFiles, catalog)), Read(Path.Combine(rewritten, catalog))),
                        $"Whole-catalog fallback changed stored data in {catalog}.");
                File.Copy(Path.Combine(builtInFiles, file), Path.Combine(faults, file), overwrite: true);
            }
            string locked = Path.Combine(faults, "containers.json");
            using (File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Require(PresetCatalogSet.Load(faults).Diagnostics.Single().FilePath == locked,
                    "An unreadable catalog should use its own fallback.");

            // Invalid app-local data must not fall through to the valid source tree.
            var mixed = Probe(Path.Combine(root, "mixed"), copyCatalogs: true, catalogs =>
            {
                Edit(catalogs, "detectors.json", n =>
                {
                    n["Data"]![0]!["RadiusMm"] = 99;
                    n["Data"]![1]!["LengthMm"] = 0;
                });
                Edit(catalogs, "environments.json", n => n["Data"]!["Presets"]![0]!["CavityHeightMm"] = 351.25);
            });
            Require(mixed["Diagnostics"]!.AsArray().Count == 1 &&
                    mixed["Diagnostics"]![0]!["Reason"]!.GetValue<string>().Contains("Preset 'nai-2x2': LengthMm") &&
                    JsonNode.DeepEquals(fallback["Configurations"]!["Detector"]![0]!["DetectorRadiusMm"],
                        mixed["Configurations"]!["Detector"]![0]!["DetectorRadiusMm"]) &&
                    !JsonNode.DeepEquals(fallback["Configurations"]!["Environment"], mixed["Configurations"]!["Environment"]),
                $"An invalid entry must discard every edit in that catalog and preserve the other catalogs. {mixed["Diagnostics"]}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        Console.WriteLine("Preset catalogs passed exact round-trip, isolated fallback, first-access, and simulation configuration checks.");
    }

    internal static void RunProbe(string outputPath, bool verifyNative)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        // Read all legacy entry points before creating any Avalonia or MainViewModel instance.
        var detectors = MainViewModel.Presets;
        var environments = EnvironmentPresetLibrary.Presets;
        var shields = EnvironmentOptionsLibrary.ShieldEnclosures;
        var surroundings = EnvironmentOptionsLibrary.Surroundings;
        var containers = ContainerPresetLibrary.Presets;
        var encapsulations = EncapsulationPresetLibrary.Presets;
        var cocktails = NuclideCocktailPresetLibrary.Presets;
        var lines = DiscreteLinesPresetLibrary.Presets;
        var bins = SpectrumBinsPresetLibrary.Presets;
        var diagnostics = PresetCatalogs.Diagnostics;
        var vm = new MainViewModel();
        Require(ReferenceEquals(detectors, vm.DetectorPresets) && ReferenceEquals(environments, vm.EnvironmentPresets) &&
                ReferenceEquals(shields, vm.AvailableShieldEnclosures) && ReferenceEquals(surroundings, vm.AvailableSurroundings) &&
                ReferenceEquals(encapsulations, vm.EncapsulationPresets) && ReferenceEquals(cocktails, vm.CocktailPresets) &&
                ReferenceEquals(lines, vm.DiscreteLinePresets) && ReferenceEquals(bins, vm.SpectrumBinPresets) &&
                ReferenceEquals(containers.First(p => p.Geometry == vm.SourceGeometry), vm.ContainerPresets[0]),
            "View model must use the same effective catalogs read before construction.");
        foreach (var issue in diagnostics)
            Require(vm.WorkerLog.Records.Any(r => r.Text.Contains(issue.FilePath, StringComparison.Ordinal)),
                "Catalog diagnostic is missing from the worker log.");

        var configurations = new Dictionary<string, SimulationConfig[]>();
        configurations["Defaults"] = [Snapshot(vm)];
        Capture("Detector", detectors, (target, _, i) => target.ApplyPreset(i));
        Capture("Environment", environments, (target, _, i) => target.SelectedEnvironmentPresetIndex = i);
        Capture("Shield", shields, (target, p, _) => target.ApplyShieldEnclosureMode(p.Id));
        Capture("Surroundings", surroundings, (target, p, _) => target.ApplySurroundingsMode(p.Id));
        Capture("Container", containers, (target, p, _) =>
        {
            target.SourceGeometry = p.Geometry;
            int index = target.ContainerPresets.ToList().FindIndex(c => c.Id == p.Id);
            target.ApplyContainerPreset(index);
        });
        Capture("Encapsulation", encapsulations, (target, _, i) => target.ApplyEncapsulationPreset(i));
        Capture("Cocktail", cocktails, (target, p, _) => target.ApplyCocktailPreset(p));
        Capture("DiscreteLines", lines, (target, _, i) =>
        {
            target.SelectedEmissionMode = SourceEmissionMode.DiscreteLines;
            target.SelectedDiscretePresetIndex = i;
        });
        Capture("Histogram", bins, (target, _, i) =>
        {
            target.SelectedEmissionMode = SourceEmissionMode.HistogramSpectrum;
            target.SelectedSpectrumPresetIndex = i;
        });
        var templateTarget = new MainViewModel(isWorkingCopy: true);
        var template = templateTarget.ExportSetupTemplate(SetupTemplateScope.Detector, "Preset ID resolution");
        template.Detector!.SelectedDetectorPresetId = detectors[1].Id;
        template.Detector.SelectedPresetIndex = 0;
        Require(templateTarget.ApplySetupTemplate(template).Succeeded && templateTarget.SelectedPresetIndex == 1,
            "Template preset ID should override the stored compatibility index.");
        template.Detector.SelectedDetectorPresetId = null;
        Require(templateTarget.ApplySetupTemplate(template).Succeeded && templateTarget.SelectedPresetIndex == 0,
            "Template without a preset ID should keep index-based compatibility.");
        var rawSpectra = new List<long[]>();
        if (verifyNative)
        {
            foreach (int index in new[] { 0, 3 })
            {
                vm.ApplyPreset(index);
                var config = vm.CreateSimulationConfig(24680, 4096, threads: 1);
                config.EmissionMode = SourceEmissionMode.DiscreteLines;
                config.DiscreteLines = [new DiscreteLineItem(661.657, 1)];
                using var service = new Geant4SimulationService();
                rawSpectra.Add(service.RunSimulationAsync(config).GetAwaiter().GetResult().RawCounts);
            }
        }
        File.WriteAllText(outputPath, JsonSerializer.Serialize(new
        {
            Diagnostics = diagnostics,
            FirstRadiusMm = detectors[0].RadiusMm,
            FirstWindowThicknessMm = detectors[0].WindowThicknessMm,
            Configurations = configurations,
            RawSpectra = rawSpectra
        }));

        void Capture<T>(string key, IEnumerable<T> presets, Action<MainViewModel, T, int> apply)
            => configurations[key] = presets.Select((preset, i) =>
            {
                var target = new MainViewModel(isWorkingCopy: true);
                apply(target, preset, i);
                return Snapshot(target);
            }).ToArray();

        static SimulationConfig Snapshot(MainViewModel target) =>
            target.CreateSimulationConfig(24680, 500, threads: 1);
    }

    private static JsonNode Probe(string directory, bool copyCatalogs, Action<string>? edit = null, bool verifyNative = false)
    {
        Directory.CreateDirectory(directory);
        foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory))
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
        string data = Path.Combine(directory, "data");
        Directory.CreateDirectory(data);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "radionuclides.json"), Path.Combine(data, "radionuclides.json"));
        if (copyCatalogs)
        {
            string catalogs = Path.Combine(data, "presets");
            Directory.CreateDirectory(catalogs);
            foreach (string file in CatalogFiles)
                File.Copy(Path.Combine(PresetCatalogs.DirectoryPath, file), Path.Combine(catalogs, file));
            edit?.Invoke(catalogs);
        }
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        start.ArgumentList.Add(Path.Combine(directory, "DetectorLibraryRegression.dll"));
        start.ArgumentList.Add("--preset-probe");
        string output = Path.Combine(directory, "probe.json");
        start.ArgumentList.Add(output);
        if (verifyNative) start.ArgumentList.Add("--native");
        using var process = Process.Start(start)!;
        if (!process.WaitForExit(60_000))
        {
            process.Kill();
            throw new Exception("Catalog first-access probe timed out.");
        }
        Require(process.ExitCode == 0, $"Catalog probe failed for {directory}: {process.ExitCode}.");
        return Read(output);
    }

    private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

    private static void Edit(string directory, string file, Action<JsonNode> edit)
    {
        string path = Path.Combine(directory, file);
        var document = Read(path);
        edit(document);
        File.WriteAllText(path, document.ToJsonString());
    }

    private static JsonNode Read(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
