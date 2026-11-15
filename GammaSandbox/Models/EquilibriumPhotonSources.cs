using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace GammaSandbox.Models;

public enum PhotonNormalization { EmittedPhotonRate, ParentEquivalentActivity }

public sealed class PhotonLineHistory
{
    [System.Text.Json.Serialization.JsonPropertyName("energyKeV")]
    public double EnergyKeV { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("histories")]
    public long Histories { get; set; }
}

public sealed record EvaluatedPhotonLine(string EmitterId, double EnergyKeV, double PhotonsPerEmitterDecay,
    double YieldStandardUncertainty, double ActivityRatio, string EvaluationDate, string ReferenceUrl, int PdfPage)
{
    public double PhotonsPerParentDecay => PhotonsPerEmitterDecay * ActivityRatio;
}

public sealed record EquilibriumPhotonDefinition(string Id, int Revision, string Name, string ParentNuclideId,
    double ParentHalfLifeSeconds, string RatioProvenance, IReadOnlyList<EvaluatedPhotonLine> Lines)
{
    public double SelectedYield => Lines.Sum(l => l.PhotonsPerParentDecay);
    public DiscreteLinesPreset ToPreset() => new()
    {
        Id = Id, Name = Name,
        Description = "Representative equilibrium lines; one independent photon per history. Source betas, omitted lines, cascade summing and random pileup are excluded.",
        Lines = Lines.Select(l => new DiscreteLineItem(l.EnergyKeV, l.PhotonsPerParentDecay,
            string.Create(CultureInfo.InvariantCulture, $"{l.EmitterId} {l.EnergyKeV:G7} keV"))).ToList()
    };
}

// Photon probabilities come from the photon-emission sections, not gamma+conversion transition totals.
// Values and evaluation dates are pinned; see docs/decay-series-stage2.md for the audit.
public static class EquilibriumPhotonLibrary
{
    public static EquilibriumPhotonDefinition Thorium => Services.PresetCatalogs.Sources.EquilibriumPhotons
        .First(p => p.Id == "th232_eq_photon_lines_5");

    public static EquilibriumPhotonDefinition Radium => Services.PresetCatalogs.Sources.EquilibriumPhotons
        .First(p => p.Id == "ra226_eq_lower_photon_lines_7");

    private static EvaluatedPhotonLine Line(string id, double energy, double yield, double uncertainty,
        string date, int page, double ratio = 1) => new(id, energy, yield, uncertainty, ratio, date,
            $"https://www.lnhb.fr/nuclides/{id.Insert(id.TakeWhile(char.IsLetter).Count(), "-")}_tables.pdf", page);

    private static readonly EquilibriumPhotonDefinition DefaultThorium = new("th232_eq_photon_lines_5", 1,
        "Th-232 Equilibrium: 5 Representative Photon Lines", "Th232", 4.43e17,
        "Selected equilibrium emitter ratios 1:1:0.3594; Bi-212 alpha branch from RadioactiveDecay6.1.2/z83.a212",
        Array.AsReadOnly(new[] {
            Line("Pb212", 238.632, .4326, .0042, "2025-05-31", 4),
            Line("Tl208", 583.187, .850, .003, "2016-05-31", 5, .3594),
            Line("Ac228", 911.196, .262, .008, "2010-01-12", 15),
            Line("Ac228", 968.960, .159, .005, "2010-01-12", 15),
            Line("Tl208", 2614.511, .99755, .00004, "2016-05-31", 6, .3594)
        }));

    private static readonly EquilibriumPhotonDefinition DefaultRadium = new("ra226_eq_lower_photon_lines_7", 1,
        "Ra-226 Lower-Chain Equilibrium: 7 Representative Photon Lines", "Ra226", 5.049e10,
        "Selected lower-chain emitter activity ratios 1:1:1; retained radon and established equilibrium assumed",
        Array.AsReadOnly(new[] {
            Line("Ra226", 186.211, .03555, .00019, "2007-06-01", 3),
            Line("Pb214", 295.224, .18414, .00036, "2010-12-15", 5),
            Line("Pb214", 351.932, .3560, .0007, "2010-12-15", 5),
            Line("Bi214", 609.312, .4549, .0019, "2010-12-15", 15),
            Line("Bi214", 1120.287, .1491, .0003, "2010-12-15", 16),
            Line("Bi214", 1764.494, .1531, .0005, "2010-12-15", 17),
            Line("Bi214", 2204.21, .04913, .00023, "2010-12-15", 17)
        }));

    internal static List<EquilibriumPhotonDefinition> CreateDefaults() => new() { DefaultThorium, DefaultRadium };

    public static EquilibriumPhotonDefinition? Find(string id) =>
        Services.PresetCatalogs.Sources.EquilibriumPhotons.FirstOrDefault(p => p.Id == id);
}

public sealed record PhotonSourceSettings(string PresetId, int Revision, PhotonNormalization Normalization,
    double ParentActivityKBq, double CoolingSeconds)
{
    public string NormalizationBasis => Normalization == PhotonNormalization.ParentEquivalentActivity
        ? "parent_equivalent_activity" : "emitted_photons_per_second";
    [System.Text.Json.Serialization.JsonIgnore]
    public EquilibriumPhotonDefinition Definition => EquilibriumPhotonLibrary.Find(PresetId) is { } d && d.Revision == Revision
        ? d : throw new ArgumentException("Unknown photon preset or evaluation revision. Choose a current preset.");

    public void Validate(IReadOnlyList<DiscreteLineItem> lines)
    {
        var d = Definition;
        if (!Enum.IsDefined(Normalization) || !double.IsFinite(ParentActivityKBq) || ParentActivityKBq <= 0 ||
            !double.IsFinite(CoolingSeconds) || CoolingSeconds < 0 || lines.Count != d.Lines.Count ||
            !lines.Select((l, i) => l.EnergyKeV == d.Lines[i].EnergyKeV && l.Intensity == d.Lines[i].PhotonsPerParentDecay).All(v => v))
            throw new ArgumentException("Parent normalization requires an unmodified evaluated photon preset and valid activity/cooling.");
    }

    public AcquisitionClock CreateClock(double directPhotonRate)
    {
        if (Normalization == PhotonNormalization.EmittedPhotonRate)
            return new(new[] { new DecayComponent("Photons", directPhotonRate, double.PositiveInfinity) });
        var d = Definition;
        double rate = NuclideDefinition.CalculateActivityAtTime(ParentActivityKBq * 1000, d.ParentHalfLifeSeconds, CoolingSeconds) * d.SelectedYield;
        return new(new[] { new DecayComponent("Photons", rate, d.ParentHalfLifeSeconds,
            new ActivitySupport(d.Id, d.Revision, d.ParentNuclideId, d.ParentHalfLifeSeconds, d.RatioProvenance)) });
    }
}
