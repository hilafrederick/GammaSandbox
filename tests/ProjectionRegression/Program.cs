using System;
using System.Numerics;
using System.Reflection;
using Avalonia;
using GammaSandbox.Views;

// Exercise the actual renderer's private projection without starting a UI or Geant4.
var type = typeof(EventDisplay3DControl).GetNestedType("CameraProjection", BindingFlags.NonPublic)!;
var camera = Activator.CreateInstance(type)!;
var segment = type.GetMethod("ProjectSegment")!;
var project = type.GetMethod("Project")!;
type.GetField("Width")!.SetValue(camera, 800.0);
type.GetField("Height")!.SetValue(camera, 600.0);
var perspective = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 800f / 600f, 1, 20000);
SetMatrix(perspective);

CheckSegment(new(0, 0, -10), new(1, 0, -10), true, "visible track");
CheckSegment(new(0, 0, -10), new(0, 0, 10), true, "crossing camera and near plane");
CheckSegment(new(0, 0, 10), new(0, 0, -10), true, "reversed crossing");
CheckSegment(new(0, 0, -0.001f), new(0, 0, 10), false, "entirely before near plane");
CheckSegment(new(0, 0, 1), new(1, 0, 10), false, "behind camera");
CheckSegment(new(-100, 0, -10), new(100, 0, -10), true, "both endpoints offscreen, crossing viewport");
CheckSegment(new(100, 0, -10), new(200, 0, -10), false, "outside same side");
CheckSegment(new(0, 0, -30000), new(1, 0, -30000), false, "beyond far plane");
CheckSegment(new(0, 0, -10), new(0, 0, -30000), true, "crossing far plane");
CheckSegment(new(float.NaN, 0, -10), new(0, 0, -10), false, "invalid coordinate");
CheckSegment(new(0, 0, -10), new(float.PositiveInfinity, 0, -10), false, "infinite coordinate");
foreach (var z in new[] { 1f, 0f, -0.001f, -0.5f, -30000f, float.NaN })
{
    object?[] pointArguments = { new Vector3(0, 0, z), null, null };
    Require(!(bool)project.Invoke(camera, pointArguments)!, $"point at depth {z} should be rejected");
}

// Sweep an escaping particle around the camera plane. Every submitted line must
// stay finite and bounded, even when an endpoint almost coincides with that plane.
for (int i = 0; i < 3600; i++)
{
    float angle = i * MathF.PI / 1800;
    var eye = new Vector3(320 * MathF.Cos(angle), 320 * MathF.Sin(angle), 60);
    SetMatrix(Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitZ) * perspective);
    CheckSegment(Vector3.Zero, new Vector3(3000, 1000, 500), true, "orbit sweep");
}
Console.WriteLine("Passed 11 segment cases, 6 point cases, and 3,600 orbit angles.");
TrackGeometryRegression.Run();

void SetMatrix(Matrix4x4 matrix) => type.GetField("ViewProj")!.SetValue(camera, matrix);

void CheckSegment(Vector3 a, Vector3 b, bool expected, string label)
{
    object?[] args = { a, b, null, null };
    bool visible = (bool)segment.Invoke(camera, args)!;
    Require(visible == expected, label);
    if (!visible) return;
    foreach (int index in new[] { 2, 3 })
    {
        var point = (Point)args[index]!;
        Require(double.IsFinite(point.X) && double.IsFinite(point.Y) &&
            point.X >= 0 && point.X <= 800 && point.Y >= 0 && point.Y <= 600,
            $"{label}: unbounded projected endpoint {point}");
    }
    // Clipping must preserve the projected direction, including reversed tracks.
    object?[] reversed = { b, a, null, null };
    Require((bool)segment.Invoke(camera, reversed)!, $"{label}: reversed visibility");
    Require(Close((Point)args[2]!, (Point)reversed[3]!) &&
        Close((Point)args[3]!, (Point)reversed[2]!), $"{label}: reversed endpoints");
}

static bool Close(Point a, Point b) => Math.Abs(a.X - b.X) < 0.001 && Math.Abs(a.Y - b.Y) < 0.001;
static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
