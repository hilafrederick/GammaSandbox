using System;
using System.Linq;

namespace GammaSandbox.Models;

public enum DecayTimingMode { Automatic, LocalDecayBlock, LegacyDelayedResponse }

public static class DecayTiming
{
    public const string LocalPolicy = "local_decay_block_v1";
    public const string LegacyPolicy = "legacy_mean_lifetime_window_v1";
    public const string OwnershipPolicy = "root_and_electromagnetic_deexcitation_plus_po212_po214_v1";
    public static readonly string[] DelayedResponseIds = { "Cs137", "Ce144", "Mo99", "Sn113" };

    public static string[] LegacySources(SimulationConfig config)
    {
        if (config.EmissionMode != SourceEmissionMode.RadioactiveDecay) return Array.Empty<string>();
        var nuclides = config.NuclideMixture.Where(n => n.IsEnabled).Select(n => n.Nuclide).ToArray();
        if (nuclides.Length == 0) nuclides = new[] { config.Nuclide ?? RadionuclideLibrary.GetById(config.Source) };
        return nuclides.Select(n => (n.Z, n.A) switch
        {
            (55, 137) => "Cs137", (58, 144) => "Ce144", (42, 99) => "Mo99", (50, 113) => "Sn113", _ => null
        }).OfType<string>().Distinct().ToArray();
    }

    public static string Resolve(SimulationConfig config)
    {
        if (!Enum.IsDefined(config.DecayTimingMode)) throw new ArgumentException("Unknown decay timing mode.");
        if (config.DecayTimingMode == DecayTimingMode.LegacyDelayedResponse) return LegacyPolicy;
        var legacy = LegacySources(config);
        if (config.DecayTimingMode == DecayTimingMode.LocalDecayBlock && legacy.Length > 0)
            throw new ArgumentException("These delayed calibration responses require the legacy policy until their daughter inventories are migrated: " + string.Join(", ", legacy));
        bool oldSupport = config.EmissionMode == SourceEmissionMode.RadioactiveDecay &&
            config.NuclideMixture.Any(n => n.IsEnabled && n.Support is { Revision: 1 });
        return config.DecayTimingMode == DecayTimingMode.Automatic && (legacy.Length > 0 || oldSupport) ? LegacyPolicy : LocalPolicy;
    }
}
