using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GammaSandbox.Scene;

internal readonly record struct GeometrySceneMetrics(int Requests, int Exports, int Coalesced, int CacheHits, int Failures,
    int CachedScenes, long CachedBytes);

internal sealed class GeometryExporterUnavailableException() : IOException("The geometry helper or its Geant4 runtime is unavailable.");

internal sealed class GeometrySceneService
{
    private sealed record ContentKey(GeometryRequestDigest Digest, string NativeInputDigest, MeshDetailPolicy Detail);
    private sealed record CachedScene(ContentKey Content, string Stamp, NativeGeometryScene Scene);

    private sealed class Job(ContentKey key)
    {
        public ContentKey Key { get; } = key;
        public CancellationTokenSource Cancellation { get; } = new();
        public TaskCompletionSource<NativeGeometryScene> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Consumers { get; set; } = 1;
        public Task CancellationCompletion { get; set; } = Task.CompletedTask;
    }

    public static GeometrySceneService Shared { get; } = new(new GeometryExporterProcess());

    private readonly object _gate = new();
    private readonly IGeometryExportTransport _transport;
    private readonly TimeSpan _timeout;
    private readonly int _cacheCount;
    private readonly long _cacheBytes;
    private readonly SemaphoreSlim _processSlots = new(2, 2);
    private readonly Dictionary<ContentKey, Job> _jobs = [];
    private readonly LinkedList<CachedScene> _cache = new();
    private int _requests, _exports, _coalesced, _hits, _failures;
    private long _bytes;

    internal GeometrySceneService(IGeometryExportTransport transport, TimeSpan? timeout = null,
        int cacheCount = 12, long cacheBytes = 128 * 1024 * 1024)
    {
        _transport = transport;
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
        _cacheCount = cacheCount;
        _cacheBytes = cacheBytes;
    }

    internal GeometrySceneMetrics Metrics
    {
        get
        {
            lock (_gate)
                return new(_requests, Volatile.Read(ref _exports), _coalesced, _hits, Volatile.Read(ref _failures), _cache.Count, _bytes);
        }
    }

    internal async Task<NativeGeometryScene> GetAsync(PreparedGeometryExport request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var key = new ContentKey(request.Preview.Digest, request.NativeInputDigest, request.Detail);
        var (job, start) = Join(key);
        if (start) _ = Task.Run(() => RunAsync(job, request));
        try
        {
            return await job.Completion.Task.WaitAsync(cancellation).ConfigureAwait(false);
        }
        finally { Leave(job); }
    }

    private (Job Job, bool Start) Join(ContentKey key)
    {
        lock (_gate)
        {
            _requests++;
            if (_jobs.TryGetValue(key, out var running))
            {
                running.Consumers++;
                _coalesced++;
                return (running, false);
            }
            if (_jobs.Count < 32)
            {
                var job = new Job(key);
                _jobs.Add(key, job);
                return (job, true);
            }
        }
        throw new IOException("Too many geometry requests are queued.");
    }

    private void Leave(Job job)
    {
        lock (_gate)
        {
            if (--job.Consumers == 0 && _jobs.TryGetValue(job.Key, out var current) && ReferenceEquals(current, job))
            {
                _jobs.Remove(job.Key);
                job.CancellationCompletion = job.Cancellation.CancelAsync();
            }
        }
    }

    private void RemoveJob(Job job)
    {
        lock (_gate)
            if (_jobs.TryGetValue(job.Key, out var current) && ReferenceEquals(current, job))
                _jobs.Remove(job.Key);
    }

    private async Task RunAsync(Job job, PreparedGeometryExport request)
    {
        var cancellation = job.Cancellation.Token;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(_timeout);
        try
        {
            var scene = await LoadAsync(job, request, deadline.Token).ConfigureAwait(false);
            RemoveJob(job);
            job.Completion.TrySetResult(scene);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            RemoveJob(job);
            job.Completion.TrySetCanceled(cancellation);
        }
        catch (Exception error)
        {
            Interlocked.Increment(ref _failures);
            Exception diagnostic = error is OperationCanceledException
                ? new TimeoutException($"Geometry export exceeded {_timeout.TotalSeconds:g} seconds.", error) : error;
            RemoveJob(job);
            job.Completion.TrySetException(diagnostic);
            _ = job.Completion.Task.Exception;
        }
        finally
        {
            await job.CancellationCompletion.ConfigureAwait(false);
            job.Cancellation.Dispose();
        }
    }

    private async Task<NativeGeometryScene> LoadAsync(Job job, PreparedGeometryExport request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var location = _transport.Locate();
        var cached = FindCached(job.Key, location?.Stamp);
        if (cached is not null) return cached;
        if (location is null) throw new GeometryExporterUnavailableException();

        await _processSlots.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _exports);
            var scene = await _transport.ExportAsync(location, request, cancellation).ConfigureAwait(false);
            var expectedKey = GeometryMeshCacheKey.Create(request.Preview.Digest, request.Detail,
                scene.MeshKey.ExporterVersion, scene.Identity.GeometryBuildId, scene.Identity.ToolkitVersion,
                nativeInputDigest: request.NativeInputDigest);
            if (scene.MeshKey != expectedKey || request.NativeInputDigest != scene.NativeInputDigest)
                throw new InvalidDataException("The geometry response does not belong to this request.");
            cancellation.ThrowIfCancellationRequested();
            AddCached(job, location.Stamp, scene);
            return scene;
        }
        finally { _processSlots.Release(); }
    }

    private NativeGeometryScene? FindCached(ContentKey key, string? stamp)
    {
        lock (_gate)
        {
            for (var item = _cache.First; item is not null; item = item.Next)
            {
                if (item.Value.Content != key || (stamp is not null && stamp != item.Value.Stamp)) continue;
                _cache.Remove(item);
                _cache.AddFirst(item);
                _hits++;
                return item.Value.Scene;
            }
            return null;
        }
    }

    private void AddCached(Job job, string stamp, NativeGeometryScene scene)
    {
        if (scene.CacheBytes > _cacheBytes || _cacheCount <= 0) return;
        lock (_gate)
        {
            if (!_jobs.TryGetValue(job.Key, out var current) || !ReferenceEquals(current, job)) return;
            var old = _cache.First;
            while (old is not null && old.Value.Content != job.Key) old = old.Next;
            if (old is not null) RemoveCached(old);
            _bytes += scene.CacheBytes;
            _cache.AddFirst(new CachedScene(job.Key, stamp, scene));
            while (_cache.Count > _cacheCount || _bytes > _cacheBytes)
                RemoveCached(_cache.Last!);
        }
    }

    private void RemoveCached(LinkedListNode<CachedScene> item)
    {
        _bytes -= item.Value.Scene.CacheBytes;
        _cache.Remove(item);
    }
}
