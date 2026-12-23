using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia.Media;
using Avalonia.OpenGL;
using GammaSandbox.Models;
using static Avalonia.OpenGL.GlConsts;

namespace GammaSandbox.Views;

internal sealed unsafe partial class NativeGeometryGlSurface
{
    private const int StreamDraw = 0x88E0;
    private int _trackProgram, _trackVao, _trackBuffer, _trackMatrix, _trackPixels, _trackThickness,
        _trackVisibility, _trackStyle, _trackOutline;
    private readonly int[] _trackColors = new int[4];
    private int _pointProgram, _pointVao, _pointBuffer, _pointPixels, _pointHitColor, _pointSourceColor;
    private GpuTrajectoryScene? _uploadedPaths;
    private readonly Dictionary<long, (Vector4 Clip, double DepositKeV)> _hitCells = [];
    private readonly Dictionary<long, Vector4> _sourceCells = [];
    private readonly List<MarkerInstance> _pointInstances = [];

    private readonly record struct MarkerInstance(Vector4 Clip, Vector4 Shape);
    private readonly record struct TrajectoryDrawCounts(int Segments, int Highlight, int Hits, int Sources);
    internal int TrajectoryUploadCount { get; private set; }

    private const string TrackVertex = """
        #version 300 es
        layout(location = 0) in vec3 start;
        layout(location = 1) in vec3 end;
        layout(location = 2) in float particleFlags;
        uniform mat4 worldToClip;
        uniform vec4 pixels;
        uniform vec4 thickness;
        uniform vec4 visibility;
        uniform vec4 style;
        uniform vec4 outline;
        uniform vec4 particleColor[4];
        out vec2 alongTimesW;
        flat out vec2 capsule;
        flat out vec4 ink;

        bool clipPlane(float a, float b, inout float lo, inout float hi) {
            if (a < 0.0 && b < 0.0) return false;
            if (a < 0.0) lo = max(lo, a / (a - b));
            else if (b < 0.0) hi = min(hi, a / (a - b));
            return lo <= hi;
        }

        void main() {
            gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
            alongTimesW = vec2(0.0);
            capsule = vec2(0.0);
            ink = vec4(0.0);
            int flags = int(particleFlags);
            int kind = flags % 4;
            if (visibility[kind] == 0.0 || (style.y > 0.0 && flags >= 4)) return;

            vec4 a = worldToClip * vec4(start, 1.0);
            vec4 b = worldToClip * vec4(end, 1.0);
            if (any(isnan(a)) || any(isinf(a)) || any(isnan(b)) || any(isinf(b))) return;
            float lo = 0.0, hi = 1.0;
            if (!clipPlane(a.w + a.x, b.w + b.x, lo, hi) || !clipPlane(a.w - a.x, b.w - b.x, lo, hi) ||
                !clipPlane(a.w + a.y, b.w + b.y, lo, hi) || !clipPlane(a.w - a.y, b.w - b.y, lo, hi) ||
                !clipPlane(a.w + a.z, b.w + b.z, lo, hi) || !clipPlane(a.w - a.z, b.w - b.z, lo, hi)) return;
            vec4 p = mix(a, b, lo);
            vec4 q = mix(a, b, hi);
            if (min(p.w, q.w) <= 0.0) return;
            vec2 halfViewport = pixels.xy * 0.5;
            vec2 delta = (q.xy / q.w - p.xy / p.w) * halfViewport;
            float span = length(delta);
            if (isnan(span) || isinf(span)) return;
            vec2 tangent = span < 0.001 ? vec2(1.0, 0.0) : delta / span;
            vec2 normal = vec2(-tangent.y, tangent.x);
            if (span < 0.35 * pixels.z) {
                // A collapsed segment stays local and uses the nearer endpoint's depth.
                p = p.z / p.w <= q.z / q.w ? p : q;
                q = p;
                span = 0.0;
            }
            float radius = (thickness[kind] + style.x) * 0.5 * pixels.z;
            float extent = radius + 0.75;
            bool tail = gl_VertexID >= 2;
            float outward = tail ? extent : -extent;
            float side = gl_VertexID % 2 == 0 ? -extent : extent;
            vec4 endpoint = tail ? q : p;
            endpoint.xy += (tangent * outward + normal * side) * endpoint.w / halfViewport;
            gl_Position = endpoint;
            alongTimesW = vec2((tail ? span : 0.0) + outward, side) * endpoint.w;
            capsule = vec2(span, radius);
            ink = style.z > 0.0 ? outline : particleColor[kind];
        }
        """;

