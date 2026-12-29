using System.Globalization;
using System.Text.Json;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
double[] lines = {59.54, 122.06, 356.01, 661.66, 1173.23, 1332.49, 1836.06};
var cases = new List<(string id, string detector, double gap, string material, double density, int seed)>
{
    ("water", "hpge-large-coaxial", 2, "G4_WATER", 1, 11001),
    ("silica15", "hpge-large-coaxial", 2, "G4_SILICON_DIOXIDE", 1.5, 11002),
    ("silica20", "hpge-large-coaxial", 2, "G4_SILICON_DIOXIDE", 2, 11003),
    ("air", "hpge-large-coaxial", 2, "G4_AIR", 0.0012, 11004),
    ("well", "nai-well-3x3", 10, "", 0, 207),
    ("nai100", "nai-3x3", 100, "", 0, 201),
    ("nai1", "nai-3x3", 1, "", 0, 205),
    ("ge100", "hpge-bulletized", 100, "", 0, 209),
    ("ge10", "hpge-bulletized", 10, "", 0, 211),
    ("ge1", "hpge-bulletized", 1, "", 0, 213),
    ("nai10", "nai-3x3", 10, "", 0, 42)
};
foreach (var c in cases.Take(4).ToArray())
    cases.Add((c.id + "_mono", c.detector, c.gap, c.material, c.density, c.seed + 100));
foreach (var (id, detector, gap, material, density, seed) in cases)
{
    bool matrix = material.Length > 0;
    var energies = id.EndsWith("_mono") ? new double[] {661.66} : lines;
    var p = MainViewModel.Presets.Single(p => p.Id == detector);
    File.WriteAllText(detector + ".json",JsonSerializer.Serialize(p,new JsonSerializerOptions {WriteIndented=true}));
    foreach (bool single in matrix ? new[] {true} : new[] {false, true})
    {
        string name = matrix ? id : id + (single ? "_single" : "_decay");
        if (args.Length > 0 && !args.Contains(name)) continue;
        using var service = new Geant4SimulationService();
        var config = new SimulationConfig
        {
            TotalEvents = 1_000_000, Threads = 16,
            Seed = seed + (single && !matrix ? (id == "nai10" ? 7369 : 1) : 0),
            Channels = detector.StartsWith("nai") ? 2048 : 8192, MaxEnergyKeV = 3000,
            Source = "Co-60", SourceDiskRadiusMm = 2.5, StandoffDistanceMm = gap,
            CoincidenceWindowSeconds = 10e-6, SourceInWell = id == "well",
            DetectorPresetId = p.Id, DetectorFamily = p.Family, Topology = p.Topology,
            DetectorMaterial = p.Material, DetectorDensityGcm3 = p.DensityGcm3,
            DetectorRadiusMm = p.RadiusMm, DetectorLengthMm = p.LengthMm,
            ReflectorThicknessMm = p.ReflectorThicknessMm, CasingThicknessMm = p.CasingThicknessMm,
            WindowThicknessMm = p.WindowThicknessMm, WindowMaterial = p.WindowMaterial,
            LightGuideThicknessMm = p.LightGuideThicknessMm, UseExpandedCoaxial = p.UseExpandedCoaxial,
            Well = p.Well, Coaxial = p.Coaxial, Scintillator = p.Scintillator,
            ResolutionCoeffA = p.CoeffA, ResolutionCoeffB = p.CoeffB, ResolutionCoeffC = p.CoeffC
        };
        if (single)
        {
            config.EmissionMode = SourceEmissionMode.DiscreteLines;
            config.DiscreteLines = matrix
                ? energies.Select(e => new DiscreteLineItem(e, 1, e + " keV")).ToList()
                : new() {new(1173.228, 0.9985, "Co-60 (1)"),new(1332.492, 0.9998, "Co-60 (2)")};
        }
        else config.Nuclide = RadionuclideLibrary.GetById("Co-60");
        if (matrix)
        {
            config.SourceGeometry = "marinelli";
            config.Marinelli = new MarinelliConfig
            {
                OuterRadiusMm = 65, TotalHeightMm = 105, WellDepthMm = 70, AnnularGapMm = 2
            };
            config.Matrix = new SourceMatrixConfig
            {
                Material = material, DensityGcm3 = density, ContainerWallMm = 2,
                ContainerWallMaterial = "G4_POLYETHYLENE", FillHeightMm = 95
            };
        }
        Console.WriteLine(name + " started");
        var spectrum = await service.RunSimulationAsync(config);
        if (spectrum.TotalScoredEvents == 0 || spectrum.TotalSimulatedHistories != config.TotalEvents)
            throw new Exception("Incomplete acquisition");
        using var file = new StreamWriter(name + ".csv");
        file.WriteLine("channel,center_keV,deposited,broadened");
        for (int k = 0; k < config.Channels; ++k)
            file.WriteLine($"{k},{(k + 0.5) * config.EnergyBinWidthKeV:R},{spectrum.RawCounts[k]},{spectrum.SmearedCounts[k]}");
        using var results = new StreamWriter(name + "_roi.csv");
        results.WriteLine("run,seed,histories,scored,energy_keV,left_min,left_max,peak_min,peak_max,right_min,right_max,net,u_net");
        foreach (double energy in matrix ? energies : new double[] {1173.228, 1332.492, 2505.720})
        {
            var r = spectrum.CalculateAutomaticRoi(energy, bgWidth: 3, useSmeared: true);
            results.WriteLine($"{name},{config.Seed},{spectrum.TotalSimulatedHistories},{spectrum.TotalScoredEvents},{energy},{r.LeftBackgroundStartChannel},{r.LeftBackgroundEndChannel},{r.LowerChannel},{r.UpperChannel},{r.RightBackgroundStartChannel},{r.RightBackgroundEndChannel},{r.NetCounts:R},{r.NetCountsUncertainty:R}");
        }
        Console.WriteLine($"{name} {spectrum.TotalScoredEvents} scored");
    }
}
