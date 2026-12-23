using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using SkiaSharp;

namespace GammaSandbox.Views;

internal readonly record struct NativeGeometrySoftwareFrameInfo(
    int Width, int Height, double Scale, int Triangles, int ContourEdges,
    int SubmittedSegments, int HighlightSegments, int HitMarkers, int SourceMarkers,
    double CpuRenderMs);

/// <summary>
/// Pure CPU Skia + Z-buffered software rasterizer consuming the exact same immutable
/// <see cref="NativeGeometryScene"/>, <see cref="NativeGeometryAppearance"/>,
/// <see cref="NativeGeometryEdges"/>, emission markers and <see cref="GpuTrajectoryScene"/>
/// buffers as <see cref="NativeGeometryGlSurface"/>.
/// Distinct from the approximate Classic local preview used when native data is unavailable.
/// </summary>
internal sealed class NativeGeometrySoftwareRenderer : IDisposable
{
    private const int MaxDim = 4096;
    private const int GridExtent = 20;
    private static readonly Vector3 LampWorld = Vector3.Normalize(new(-0.35f, -0.48f, 0.8f));
    private static readonly Color[] AxisColors =
        [Color.FromRgb(248, 93, 94), Color.FromRgb(73, 222, 128), Color.FromRgb(95, 182, 255)];

    private sealed class CachedMeshData(
        float[] vertices, int strideFloats, int[] triangles, NativeGeometryEdges.Edge[] edges)
    {
        public readonly float[] Vertices = vertices;
        public readonly int StrideFloats = strideFloats;
        public readonly int[] Triangles = triangles;
        public readonly NativeGeometryEdges.Edge[] Edges = edges;
    }

    private readonly record struct DrawPart(
        NativeGeometryPlacement Placement, NativeDisplayPart Part, NativePartPaint Paint,
        Matrix4x4 LocalToWorld, double BackDepth, double FrontDepth, double FoilOrder);

    private readonly record struct ClippedVertex(Vector4 Clip, Vector3 Normal, Vector3 LocalPos = default);

    private readonly object _lock = new();
    private NativeGeometryScene? _cachedScene;
    private readonly Dictionary<int, CachedMeshData> _meshes = [];
    private (NativeGeometryPlacement Placement, NativeDisplayPart Part)[] _displayParts = [];
    private NativeGeometryPlacement? _foilEnvelope;
    private (Vector3 A, Vector3 B)[] _emissionLines = [];

    private readonly List<DrawPart> _parts = [];
    private readonly List<DrawPart> _transparent = [];
    private readonly Dictionary<long, (Vector4 Clip, double DepositKeV)> _hitCells = [];
    private readonly Dictionary<long, Vector4> _sourceCells = [];
    private readonly ClippedVertex[] _clipBufA = new ClippedVertex[16];
    private readonly ClippedVertex[] _clipBufB = new ClippedVertex[16];

    private int _bufW, _bufH;
    private int[] _colorBuf = [];
    private float[] _depthBuf = [];
    private SKBitmap? _bitmap;
    private SKPaint? _linePaint;
    private bool _disposed;

    internal int UploadCount { get; private set; }
    internal int FrameCount { get; private set; }
    internal NativeGeometrySoftwareFrameInfo LastFrameInfo { get; private set; }

    public void Render(SKCanvas canvas, in NativeGeometryGlFrame frame, double logicalWidth, double logicalHeight, double scale)
    {
        if (_disposed || logicalWidth < 1 || logicalHeight < 1) return;
        long startTicks = Stopwatch.GetTimestamp();
        if (!double.IsFinite(scale) || scale <= 0) scale = 1.0;

        int physW = Math.Clamp((int)Math.Ceiling(logicalWidth * scale), 1, MaxDim);
        int physH = Math.Clamp((int)Math.Ceiling(logicalHeight * scale), 1, MaxDim);
        float effScaleX = (float)(physW / logicalWidth);
        float effScaleY = (float)(physH / logicalHeight);
        float effScale = (effScaleX + effScaleY) * 0.5f;

        lock (_lock)
        {
            if (_disposed) return;
            EnsureScene(frame.Scene);
            EnsureBuffers(physW, physH);

            // Clear premultiplied RGBA to transparent and depth to 1.0 (far).
            Array.Clear(_colorBuf);
            Array.Fill(_depthBuf, 1.0f);

            // 1. Grid & world axes directly on Skia behind the premultiplied Z-buffered geometry layer.
            if (frame.ShowGrid)
                DrawGridAndAxes(canvas, frame, logicalWidth, logicalHeight);

            PrepareParts(frame);
            var vp = frame.ViewProjection;
            bool wireframe = frame.Appearance.Style == NativeGeometryStyle.Wireframe;
            int shadingMode = frame.Appearance.Style switch
            {
                NativeGeometryStyle.Lit => 1,
                NativeGeometryStyle.SolidShaded => 2,
                _ => 0
            };
            int triangles = 0;
            int submittedSegments = 0;
            int highlightSegments = 0;
            int hitMarkers = 0;
            int sourceMarkers = 0;

            // 2. Opaque geometry pass (depth test <, depth write ON).
            if (!wireframe)
            {
                foreach (var part in _parts)
                {
                    if (part.Paint.Fill.A == 255)
                        triangles += RasterizePart(part, frame, vp, physW, physH, shadingMode, cullMode: 0, depthWrite: true);
                }

                // 3. Transparent back-faces (depth test <=, depth write OFF; foil layers skip back-face pass).
                _transparent.Sort(CompareBack);
                foreach (var part in _transparent)
                {
                    if (part.Part == NativeDisplayPart.Foil) continue;
                    triangles += RasterizePart(part, frame, vp, physW, physH, shadingMode, cullMode: 1, depthWrite: false);
                }
            }

            // 4. Matched recorded trajectories, hits & source markers (depth-tested against opaque buffer!).
            if (frame.Trajectories is { } trajView)
            {
                (submittedSegments, highlightSegments, hitMarkers, sourceMarkers) =
                    RasterizeTrajectories(trajView, frame.Appearance.Palette, vp, physW, physH, effScale);
            }

            // 5. Transparent front-faces (depth test <=, depth write OFF; tints interior tracks & hits).
            if (!wireframe)
            {
                _transparent.Sort(CompareFront);
                foreach (var part in _transparent)
                {
                    triangles += RasterizePart(part, frame, vp, physW, physH, shadingMode, cullMode: 2, depthWrite: false);
                }
            }

            // 6. Silhouettes & crease contours (depth test <=, depth write OFF; zero triangulation diagonals).
            int edges = RasterizeContours(frame, vp, physW, physH, effScale);

            // 7. Physical emission disk/point markers (no solid thickness).
            if (frame.Appearance.Source && _emissionLines.Length > 0)
            {
                var markerColor = frame.Appearance.Palette.RenderGeometryColor(frame.Appearance.Palette.SourceActiveColor);
                float thickness = MathF.Max(1.0f, effScale);
                for (int i = 0; i < _emissionLines.Length; i++)
                {
                    var (a, b) = _emissionLines[i];
                    RasterizeCapsuleSegment(a, b, vp, physW, physH, thickness, markerColor, depthBias: 1e-4f);
                }
            }

            // 8. Blit premultiplied BGRA bitmap into Skia canvas at exact logical bounds.
            CopyBufferToBitmap();
            if (_bitmap is not null)
                canvas.DrawBitmap(_bitmap, new SKRect(0, 0, (float)logicalWidth, (float)logicalHeight));

            FrameCount++;
            LastFrameInfo = new(physW, physH, scale, triangles, edges, submittedSegments, highlightSegments,
                hitMarkers, sourceMarkers, Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds);
        }
    }

