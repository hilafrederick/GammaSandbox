using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

/// <summary>
/// Deterministic content hash of recorded event batches and their built-world identities.
/// Independent of camera, palette, selection and visibility filters.
/// </summary>
public readonly record struct EventDataCacheKey(string Value)
{
    public static readonly EventDataCacheKey Empty = new(string.Empty);
    public bool IsEmpty => string.IsNullOrEmpty(Value);
}

/// <summary>
/// Stable compound selection identity distinguishing the All-Events aggregate from a real Event #0
/// and disambiguating repeated native EventId/TrackId across appended batches.
/// </summary>
public sealed record EventSelectionKey(
    bool IsAllEvents,
    string? BatchId = null,
    long? DisplayEventId = null,
    long? NativeEventId = null,
    int? SelectedTrackId = null)
{
    public static EventSelectionKey AllEvents { get; } = new(true);

    public static EventSelectionKey ForEvent(ImmutableEventRecord evt, int? trackId = null) =>
        new(false, evt.BatchId, evt.DisplayEventId, evt.NativeEventId, trackId);
}

public readonly record struct ImmutableTrajectoryStep(
    double XMm,
    double YMm,
    double ZMm,
    double EdepKeV,
    string Process,
    string Volume);

public sealed record ImmutableTrackRecord(
    int TrackId,
    int ParentId,
    string Particle,
    double Charge,
    double InitialEnergyKeV,
    ImmutableArray<ImmutableTrajectoryStep> Steps);

public sealed record ImmutableEventRecord(
    string BatchId,
    long NativeEventId,
    long DisplayEventId,
    double TotalEdepKeV,
    ImmutableArray<ImmutableTrackRecord> Tracks)
{
    public bool HasDetectorInteraction => TotalEdepKeV > 0.0;
}

public sealed record ImmutableEventBatch(
    EventBatchIdentity Identity,
    ImmutableArray<ImmutableEventRecord> Events);

/// <summary>
/// Thread-safe immutable snapshot of recorded Geant4 event batches.
/// Retains zero references to mutable EventTrajectory/TrackTrajectory/TrajectoryStep/MainViewModel instances.
/// Preserves original ordered steps, non-interaction events and per-batch world provenance.
/// </summary>
public sealed record EventDataSnapshot(
    long Revision,
    EventDataCacheKey CacheKey,
    ImmutableArray<ImmutableEventBatch> Batches,
    ImmutableArray<ImmutableEventRecord> AllEvents,
    int InteractingEventCount,
    int TotalTrackCount,
    int TotalStepCount)
{
    public static EventDataSnapshot Empty { get; } = new(
        Revision: 0,
        CacheKey: EventDataCacheKey.Empty,
        Batches: ImmutableArray<ImmutableEventBatch>.Empty,
        AllEvents: ImmutableArray<ImmutableEventRecord>.Empty,
        InteractingEventCount: 0,
        TotalTrackCount: 0,
        TotalStepCount: 0);

    public bool HasEvents => !AllEvents.IsDefaultOrEmpty;

    public ImmutableArray<EventBatchIdentity> BatchIdentities =>
        Batches.Select(b => b.Identity).ToImmutableArray();

    public EventDataSnapshot AppendBatch(
        IReadOnlyList<EventTrajectory>? rawEvents,
        EventBatchIdentity batchIdentity)
    {
        ArgumentNullException.ThrowIfNull(batchIdentity);
        if (rawEvents is null || rawEvents.Count == 0)
            return this;

        long nextDisplayId = AllEvents.Length > 0 ? AllEvents.Max(e => e.DisplayEventId) : 0;
        var converted = ConvertEvents(rawEvents, batchIdentity.BatchId, renumberDisplayIds: Batches.Length > 0, ref nextDisplayId);
        if (converted.Length == 0)
            return this;

        var normalizedIdentity = batchIdentity with { RecordedEventCount = converted.Length };
        var nextBatches = Batches.Add(new ImmutableEventBatch(normalizedIdentity, converted));
        return EventSnapshotBuilder.FromBatches(Revision + 1, nextBatches);
    }

    internal static ImmutableArray<ImmutableEventRecord> ConvertEvents(
        IReadOnlyList<EventTrajectory> rawEvents,
        string batchId,
        bool renumberDisplayIds,
        ref long lastDisplayId)
    {
        var builder = ImmutableArray.CreateBuilder<ImmutableEventRecord>(rawEvents.Count);
        foreach (var evt in rawEvents)
        {
            if (evt is null || evt.IsAllEvents) continue;
            long displayId = renumberDisplayIds ? ++lastDisplayId : evt.EventId;
            if (!renumberDisplayIds && displayId > lastDisplayId)
                lastDisplayId = displayId;

            var tracks = ImmutableArray.CreateBuilder<ImmutableTrackRecord>(evt.Tracks?.Count ?? 0);
            if (evt.Tracks is not null)
            {
                foreach (var trk in evt.Tracks)
                {
                    if (trk is null) continue;
                    var steps = ImmutableArray.CreateBuilder<ImmutableTrajectoryStep>(trk.Steps?.Count ?? 0);
                    if (trk.Steps is not null)
                    {
                        foreach (var stp in trk.Steps)
                        {
                            if (stp is null) continue;
                            steps.Add(new ImmutableTrajectoryStep(
                                CanonicalByteWriter.NormalizeSignedZero(stp.X),
                                CanonicalByteWriter.NormalizeSignedZero(stp.Y),
                                CanonicalByteWriter.NormalizeSignedZero(stp.Z),
                                CanonicalByteWriter.NormalizeSignedZero(stp.EdepKeV),
                                stp.Process ?? string.Empty,
                                stp.Volume ?? string.Empty));
                        }
                    }

                    tracks.Add(new ImmutableTrackRecord(
                        trk.TrackId,
                        trk.ParentId,
                        trk.Particle ?? string.Empty,
                        CanonicalByteWriter.NormalizeSignedZero(trk.Charge),
                        CanonicalByteWriter.NormalizeSignedZero(trk.InitialEnergyKeV),
                        steps.ToImmutable()));
                }
            }

            builder.Add(new ImmutableEventRecord(
                BatchId: batchId,
                NativeEventId: evt.EventId,
                DisplayEventId: displayId,
                TotalEdepKeV: CanonicalByteWriter.NormalizeSignedZero(evt.TotalEdepKeV),
                Tracks: tracks.ToImmutable()));
        }
        return builder.ToImmutable();
    }
}