    private const string TrackFragment = """
        #version 300 es
        precision highp float;
        in vec2 alongTimesW;
        flat in vec2 capsule;
        flat in vec4 ink;
        out vec4 fragment;
        void main() {
            vec2 p = alongTimesW * gl_FragCoord.w;
            float distanceToPath = length(vec2(p.x - clamp(p.x, 0.0, capsule.x), p.y));
            float coverage = 1.0 - smoothstep(capsule.y - 0.5, capsule.y + 0.5, distanceToPath);
            fragment = vec4(ink.rgb, ink.a * coverage);
        }
        """;

    private const string MarkerVertex = """
        #version 300 es
        layout(location = 0) in vec4 clipCenter;
        layout(location = 1) in vec4 shape;
        uniform vec4 pixels;
        out vec2 markerPoint;
        flat out vec4 dimensions;
        void main() {
            float extent = shape.x + shape.y + shape.z * 0.5 + 1.0 / pixels.z;
            markerPoint = extent * vec2(gl_VertexID >= 2 ? 1.0 : -1.0, gl_VertexID % 2 == 0 ? -1.0 : 1.0);
            dimensions = shape;
            gl_Position = clipCenter;
            gl_Position.xy += markerPoint * (2.0 * pixels.z) * clipCenter.w / pixels.xy;
        }
        """;

    private const string MarkerFragment = """
        #version 300 es
        precision highp float;
        uniform vec4 pixels;
        uniform vec4 hitColor;
        uniform vec4 sourceColor;
        in vec2 markerPoint;
        flat in vec4 dimensions;
        out vec4 fragment;
        void main() {
            float radius = length(markerPoint);
            float feather = 0.5 / pixels.z;
            float fill = 1.0 - smoothstep(dimensions.x - feather, dimensions.x + feather, radius);
            float ringDist = abs(radius - dimensions.x - dimensions.y);
            float halfRing = dimensions.z * 0.5;
            float ring = 1.0 - smoothstep(halfRing - feather, halfRing + feather, ringDist);
            bool source = dimensions.w > 0.0;
            vec4 ink = source ? sourceColor : hitColor;
            float alpha = max(fill, ring * (source ? 200.0 : dimensions.z > 1.4 ? 220.0 : 180.0) / 255.0);
            if (source) {
                vec2 p = abs(markerPoint);
                float crossDistance = max(min(p.x, p.y) - 0.6, max(p.x, p.y) - 4.5);
                alpha = max(alpha, 1.0 - smoothstep(-feather, feather, crossDistance));
            }
            fragment = vec4(ink.rgb, ink.a * alpha);
        }
        """;

    private void InitTrajectoryBuffers(GlInterface gl)
    {
        _trackProgram = MakeProgram(gl, TrackVertex, TrackFragment);
        _trackMatrix = gl.GetUniformLocationString(_trackProgram, "worldToClip");
        _trackPixels = gl.GetUniformLocationString(_trackProgram, "pixels");
        _trackThickness = gl.GetUniformLocationString(_trackProgram, "thickness");
        _trackVisibility = gl.GetUniformLocationString(_trackProgram, "visibility");
        _trackStyle = gl.GetUniformLocationString(_trackProgram, "style");
        _trackOutline = gl.GetUniformLocationString(_trackProgram, "outline");
        for (int i = 0; i < _trackColors.Length; ++i)
            _trackColors[i] = gl.GetUniformLocationString(_trackProgram, $"particleColor[{i}]");
        _trackVao = gl.GenVertexArray();
        _trackBuffer = gl.GenBuffer();
        _pointProgram = MakeProgram(gl, MarkerVertex, MarkerFragment);
        _pointPixels = gl.GetUniformLocationString(_pointProgram, "pixels");
        _pointHitColor = gl.GetUniformLocationString(_pointProgram, "hitColor");
        _pointSourceColor = gl.GetUniformLocationString(_pointProgram, "sourceColor");
        _pointVao = gl.GenVertexArray();
        _pointBuffer = gl.GenBuffer();
    }

    private void UploadTrajectoryScene(GlInterface gl, GpuTrajectoryScene? paths)
    {
        if (ReferenceEquals(paths, _uploadedPaths)) return;
        Upload(gl, GL_ARRAY_BUFFER, _trackBuffer, paths is null ? [] : MemoryMarshal.AsBytes(paths.Segments.AsSpan()));
        _uploadedPaths = paths;
        if (paths is not null) TrajectoryUploadCount++;
    }

