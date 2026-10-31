using System.Text.Json.Serialization;

namespace GammaSandbox.Models;

// Photons produced by accepted local radioactive decays, before detector transport.
// Diagnostic only: multiple photons may be emitted in a single history.
public sealed class DecayPhotonTally
{
    [JsonPropertyName("energyKeV")] public double EnergyKeV { get; set; }
    [JsonPropertyName("photons")] public long Photons { get; set; }
}
