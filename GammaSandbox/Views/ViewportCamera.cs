using System;
using System.Numerics;

namespace GammaSandbox.Views;

internal static class ViewportCamera
{
    private const float FieldOfView = (float)(44.0 * Math.PI / 180.0);

    // Analytic basis stays defined at both poles and through full orbits.
    internal static (Vector3 Back, Vector3 Right, Vector3 Up) Basis(float yaw, float pitch)
    {
        float sy = MathF.Sin(yaw), cy = MathF.Cos(yaw);
        float sp = MathF.Sin(pitch), cp = MathF.Cos(pitch);
        if (MathF.Abs(cp) < 1e-6f) cp = 0;
        return (new(cp * sy, cp * cy, sp), new(-cy, sy, 0), new(-sp * sy, -sp * cy, cp));
    }

    internal static Vector3 Pan(float yaw, float pitch, float distance, double dx, double dy, double height)
    {
        var basis = Basis(yaw, pitch);
        float mmPerPixel = 2 * distance * MathF.Tan(FieldOfView / 2) / (float)Math.Max(1, height);
        return basis.Right * (float)(-dx * mmPerPixel) + basis.Up * (float)(dy * mmPerPixel);
    }

    internal static float Zoom(float distance, double wheelSteps, float maximum)
    {
        if (!double.IsFinite(wheelSteps) || Math.Abs(wheelSteps) < 1e-6) return distance;
        float factor = wheelSteps > 0
            ? MathF.Pow(0.88f, (float)wheelSteps)
            : MathF.Pow(1.14f, (float)-wheelSteps);
        return Math.Clamp(distance * factor, 30.0f, maximum);
    }

    internal static (Matrix4x4 View, Matrix4x4 ViewProjection, Vector3 Eye) Build(
        float yaw, float pitch, Vector3 target, float distance, bool orthographic, double width, double height, float far,
        float? nearPlane = null)
    {
        var basis = Basis(yaw, pitch);
        var eye = target + basis.Back * distance;
        var view = Matrix4x4.CreateLookAt(eye, target, basis.Up);
        float aspect = (float)(width / Math.Max(1.0, height));
        float near = nearPlane ?? Math.Max(1.0f, distance * 0.002f);
        float orthoHeight = (float)(2.0 * Math.Tan(FieldOfView / 2.0) * distance);
        var projection = orthographic
            ? Matrix4x4.CreateOrthographic(orthoHeight * aspect, orthoHeight, near, far)
            : Matrix4x4.CreatePerspectiveFieldOfView(FieldOfView, aspect, near, far);
        return (view, view * projection, eye);
    }

    // With transpose=false, GLSL interprets the row-major .NET bytes as the
    // transposed column-vector matrix. Map [0,w] depth to [-w,w] once, at the end.
    internal static Matrix4x4 OpenGlClip(Matrix4x4 worldViewProjection) =>
        worldViewProjection * new Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 2, 0, 0, 0, -1, 1);
}
