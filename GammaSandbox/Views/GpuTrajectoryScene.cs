using System;
using System.Collections.Immutable;
using System.Numerics;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal readonly record struct TrajectoryDrawRange(int Start, int Count);
internal readonly record struct GpuTrajectorySegment(Vector3 Start, Vector3 End, float ParticleFlags);
internal readonly record struct GpuTrajectoryHit(Vector3 Position, double DepositKeV, ParticleKind Kind);

/// <summary>Display-only paths built from eligible immutable batches, in rebased world coordinates.</summary>
internal sealed class GpuTrajectoryScene
{
    internal sealed record EventSpans(ImmutableEventRecord Event, TrajectoryDrawRange Segments,
        TrajectoryDrawRange Hits, TrajectoryDrawRange Sources, ImmutableDictionary<int, TrajectoryDrawRange> Tracks);

    internal EventDataCacheKey EventKey { get; }
    internal NativeGeometryScene Geometry { get; }
    internal ImmutableArray<GpuTrajectorySegment> Segments { get; }
    internal ImmutableArray<GpuTrajectoryHit> Hits { get; }
    internal ImmutableArray<Vector3> Sources { get; }
    internal ImmutableArray<EventSpans> Events { get; }
    internal ImmutableDictionary<long, EventSpans> ByDisplayId { get; }

    internal GpuTrajectoryScene(EventDataSnapshot snapshot, NativeGeometryScene geometry, Vec3D origin)
    {
        EventKey = snapshot.CacheKey;
        Geometry = geometry;
        var trust = SceneTrustEvaluator.EvaluateEventOverlay(geometry.Status, snapshot.BatchIdentities);
        var segments = ImmutableArray.CreateBuilder<GpuTrajectorySegment>();
        var hits = ImmutableArray.CreateBuilder<GpuTrajectoryHit>();
        var sources = ImmutableArray.CreateBuilder<Vector3>();
        var events = ImmutableArray.CreateBuilder<EventSpans>();
        var byDisplayId = ImmutableDictionary.CreateBuilder<long, EventSpans>();
        foreach (var batch in snapshot.Batches)
        {
            if (!trust.EligibleBatchIds.Contains(batch.Identity.BatchId)) continue;
            foreach (var evt in batch.Events)
            {
                var tracks = ImmutableDictionary.CreateBuilder<int, TrajectoryDrawRange>();
                int firstSegment = segments.Count, firstHit = hits.Count, firstSource = sources.Count;
                foreach (var track in evt.Tracks)
                {
                    if (track.Steps.IsEmpty || TrajectoryParticles.IsNeutrino(track.Particle)) continue;
                    if (track.ParentId == 0 && TryPosition(track.Steps[0], origin, out var source)) sources.Add(source);
                    if (track.Steps.Length < 2 || TrajectoryParticles.Classify(track.Particle) is not { } kind) continue;

                    int start = segments.Count;
                    float flags = (int)kind + (evt.HasDetectorInteraction ? 0 : 4);
                    Vector3? anchor = null;
                    for (int i = 0; i < track.Steps.Length; i++)
                    {
                        var step = track.Steps[i];
                        if (!TryPosition(step, origin, out var point))
                        {
                            anchor = null;
                            continue;
                        }
                        if (step.EdepKeV >= 0.1 && double.IsFinite(step.EdepKeV)) hits.Add(new(point, step.EdepKeV, kind));
                        if (anchor is { } previous)
                        {
                            if (i != track.Steps.Length - 1 && Vector3.DistanceSquared(previous, point) < 1e-8f)
                                continue;
                            segments.Add(new(previous, point, flags));
                        }
                        anchor = point;
                    }
                    if (segments.Count > start) tracks.Add(track.TrackId, new(start, segments.Count - start));
                }
                var spans = new EventSpans(evt, new(firstSegment, segments.Count - firstSegment),
                    new(firstHit, hits.Count - firstHit), new(firstSource, sources.Count - firstSource), tracks.ToImmutable());
                events.Add(spans);
                byDisplayId.Add(evt.DisplayEventId, spans);
            }
        }
        Segments = segments.ToImmutable();
        Hits = hits.ToImmutable();
        Sources = sources.ToImmutable();
        Events = events.ToImmutable();
        ByDisplayId = byDisplayId.ToImmutable();
    }

    private static bool TryPosition(ImmutableTrajectoryStep step, Vec3D origin, out Vector3 point)
    {
        point = (new Vec3D(step.XMm, step.YMm, step.ZMm) - origin).ToVector3();
        return float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);
    }
}

internal readonly record struct GpuTrajectoryFrame(GpuTrajectoryScene Paths, bool AllEvents, long? DisplayEventId,
    int? HighlightTrackId, bool InteractingOnly, int VisibleParticles, bool ShowHits, bool ShowSourcePoints,
    double TrackOpacity = 1.0);
