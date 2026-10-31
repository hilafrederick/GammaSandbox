using System;

namespace GammaSandbox.Models;

// Immutable provenance for a root whose inventory is replenished by an implicit parent.
// Physical nuclide half-lives remain unchanged; only inventory evolution uses this law.
public sealed record ActivitySupport(
    string PresetId,
    int Revision,
    string ParentNuclideId,
    double ParentHalfLifeSeconds,
    string NuclearData)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(PresetId) || Revision < 1 ||
            string.IsNullOrWhiteSpace(ParentNuclideId) ||
            !double.IsFinite(ParentHalfLifeSeconds) || ParentHalfLifeSeconds <= 0 ||
            string.IsNullOrWhiteSpace(NuclearData))
            throw new ArgumentException("Supported activity requires a preset revision, parent lifetime, and nuclear-data provenance.");
    }
}