    private void EnsureScene(NativeGeometryScene scene)
    {
        if (ReferenceEquals(scene, _cachedScene)) return;
        _meshes.Clear();
        _displayParts = scene.Placements
            .Select(p => (Placement: p, Part: NativeGeometryAppearance.Classify(p)))
            .Where(item => item.Part != NativeDisplayPart.Hidden)
            .ToArray();
        var foilParent = _displayParts.FirstOrDefault(item => item.Part == NativeDisplayPart.Foil).Placement?.ParentId;
        _foilEnvelope = foilParent is null ? null : scene.Placements.FirstOrDefault(p => p.Id == foilParent);

        var used = new HashSet<int>();
        foreach (var (placement, _) in _displayParts)
            if (placement.MeshId is int id) used.Add(id);

        foreach (var mesh in scene.Meshes)
        {
            if (!used.Contains(mesh.Id)) continue;
            var verts = MemoryMarshal.Cast<byte, float>(scene.Read(mesh.Vertices)).ToArray();
            var tris = MemoryMarshal.Cast<byte, int>(scene.Read(mesh.Triangles)).ToArray();
            var edges = NativeGeometryEdges.Build(scene, mesh);
            _meshes[mesh.Id] = new CachedMeshData(verts, mesh.Vertices.Stride / sizeof(float), tris, edges);
        }

        _emissionLines = BuildEmissionLines(scene);
        _cachedScene = scene;
        UploadCount++;
    }

