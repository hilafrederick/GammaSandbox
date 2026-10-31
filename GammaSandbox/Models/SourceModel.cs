using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GammaSandbox.Models;

public static class SourceModel
{
    public const int Version = 5;
    public const string TransportPolicy = "full_transport";

    public static string DisplayName(SimulationConfig config)
    {
        if (config.EmissionMode == SourceEmissionMode.DiscreteLines)
            return config.PhotonSource?.Definition.Name ?? "Independent photon lines";
        var roots = config.NuclideMixture.Where(n => n.IsEnabled && n.CurrentActivityKBq > 0).ToList();
        if (roots.Count == 0) return config.Nuclide?.Name ?? config.Source ?? "Source";
        var support = roots[0].Support;
        if (support != null && roots.All(n => n.Support == support))
        {
            var preset = NuclideCocktailPresetLibrary.Presets.FirstOrDefault(p => p.Id == support.PresetId);
            if (preset != null && roots.Count == preset.Components.Count && roots.Select((n, i) =>
                n.Nuclide.Id == preset.Components[i].NuclideId && n.ActivityKBq == preset.Components[i].ActivityKBq).All(v => v))
                return preset.Name;
        }
        return roots.Count == 1 && support == null ? roots[0].Nuclide.Name :
            "Custom " + (roots.Any(n => n.Support != null) ? "supported " : "") +
            "mixture (" + string.Join(" + ", roots.Select(n => n.Nuclide.Id)) + ")";
    }

    public static void Validate(SimulationConfig config)
    {
        if (!double.IsFinite(config.CoincidenceWindowSeconds) || config.CoincidenceWindowSeconds <= 0)
            throw new ArgumentException("The coincidence window must be positive and finite.");
        _ = DecayTiming.Resolve(config);
        if (config.RecordDecayPhotons && (config.EmissionMode != SourceEmissionMode.RadioactiveDecay ||
            DecayTiming.Resolve(config) != DecayTiming.LocalPolicy))
            throw new ArgumentException("Decay-photon diagnostics require a local radioactive decay source.");
        if (config.PhotonSource != null)
        {
            if (config.EmissionMode != SourceEmissionMode.DiscreteLines)
                throw new ArgumentException("Photon normalization requires independent discrete lines.");
            config.PhotonSource.Validate(config.DiscreteLines);
        }
        if (config.EmissionMode != SourceEmissionMode.RadioactiveDecay) return;
        var roots = config.NuclideMixture.Where(n => n.IsEnabled).ToList();
        if (roots.Count == 0)
        {
            var nuclide = config.Nuclide ?? Services.RadionuclideLibraryService.Instance.FindById(config.Source ?? "Cs137");
            if (nuclide == null) throw new ArgumentException("Unknown radioactive nuclide: " + config.Source);
            if (nuclide?.SourceType != NuclideSourceType.RadioactiveIon)
                throw new ArgumentException("A decay-series line entry cannot be simulated as a parent ion. Choose an equilibrium source preset or independent photon lines.");
            ValidateState(nuclide);
        }
        foreach (var root in roots)
        {
            if (root.Nuclide.SourceType != NuclideSourceType.RadioactiveIon ||
                !double.IsFinite(root.ActivityKBq) || root.ActivityKBq <= 0)
                throw new ArgumentException("Radioactive sources require physical nuclides with positive finite activity.");
            root.Support?.Validate();
            if (root.Support?.PresetId is ExtendedDecaySeries.ThoriumId or ExtendedDecaySeries.UraniumId &&
                DecayTiming.Resolve(config) != DecayTiming.LocalPolicy)
                throw new ArgumentException("Extended actinide inventories require Automatic or Local decay-block timing to prevent duplicate daughter decays.");
            ValidateState(root.Nuclide);
        }
    }

    private static void ValidateState(NuclideDefinition nuclide)
    {
        if (nuclide.Z <= 0 || nuclide.A < nuclide.Z || nuclide.A > 999 ||
            !double.IsFinite(nuclide.IsomerEnergyKeV) || nuclide.IsomerEnergyKeV < 0)
            throw new ArgumentException("Radioactive sources require a valid atomic/mass number and finite nonnegative excitation energy.");
        if (!string.IsNullOrEmpty(nuclide.FloatLevelBase) && (nuclide.FloatLevelBase.Length != 1 ||
            !"XYZUVWRSTABCDE".Contains(nuclide.FloatLevelBase) || !double.IsFinite(nuclide.IsomerEnergyKeV) || nuclide.IsomerEnergyKeV <= 0))
            throw new ArgumentException("Invalid nuclear floating level identity.");
    }

    // History offset, batch size, seed and output paths intentionally do not identify a source.
    public static string Signature(SimulationConfig config)
    {
        string timingPolicy = DecayTiming.Resolve(config);
        var roots = config.NuclideMixture.Where(n => n.IsEnabled).Select(n => new
        {
            n.Nuclide.Id, n.Nuclide.Z, n.Nuclide.A, n.Nuclide.IsomerLevel, n.Nuclide.IsomerEnergyKeV, n.Nuclide.FloatLevelBase,
            n.ActivityKBq, n.CoolingTimeMinutes, n.Support
        }).ToArray();
        var single = roots.Length == 0 && config.EmissionMode == SourceEmissionMode.RadioactiveDecay
            ? config.Nuclide ?? Services.RadionuclideLibraryService.Instance.FindById(config.Source) : null;
        var payload = JsonSerializer.Serialize(new
        {
            Version, TimingPolicy = timingPolicy,
            DecayOwnershipPolicy = timingPolicy == DecayTiming.LocalPolicy ? DecayTiming.OwnershipPolicy : "legacy_recursive_isomers_v1",
            TransportPolicy, config.CoincidenceWindowSeconds, config.MonoEnergyKeV,
            config.EmissionMode, config.PhotonSource,
            PhotonFallbackNuclide = config.EmissionMode == SourceEmissionMode.DiscreteLines && config.DiscreteLines.Count == 0
                ? config.Nuclide?.Id ?? config.Source : null,
            Roots = config.EmissionMode == SourceEmissionMode.RadioactiveDecay ? roots : null,
            SingleNuclide = single != null
                ? new { single.Id, single.Z, single.A,
                    single.IsomerLevel, single.IsomerEnergyKeV, single.FloatLevelBase,
                    config.ActivityKBq, config.CoolingTimeSeconds } : null,
            Lines = config.EmissionMode == SourceEmissionMode.DiscreteLines
                ? config.DiscreteLines.Select(l => new { l.EnergyKeV, l.SamplingWeight }).ToArray() : null,
            Bins = config.EmissionMode == SourceEmissionMode.HistogramSpectrum
                ? config.SpectrumBins.Select(b => new { b.EMinKeV, b.EMaxKeV, b.Weight }).ToArray() : null,
            PhotonRate = config.EmissionMode != SourceEmissionMode.RadioactiveDecay &&
                config.PhotonSource?.Normalization != PhotonNormalization.ParentEquivalentActivity ? config.EffectiveEmissionRate : 0
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}
