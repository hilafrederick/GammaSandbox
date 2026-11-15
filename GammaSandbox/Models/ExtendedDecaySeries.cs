using System.Collections.Generic;

namespace GammaSandbox.Models;

// Inventories are sampled as decay blocks. Po-212/Po-214 remain owned descendants,
// not independently sampled roots, so the finite-window Bi-Po response is retained.
public static class ExtendedDecaySeries
{
    public const string ThoriumId = "th232_eq_extended_main_branches";
    public const string UraniumId = "u238_eq_extended_main_branches";
    public static IReadOnlyList<NuclideCocktailPreset> Presets => Services.PresetCatalogs.Sources.ExtendedSeries;

    internal static IReadOnlyList<NuclideCocktailPreset> CreateDefaults() => new[]
    {
        new NuclideCocktailPreset
        {
            Id = ThoriumId,
            Name = "Th-232 Equilibrium: Extended Main-Branch Inventory",
            Description = "Closed, retained-daughter equilibrium at 100 kBq parent activity. Ten sampled roots include alpha/beta emitters and Bi-212; Po-212 stays in its Bi-212 decay block. Tl-208 activity is 35.94 kBq. Gamma-response model with one source distribution; correlations across sampled roots, radon migration, chain aging, random pileup, and trace-branch inventories are excluded.",
            Support = new(ThoriumId, 2, "Th232", 4.418064e17,
                "RadioactiveDecay6.1.2 / PhotonEvaporation6.1.2 / ENSDFSTATE3.0; dominant-chain equilibrium; Bi212 alpha=0.3594; trace branch inventories omitted"),
            Components = new()
            {
                ("Th232", 100), ("Ra228", 100), ("Ac228", 100), ("Th228", 100), ("Ra224", 100),
                ("Rn220", 100), ("Po216", 100), ("Pb212", 100), ("Bi212", 100), ("Tl208", 35.94)
            }
        },
        new NuclideCocktailPreset
        {
            Id = UraniumId,
            Name = "U-238 Equilibrium: Extended Main-Branch Inventory",
            Description = "Closed-system main-branch gamma-response model at 100 kBq U-238 activity, from U-238 through Po-210. Includes Th-234, Pa-234m (+X state), and 0.16 kBq Pa-234 ground state. Po-214 stays in its Bi-214 decay block; decays after the window are omitted, so total alpha activity is incomplete. Trace-branch inventories (including Po-218 beta 0.02%) and correlations across sampled roots are excluded. Assumes retained radon and one source distribution; no chain aging or random pileup.",
            Support = new(UraniumId, 2, "U238", 1.409994e17,
                "RadioactiveDecay6.1.2 / PhotonEvaporation6.1.2 / ENSDFSTATE3.0; dominant-chain equilibrium; Pa234m IT=0.0016; trace branch inventories omitted"),
            Components = new()
            {
                ("U238", 100), ("Th234", 100), ("Pa234m", 100), ("Pa234", .16), ("U234", 100),
                ("Th230", 100), ("Ra226", 100), ("Rn222", 100), ("Po218", 100), ("Pb214", 100),
                ("Bi214", 100), ("Pb210", 100), ("Bi210", 100), ("Po210", 100)
            }
        }
    };
}
