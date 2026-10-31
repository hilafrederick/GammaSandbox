using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace GammaSandbox.Models;

public sealed class TransportProfileCategory
{
    [JsonPropertyName("tracks")] public long Tracks { get; set; }
    [JsonPropertyName("steps")] public long Steps { get; set; }
    [JsonPropertyName("seconds")] public double Seconds { get; set; }
}

public sealed class TransportProfile
{
    [JsonPropertyName("generationSeconds")] public double GenerationSeconds { get; set; }
    [JsonPropertyName("weightSeconds")] public double WeightSeconds { get; set; }
    [JsonPropertyName("ionLookupSeconds")] public double IonLookupSeconds { get; set; }
    [JsonPropertyName("categories")] public Dictionary<string, TransportProfileCategory> Categories { get; set; } = new();
    public void Merge(TransportProfile other)
    {
        GenerationSeconds += other.GenerationSeconds;
        WeightSeconds += other.WeightSeconds;
        IonLookupSeconds += other.IonLookupSeconds;
        foreach (var (name, value) in other.Categories)
        {
            if (!Categories.TryGetValue(name, out var target)) Categories[name] = target = new();
            target.Tracks += value.Tracks; target.Steps += value.Steps; target.Seconds += value.Seconds;
        }
    }
}