    private TrajectoryDrawCounts DrawTrajectories(GlInterface gl, NativeGeometryGlFrame frame, Matrix4x4 clip,
        int width, int height, double scale)
    {
        if (frame.Trajectories is not { } view) return default;
        GpuTrajectoryScene.EventSpans? single = null;
        if (!view.AllEvents && (view.DisplayEventId is not long selected ||
            !view.Paths.ByDisplayId.TryGetValue(selected, out single))) return default;
        var segments = single?.Segments ?? new(0, view.Paths.Segments.Length);
        var palette = frame.Appearance.Palette;
        int highlight = 0;
        float trackOpacity = double.IsFinite(view.TrackOpacity) ? Math.Clamp((float)view.TrackOpacity, 0f, 1f) : 1f;
        int submittedSegments = 0;
        gl.DepthFunc(LessOrEqual);
        if (segments.Count > 0 && view.VisibleParticles != 0 && trackOpacity > 0f)
        {
            gl.UseProgram(_trackProgram);
            gl.BindVertexArray(_trackVao);
            gl.BindBuffer(GL_ARRAY_BUFFER, _trackBuffer);
            gl.UniformMatrix4fv(_trackMatrix, 1, false, &clip);
            _setColor!(_trackPixels, width, height, (float)scale, 0);
            _setColor(_trackThickness, (float)palette.GammaTrackThickness, (float)palette.ElectronTrackThickness,
                (float)palette.PositronTrackThickness, (float)palette.AlphaTrackThickness);
            int mask = view.VisibleParticles;
            _setColor(_trackVisibility, mask & 1, (mask >> 1) & 1, (mask >> 2) & 1, (mask >> 3) & 1);
            SetScaledAlphaColor(palette.RenderColor(palette.GammaTrackColor), trackOpacity, _trackColors[0]);
            SetScaledAlphaColor(palette.RenderColor(palette.ElectronTrackColor), trackOpacity, _trackColors[1]);
            SetScaledAlphaColor(palette.RenderColor(palette.PositronTrackColor), trackOpacity, _trackColors[2]);
            SetScaledAlphaColor(palette.RenderColor(palette.AlphaTrackColor), trackOpacity, _trackColors[3]);
            var bg = palette.BackgroundColor;
            var outlineColor = bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114 > 130 ? Colors.Black : Colors.White;
            SetScaledAlphaColor(outlineColor, trackOpacity, _trackOutline);
            _setColor(_trackStyle, 0, view.InteractingOnly ? 1 : 0, 0, 0);
            DrawSegmentRange(gl, segments);
            submittedSegments = segments.Count;
            if (single is not null && view.HighlightTrackId is int track && single.Tracks.TryGetValue(track, out var span) &&
                (mask & (1 << ((int)view.Paths.Segments[span.Start].ParticleFlags % 4))) != 0)
            {
                _setColor(_trackStyle, 5.5f, view.InteractingOnly ? 1 : 0, 1, 0);
                DrawSegmentRange(gl, span);
                _setColor(_trackStyle, 2.5f, view.InteractingOnly ? 1 : 0, 0, 0);
                DrawSegmentRange(gl, span);
                highlight = span.Count;
            }
        }
        var markers = DrawTrajectoryMarkers(gl, view, single, palette, clip, width, height, scale);
        gl.DepthFunc(GL_LESS);
        return new(submittedSegments, highlight, markers.Hits, markers.Sources);
    }

    private void SetScaledAlphaColor(Color color, float alphaScale, int uniform) =>
        _setColor!(uniform, color.R / 255f, color.G / 255f, color.B / 255f, (color.A / 255f) * alphaScale);

    private void DrawSegmentRange(GlInterface gl, TrajectoryDrawRange range)
    {
        const int stride = 7 * sizeof(float);
        int start = range.Start * stride;
        BindInstanceAttribute(gl, 0, 3, stride, start);
        BindInstanceAttribute(gl, 1, 3, stride, start + 3 * sizeof(float));
        BindInstanceAttribute(gl, 2, 1, stride, start + 6 * sizeof(float));
        _drawInstanced!(TriangleStrip, 0, 4, range.Count);
    }

