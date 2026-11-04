using System;
using System.Linq;
using System.Reflection;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace SourceStateSyncRegression;

internal static class Program
{
    private static void Main(string[] args)
    {
        // The recovery catalog must still describe the same physical nuclides.
        foreach (var fallback in RadionuclideLibrary.FallbackNuclides)
        {
            var canonical = RadionuclideLibraryService.Instance.FindById(fallback.Id);
            Require(canonical != null, $"Fallback nuclide missing from canonical catalog: {fallback.Id}");
            Require(fallback.SourceType == NuclideSourceType.RadioactiveIon &&
                fallback.SourceType == canonical!.SourceType && fallback.Z == canonical.Z && fallback.A == canonical.A &&
                fallback.IsomerLevel == canonical.IsomerLevel && fallback.IsomerEnergyKeV == canonical.IsomerEnergyKeV &&
                fallback.FloatLevelBase == canonical.FloatLevelBase,
                $"Fallback physical identity differs from canonical catalog: {fallback.Id}");
            SourceModel.Validate(new SimulationConfig { Source = fallback.Id, Nuclide = fallback });
            SourceModel.Validate(new SimulationConfig
            {
                NuclideMixture = new() { new SourceNuclideItem(fallback) }
            });
        }

        var vm = new MainViewModel();

        // 1. Initial State
        Require(vm.SelectedNuclide.Name == "Co-60" && vm.SelectedNuclide.Id == "Co60", "Default nuclide must be Co-60 (Co60)");
        Require(vm.SelectedNuclideIndex == 1, "Default SelectedNuclideIndex must be 1");
        Require(vm.ActiveNuclides.Count == 1, "Default ActiveNuclides must contain 1 item");
        Require(vm.ActiveNuclides[0].Nuclide.Name == "Co-60", "Default ActiveNuclides[0] must be Co-60");
        Require(vm.MaxEnergyKeV == 3000.0, "Co-60 MaxEnergyKeV must be 3000 keV");

        // 2. Apply Cs-137 + Co-60 Cocktail Preset
        vm.SelectedCocktailPresetIndex = 0;
        Require(vm.ActiveNuclides.Count == 2, "Cs-137 + Co-60 preset should load 2 items");
        Require(vm.ActiveNuclides.Any(n => n.Nuclide.Name == "Cs-137") && vm.ActiveNuclides.Any(n => n.Nuclide.Name == "Co-60"),
            "Cs-137 + Co-60 preset must contain both isotopes");

        // 3. Apply Triple Calibration Standard (Am-241 + Cs-137 + Co-60)
        vm.SelectedCocktailPresetIndex = 1;
        Require(vm.ActiveNuclides.Count == 3, "Triple preset must have 3 components");
        Require(vm.MaxEnergyKeV == 3000.0, "Triple preset MaxEnergyKeV must be 3000 keV (Co-60)");

        // 4. Remove Cs-137
        var cs137 = vm.ActiveNuclides.First(n => n.Nuclide.Name == "Cs-137");
        vm.RemoveNuclideFromCocktail(cs137);
        Require(vm.ActiveNuclides.Count == 2, "Removing Cs-137 must leave 2 components");
        Require(vm.MaxEnergyKeV == 3000.0, "MaxEnergyKeV must remain 3000 keV while Co-60 is present");
        Require(vm.SelectedCocktailPresetIndex == -1, "Modifying cocktail must reset SelectedCocktailPresetIndex to -1");

        // 5. Remove Co-60 (leaving only Am-241)
        var co60 = vm.ActiveNuclides.First(n => n.Nuclide.Name == "Co-60");
        vm.RemoveNuclideFromCocktail(co60);
        Require(vm.ActiveNuclides.Count == 1, "Removing Co-60 must leave only 1 component (Am-241)");
        Require(vm.ActiveNuclides[0].Nuclide.Name == "Am-241", "Remaining component must be Am-241");
        Require(vm.MaxEnergyKeV == 100.0, $"MaxEnergyKeV must be recalculated to 100 keV for Am-241, got {vm.MaxEnergyKeV}");
        Require(vm.SelectedNuclide.Name == "Am-241", $"SelectedNuclide must sync to Am-241, got {vm.SelectedNuclide.Name}");

        // 6. Set a mock spectrum for Am-241
        var am241Spectrum = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata { Channels = 1024, MaxEnergyKeV = 100, TotalEvents = 10000 },
            EdepRaw = new long[1024],
            EdepSmeared = new long[1024]
        }, 0, 0, 0);
        typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentSpectrum))!.SetValue(vm, am241Spectrum);
        Require(vm.CurrentSpectrum != null, "Mock spectrum should be assigned");

        // 7. Click Source > Active Nuclide > Co-60 (setting SelectedNuclide to Co-60)
        var co60Def = RadionuclideLibrary.GetById("Co-60") ?? RadionuclideLibrary.GetById("Co60")!;
        vm.SelectedNuclide = co60Def;

        Require(vm.CurrentSpectrum == null, "Selecting a single nuclide must clear the previous spectrum");
        Require(vm.SelectedNuclide.Name == "Co-60", "SelectedNuclide must be Co-60");
        Require(vm.SelectedNuclideIndex == 1, "SelectedNuclideIndex must be 1 (Co-60)");
        Require(vm.ActiveNuclides.Count == 1, "ActiveNuclides must be reset to exactly 1 component");
        Require(vm.ActiveNuclides[0].Nuclide.Name == "Co-60", "ActiveNuclides[0] must be Co-60");
        Require(vm.MaxEnergyKeV == 3000.0, $"MaxEnergyKeV must be restored to 3000 keV, got {vm.MaxEnergyKeV}");
        Require(vm.ExpectedEmissionLines.Any(l => Math.Abs(l.EnergyKeV - 1173.2) < 0.5), "Expected emission lines must contain Co-60 1173.2 keV");
        Require(vm.ExpectedEmissionLines.Any(l => Math.Abs(l.EnergyKeV - 1332.5) < 0.5), "Expected emission lines must contain Co-60 1332.5 keV");
        Require(!vm.ExpectedEmissionLines.Any(l => Math.Abs(l.EnergyKeV - 59.5) < 0.5), "Expected emission lines must not contain Am-241 59.5 keV");

        // 8. Cocktail-to-single desync when SelectedNuclideIndex matches target
        // Apply Cs-137 + Co-60 cocktail (2 items)
        vm.SelectedCocktailPresetIndex = 0;
        Require(vm.ActiveNuclides.Count == 2, "Cocktail preset loaded 2 items");
        // Force SelectedNuclideIndex = 1 (Co-60)
        vm.SelectedNuclideIndex = 1;
        Require(vm.ActiveNuclides.Count == 1, "Setting SelectedNuclideIndex must collapse cocktail to single nuclide");
        Require(vm.ActiveNuclides[0].Nuclide.Name == "Co-60", "Single nuclide must be Co-60");
        Require(vm.SelectedCocktailPresetIndex == -1, "SelectedCocktailPresetIndex must be -1");

        // 9. Invalidate spectrum when cocktail checkbox IsEnabled is toggled
        vm.SelectedCocktailPresetIndex = 1; // Triple standard
        var tripleSpectrum = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata
            {
                Channels = 1024,
                MaxEnergyKeV = 3000,
                TotalEvents = 10000
            },
            EdepRaw = new long[1024],
            EdepSmeared = new long[1024]
        }, 0, 0, 0, nuclideMixture: vm.ActiveNuclides.Select(n => new SourceNuclideItem(n.Nuclide, n.ActivityKBq)).ToList());
        typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentSpectrum))!.SetValue(vm, tripleSpectrum);
        Require(vm.CurrentSpectrum != null, "Triple spectrum assigned");

        // Uncheck first nuclide
        vm.ActiveNuclides[0].IsEnabled = false;
        Require(vm.CurrentSpectrum == null, "Disabling a nuclide in mixture must invalidate and clear the spectrum");

        Console.WriteLine("All SourceStateSyncRegression tests passed successfully!");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception($"Assertion failed: {message}");
        }
    }
}