    private static (Vector3 A, Vector3 B)[] BuildEmissionLines(NativeGeometryScene scene)
    {
        var origin = scene.Placements.First(p => p.PartId == "crystal").WorldBounds.CenterMm;
        var lines = new List<(Vector3, Vector3)>();
        foreach (var region in scene.EmissionRegions.EnumerateArray())
        {
            var kind = region.GetProperty("kind").GetString();
            if (kind is not ("disk" or "point")) continue;
            var c = ReadVec3(region.GetProperty("centerMm"));
            var center = new Vector3((float)(c[0] - origin.X), (float)(c[1] - origin.Y), (float)(c[2] - origin.Z));
            var n = ReadVec3(region.GetProperty("normal"));
            var normal = Vector3.Normalize(new((float)n[0], (float)n[1], (float)n[2]));
            var u = Vector3.Normalize(Vector3.Cross(normal, Math.Abs(normal.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
            var v = Vector3.Cross(normal, u);
            var radius = (float)region.GetProperty("radiusMm").GetDouble();
            if (kind == "disk")
            {
                const int sides = 96;
                Vector3 At(int i)
                {
                    float angle = (float)(2 * Math.PI * i / sides);
                    return center + radius * (MathF.Cos(angle) * u + MathF.Sin(angle) * v);
                }
                for (int i = 0; i < sides; i++) lines.Add((At(i), At(i + 1)));
            }
            float arm = kind == "point" ? 2f : radius * 0.4f;
            lines.Add((center - arm * u, center + arm * u));
            lines.Add((center - arm * v, center + arm * v));
        }
        return lines.ToArray();
    }

    private static double[] ReadVec3(JsonElement value) =>
        value.EnumerateArray().Select(component => component.GetDouble()).ToArray();

    private void EnsureBuffers(int width, int height)
    {
        if (_bufW == width && _bufH == height && _bitmap is not null) return;
        _bufW = width;
        _bufH = height;
        int count = checked(width * height);
        _colorBuf = new int[count];
        _depthBuf = new float[count];
        _bitmap?.Dispose();
        _bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
    }

    private void CopyBufferToBitmap()
    {
        if (_bitmap is null) return;
        var ptr = _bitmap.GetPixels();
        if (ptr == IntPtr.Zero || _colorBuf.Length == 0) return;
        Marshal.Copy(_colorBuf, 0, ptr, _colorBuf.Length);
    }

    private void PrepareParts(in NativeGeometryGlFrame frame)
    {
        _parts.Clear();
        _transparent.Clear();
        var back = new Vec3D(frame.Back.X, frame.Back.Y, frame.Back.Z);
        var eye = new Vec3D(frame.Eye.X, frame.Eye.Y, frame.Eye.Z);
        var foilCenter = _foilEnvelope?.WorldBounds.CenterMm - frame.OriginMm ?? Vec3D.Zero;
        var foilNormal = _foilEnvelope?.WorldTransform.TransformDirection(Vec3D.UnitZ) ?? Vec3D.Zero;
        double foilSide = (frame.Orthographic ? back : eye - foilCenter).Dot(foilNormal) >= 0 ? 1 : -1;
        foreach (var (placement, part) in _displayParts)
        {
            if (frame.Appearance.Paint(placement, part) is not { } paint) continue;
            var relative = placement.WorldTransform with
            {
                TranslationMm = placement.WorldTransform.TranslationMm - frame.OriginMm
            };
            var center = placement.LocalBounds.CenterMm;
            var position = relative.TransformPoint(center);
            double depth = position.Dot(back);
            var radii = placement.LocalBounds.SizeMm * 0.5;
            double reach = Math.Abs(relative.TransformDirection(Vec3D.UnitX).Dot(back)) * radii.X +
                           Math.Abs(relative.TransformDirection(Vec3D.UnitY).Dot(back)) * radii.Y +
                           Math.Abs(relative.TransformDirection(Vec3D.UnitZ).Dot(back)) * radii.Z;
            bool foil = part == NativeDisplayPart.Foil;
            var draw = new DrawPart(placement, part, paint, relative.ToRowVectorMatrix4x4(), depth - reach,
                foil ? foilCenter.Dot(back) : depth + reach,
                foil ? (position - foilCenter).Dot(foilNormal) * foilSide : 0);
            _parts.Add(draw);
            if (paint.Fill.A is > 0 and < 255) _transparent.Add(draw);
        }
    }

    private static int CompareBack(DrawPart a, DrawPart b)
    {
        int result = a.BackDepth.CompareTo(b.BackDepth);
        return result != 0 ? result : StringComparer.Ordinal.Compare(a.Placement.Id, b.Placement.Id);
    }

    private static int CompareFront(DrawPart a, DrawPart b)
    {
        int result = a.FrontDepth.CompareTo(b.FrontDepth);
        if (result == 0) result = a.FoilOrder.CompareTo(b.FoilOrder);
        return result != 0 ? result : StringComparer.Ordinal.Compare(a.Placement.Id, b.Placement.Id);
    }

    private void DrawGridAndAxes(SKCanvas canvas, in NativeGeometryGlFrame frame, double width, double height)
    {
        _linePaint ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Butt };
        var palette = frame.Appearance.Palette;
        var gridColor = palette.RenderGeometryColor(palette.GridFloorColor);
        var vp = frame.ViewProjection;

        var gridMat = Matrix4x4.CreateScale(frame.GridSpacing) * Matrix4x4.CreateTranslation(frame.GridCenter) * vp;
        _linePaint.StrokeWidth = 1.0f;
        for (int i = -GridExtent; i <= GridExtent; i++)
        {
            float distFade = 1.0f - SmoothStep(4.0f, 20.0f, MathF.Abs(i));
            byte alpha = (byte)Math.Clamp((int)Math.Round(gridColor.A * distFade), 0, 255);
            if (alpha == 0) continue;
            _linePaint.Color = new SKColor(gridColor.R, gridColor.G, gridColor.B, alpha);
            // Subdivide slightly so radial fade matches GL nicely without shader overhead.
            const int segs = 4;
            float span = (2f * GridExtent) / segs;
            for (int s = 0; s < segs; s++)
            {
                float u0 = -GridExtent + s * span;
                float u1 = u0 + span;
                float mid = (u0 + u1) * 0.5f;
                float rFade = 1.0f - SmoothStep(4.0f, 20.0f, MathF.Sqrt(i * i + mid * mid));
                byte segAlpha = (byte)Math.Clamp((int)Math.Round(gridColor.A * rFade), 0, 255);
                if (segAlpha == 0) continue;
                _linePaint.Color = new SKColor(gridColor.R, gridColor.G, gridColor.B, segAlpha);
                DrawClippedLine(canvas, new(i, u0, 0), new(i, u1, 0), gridMat, width, height, _linePaint);
                DrawClippedLine(canvas, new(u0, i, 0), new(u1, i, 0), gridMat, width, height, _linePaint);
            }
        }

        var origin = frame.OriginMm;
        var axisMat = Matrix4x4.CreateTranslation(-(float)origin.X, -(float)origin.Y, -(float)origin.Z) * vp;
        Vector3[] axes = [new(30, 0, 0), new(0, 30, 0), new(0, 0, 30)];
        for (int i = 0; i < 3; i++)
        {
            var c = palette.RenderGeometryColor(AxisColors[i]);
            _linePaint.Color = new SKColor(c.R, c.G, c.B, c.A);
            DrawClippedLine(canvas, Vector3.Zero, axes[i], axisMat, width, height, _linePaint);
        }
    }

    private static void DrawClippedLine(SKCanvas canvas, Vector3 a, Vector3 b, Matrix4x4 mat, double w, double h, SKPaint paint)
    {
        var ca = Vector4.Transform(new Vector4(a, 1), mat);
        var cb = Vector4.Transform(new Vector4(b, 1), mat);
        if (!ClipLineSixPlanes(ca, cb, out var p, out var q)) return;
        float x0 = (p.X / p.W + 1f) * 0.5f * (float)w;
        float y0 = (1f - p.Y / p.W) * 0.5f * (float)h;
        float x1 = (q.X / q.W + 1f) * 0.5f * (float)w;
        float y1 = (1f - q.Y / q.W) * 0.5f * (float)h;
        canvas.DrawLine(x0, y0, x1, y1, paint);
    }

    // cullMode: 0 = none, 1 = cull front (keep back), 2 = cull back (keep front)
    private int RasterizePart(in DrawPart part, in NativeGeometryGlFrame frame, Matrix4x4 vp, int width, int height,
        int shadingMode, int cullMode, bool depthWrite)
    {
        if (part.Placement.MeshId is not int meshId || !_meshes.TryGetValue(meshId, out var mesh)) return 0;
        var localToClip = part.LocalToWorld * vp;
        int effectiveMode = part.Paint.Flat ? 0 : shadingMode;
        var lamp = Vector3.Zero;
        var localView = Vector4.Zero;
        if (effectiveMode > 0)
        {
            var worldLamp = effectiveMode == 2
                ? NativeGeometryAppearance.ComputeSolidLampWorld(frame.Back)
                : LampWorld;
            lamp = Vector3.TransformNormal(worldLamp, Matrix4x4.Transpose(part.LocalToWorld));
            if (effectiveMode == 2)
            {
                float lampLen = lamp.Length();
                if (lampLen > 1e-6f) lamp /= lampLen;
                if (Matrix4x4.Invert(part.LocalToWorld, out var inverse))
                {
                    var view = frame.Orthographic
                        ? Vector3.TransformNormal(frame.Back, inverse)
                        : Vector3.Transform(frame.Eye, inverse);
                    localView = new Vector4(view, frame.Orthographic ? 0f : 1f);
                }
                else
                {
                    localView = new Vector4(lamp, 0f);
                }
            }
        }
        var fill = part.Paint.Fill;
        var verts = mesh.Vertices;
        var tris = mesh.Triangles;
        int stride = mesh.StrideFloats;
        int drawn = 0;

        for (int t = 0; t + 2 < tris.Length; t += 3)
        {
            int i0 = tris[t] * stride;
            int i1 = tris[t + 1] * stride;
            int i2 = tris[t + 2] * stride;

            var p0 = new Vector3(verts[i0], verts[i0 + 1], verts[i0 + 2]);
            var p1 = new Vector3(verts[i1], verts[i1 + 1], verts[i1 + 2]);
            var p2 = new Vector3(verts[i2], verts[i2 + 1], verts[i2 + 2]);

            var c0 = Vector4.Transform(new Vector4(p0, 1f), localToClip);
            var c1 = Vector4.Transform(new Vector4(p1, 1f), localToClip);
            var c2 = Vector4.Transform(new Vector4(p2, 1f), localToClip);

            // Fast trivial reject for entire triangle outside one clip plane.
            if (c0.W <= 0 && c1.W <= 0 && c2.W <= 0) continue;
            if (c0.Z < 0 && c1.Z < 0 && c2.Z < 0) continue;
            if (c0.Z > c0.W && c1.Z > c1.W && c2.Z > c2.W) continue;
            if (c0.X < -c0.W && c1.X < -c1.W && c2.X < -c2.W) continue;
            if (c0.X > c0.W && c1.X > c1.W && c2.X > c2.W) continue;
            if (c0.Y < -c0.W && c1.Y < -c1.W && c2.Y < -c2.W) continue;
            if (c0.Y > c0.W && c1.Y > c1.W && c2.Y > c2.W) continue;

            var n0 = new Vector3(verts[i0 + 3], verts[i0 + 4], verts[i0 + 5]);
            var n1 = new Vector3(verts[i1 + 3], verts[i1 + 4], verts[i1 + 5]);
            var n2 = new Vector3(verts[i2 + 3], verts[i2 + 4], verts[i2 + 5]);

            int count = ClipTriangleNearFar(
                new(c0, n0, p0), new(c1, n1, p1), new(c2, n2, p2), _clipBufA, _clipBufB);
            if (count < 3) continue;

            var v0 = _clipBufA[0];
            for (int f = 1; f + 1 < count; f++)
            {
                RasterizeScreenTriangle(in v0, in _clipBufA[f], in _clipBufA[f + 1], width, height,
                    fill, effectiveMode, lamp, localView, cullMode, depthWrite);
            }
            drawn++;
        }
        return drawn;
    }

    private void RasterizeScreenTriangle(
        in ClippedVertex v0, in ClippedVertex v1, in ClippedVertex v2,
        int width, int height, Color fill, int shadingMode, Vector3 lamp, Vector4 localView, int cullMode, bool depthWrite)
    {
        if (v0.Clip.W <= 0 || v1.Clip.W <= 0 || v2.Clip.W <= 0) return;

        float invW0 = 1f / v0.Clip.W, invW1 = 1f / v1.Clip.W, invW2 = 1f / v2.Clip.W;
        float ndcX0 = v0.Clip.X * invW0, ndcY0 = v0.Clip.Y * invW0, z0 = v0.Clip.Z * invW0;
        float ndcX1 = v1.Clip.X * invW1, ndcY1 = v1.Clip.Y * invW1, z1 = v1.Clip.Z * invW1;
        float ndcX2 = v2.Clip.X * invW2, ndcY2 = v2.Clip.Y * invW2, z2 = v2.Clip.Z * invW2;

        float sx0 = (ndcX0 + 1f) * 0.5f * width, sy0 = (1f - ndcY0) * 0.5f * height;
        float sx1 = (ndcX1 + 1f) * 0.5f * width, sy1 = (1f - ndcY1) * 0.5f * height;
        float sx2 = (ndcX2 + 1f) * 0.5f * width, sy2 = (1f - ndcY2) * 0.5f * height;

        // Area in screen space (Y down): negative area == CCW in GL NDC == front-facing.
        float area = (sx1 - sx0) * (sy2 - sy0) - (sy1 - sy0) * (sx2 - sx0);
        if (MathF.Abs(area) < 1e-6f) return;
        bool frontFacing = area < 0f;
        if (cullMode == 1 && frontFacing) return;
        if (cullMode == 2 && !frontFacing) return;

        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(sx0, MathF.Min(sx1, sx2))));
        int maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(sx0, MathF.Max(sx1, sx2))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(sy0, MathF.Min(sy1, sy2))));
        int maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(sy0, MathF.Max(sy1, sy2))));
        if (minX > maxX || minY > maxY) return;

        // Compute flat shade when unlit or vertex normals are identical; Solid shaded evaluates view-dependent highlight per pixel.
        bool uniformShade = shadingMode == 0 ||
                            (shadingMode == 1 &&
                             (v0.Normal - v1.Normal).LengthSquared() < 1e-6f &&
                             (v0.Normal - v2.Normal).LengthSquared() < 1e-6f);
        int flatPremul = 0;
        if (uniformShade)
        {
            float shade = shadingMode == 1 ? ComputeShade(v0.Normal, frontFacing, lamp) : 1f;
            flatPremul = ToPremulBgra(fill, shade);
        }

        float invArea = 1f / area;
        // Edge orientation flipped to positive inside for both CW and CCW.
        float sign = frontFacing ? -1f : 1f;
        float absInvArea = MathF.Abs(invArea);
        float a0 = (sy1 - sy2) * sign, b0 = (sx2 - sx1) * sign;
        float a1 = (sy2 - sy0) * sign, b1 = (sx0 - sx2) * sign;
        float a2 = (sy0 - sy1) * sign, b2 = (sx1 - sx0) * sign;
        bool opaque = fill.A == 255;

        for (int py = minY; py <= maxY; py++)
        {
            float fy = py + 0.5f;
            int row = py * width;
            for (int px = minX; px <= maxX; px++)
            {
                float fx = px + 0.5f;
                float e0 = (fx - sx1) * a0 + (fy - sy1) * b0;
                float e1 = (fx - sx2) * a1 + (fy - sy2) * b1;
                float e2 = (fx - sx0) * a2 + (fy - sy0) * b2;
                if (e0 < 0f || e1 < 0f || e2 < 0f) continue;

                float w0 = e0 * absInvArea;
                float w1 = e1 * absInvArea;
                float w2 = e2 * absInvArea;
                float z = w0 * z0 + w1 * z1 + w2 * z2;
                if (z < 0f || z > 1f) continue;

                int idx = row + px;
                if (opaque ? z >= _depthBuf[idx] : z > _depthBuf[idx]) continue;

                int src = flatPremul;
                if (!uniformShade)
                {
                    float p0w = w0 * invW0, p1w = w1 * invW1, p2w = w2 * invW2;
                    var n = v0.Normal * p0w + v1.Normal * p1w + v2.Normal * p2w;
                    if (shadingMode == 2)
                    {
                        float invWInterp = p0w + p1w + p2w;
                        var localPos = invWInterp > 1e-12f
                            ? (v0.LocalPos * p0w + v1.LocalPos * p1w + v2.LocalPos * p2w) / invWInterp
                            : v0.LocalPos;
                        src = ToSolidPremulBgra(fill, n, localPos, frontFacing, lamp, localView);
                    }
                    else
                    {
                        src = ToPremulBgra(fill, ComputeShade(n, frontFacing, lamp));
                    }
                }

                if (opaque)
                {
                    _colorBuf[idx] = src;
                    if (depthWrite) _depthBuf[idx] = z;
                }
                else
                {
                    _colorBuf[idx] = BlendPremul(src, _colorBuf[idx]);
                }
            }
        }
    }

    private static float ComputeShade(Vector3 localNormal, bool frontFacing, Vector3 lamp)
    {
        float lenSq = localNormal.LengthSquared();
        if (lenSq < 1e-12f) return 0.75f;
        var n = (frontFacing ? localNormal : -localNormal) / MathF.Sqrt(lenSq);
        return 0.64f + 0.31f * MathF.Max(0f, Vector3.Dot(n, lamp)) + 0.11f * MathF.Abs(n.Z);
    }

    private static int ToSolidPremulBgra(Color c, Vector3 localNormal, Vector3 localPos, bool frontFacing, Vector3 lamp, Vector4 localView)
    {
        float lenSq = localNormal.LengthSquared();
        var n = lenSq < 1e-12f
            ? Vector3.UnitZ
            : (frontFacing ? localNormal : -localNormal) / MathF.Sqrt(lenSq);
        float ndotl = MathF.Max(0f, Vector3.Dot(n, lamp));
        var toEye = new Vector3(localView.X, localView.Y, localView.Z) - localView.W * localPos;
        float toEyeLen = toEye.Length();
        var viewDir = toEyeLen > 1e-5f ? toEye / toEyeLen : Vector3.UnitZ;
        var halfSum = lamp + viewDir;
        float halfLen = halfSum.Length();
        float spec = 0f;
        if (ndotl > 0f && halfLen > 1e-5f)
            spec = 0.12f * MathF.Pow(MathF.Max(0f, Vector3.Dot(n, halfSum / halfLen)), 28f);
        float shade = 0.42f + 0.48f * ndotl + 0.10f * (0.5f + 0.5f * MathF.Abs(n.Z));
        float a = c.A / 255f;
        float rf = Math.Clamp((c.R / 255f) * shade + spec, 0f, 1f);
        float gf = Math.Clamp((c.G / 255f) * shade + spec, 0f, 1f);
        float bf = Math.Clamp((c.B / 255f) * shade + spec, 0f, 1f);
        byte r = (byte)Math.Clamp((int)Math.Round(rf * a * 255f), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(gf * a * 255f), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(bf * a * 255f), 0, 255);
        return unchecked((int)(((uint)c.A << 24) | ((uint)r << 16) | ((uint)g << 8) | b));
    }

    private static int ClipTriangleNearFar(
        in ClippedVertex a, in ClippedVertex b, in ClippedVertex c,
        ClippedVertex[] dst, ClippedVertex[] scratch)
    {
        dst[0] = a;
        dst[1] = b;
        dst[2] = c;
        int n = ClipPolyPlane(dst, 3, scratch, near: true);
        if (n < 3) return 0;
        return ClipPolyPlane(scratch, n, dst, near: false);
    }

    private static int ClipPolyPlane(ClippedVertex[] src, int count, ClippedVertex[] dst, bool near)
    {
        int outCount = 0;
        var prev = src[count - 1];
        float prevD = near ? prev.Clip.Z : prev.Clip.W - prev.Clip.Z;
        bool prevIn = prevD >= 0f;

        for (int i = 0; i < count; i++)
        {
            var curr = src[i];
            float currD = near ? curr.Clip.Z : curr.Clip.W - curr.Clip.Z;
            bool currIn = currD >= 0f;

            if (currIn != prevIn)
            {
                float t = prevD / (prevD - currD);
                if (outCount < dst.Length)
                    dst[outCount++] = new(
                        Vector4.Lerp(prev.Clip, curr.Clip, t),
                        Vector3.Lerp(prev.Normal, curr.Normal, t),
                        Vector3.Lerp(prev.LocalPos, curr.LocalPos, t));
            }
            if (currIn && outCount < dst.Length)
                dst[outCount++] = curr;

            prev = curr;
            prevD = currD;
            prevIn = currIn;
        }
        return outCount;
    }

    private (int Segments, int Highlight, int Hits, int Sources) RasterizeTrajectories(
        in GpuTrajectoryFrame view, EventDisplayColorSettings palette, Matrix4x4 vp, int width, int height, float scale)
    {
        GpuTrajectoryScene.EventSpans? single = null;
        if (!view.AllEvents && (view.DisplayEventId is not long selected ||
            !view.Paths.ByDisplayId.TryGetValue(selected, out single))) return default;

        var segmentsRange = single?.Segments ?? new TrajectoryDrawRange(0, view.Paths.Segments.Length);
        int mask = view.VisibleParticles;
        float trackOpacity = double.IsFinite(view.TrackOpacity) ? Math.Clamp((float)view.TrackOpacity, 0f, 1f) : 1f;
        int submittedSegments = 0;
        int highlight = 0;
        if (segmentsRange.Count > 0 && mask != 0 && trackOpacity > 0f)
        {
            Span<float> thick =
            [
                (float)palette.GammaTrackThickness, (float)palette.ElectronTrackThickness,
                (float)palette.PositronTrackThickness, (float)palette.AlphaTrackThickness
            ];
            Span<Color> colors =
            [
                palette.RenderColor(palette.GammaTrackColor),
                palette.RenderColor(palette.ElectronTrackColor),
                palette.RenderColor(palette.PositronTrackColor),
                palette.RenderColor(palette.AlphaTrackColor)
            ];
            var bg = palette.BackgroundColor;
            var outline = bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114 > 130 ? Colors.Black : Colors.White;

            var all = view.Paths.Segments.AsSpan(segmentsRange.Start, segmentsRange.Count);
            for (int i = 0; i < all.Length; i++)
            {
                ref readonly var seg = ref all[i];
                int flags = (int)seg.ParticleFlags;
                int kind = flags % 4;
                if ((mask & (1 << kind)) == 0 || (view.InteractingOnly && flags >= 4)) continue;
                RasterizeCapsuleSegment(seg.Start, seg.End, vp, width, height, thick[kind] * scale, colors[kind],
                    collapseThreshold: 0.35f * scale, depthBias: 1e-4f, opacity: trackOpacity);
            }
            submittedSegments = segmentsRange.Count;

            if (single is not null && view.HighlightTrackId is int track &&
                single.Tracks.TryGetValue(track, out var span) &&
                (mask & (1 << ((int)view.Paths.Segments[span.Start].ParticleFlags % 4))) != 0)
            {
                var hSegs = view.Paths.Segments.AsSpan(span.Start, span.Count);
                for (int i = 0; i < hSegs.Length; i++)
                {
                    ref readonly var seg = ref hSegs[i];
                    int flags = (int)seg.ParticleFlags;
                    int kind = flags % 4;
                    if (view.InteractingOnly && flags >= 4) continue;
                    RasterizeCapsuleSegment(seg.Start, seg.End, vp, width, height, (thick[kind] + 5.5f) * scale, outline,
                        collapseThreshold: 0.35f * scale, depthBias: 1.5e-4f, opacity: trackOpacity);
                }
                for (int i = 0; i < hSegs.Length; i++)
                {
                    ref readonly var seg = ref hSegs[i];
                    int flags = (int)seg.ParticleFlags;
                    int kind = flags % 4;
                    if (view.InteractingOnly && flags >= 4) continue;
                    RasterizeCapsuleSegment(seg.Start, seg.End, vp, width, height, (thick[kind] + 2.5f) * scale, colors[kind],
                        collapseThreshold: 0.35f * scale, depthBias: 2e-4f, opacity: trackOpacity);
                }
                highlight = span.Count;
            }
        }

        var (hits, sources) = RasterizeMarkers(view, single, palette, vp, width, height, scale);
        return (submittedSegments, highlight, hits, sources);
    }

    private (int Hits, int Sources) RasterizeMarkers(
        GpuTrajectoryFrame view, GpuTrajectoryScene.EventSpans? single,
        EventDisplayColorSettings palette, Matrix4x4 vp, int width, int height, float scale)
    {
        _hitCells.Clear();
        _sourceCells.Clear();

        void Collect(GpuTrajectoryScene.EventSpans evt)
        {
            if (view.InteractingOnly && !evt.Event.HasDetectorInteraction) return;
            if (view.ShowHits && view.VisibleParticles != 0)
                foreach (var hit in view.Paths.Hits.AsSpan(evt.Hits.Start, evt.Hits.Count))
                {
                    if ((view.VisibleParticles & (1 << (int)hit.Kind)) == 0 ||
                        !ProjectCell(hit.Position, vp, width / (scale * 6.0), height / (scale * 6.0), out var point, out long cell))
                        continue;
                    if (!_hitCells.TryGetValue(cell, out var prev) || hit.DepositKeV > prev.DepositKeV)
                        _hitCells[cell] = (point, hit.DepositKeV);
                }
            if (view.ShowSourcePoints)
                foreach (var source in view.Paths.Sources.AsSpan(evt.Sources.Start, evt.Sources.Count))
                    if (ProjectCell(source, vp, width / (scale * 4.0), height / (scale * 4.0), out var point, out long cell))
                        _sourceCells.TryAdd(cell, point);
        }

        if (view.ShowHits && view.VisibleParticles != 0 || view.ShowSourcePoints)
        {
            if (single is not null) Collect(single);
            else foreach (var evt in view.Paths.Events) Collect(evt);
        }

        var hitColor = palette.RenderColor(palette.HitMarkerColor);
        foreach (var hit in _hitCells.Values)
        {
            float rLog = (float)Math.Clamp(3.0 + Math.Sqrt(hit.DepositKeV) * 0.20, 3.0, 10.0);
            bool major = hit.DepositKeV >= 15.0;
            RasterizeMarker(hit.Clip, width, height, scale, rLog, major ? 2.5f : 1.8f, major ? 1.5f : 1.2f,
                source: false, hitColor);
        }

        var sourceColor = palette.RenderColor(palette.SourcePointColor);
        foreach (var source in _sourceCells.Values)
            RasterizeMarker(source, width, height, scale, 3f, 2.5f, 1.2f, source: true, sourceColor);

        return (_hitCells.Count, _sourceCells.Count);
    }

    private void RasterizeMarker(
        Vector4 clipCenter, int width, int height, float scale,
        float radiusLog, float ringGapLog, float ringWidthLog, bool source, Color ink)
    {
        if (clipCenter.W <= 0 || !float.IsFinite(clipCenter.W)) return;
        float cx = (clipCenter.X / clipCenter.W + 1f) * 0.5f * width;
        float cy = (1f - clipCenter.Y / clipCenter.W) * 0.5f * height;
        float cz = Math.Clamp(clipCenter.Z / clipCenter.W - 2e-4f, 0f, 1f);
        float extentLog = radiusLog + ringGapLog + ringWidthLog * 0.5f + 1f / scale;
        float extentPx = extentLog * scale;

        int minX = Math.Max(0, (int)MathF.Floor(cx - extentPx));
        int maxX = Math.Min(width - 1, (int)MathF.Ceiling(cx + extentPx));
        int minY = Math.Max(0, (int)MathF.Floor(cy - extentPx));
        int maxY = Math.Min(height - 1, (int)MathF.Ceiling(cy + extentPx));
        float feather = 0.5f / scale;
        float halfRing = ringWidthLog * 0.5f;
        float ringScale = (source ? 200f : ringWidthLog > 1.4f ? 220f : 180f) / 255f;

        for (int py = minY; py <= maxY; py++)
        {
            float dy = (py + 0.5f - cy) / scale;
            int row = py * width;
            for (int px = minX; px <= maxX; px++)
            {
                int idx = row + px;
                if (cz > _depthBuf[idx]) continue;
                float dx = (px + 0.5f - cx) / scale;
                float r = MathF.Sqrt(dx * dx + dy * dy);
                float fillCov = 1f - SmoothStep(radiusLog - feather, radiusLog + feather, r);
                float ringCov = 1f - SmoothStep(halfRing - feather, halfRing + feather, MathF.Abs(r - radiusLog - ringGapLog));
                float alpha = MathF.Max(fillCov, ringCov * ringScale);
                if (source)
                {
                    float ax = MathF.Abs(dx), ay = MathF.Abs(dy);
                    float crossDist = MathF.Max(MathF.Min(ax, ay) - 0.6f, MathF.Max(ax, ay) - 4.5f);
                    alpha = MathF.Max(alpha, 1f - SmoothStep(-feather, feather, crossDist));
                }
                if (alpha <= 0.001f) continue;
                _colorBuf[idx] = BlendPremul(ToPremulBgra(ink, 1f, alpha), _colorBuf[idx]);
            }
        }
    }

    private int RasterizeContours(in NativeGeometryGlFrame frame, Matrix4x4 vp, int width, int height, float scale)
    {
        int edges = 0;
        bool showCreases = frame.Appearance.Style is NativeGeometryStyle.Wireframe or NativeGeometryStyle.SolidShaded;
        foreach (var part in _parts)
        {
            if (part.Placement.MeshId is not int id || !_meshes.TryGetValue(id, out var mesh) || mesh.Edges.Length == 0)
                continue;
            var localToClip = part.LocalToWorld * vp;
            if (!Matrix4x4.Invert(part.LocalToWorld, out var inverse)) continue;
            var view = frame.Orthographic
                ? Vector3.TransformNormal(frame.Back, inverse)
                : Vector3.Transform(frame.Eye, inverse);
            float viewW = frame.Orthographic ? 0f : 1f;
            float thickness = (float)((part.Part == NativeDisplayPart.Crystal
                ? frame.Appearance.Palette.CrystalOutlineThickness
                : 1.0) * scale);
            var edgeColor = part.Paint.Edge;

            for (int i = 0; i < mesh.Edges.Length; i++)
            {
                ref readonly var edge = ref mesh.Edges[i];
                var towardEye = view - viewW * ((edge.A + edge.B) * 0.5f);
                float f1 = Vector3.Dot(towardEye, edge.First);
                float f2 = Vector3.Dot(towardEye, edge.Second);
                bool silhouette = (f1 > 0f) != (f2 > 0f);
                bool crease = edge.Feature > 0.5f && showCreases && MathF.Max(f1, f2) > 0f;
                if (!silhouette && !crease) continue;
                RasterizeCapsuleSegment(edge.A, edge.B, localToClip, width, height, thickness, edgeColor,
                    depthBias: 1.2e-4f);
            }
            edges += mesh.Edges.Length;
        }
        return edges;
    }

    private void RasterizeCapsuleSegment(
        Vector3 a, Vector3 b, Matrix4x4 toClip, int width, int height,
        float thicknessPx, Color ink, float collapseThreshold = 0f, float depthBias = 0f, float opacity = 1f)
    {
        var ca = Vector4.Transform(new Vector4(a, 1f), toClip);
        var cb = Vector4.Transform(new Vector4(b, 1f), toClip);
        if (!ClipLineSixPlanes(ca, cb, out var p, out var q)) return;
        if (MathF.Min(p.W, q.W) <= 0f) return;

        float x0 = (p.X / p.W + 1f) * 0.5f * width, y0 = (1f - p.Y / p.W) * 0.5f * height, z0 = p.Z / p.W;
        float x1 = (q.X / q.W + 1f) * 0.5f * width, y1 = (1f - q.Y / q.W) * 0.5f * height, z1 = q.Z / q.W;
        float dx = x1 - x0, dy = y1 - y0;
        float spanSq = dx * dx + dy * dy;
        float span = MathF.Sqrt(spanSq);
        if (!float.IsFinite(span)) return;
        if (collapseThreshold > 0f && span < collapseThreshold)
        {
            if (z0 <= z1) { x1 = x0; y1 = y0; z1 = z0; }
            else { x0 = x1; y0 = y1; z0 = z1; }
            dx = dy = span = spanSq = 0f;
        }

        float radius = thicknessPx * 0.5f;
        float extent = radius + 0.75f;
        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, x1) - extent));
        int maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(x0, x1) + extent));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, y1) - extent));
        int maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(y0, y1) + extent));
        if (minX > maxX || minY > maxY) return;

        float loEdge = radius - 0.5f, hiEdge = radius + 0.5f;
        for (int py = minY; py <= maxY; py++)
        {
            float fy = py + 0.5f;
            int row = py * width;
            for (int px = minX; px <= maxX; px++)
            {
                float fx = px + 0.5f;
                float t = spanSq > 1e-6f ? Math.Clamp(((fx - x0) * dx + (fy - y0) * dy) / spanSq, 0f, 1f) : 0f;
                float cx = x0 + dx * t;
                float cy = y0 + dy * t;
                float dist = MathF.Sqrt((fx - cx) * (fx - cx) + (fy - cy) * (fy - cy));
                if (dist >= hiEdge) continue;
                float z = Math.Clamp(z0 + (z1 - z0) * t - depthBias, 0f, 1f);
                int idx = row + px;
                if (z > _depthBuf[idx]) continue;
                float alpha = (1f - SmoothStep(loEdge, hiEdge, dist)) * opacity;
                if (alpha <= 0.001f) continue;
                _colorBuf[idx] = BlendPremul(ToPremulBgra(ink, 1f, alpha), _colorBuf[idx]);
            }
        }
    }

    private static bool ClipLineSixPlanes(Vector4 a, Vector4 b, out Vector4 p, out Vector4 q)
    {
        p = q = default;
        if (!IsFinite(a) || !IsFinite(b)) return false;
        float lo = 0f, hi = 1f;
        if (!ClipPlane(a.W + a.X, b.W + b.X, ref lo, ref hi) ||
            !ClipPlane(a.W - a.X, b.W - b.X, ref lo, ref hi) ||
            !ClipPlane(a.W + a.Y, b.W + b.Y, ref lo, ref hi) ||
            !ClipPlane(a.W - a.Y, b.W - b.Y, ref lo, ref hi) ||
            !ClipPlane(a.Z, b.Z, ref lo, ref hi) ||
            !ClipPlane(a.W - a.Z, b.W - b.Z, ref lo, ref hi))
            return false;
        p = Vector4.Lerp(a, b, lo);
        q = Vector4.Lerp(a, b, hi);
        return true;
    }

    private static bool ClipPlane(float a, float b, ref float lo, ref float hi)
    {
        if (a < 0f && b < 0f) return false;
        if (a < 0f) lo = MathF.Max(lo, a / (a - b));
        else if (b < 0f) hi = MathF.Min(hi, a / (a - b));
        return lo <= hi;
    }

    private static bool ProjectCell(Vector3 position, Matrix4x4 matrix, double cellsX, double cellsY,
        out Vector4 clip, out long cell)
    {
        clip = Vector4.Transform(new Vector4(position, 1f), matrix);
        cell = 0;
        if (!float.IsFinite(clip.W) || clip.W <= 0f ||
            !(MathF.Abs(clip.X) <= clip.W && MathF.Abs(clip.Y) <= clip.W && clip.Z >= 0f && clip.Z <= clip.W))
            return false;
        int x = (int)((clip.X / clip.W + 1f) * 0.5f * cellsX);
        int y = (int)((1f - clip.Y / clip.W) * 0.5f * cellsY);
        cell = ((long)x << 32) | (uint)y;
        return true;
    }

    private static bool IsFinite(Vector4 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);

    private static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / MathF.Max(1e-6f, e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static int ToPremulBgra(Color c, float shade, float alphaScale = 1f)
    {
        float a = Math.Clamp((c.A / 255f) * alphaScale, 0f, 1f);
        byte r = (byte)Math.Clamp((int)Math.Round(c.R * shade * a), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(c.G * shade * a), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(c.B * shade * a), 0, 255);
        byte ab = (byte)Math.Clamp((int)Math.Round(a * 255f), 0, 255);
        return unchecked((int)(((uint)ab << 24) | ((uint)r << 16) | ((uint)g << 8) | b));
    }

    private static int BlendPremul(int srcInt, int dstInt)
    {
        uint src = unchecked((uint)srcInt);
        uint dst = unchecked((uint)dstInt);
        uint sa = src >> 24;
        if (sa == 0) return dstInt;
        if (sa == 255) return srcInt;
        uint inv = 255 - sa;
        uint da = dst >> 24;
        uint sr = (src >> 16) & 0xFF, sg = (src >> 8) & 0xFF, sb = src & 0xFF;
        uint dr = (dst >> 16) & 0xFF, dg = (dst >> 8) & 0xFF, db = dst & 0xFF;
        uint oa = sa + ((da * inv + 127) / 255);
        uint or = sr + ((dr * inv + 127) / 255);
        uint og = sg + ((dg * inv + 127) / 255);
        uint ob = sb + ((db * inv + 127) / 255);
        return unchecked((int)((Math.Min(255u, oa) << 24) | (Math.Min(255u, or) << 16) | (Math.Min(255u, og) << 8) | Math.Min(255u, ob)));
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _bitmap?.Dispose();
            _bitmap = null;
            _linePaint?.Dispose();
            _linePaint = null;
            _meshes.Clear();
            _cachedScene = null;
        }
    }
}
