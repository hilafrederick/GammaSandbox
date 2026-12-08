using System;
using System.Collections.Generic;
using System.Linq;

namespace GammaSandbox.Models;

public enum DecayTimingMode { Automatic, LocalDecayBlock, LegacyDelayedResponse }

public static class DecayTiming
{
    public const string LocalPolicy = "local_decay_block_v1";
    public const string LegacyPolicy = "legacy_mean_lifetime_window_v1";
    public const string OwnershipPolicy = "root_and_electromagnetic_deexcitation_plus_po212_po214_v1";

    private sealed record DelayedIsomerEntry(int Z, int A, string Id, string DaughterState);

    private static readonly DelayedIsomerEntry[] LegacyEntries =
    {
        new(55, 137, "Cs137", "Ba137[661.659] (153.1 s)"),
        new(58, 144, "Ce144", "Pr144[59.03] (432 s)"),
        new(42, 99,  "Mo99",  "Tc99[142.684] (6.01 h)"),
        new(50, 113, "Sn113", "In113[391.699] (99.5 min)"),
        new(48, 109, "Cd109", "Ag109[88.034] (39.79 s)"),
        new(83, 207, "Bi207", "Pb207[1633.356] (0.806 s)"),
        new(40, 89,  "Zr89",  "Y89[908.97] (15.663 s)"),
        new(72, 181, "Hf181", "Ta181[615.19/6.24] (18 us)"),
        new(31, 67,  "Ga67",  "Zn67[93.312] (9.07 us)"),
        new(55, 136, "Cs136", "Ba136[2030.535] (0.308 s)")
    };

    public static readonly string[] DelayedResponseIds = LegacyEntries.Select(e => e.Id).ToArray();

    private static IReadOnlyList<(NuclideDefinition Nuclide, ActivitySupport? Support)> ResolveEntries(SimulationConfig config)
    {
        var enabled = config.NuclideMixture
            .Where(n => n.IsEnabled && n.Nuclide != null)
            .Select(n => (n.Nuclide, n.Support))
            .ToArray();
        if (enabled.Length > 0) return enabled;
        var single = config.Nuclide ?? RadionuclideLibrary.GetById(config.Source);
        return single != null
            ? new[] { (single, (ActivitySupport?)null) }
            : Array.Empty<(NuclideDefinition, ActivitySupport?)>();
    }

    private static string? TryGetDelayedResponseId(NuclideDefinition? nuclide)
    {
        if (nuclide == null || nuclide.IsomerLevel != 0) return null;
        return LegacyEntries.FirstOrDefault(e => e.Z == nuclide.Z && e.A == nuclide.A)?.Id;
    }

