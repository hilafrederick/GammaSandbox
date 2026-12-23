using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

internal sealed record GeometrySceneUpdate(SceneRevisionId Revision, GeometryRequest? LocalPreview,
    NativeGeometryScene? NativeScene, SceneAvailabilityStatus Status);

/// <summary>Owns one viewport's delivery generation. Calls to the owner and dispatch run on its UI thread.</summary>
internal sealed class GeometrySceneSubscription : IDisposable
{
    private readonly GeometrySceneService _service;
    private readonly Action<Action> _dispatch;
    private readonly Action<GeometrySceneUpdate> _publish;
    private readonly TimeSpan _debounce;
    private SceneRevisionId _revision;
    private CancellationTokenSource? _request;
    private GeometryRequestDigest _content;
    private bool _disposed;

    public GeometrySceneSubscription(GeometrySceneService service, SceneScopeId scope, Action<Action> dispatch,
        Action<GeometrySceneUpdate> publish, TimeSpan? debounce = null)
    {
        _service = service;
        _dispatch = dispatch;
        _publish = publish;
        _revision = new(scope, 0);
        _debounce = debounce ?? (scope.IsDraft ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero);
    }

    internal NativeGeometryScene? LastReadyCommitted { get; private set; }

    public void Supersede(bool showStatus)
    {
        if (_disposed) return;
        _revision = _revision.Next();
        _content = GeometryRequestDigest.Invalid;
        var previous = _request;
        _request = null;
        if (previous is not null) _ = CancelAsync(previous);
        if (showStatus)
            _publish(new(_revision, null, null, SceneAvailabilityStatus.Stale(SceneSourceKind.ClassicReference,
                "Geometry inputs changed.")));
    }

    private static async Task CancelAsync(CancellationTokenSource cancellation)
    {
        using (cancellation)
            await cancellation.CancelAsync().ConfigureAwait(false);
    }
    public Task SubmitAsync(SimulationConfig? config, string? invalidReason = null, MeshDetailPolicy? detail = null)
    {
        if (_disposed) return Task.CompletedTask;
        Supersede(showStatus: false);
        var revision = _revision;
        if (config is null || invalidReason is not null)
        {
            _publish(new(revision, null, null, new(SceneTrustState.Invalid, SceneSourceKind.Unavailable,
                invalidReason ?? "No valid geometry configuration.", [])));
            return Task.CompletedTask;
        }

        var cancellation = new CancellationTokenSource();
        _request = cancellation;
        var token = cancellation.Token;
        _publish(new(revision, null, null, SceneAvailabilityStatus.Pending(SceneSourceKind.ClassicReference)));
        return Task.Run(() => LoadAsync(config, detail ?? MeshDetailPolicy.Standard, revision, token));
    }

    private async Task LoadAsync(SimulationConfig config, MeshDetailPolicy detail, SceneRevisionId revision, CancellationToken cancellation)
    {
        GeometryRequest? preview = null;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            preview = SceneSnapshotAdapter.CreateGeometryRequest(config, revision.Scope, revision);
            if (!preview.IsValid)
                throw new ArgumentException(string.Join(" · ", preview.ValidationIssues));
            var request = PreparedGeometryExport.Create(preview, config, detail);
            Post(revision, preview.Digest, new(revision, preview, null,
                SceneAvailabilityStatus.Pending(SceneSourceKind.LocalPreview, "Local approximation. Native geometry is pending.")),
                first: true);

            await Task.Delay(_debounce, cancellation).ConfigureAwait(false);
            var scene = await _service.GetAsync(request, cancellation).ConfigureAwait(false);
            Post(revision, request.Preview.Digest, new(revision, preview, scene, scene.Status));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException or FormatException)
        {
            Post(revision, preview?.Digest ?? GeometryRequestDigest.Invalid, new(revision, null, null,
                new(SceneTrustState.Invalid, SceneSourceKind.Unavailable, ex.Message, [])), first: true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or Win32Exception or UnauthorizedAccessException)
        {
            bool unavailable = ex is GeometryExporterUnavailableException;
            string diagnostic = ex.Message[..Math.Min(ex.Message.Length, 2048)];
            Post(revision, preview?.Digest ?? GeometryRequestDigest.Invalid, new(revision, preview, null,
                new(unavailable ? SceneTrustState.Unavailable : SceneTrustState.Failed,
                    preview is not null ? SceneSourceKind.LocalPreview : SceneSourceKind.Unavailable, diagnostic, [])));
        }
    }

    private void Post(SceneRevisionId revision, GeometryRequestDigest content, GeometrySceneUpdate update, bool first = false)
    {
        _dispatch(() =>
        {
            if (_disposed || revision != _revision) return;
            if (first) _content = content;
            if (content != _content) return;
            if (!_revision.Scope.IsDraft && update is { Status.State: SceneTrustState.NativePreview, NativeScene: { } ready })
                LastReadyCommitted = ready;
            _publish(update);
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        Supersede(showStatus: false);
        _disposed = true;
        LastReadyCommitted = null;
    }
}