public static class EventSnapshotBuilder
{
    public static ImmutableEventBatch CreateBatch(IReadOnlyList<EventTrajectory> rawEvents, EventBatchIdentity identity)
    {
        long lastDisplayId = 0;
        var converted = EventDataSnapshot.ConvertEvents(rawEvents, identity.BatchId, renumberDisplayIds: false, ref lastDisplayId);
        return new ImmutableEventBatch(identity with { RecordedEventCount = converted.Length }, converted);
    }

    public static EventDataSnapshot FromSingleBatch(
        long revision,
        IReadOnlyList<EventTrajectory>? rawEvents,
        EventBatchIdentity? batchIdentity = null)
    {
        if (rawEvents is null || rawEvents.Count == 0)
            return EventDataSnapshot.Empty with { Revision = revision };

        var identity = batchIdentity ?? EventBatchIdentity.CreateUnknown(
            sequenceNumber: Math.Max(1, revision),
            recordedEventCount: rawEvents.Count,
            reason: "Recorded before Stage 02A constructed-world identity metadata.");

        var batch = CreateBatch(rawEvents, identity);
        if (batch.Events.IsEmpty)
            return EventDataSnapshot.Empty with { Revision = revision };
        return FromBatches(revision, ImmutableArray.Create(batch));
    }

    public static EventDataSnapshot FromBatches(long revision, ImmutableArray<ImmutableEventBatch> batches)
    {
        if (batches.IsDefaultOrEmpty)
            return EventDataSnapshot.Empty with { Revision = revision };

        var allEvents = ImmutableArray.CreateBuilder<ImmutableEventRecord>();
        int interacting = 0;
        int totalTracks = 0;
        int totalSteps = 0;

        foreach (var batch in batches)
        {
            foreach (var evt in batch.Events)
            {
                allEvents.Add(evt);
                if (evt.HasDetectorInteraction) interacting++;
                totalTracks += evt.Tracks.Length;
                foreach (var trk in evt.Tracks)
                    totalSteps += trk.Steps.Length;
            }
        }

        var flat = allEvents.ToImmutable();
        var cacheKey = ComputeCacheKey(batches);

        return new EventDataSnapshot(
            Revision: revision,
            CacheKey: cacheKey,
            Batches: batches,
            AllEvents: flat,
            InteractingEventCount: interacting,
            TotalTrackCount: totalTracks,
            TotalStepCount: totalSteps);
    }

    private static EventDataCacheKey ComputeCacheKey(ImmutableArray<ImmutableEventBatch> batches)
    {
        if (batches.IsDefaultOrEmpty)
            return EventDataCacheKey.Empty;

        using var w = new CanonicalByteWriter("EVENT_SNAPSHOT", SceneContractVersions.SceneContractVersion);
        w.WriteInt32(batches.Length);
        foreach (var batch in batches)
        {
            var id = batch.Identity;
            w.WriteString(id.BatchId);
            w.WriteInt64(id.SequenceNumber);
            w.WriteInt64(id.HistoryOffset);
            w.WriteInt32(id.WorldIdentity.DescriptorVersion);
            w.WriteString(id.WorldIdentity.PhysicalDigest);
            w.WriteString(id.WorldIdentity.GeometryBuildId);
            w.WriteString(id.WorldIdentity.ToolkitVersion);
            w.WriteInt32((int)id.WorldIdentity.Coverage);
            w.WriteInt32(batch.Events.Length);

            foreach (var evt in batch.Events)
            {
                w.WriteInt64(evt.NativeEventId);
                w.WriteInt64(evt.DisplayEventId);
                w.WriteDouble(evt.TotalEdepKeV, nameof(evt.TotalEdepKeV));
                w.WriteInt32(evt.Tracks.Length);
                foreach (var trk in evt.Tracks)
                {
                    w.WriteInt32(trk.TrackId);
                    w.WriteInt32(trk.ParentId);
                    w.WriteString(trk.Particle);
                    w.WriteDouble(trk.Charge, nameof(trk.Charge));
                    w.WriteDouble(trk.InitialEnergyKeV, nameof(trk.InitialEnergyKeV));
                    w.WriteInt32(trk.Steps.Length);
                    foreach (var stp in trk.Steps)
                    {
                        w.WriteDouble(stp.XMm, nameof(stp.XMm));
                        w.WriteDouble(stp.YMm, nameof(stp.YMm));
                        w.WriteDouble(stp.ZMm, nameof(stp.ZMm));
                        w.WriteDouble(stp.EdepKeV, nameof(stp.EdepKeV));
                        w.WriteString(stp.Process);
                        w.WriteString(stp.Volume);
                    }
                }
            }
        }
        return new EventDataCacheKey(w.ComputeSha256Hex());
    }
}
