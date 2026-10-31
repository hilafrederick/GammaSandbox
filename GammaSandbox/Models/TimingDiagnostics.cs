using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace GammaSandbox.Models;

public sealed class TimingDiagnostics
{
    [JsonPropertyName("rootDecays")] public long RootDecays { get; set; }
    [JsonPropertyName("lateTracks")] public long LateTracks { get; set; }
    [JsonPropertyName("rejectedDepositSteps")] public long RejectedDepositSteps { get; set; }
    [JsonPropertyName("rejectedEnergyKeV")] public double RejectedEnergyKeV { get; set; }
    [JsonPropertyName("maximumScoredTimeSeconds")] public double MaximumScoredTimeSeconds { get; set; }
    [JsonPropertyName("maximumAcceptedDecayTimeSeconds")] public double MaximumAcceptedDecayTimeSeconds { get; set; }
    [JsonPropertyName("descendantDecays")] public Dictionary<string, long> DescendantDecays { get; set; } = new();
    [JsonPropertyName("lateDecays")] public Dictionary<string, long> LateDecays { get; set; } = new();
    [JsonPropertyName("boundaryDecays")] public Dictionary<string, long> BoundaryDecays { get; set; } = new();
    [JsonPropertyName("independentlyOwnedDecays")] public Dictionary<string, long> IndependentlyOwnedDecays { get; set; } = new();
    public void Merge(TimingDiagnostics other)
    {
        RootDecays += other.RootDecays; LateTracks += other.LateTracks; RejectedDepositSteps += other.RejectedDepositSteps;
        RejectedEnergyKeV += other.RejectedEnergyKeV;
        MaximumScoredTimeSeconds = Math.Max(MaximumScoredTimeSeconds, other.MaximumScoredTimeSeconds);
        MaximumAcceptedDecayTimeSeconds = Math.Max(MaximumAcceptedDecayTimeSeconds, other.MaximumAcceptedDecayTimeSeconds);
        static void MergeMap(Dictionary<string, long> target, Dictionary<string, long> source)
        { foreach (var item in source) target[item.Key] = target.GetValueOrDefault(item.Key) + item.Value; }
        MergeMap(DescendantDecays, other.DescendantDecays); MergeMap(LateDecays, other.LateDecays);
        MergeMap(BoundaryDecays, other.BoundaryDecays); MergeMap(IndependentlyOwnedDecays, other.IndependentlyOwnedDecays);
    }
}