    private (int Hits, int Sources) DrawTrajectoryMarkers(GlInterface gl, GpuTrajectoryFrame view,
        GpuTrajectoryScene.EventSpans? single, EventDisplayColorSettings palette, Matrix4x4 clip,
        int width, int height, double scale)
    {
        _hitCells.Clear();
        _sourceCells.Clear();
        _pointInstances.Clear();
        if (view.ShowHits && view.VisibleParticles != 0 || view.ShowSourcePoints)
        {
            if (single is not null) Collect(single);
            else foreach (var evt in view.Paths.Events) Collect(evt);
        }
        foreach (var hit in _hitCells.Values)
        {
            float radius = (float)Math.Clamp(3 + Math.Sqrt(hit.DepositKeV) * 0.20, 3, 10);
            bool major = hit.DepositKeV >= 15;
            _pointInstances.Add(new(hit.Clip, new(radius, major ? 2.5f : 1.8f, major ? 1.5f : 1.2f, 0)));
        }
        foreach (var source in _sourceCells.Values)
            _pointInstances.Add(new(source, new(3, 2.5f, 1.2f, 1)));
        if (_pointInstances.Count == 0) return default;

        gl.UseProgram(_pointProgram);
        gl.BindVertexArray(_pointVao);
        gl.BindBuffer(GL_ARRAY_BUFFER, _pointBuffer);
        var bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_pointInstances));
        fixed (byte* data = bytes) gl.BufferData(GL_ARRAY_BUFFER, bytes.Length, (IntPtr)data, StreamDraw);
        BindInstanceAttribute(gl, 0, 4, 8 * sizeof(float), 0);
        BindInstanceAttribute(gl, 1, 4, 8 * sizeof(float), 4 * sizeof(float));
        _setColor!(_pointPixels, width, height, (float)scale, 0);
        SetDrawColor(palette.RenderColor(palette.HitMarkerColor), _pointHitColor);
        SetDrawColor(palette.RenderColor(palette.SourcePointColor), _pointSourceColor);
        _drawInstanced!(TriangleStrip, 0, 4, _pointInstances.Count);
        return (_hitCells.Count, _sourceCells.Count);

        void Collect(GpuTrajectoryScene.EventSpans evt)
        {
            if (view.InteractingOnly && !evt.Event.HasDetectorInteraction) return;
            if (view.ShowHits && view.VisibleParticles != 0)
                foreach (var hit in view.Paths.Hits.AsSpan(evt.Hits.Start, evt.Hits.Count))
                {
                    if ((view.VisibleParticles & (1 << (int)hit.Kind)) == 0 ||
                        !ProjectCell(hit.Position, clip, width / (scale * 6), height / (scale * 6), out var point, out long cell)) continue;
                    if (!_hitCells.TryGetValue(cell, out var previous) || hit.DepositKeV > previous.DepositKeV)
                        _hitCells[cell] = (point, hit.DepositKeV);
                }
            if (view.ShowSourcePoints)
                foreach (var source in view.Paths.Sources.AsSpan(evt.Sources.Start, evt.Sources.Count))
                    if (ProjectCell(source, clip, width / (scale * 4), height / (scale * 4), out var point, out long cell))
                        _sourceCells.TryAdd(cell, point);
        }
    }

    private static bool ProjectCell(Vector3 position, Matrix4x4 matrix, double cellsX, double cellsY,
        out Vector4 clip, out long cell)
    {
        clip = Vector4.Transform(new Vector4(position, 1), matrix);
        cell = 0;
        if (!float.IsFinite(clip.W) || clip.W <= 0 || !(MathF.Abs(clip.X) <= clip.W &&
            MathF.Abs(clip.Y) <= clip.W && MathF.Abs(clip.Z) <= clip.W)) return false;
        int x = (int)((clip.X / clip.W + 1) * 0.5 * cellsX);
        int y = (int)((1 - clip.Y / clip.W) * 0.5 * cellsY);
        cell = ((long)x << 32) | (uint)y;
        return true;
    }

    private void BindInstanceAttribute(GlInterface gl, int index, int size, int stride, int offset)
    {
        gl.VertexAttribPointer(index, size, GL_FLOAT, 0, stride, new IntPtr(offset));
        gl.EnableVertexAttribArray(index);
        _attributeDivisor!(index, 1);
    }

    private void ReleaseTrajectories(GlInterface gl)
    {
        if (_trackProgram != 0) gl.DeleteProgram(_trackProgram);
        if (_trackVao != 0) gl.DeleteVertexArray(_trackVao);
        if (_trackBuffer != 0) gl.DeleteBuffer(_trackBuffer);
        if (_pointProgram != 0) gl.DeleteProgram(_pointProgram);
        if (_pointVao != 0) gl.DeleteVertexArray(_pointVao);
        if (_pointBuffer != 0) gl.DeleteBuffer(_pointBuffer);
    }

    private void ForgetTrajectoryContext()
    {
        _trackProgram = _trackVao = _trackBuffer = _pointProgram = _pointVao = _pointBuffer = 0;
        _uploadedPaths = null;
    }
}