    public static string[] LegacySources(SimulationConfig config)
    {
        if (config.EmissionMode != SourceEmissionMode.RadioactiveDecay) return Array.Empty<string>();
        return ResolveEntries(config)
            // Migrated equilibrium members (Revision >= 2) retain local decay-block ownership.
            .Where(entry => entry.Support is not { Revision: > 1 })
            .Select(entry => TryGetDelayedResponseId(entry.Nuclide))
            .OfType<string>()
            .Distinct()
            .ToArray();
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

    public static string? BuildProvenanceAdvisory(SimulationConfig config, string resolvedPolicy)
    {
        if (config.EmissionMode != SourceEmissionMode.RadioactiveDecay) return null;
        var entries = ResolveEntries(config);
        if (entries.Count == 0) return null;

        if (resolvedPolicy == LegacyPolicy)
        {
            var delayed = entries
                .Where(e => e.Support is not { Revision: > 1 })
                .Select(e => LegacyEntries.FirstOrDefault(x => x.Z == e.Nuclide.Z && x.A == e.Nuclide.A && e.Nuclide.IsomerLevel == 0))
                .OfType<DelayedIsomerEntry>()
                .Distinct()
                .ToArray();
            if (delayed.Length == 0) return null;
            string labels = string.Join(", ", delayed.Select(d => d.Id));
            return $"Note ({labels}): Geant4 tracks the delayed isomer inside the same event history as prompt EC/beta+ radiation, which overstates prompt+delayed coincidence summing relative to separate equilibrium pulses.";
        }

        var notes = new List<string>();
        double windowUs = config.CoincidenceWindowSeconds * 1.0e6;
        foreach (var (nuclide, support) in entries)
        {
            if (nuclide.IsomerLevel != 0) continue;
            bool unsupported = support is not { Revision: > 1 };
            switch ((nuclide.Z, nuclide.A))
            {
                case (38, 85):
                    if (windowUs < 10.0)
                    {
                        double lostPct = Math.Exp(-windowUs / 1.4643) * 100.0;
                        notes.Add($"Warning (Sr85): Rb85[514.0] has T1/2 = 1.015 µs; the {windowUs:G6} µs cutoff gates out ~{lostPct:F1}% of 514.0 keV decays (set >= 10 µs to retain >99.8%).");
                    }
                    else
                        notes.Add("Sr85 -> Rb85[514.0] (1.015 µs): >99.8% captured at >= 10 µs; lower cutoffs gate out 514.0 keV IT decays.");
                    break;
                case (51, 125):
                    notes.Add("Sb125 -> Te125[144.8] (57.4 d, ~13.6% direct IT): main 176-636 keV lines remain prompt while separated Te-125m IT decays are gated out.");
                    break;
                case (53, 131):
                    notes.Add("I131 -> Xe131[163.9] (11.84 d, 0.39% direct IT): main 364.5 keV line remains prompt while trace Xe-131m decays are gated out.");
                    break;
                case (53, 133):
                    notes.Add("I133 -> Xe133[233.2] (2.198 d, 1.08% direct IT): main 529.9 keV line remains prompt; trace Xe-133m is gated out and Xe133 stops at the boundary.");
                    break;
                case (40, 95):
                    notes.Add("Zr95 -> Nb95[235.7] (3.61 d, 1.08% boundary): main 724.2/756.7 keV lines remain prompt while separated Nb-95m/Nb-95 progeny stop at the boundary.");
                    break;
                case (90, 234) when unsupported:
                    notes.Add("Th234 -> Pa234[73.92+X] (69.54 s boundary): Th-234 63.3/92.4/92.8 keV lines remain prompt while separated Pa-234m (1001 keV) stops at the boundary (use u238_eq_extended_main_branches for equilibrium progeny).");
                    break;
                case (91, 234) when unsupported:
                    notes.Add("Pa234 -> U234[1421.3] (33.5 µs, ~17.7% IT): late U-234[1421.3] decays beyond the cutoff are gated out.");
                    break;
                case (94, 239):
                    notes.Add("Pu239 -> U235[0.076] (1560 s, 76 eV internal-conversion IT): analytical 51.6-413.7 keV gammas remain prompt while gated 76 eV IT states appear in LateDecays.");
                    break;
                case (44, 103):
                    notes.Add("Ru103 -> Rh103[39.8] (56.1 min, 98.8% IT, ICC~1403): main 497.1/610.3 keV gammas remain prompt while separated Rh-103m transitions are gated out.");
                    break;
                case (34, 75):
                    notes.Add("Se75 -> As75[303.9] (17.62 ms, ~3.7-6% IT): main 136.0/264.7 keV lines remain prompt while late As-75[303.9] cascades (partially feeding 279.5/303.9 keV) are gated out.");
                    break;
            }
        }
        return notes.Count > 0 ? string.Join(" ", notes.Distinct()) : null;
    }

    public static string? FormatLateDecayWarning(SpectrumMetadata? metadata)
    {
        var late = metadata?.TimingDiagnostics?.LateDecays;
        if (late == null || late.Count == 0) return null;
        var active = late.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ToArray();
        if (active.Length == 0) return null;

        long total = active.Sum(kv => kv.Value);
        double windowUs = metadata!.CoincidenceWindowSeconds > 0 ? metadata.CoincidenceWindowSeconds * 1.0e6 : 10.0;
        string breakdown = string.Join(", ", active.Select(kv => $"{kv.Key}: {kv.Value:N0}"));
        return $"Warning: {total:N0} late IT decay(s) were gated out at the {windowUs:G6} µs coincidence cutoff and excluded from detector peaks ({breakdown}).";
    }
}
