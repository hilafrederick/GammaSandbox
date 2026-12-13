using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

/// <summary>Differences between two configurations, independent of any recorded data.</summary>
public sealed record ConfigurationChanges(
    ImmutableArray<SetupSection> Sections,
    bool Geometry = false, bool Spectrum = false, bool Physics = false,
    bool Resolution = false, bool RoiBackground = false, bool ExpectedLines = false,
    bool NextRequest = false, bool Presentation = false);

public readonly record struct RetainedResults(
    bool HasSpectrum, long Histories, long ScoredHits, int Rois, int RecordedEvents, int Tracks,
    long? PendingTargetHistories, bool IsSpectrumStale, bool HasCheckpoint);

public enum ConfigurationEffect { Unchanged, Presentation, NextRequest, RecalculateRois, Rebroaden, Stale, Reset }

/// <summary>Consequences for resources present at preparation. Direct physics edits invalidate
/// continuation but leave the original spectrum and its applied provenance on display.</summary>
public sealed record ConfigurationImpact(ConfigurationChanges Changes, RetainedResults Before, bool DirectPhysics = false)
{
    public bool ClearsSpectrum => Changes.Spectrum && !DirectPhysics && Before.HasSpectrum;
    public bool ClearsRois => ClearsSpectrum && Before.Rois > 0;
    public bool ClearsTracks => Changes.Spectrum && Before.RecordedEvents > 0;
    public bool ClearsCheckpoint => Changes.Spectrum && Before.HasCheckpoint;
    // InvalidateDetectorSpectrum calls ClearSpectrum only if a spectrum exists.
    public bool ClearsPendingTarget => ClearsSpectrum && Before.PendingTargetHistories.HasValue;
    public bool MarksSpectrumStale => DirectPhysics && Changes.Physics && Before.HasSpectrum;
    public bool Rebroaden => !Changes.Spectrum && Changes.Resolution && Before.HasSpectrum;
    public bool RecalculateRois => !Changes.Spectrum && (Changes.RoiBackground || Rebroaden) &&
        Before.HasSpectrum && Before.Rois > 0;
    public bool RefreshExpectedLines => !DirectPhysics && (Changes.Spectrum || Changes.ExpectedLines);
    public bool LosesResults => ClearsSpectrum || ClearsTracks || ClearsCheckpoint || MarksSpectrumStale;
    public ConfigurationEffect Effect =>
        MarksSpectrumStale ? ConfigurationEffect.Stale :
        ClearsSpectrum || ClearsTracks || ClearsCheckpoint ? ConfigurationEffect.Reset :
        Rebroaden ? ConfigurationEffect.Rebroaden :
        RecalculateRois ? ConfigurationEffect.RecalculateRois :
        Changes.Spectrum || Changes.Resolution || Changes.RoiBackground || Changes.NextRequest ? ConfigurationEffect.NextRequest :
        Changes.Presentation ? ConfigurationEffect.Presentation : ConfigurationEffect.Unchanged;
}

/// <summary>A validated, isolated candidate. An invalid draft has issues and no impact or commit action.</summary>
public sealed class PreparedConfiguration
{
    private readonly Action? _apply;
    public ConfigurationImpact? Impact { get; }
    internal ExperimentSetupSnapshot? Candidate { get; }
    public ImmutableArray<ConfigurationIssue> Issues { get; }

    internal PreparedConfiguration(ImmutableArray<ConfigurationIssue> issues) => Issues = issues;

    internal PreparedConfiguration(ConfigurationImpact impact, ExperimentSetupSnapshot candidate, Action apply)
    {
        Impact = impact;
        Candidate = candidate;
        Issues = [];
        _apply = apply;
    }

    public void Commit()
    {
        if (_apply == null)
            throw new ArgumentException("Configuration was not saved: " + string.Join("; ", Issues.Select(e => e.Message)));
        _apply();
    }
}

public partial class MainViewModel
{
    private long _operationRevision;

    // Take this only when yielding to a user or file picker. Totals alone cannot distinguish
    // a new run of the same length, or a replacement trace containing the same number of events.
    internal Func<bool> CaptureReviewGuard()
    {
        var operation = _operationRevision;
        var settings = CreateConfigurationSnapshot();
        string geometry = JsonSerializer.Serialize(ColorSettings), plot = JsonSerializer.Serialize(SpectrumColors);
        var results = RetainedResults;
        var spectrum = CurrentSpectrum;
        var checkpoint = _lastCommittedEngineStatusBytes;
        var prng = _simulationService.LastCommittedPrngB64;
        var events = RawTrajectories.ToArray();
        var windows = Rois.Select(r => (r, r.LowerEnergyKeV, r.UpperEnergyKeV, r.IsManual)).ToArray();
        return () => CanEditParameters && operation == _operationRevision &&
            ReferenceEquals(spectrum, CurrentSpectrum) && results == RetainedResults &&
            ReferenceEquals(checkpoint, _lastCommittedEngineStatusBytes) && prng == _simulationService.LastCommittedPrngB64 &&
            events.SequenceEqual(RawTrajectories) &&
            windows.SequenceEqual(Rois.Select(r => (r, r.LowerEnergyKeV, r.UpperEnergyKeV, r.IsManual))) &&
            !settings.HasAnyChanges(CreateConfigurationSnapshot()) &&
            geometry == JsonSerializer.Serialize(ColorSettings) && plot == JsonSerializer.Serialize(SpectrumColors);
    }

    public RetainedResults RetainedResults => new(HasSpectrum, CurrentSpectrum?.TotalSimulatedHistories ?? 0,
        CurrentSpectrum?.TotalScoredEvents ?? 0, Rois.Count, RawTrajectories.Count,
        RawTrajectories.Sum(e => e.Tracks.Count), _pendingRunTargetHistories, IsSpectrumStale,
        _lastCommittedEngineStatusBytes != null || _simulationService.LastCommittedPrngB64 != null);
}
