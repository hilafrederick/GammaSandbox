using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

var vm = new MainViewModel();
vm.SelectedEncapsulationPresetIndex = vm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
vm.SelectedNuclide = vm.Nuclides.First(n => n.Z == 95 && n.A == 241);
vm.StandoffDistanceMm = 14.66; // Default NaI front face: z=39.4 mm; capsule front: z=54.06 mm.
vm.DiscreteLines.Clear();
vm.DiscreteLines.Add(new DiscreteLineItem(59.54, 1));
vm.SpectrumBins.Clear();
vm.SpectrumBins.Add(new SpectrumBinItem { EMinKeV = 59.53, EMaxKeV = 59.55, Weight = 1 });
using var service = new Geant4SimulationService();
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));

foreach (var mode in new[] { SourceEmissionMode.DiscreteLines, SourceEmissionMode.HistogramSpectrum, SourceEmissionMode.RadioactiveDecay })
{
    vm.SelectedEmissionMode = mode;
    vm.EncapsulationInverted = false;
    await Check(54.3394, 54.3394);
}
// Same materials and worker, different placement: exercise geometry invalidation.
vm.SelectedEmissionMode = SourceEmissionMode.DiscreteLines;
vm.EncapsulationInverted = true;
await Check(54.1504, 54.1504);
// Returning to the existing capsule path must not retain a foil stack or planar sampler.
vm.SelectedEncapsulationPresetIndex = 1;
vm.EncapsulationInverted = false;
await Check(54.44, 54.54);
Console.WriteLine("Composite foil end-to-end transport passed in all three emission modes, inverted orientation, and legacy capsule restoration.");

async Task Check(double minimumZ, double maximumZ)
{
    var config = vm.CreateSimulationConfig(31415, 256, recordTrajectories: true, maxTrajectories: 64, threads: 1);
    var result = await service.RunSimulationAsync(config, timeout.Token);
    if (result.TotalSimulatedHistories != 256) throw new Exception("Transport did not complete all histories");
    var vertices = result.Trajectories?.SelectMany(e => e.Tracks).Where(t => t.ParentId == 0 && t.Steps.Count > 0)
        .Select(t => t.Steps[0]).ToArray() ?? [];
    if (vertices.Length == 0) throw new Exception("No primary vertices recorded");
    foreach (var vertex in vertices)
        if (vertex.Z < minimumZ - 0.0001 || vertex.Z > maximumZ + 0.0001)
            throw new Exception($"{config.EmissionMode} vertex z={vertex.Z} outside [{minimumZ}, {maximumZ}]");
    Console.WriteLine($"Passed {config.EmissionMode}, inverted={config.Encapsulation.Inverted}, capsule={config.Encapsulation.Preset}: {vertices.Length} recorded primary vertices.");
}
