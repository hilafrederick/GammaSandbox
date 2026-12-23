using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using static Avalonia.OpenGL.GlConsts;

namespace GammaSandbox.Views;

internal readonly record struct NativeGeometryFrameToken(
    NativeGeometryScene Scene, long SceneGeneration, long HostGeneration);

internal readonly record struct NativeGeometryGlFrame(NativeGeometryScene Scene, Vec3D OriginMm,
    Matrix4x4 ViewProjection, Vector3 Eye, Vector3 Back, bool Orthographic, Vector3 GridCenter,
    float GridSpacing, Color Background, NativeGeometryAppearance Appearance, bool ShowGrid,
    GpuTrajectoryFrame? Trajectories, NativeGeometryFrameToken Token = default);

internal readonly record struct NativeGeometryGlFrameInfo(int Width, int Height, double Scale, int DepthBits, int Triangles,
    string Renderer, int ContourEdges, int SubmittedSegments, int HighlightSegments, int HitMarkers, int SourceMarkers,
    double CpuRenderMs);

internal readonly record struct NativeGeometryVerificationPath(Vec3D StartMm, Vec3D EndMm, Color Color);

internal sealed unsafe partial class NativeGeometryGlSurface(
    Func<NativeGeometryGlFrame?> getFrame, Action<NativeGeometryFrameToken> ready, Action<string> onFailure, Action onLoss) : OpenGlControlBase
{
    private const int DepthBits = 0x0D56;
    private const int ScissorTest = 0x0C11;
    private const int CullFace = 0x0B44;
    private const int Blend = 0x0BE2;
    private const int SrcAlpha = 0x0302;
    private const int OneMinusSrcAlpha = 0x0303;
    private const int ShadingLanguageVersion = 0x8B8C;
    private const int UnsignedInt = 0x1405;
    private const int UnsignedByte = 0x1401;
    private const int ElementArrayBuffer = 0x8893;
    private const int Lines = 0x0001;
    private const int TriangleStrip = 0x0005;
    private const int Front = 0x0404;
    private const int Back = 0x0405;
    private const int LessOrEqual = 0x0203;

    // Avalonia supplies the core binding. Resolve only these additional GLES entry points.
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void SetColor(int location, float r, float g, float b, float a);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void SetBlend(int srcRgb, int dstRgb, int srcAlpha, int dstAlpha);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ReadPixels(int x, int y, int width, int height, int format, int type, void* pixels);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void AttributeDivisor(int index, int divisor);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DrawInstanced(int mode, int first, int count, int instances);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void SetCullFace(int mode);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DisableAttribute(int index);

    private static readonly float[] AxisVertices = [0, 0, 0, 30, 0, 0, 0, 0, 0, 0, 30, 0, 0, 0, 0, 0, 0, 30];
    private static readonly Color[] AxisColors = [Color.FromRgb(248, 93, 94), Color.FromRgb(73, 222, 128), Color.FromRgb(95, 182, 255)];
    private const int GridExtent = 20;
    private static readonly float[] GridVertices = MakeGrid();

    private readonly Dictionary<int, MeshBuffers> _meshes = new();
    private readonly List<DrawPart> _parts = [];
    private readonly List<DrawPart> _transparent = [];
    private (NativeGeometryPlacement Placement, NativeDisplayPart Part)[] _displayParts = [];
    private NativeGeometryPlacement? _foilEnvelope;
    private NativeGeometryScene? _uploadedScene;
    private int _program, _vao, _axes, _grid, _markers, _markerCount, _matrixUniform, _colorUniform, _lightUniform, _viewUniform, _modeUniform;
    private int _edgeProgram, _edgeVao, _edgeMatrix, _edgeColor, _edgeView, _edgePixels;
    private bool _failed;
    private SetColor? _setColor;
    private SetBlend? _blend;
    private AttributeDivisor? _attributeDivisor;
    private DrawInstanced? _drawInstanced;
    private SetCullFace? _cullFace;
    private DisableAttribute? _disableAttribute;
    private Action<NativeGeometryGlFrameInfo, byte[]>? _capture;
    private NativeGeometryVerificationPath[]? _verificationPaths;
    private readonly record struct MeshBuffers(int Vertices, int Indices, int Edges, int Stride, int IndexCount, int EdgeCount);
    private readonly record struct DrawPart(NativeGeometryPlacement Placement, NativeDisplayPart Part, NativePartPaint Paint,
        Matrix4x4 LocalToWorld, double BackDepth, double FrontDepth, double FoilOrder);

    private const string VertexShader = """
        #version 300 es
        layout(location = 0) in vec3 position;
        layout(location = 1) in vec3 normal;
        uniform mat4 localToClip;
        out vec3 localNormal;
        out vec3 localPosition;
        out vec2 gridPosition;
        void main() {
            gl_Position = localToClip * vec4(position, 1.0);
            localNormal = normal;
            localPosition = position;
            gridPosition = position.xy;
        }
        """;
    private const string FragmentShader = """
        #version 300 es
        precision highp float;
        uniform vec4 color;
        uniform vec4 lamp;
        uniform vec4 localView;
        uniform vec4 mode;
        in vec3 localNormal;
        in vec3 localPosition;
        in vec2 gridPosition;
        out vec4 fragment;
        void main() {
            float alpha = color.a;
            if (mode.y > 0.5) alpha *= 1.0 - smoothstep(4.0, 20.0, length(gridPosition));
            if (mode.x > 1.5) {
                vec3 n = normalize(gl_FrontFacing ? localNormal : -localNormal);
                float ndotl = max(0.0, dot(n, lamp.xyz));
                vec3 toEye = localView.xyz - localView.w * localPosition;
                float toEyeLen = length(toEye);
                vec3 viewDir = toEyeLen > 1e-5 ? toEye / toEyeLen : vec3(0.0, 0.0, 1.0);
                vec3 halfSum = lamp.xyz + viewDir;
                float halfLen = length(halfSum);
                float spec = 0.0;
                if (ndotl > 0.0 && halfLen > 1e-5) {
                    spec = 0.12 * pow(max(0.0, dot(n, halfSum / halfLen)), 28.0);
                }
                float shade = 0.42 + 0.48 * ndotl + 0.10 * (0.5 + 0.5 * abs(n.z));
                fragment = vec4(clamp(color.rgb * shade + vec3(spec), 0.0, 1.0), alpha);
                return;
            }
            float shade = 1.0;
            if (mode.x > 0.5) {
                vec3 n = normalize(gl_FrontFacing ? localNormal : -localNormal);
                shade = 0.64 + 0.31 * max(0.0, dot(n, lamp.xyz)) + 0.11 * abs(n.z);
            }
            fragment = vec4(color.rgb * shade, alpha);
        }
        """;

    private const string EdgeVertexShader = """
        #version 300 es
        layout(location = 0) in vec3 start;
        layout(location = 1) in vec3 end;
        layout(location = 2) in vec3 firstNormal;
        layout(location = 3) in vec3 secondNormal;
        layout(location = 4) in float feature;
        uniform mat4 localToClip;
        uniform vec4 localView;
        uniform vec4 pixels;
        void main() {
            vec3 towardEye = localView.xyz - localView.w * (start + end) * 0.5;
            float first = dot(towardEye, firstNormal);
            float second = dot(towardEye, secondNormal);
            bool silhouette = (first > 0.0) != (second > 0.0);
            bool crease = feature > 0.5 && pixels.w > 0.0 && max(first, second) > 0.0;
            vec4 a = localToClip * vec4(start, 1.0);
            vec4 b = localToClip * vec4(end, 1.0);
            float az = a.z + a.w;
            float bz = b.z + b.w;
            if ((!silhouette && !crease) || max(az, bz) <= 0.0) {
                gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                return;
            }
            if (az < 0.0) a = mix(a, b, az / (az - bz));
            if (bz < 0.0) b = mix(b, a, bz / (bz - max(az, 0.0)));
            vec2 span = (b.xy / b.w - a.xy / a.w) * pixels.xy;
            vec2 perpendicular = vec2(-span.y, span.x) / max(length(span), 0.001);
            vec4 p = (gl_VertexID >= 2) ? b : a;
            float side = (gl_VertexID % 2 == 0) ? -1.0 : 1.0;
            p.xy += side * pixels.z * perpendicular / pixels.xy * p.w;
            gl_Position = p;
        }
        """;
    private const string EdgeFragmentShader = """
        #version 300 es
        precision highp float;
        uniform vec4 color;
        out vec4 fragment;
        void main() { fragment = color; }
        """;

    internal int UploadCount { get; private set; }
    internal int InitCount { get; private set; }
    internal int DeinitCount { get; private set; }
    internal int FrameCount { get; private set; }
    internal event Action<NativeGeometryGlFrameInfo>? FrameRendered;

    internal void CaptureNextFrame(Action<NativeGeometryGlFrameInfo, byte[]> capture,
        NativeGeometryVerificationPath[]? verificationPaths = null)
    {
        _capture = capture;
        _verificationPaths = verificationPaths;
        RequestNextFrameRendering();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        InitCount++;
        _failed = false;
        try
        {
            string glInfo = $"Context {GlVersion}, GL {gl.Version}, renderer {gl.Renderer}, " +
                $"driver GLSL {gl.GetString(ShadingLanguageVersion)}";
            GpuViewportPreference.RecordGlInfo(glInfo);
            GpuViewportPreference.Log(glInfo);
            if (string.Equals(Environment.GetEnvironmentVariable("GS_3D_TEST_FAIL_SHADER"), "1", StringComparison.Ordinal))
                throw new InvalidOperationException("Simulated unsupported shader compile failure (GS_3D_TEST_FAIL_SHADER=1).");
            if (GlVersion.Type != GlProfileType.OpenGLES || GlVersion.Major < 3)
                throw new NotSupportedException("OpenGL ES 3.0 is required for the ANGLE viewport.");
            _setColor = Resolve<SetColor>(gl, "glUniform4f");
            _blend = Resolve<SetBlend>(gl, "glBlendFuncSeparate");
            _attributeDivisor = Resolve<AttributeDivisor>(gl, "glVertexAttribDivisor");
            _drawInstanced = Resolve<DrawInstanced>(gl, "glDrawArraysInstanced");
            _cullFace = Resolve<SetCullFace>(gl, "glCullFace");
            _disableAttribute = Resolve<DisableAttribute>(gl, "glDisableVertexAttribArray");
            _program = MakeProgram(gl, VertexShader, FragmentShader);
            _edgeProgram = MakeProgram(gl, EdgeVertexShader, EdgeFragmentShader);
            _matrixUniform = gl.GetUniformLocationString(_program, "localToClip");
            _colorUniform = gl.GetUniformLocationString(_program, "color");
            _lightUniform = gl.GetUniformLocationString(_program, "lamp");
            _viewUniform = gl.GetUniformLocationString(_program, "localView");
            _modeUniform = gl.GetUniformLocationString(_program, "mode");
            _edgeMatrix = gl.GetUniformLocationString(_edgeProgram, "localToClip");
            _edgeColor = gl.GetUniformLocationString(_edgeProgram, "color");
            _edgeView = gl.GetUniformLocationString(_edgeProgram, "localView");
            _edgePixels = gl.GetUniformLocationString(_edgeProgram, "pixels");
            _vao = gl.GenVertexArray();
            _edgeVao = gl.GenVertexArray();
            _axes = gl.GenBuffer();
            _grid = gl.GenBuffer();
            InitTrajectoryBuffers(gl);
            Upload(gl, GL_ARRAY_BUFFER, _axes, MemoryMarshal.AsBytes(AxisVertices.AsSpan()));
            Upload(gl, GL_ARRAY_BUFFER, _grid, MemoryMarshal.AsBytes(GridVertices.AsSpan()));
            CheckError(gl);
            GpuViewportPreference.Log("Compiled GLSL ES 300 surface and contour shaders.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            Release(gl);
            Fail(ex.Message);
        }
    }

    private static int MakeProgram(GlInterface gl, string vertex, string fragment)
    {
        int program = gl.CreateProgram();
        try
        {
            AttachShader(gl, program, GL_VERTEX_SHADER, vertex);
            AttachShader(gl, program, GL_FRAGMENT_SHADER, fragment);
            if (gl.LinkProgramAndGetError(program) is { } error)
                throw new InvalidOperationException($"GLSL ES 300 link error: {error}");
            return program;
        }
        catch
        {
            gl.DeleteProgram(program);
            throw;
        }
    }

    private static void AttachShader(GlInterface gl, int program, int type, string source)
    {
        int shader = gl.CreateShader(type);
        try
        {
            if (gl.CompileShaderAndGetError(shader, source) is { } error)
                throw new InvalidOperationException($"GLSL ES 300 shader 0x{type:X} compile error: {error}");
            gl.AttachShader(program, shader);
        }
        finally { gl.DeleteShader(shader); }
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_failed || !IsEffectivelyVisible || getFrame() is not { } frame) return;
        long renderStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int width = Math.Max(1, (int)(Bounds.Width * scale)), height = Math.Max(1, (int)(Bounds.Height * scale));
        try
        {
            gl.BindFramebuffer(GL_FRAMEBUFFER, fb);
            if (gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
                throw new InvalidOperationException("Avalonia supplied an incomplete OpenGL framebuffer.");
            gl.GetIntegerv(DepthBits, out int depth);
            if (depth == 0)
                throw new InvalidOperationException("Avalonia supplied an OpenGL framebuffer without depth.");

            gl.BindVertexArray(_vao);
            UploadScene(gl, frame.Scene);
            gl.Viewport(0, 0, width, height);
            gl.Disable(ScissorTest);
            gl.Disable(Blend);
            gl.Disable(CullFace);
            gl.Enable(GL_DEPTH_TEST);
            gl.DepthFunc(GL_LESS);
            gl.DepthMask(1);
            gl.ClearDepth(1);
            gl.ClearColor(frame.Background.R / 255f, frame.Background.G / 255f, frame.Background.B / 255f, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
            gl.UseProgram(_program);

            var clip = ViewportCamera.OpenGlClip(frame.ViewProjection);
            PrepareParts(frame);
            gl.Enable(Blend);
            _blend!(SrcAlpha, OneMinusSrcAlpha, 1, OneMinusSrcAlpha);
            gl.DepthMask(0);
            if (frame.ShowGrid) DrawGrid(gl, frame, clip);
            gl.DepthMask(1);
            gl.Disable(Blend);
            bool wireframe = frame.Appearance.Style == NativeGeometryStyle.Wireframe;
            int triangles = 0;
            TrajectoryDrawCounts trajectories = default;
            UploadTrajectoryScene(gl, frame.Trajectories?.Paths);
            if (!wireframe)
            {
                int shadingMode = frame.Appearance.Style switch
                {
                    NativeGeometryStyle.Lit => 1,
                    NativeGeometryStyle.SolidShaded => 2,
                    _ => 0
                };
                foreach (var part in _parts)
                    if (part.Paint.Fill.A == 255) triangles += DrawPartMesh(gl, frame, part, clip, shadingMode);

                gl.Enable(Blend);
                gl.Enable(CullFace);
                gl.DepthMask(0);
                // Render far-facing surfaces first. The space between these passes is
                // also where the diagnostic paths and the event pass belong.
                triangles += DrawTransparent(gl, frame, clip, shadingMode, backFaces: true);
                if (_verificationPaths is { Length: > 0 } paths)
                {
                    gl.Disable(CullFace);
                    DrawVerificationPaths(gl, frame.OriginMm, clip, paths);
                    gl.Enable(CullFace);
                }
                gl.Disable(CullFace);
                trajectories = DrawTrajectories(gl, frame, clip, width, height, scale);
                gl.Enable(CullFace);
                gl.UseProgram(_program);
                gl.BindVertexArray(_vao);
                triangles += DrawTransparent(gl, frame, clip, shadingMode, backFaces: false);
                gl.Disable(CullFace);
            }
            else
            {
                gl.DepthMask(0);
                gl.Enable(Blend);
                trajectories = DrawTrajectories(gl, frame, clip, width, height, scale);
            }

            gl.Enable(Blend);
            gl.DepthMask(0);
            gl.DepthFunc(LessOrEqual);
            int edges = DrawContours(gl, frame, clip, width, height, scale);
            gl.UseProgram(_program);
            gl.BindVertexArray(_vao);
            if (frame.Appearance.Source && _markerCount > 0)
            {
                SetDrawColor(frame.Appearance.Palette.RenderGeometryColor(frame.Appearance.Palette.SourceActiveColor));
                BindLines(gl, _markers, clip);
                gl.DrawArrays(Lines, 0, _markerCount);
            }
            gl.DepthMask(1);
            gl.Disable(Blend);
            gl.UseProgram(0);
            gl.BindVertexArray(0);
            CheckError(gl);

            var info = new NativeGeometryGlFrameInfo(width, height, scale, depth, triangles, gl.Renderer ?? "unknown", edges,
                trajectories.Segments, trajectories.Highlight, trajectories.Hits, trajectories.Sources,
                System.Diagnostics.Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds);
            if (_capture is { } capture)
            {
                _capture = null;
                _verificationPaths = null;
                var pixels = new byte[checked(width * height * 4)];
                var read = Resolve<ReadPixels>(gl, "glReadPixels");
                fixed (byte* data = pixels) read(0, 0, width, height, GL_RGBA, UnsignedByte, data);
                CheckError(gl);
                capture(info, pixels);
            }
            FrameCount++;
            FrameRendered?.Invoke(info);
            ready(frame.Token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            Release(gl);
            Fail(ex.Message);
        }
    }

    private void UploadScene(GlInterface gl, NativeGeometryScene scene)
    {
        if (ReferenceEquals(scene, _uploadedScene)) return;
        ReleaseMeshes(gl);
        var used = new HashSet<int>();
        _displayParts = scene.Placements.Select(p => (Placement: p, Part: NativeGeometryAppearance.Classify(p)))
            .Where(item => item.Part != NativeDisplayPart.Hidden).ToArray();
        var foilParent = _displayParts.FirstOrDefault(item => item.Part == NativeDisplayPart.Foil).Placement?.ParentId;
        _foilEnvelope = foilParent is null ? null : scene.Placements.First(p => p.Id == foilParent);
        foreach (var (placement, _) in _displayParts)
            if (placement.MeshId is int id) used.Add(id);
        foreach (var mesh in scene.Meshes)
        {
            if (!used.Contains(mesh.Id)) continue;
            var edges = NativeGeometryEdges.Build(scene, mesh);
            var buffers = new MeshBuffers(gl.GenBuffer(), gl.GenBuffer(), gl.GenBuffer(),
                mesh.Vertices.Stride, mesh.Triangles.Count * 3, edges.Length);
            _meshes.Add(mesh.Id, buffers);
            Upload(gl, GL_ARRAY_BUFFER, buffers.Vertices, scene.Read(mesh.Vertices));
            Upload(gl, ElementArrayBuffer, buffers.Indices, scene.Read(mesh.Triangles));
            Upload(gl, GL_ARRAY_BUFFER, buffers.Edges, MemoryMarshal.AsBytes(edges.AsSpan()));
        }
        UploadMarkers(gl, scene);
        _uploadedScene = scene;
        UploadCount++;
    }

    private void PrepareParts(NativeGeometryGlFrame frame)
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
                foil ? foilCenter.Dot(back) : depth + reach, foil ? (position - foilCenter).Dot(foilNormal) * foilSide : 0);
            _parts.Add(draw);
            if (paint.Fill.A is > 0 and < 255) _transparent.Add(draw);
        }
    }

    private int DrawTransparent(GlInterface gl, NativeGeometryGlFrame frame, Matrix4x4 clip, int shadingMode, bool backFaces)
    {
        _cullFace!(backFaces ? Front : Back);
        _transparent.Sort(backFaces ? CompareBack : CompareFront);
        int triangles = 0;
        foreach (var part in _transparent)
        {
            // The front of each contiguous foil layer accounts for the crossing once.
            // Blending both touching cap faces would double the shared interface.
            if (backFaces && part.Part == NativeDisplayPart.Foil) continue;
            triangles += DrawPartMesh(gl, frame, part, clip, shadingMode);
        }
        return triangles;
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

    private int DrawPartMesh(GlInterface gl, NativeGeometryGlFrame frame, DrawPart part, Matrix4x4 clip, int shadingMode)
    {
        int effectiveMode = part.Paint.Flat ? 0 : shadingMode;
        _setColor!(_modeUniform, effectiveMode, 0, 0, 0);
        if (effectiveMode > 0)
        {
            var worldLamp = effectiveMode == 2
                ? NativeGeometryAppearance.ComputeSolidLampWorld(frame.Back)
                : Vector3.Normalize(new(-0.35f, -0.48f, 0.8f));
            var lamp = Vector3.TransformNormal(worldLamp, Matrix4x4.Transpose(part.LocalToWorld));
            if (effectiveMode == 2)
            {
                float lampLen = lamp.Length();
                if (lampLen > 1e-6f) lamp /= lampLen;
                if (Matrix4x4.Invert(part.LocalToWorld, out var inverse))
                {
                    var view = frame.Orthographic
                        ? Vector3.TransformNormal(frame.Back, inverse)
                        : Vector3.Transform(frame.Eye, inverse);
                    _setColor!(_viewUniform, view.X, view.Y, view.Z, frame.Orthographic ? 0 : 1);
                }
                else
                {
                    _setColor!(_viewUniform, lamp.X, lamp.Y, lamp.Z, 0);
                }
            }
            _setColor!(_lightUniform, lamp.X, lamp.Y, lamp.Z, 0);
        }
        SetDrawColor(part.Paint.Fill);
        var matrix = part.LocalToWorld * clip;
        gl.UniformMatrix4fv(_matrixUniform, 1, false, &matrix);
        var mesh = _meshes[part.Placement.MeshId!.Value];
        BindVertices(gl, mesh.Vertices, mesh.Stride);
        gl.VertexAttribPointer(1, 3, GL_FLOAT, 0, mesh.Stride, new IntPtr(3 * sizeof(float)));
        gl.EnableVertexAttribArray(1);
        gl.BindBuffer(ElementArrayBuffer, mesh.Indices);
        gl.DrawElements(GL_TRIANGLES, mesh.IndexCount, UnsignedInt, IntPtr.Zero);
        return mesh.IndexCount / 3;
    }

    private int DrawContours(GlInterface gl, NativeGeometryGlFrame frame, Matrix4x4 clip, int width, int height, double scale)
    {
        int edges = 0;
        bool showCreases = frame.Appearance.Style is NativeGeometryStyle.Wireframe or NativeGeometryStyle.SolidShaded;
        gl.UseProgram(_edgeProgram);
        gl.BindVertexArray(_edgeVao);
        foreach (var part in _parts)
        {
            var mesh = _meshes[part.Placement.MeshId!.Value];
            if (mesh.EdgeCount == 0) continue;
            var matrix = part.LocalToWorld * clip;
            gl.UniformMatrix4fv(_edgeMatrix, 1, false, &matrix);
            SetDrawColor(part.Paint.Edge, _edgeColor);
            Matrix4x4.Invert(part.LocalToWorld, out var inverse);
            var view = frame.Orthographic ? Vector3.TransformNormal(frame.Back, inverse) : Vector3.Transform(frame.Eye, inverse);
            _setColor!(_edgeView, view.X, view.Y, view.Z, frame.Orthographic ? 0 : 1);
            var thickness = part.Part == NativeDisplayPart.Crystal ? frame.Appearance.Palette.CrystalOutlineThickness : 1;
            _setColor(_edgePixels, width, height, (float)(thickness * scale), showCreases ? 1 : 0);
            gl.BindBuffer(GL_ARRAY_BUFFER, mesh.Edges);
            const int stride = 13 * sizeof(float);
            for (int attribute = 0; attribute < 5; attribute++)
            {
                gl.VertexAttribPointer(attribute, attribute == 4 ? 1 : 3, GL_FLOAT, 0, stride, new IntPtr(attribute * 3 * sizeof(float)));
                gl.EnableVertexAttribArray(attribute);
                _attributeDivisor!(attribute, 1);
            }
            _drawInstanced!(TriangleStrip, 0, 4, mesh.EdgeCount);
            edges += mesh.EdgeCount;
        }
        return edges;
    }

    private void DrawGrid(GlInterface gl, NativeGeometryGlFrame frame, Matrix4x4 clip)
    {
        var palette = frame.Appearance.Palette;
        SetDrawColor(palette.RenderGeometryColor(palette.GridFloorColor));
        BindLines(gl, _grid, Matrix4x4.CreateScale(frame.GridSpacing) * Matrix4x4.CreateTranslation(frame.GridCenter) * clip, grid: true);
        gl.DrawArrays(Lines, 0, GridVertices.Length / 3);

        var origin = frame.OriginMm;
        BindLines(gl, _axes, Matrix4x4.CreateTranslation(-(float)origin.X, -(float)origin.Y, -(float)origin.Z) * clip);
        for (int i = 0; i < AxisColors.Length; i++)
        {
            SetDrawColor(palette.RenderGeometryColor(AxisColors[i]));
            gl.DrawArrays(Lines, i * 2, 2);
        }
    }

    private void DrawVerificationPaths(GlInterface gl, Vec3D origin, Matrix4x4 clip, NativeGeometryVerificationPath[] paths)
    {
        var buffer = gl.GenBuffer();
        try
        {
            var points = new Vector3[paths.Length * 2];
            for (int i = 0; i < paths.Length; i++)
            {
                points[2 * i] = (paths[i].StartMm - origin).ToVector3();
                points[2 * i + 1] = (paths[i].EndMm - origin).ToVector3();
            }
            Upload(gl, GL_ARRAY_BUFFER, buffer, MemoryMarshal.AsBytes(points.AsSpan()));
            BindLines(gl, buffer, clip);
            for (int i = 0; i < paths.Length; i++)
            {
                SetDrawColor(paths[i].Color);
                gl.DrawArrays(Lines, 2 * i, 2);
            }
        }
        finally { gl.DeleteBuffer(buffer); }
    }

    private void BindLines(GlInterface gl, int buffer, Matrix4x4 matrix, bool grid = false)
    {
        _setColor!(_modeUniform, 0, grid ? 1 : 0, 0, 0);
        gl.UniformMatrix4fv(_matrixUniform, 1, false, &matrix);
        BindVertices(gl, buffer, sizeof(float) * 3);
        _disableAttribute!(1);
    }

    private static float[] MakeGrid()
    {
        var lines = new List<float>();
        for (int i = -GridExtent; i <= GridExtent; i++)
            lines.AddRange([i, -GridExtent, 0, i, GridExtent, 0, -GridExtent, i, 0, GridExtent, i, 0]);
        return lines.ToArray();
    }

    private void UploadMarkers(GlInterface gl, NativeGeometryScene scene)
    {
        var origin = scene.Placements.First(p => p.PartId == "crystal").WorldBounds.CenterMm;
        var lines = new List<Vector3>();
        foreach (var region in scene.EmissionRegions.EnumerateArray())
        {
            var kind = region.GetProperty("kind").GetString();
            if (kind is not ("disk" or "point")) continue;
            var c = Vector(region.GetProperty("centerMm"));
            var center = new Vector3((float)(c[0] - origin.X), (float)(c[1] - origin.Y), (float)(c[2] - origin.Z));
            var n = Vector(region.GetProperty("normal"));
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
                for (int i = 0; i < sides; i++) { lines.Add(At(i)); lines.Add(At(i + 1)); }
            }
            // The cross is a display symbol on the sampling plane, with no material or thickness.
            float arm = kind == "point" ? 2f : radius * 0.4f;
            lines.AddRange([center - arm * u, center + arm * u, center - arm * v, center + arm * v]);
        }
        _markerCount = lines.Count;
        if (_markerCount == 0) return;
        _markers = gl.GenBuffer();
        Upload(gl, GL_ARRAY_BUFFER, _markers, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(lines)));
    }

    private static double[] Vector(JsonElement value) => value.EnumerateArray().Select(component => component.GetDouble()).ToArray();

    private void SetDrawColor(Color color, int? uniform = null) =>
        _setColor!(uniform ?? _colorUniform, color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

    private static void BindVertices(GlInterface gl, int buffer, int stride)
    {
        gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, stride, IntPtr.Zero);
        gl.EnableVertexAttribArray(0);
    }

    private static void Upload(GlInterface gl, int target, int buffer, ReadOnlySpan<byte> bytes)
    {
        gl.BindBuffer(target, buffer);
        fixed (byte* data = bytes) gl.BufferData(target, bytes.Length, (IntPtr)data, GL_STATIC_DRAW);
    }

    private static T Resolve<T>(GlInterface gl, string name) where T : Delegate
    {
        var address = gl.GetProcAddress(name);
        if (address == IntPtr.Zero) throw new NotSupportedException($"OpenGL entry point {name} is unavailable.");
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private static void CheckError(GlInterface gl)
    {
        int error = gl.GetError();
        if (error != 0) throw new InvalidOperationException($"OpenGL error 0x{error:X}.");
    }

    private void Fail(string reason)
    {
        _failed = true;
        _capture = null;
        _verificationPaths = null;
        onFailure(reason);
    }

    private void ReleaseMeshes(GlInterface gl)
    {
        foreach (var mesh in _meshes.Values)
        {
            gl.DeleteBuffer(mesh.Vertices);
            gl.DeleteBuffer(mesh.Indices);
            gl.DeleteBuffer(mesh.Edges);
        }
        if (_markers != 0) gl.DeleteBuffer(_markers);
        _markers = _markerCount = 0;
        _meshes.Clear();
        _uploadedScene = null;
    }

    private void Release(GlInterface gl)
    {
        ReleaseMeshes(gl);
        ReleaseTrajectories(gl);
        if (_axes != 0) gl.DeleteBuffer(_axes);
        if (_grid != 0) gl.DeleteBuffer(_grid);
        if (_vao != 0) gl.DeleteVertexArray(_vao);
        if (_edgeVao != 0) gl.DeleteVertexArray(_edgeVao);
        if (_program != 0) gl.DeleteProgram(_program);
        if (_edgeProgram != 0) gl.DeleteProgram(_edgeProgram);
        ForgetContext();
    }

    private void ForgetContext()
    {
        ForgetTrajectoryContext();
        _meshes.Clear();
        _parts.Clear();
        _transparent.Clear();
        _displayParts = [];
        _foilEnvelope = null;
        _uploadedScene = null;
        _program = _vao = _axes = _grid = _markers = _markerCount = _edgeProgram = _edgeVao = 0;
        _setColor = null;
        _blend = null;
        _cullFace = null;
        _attributeDivisor = null;
        _drawInstanced = null;
        _disableAttribute = null;
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        DeinitCount++;
        Release(gl);
    }

    protected override void OnOpenGlLost()
    {
        ForgetContext();
        onLoss();
    }
}
