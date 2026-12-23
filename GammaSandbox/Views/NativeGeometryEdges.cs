using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using GammaSandbox.Scene;

namespace GammaSandbox.Views;

internal static class NativeGeometryEdges
{
    // Normals can split a vertex at a crease. Weld only identical float positions from
    // this mesh so adjacency doesn't mistake a normal seam for an open boundary.
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Edge(Vector3 A, Vector3 B, Vector3 First, Vector3 Second, float Feature);

    internal static Edge[] Build(NativeGeometryScene scene, NativeGeometryMesh mesh)
    {
        var vertices = MemoryMarshal.Cast<byte, float>(scene.Read(mesh.Vertices));
        var triangles = MemoryMarshal.Cast<byte, int>(scene.Read(mesh.Triangles));
        var masks = scene.Read(mesh.Edges);
        int stride = mesh.Vertices.Stride / sizeof(float);
        var indicesByPosition = new Dictionary<Vector3, int>();
        var positions = new List<Vector3>();
        var weld = new int[mesh.Vertices.Count];
        for (int i = 0; i < weld.Length; i++)
        {
            var p = new Vector3(vertices[i * stride], vertices[i * stride + 1], vertices[i * stride + 2]);
            if (indicesByPosition.TryAdd(p, positions.Count)) positions.Add(p);
            weld[i] = indicesByPosition[p];
        }

        var edges = new Dictionary<(int A, int B), (Vector3 First, Vector3 Second, bool Feature)>();
        Span<int> corners = stackalloc int[3];
        for (int i = 0; i < masks.Length; i++)
        {
            for (int j = 0; j < 3; j++) corners[j] = weld[triangles[i * 3 + j]];
            var a = positions[corners[0]];
            var n = Vector3.Normalize(Vector3.Cross(positions[corners[1]] - a, positions[corners[2]] - a));
            for (int j = 0; j < 3; j++)
            {
                int from = corners[j], to = corners[(j + 1) % 3];
                var key = from < to ? (from, to) : (to, from);
                bool feature = (masks[i] & (1 << j)) != 0;
                if (edges.TryGetValue(key, out var incident))
                    edges[key] = (incident.First, n, feature || incident.Feature);
                else
                    edges.Add(key, (n, Vector3.Zero, feature));
            }
        }

        var result = new List<Edge>();
        foreach (var ((a, b), (first, second, feature)) in edges)
        {
            // A coplanar pair cannot create a silhouette. This drops tessellation
            // diagonals while retaining the native feature flags at real creases.
            if (second != Vector3.Zero && (first - second).LengthSquared() < 1e-10f) continue;
            result.Add(new(positions[a], positions[b], first, second, feature || second == Vector3.Zero ? 1 : 0));
        }
        return result.ToArray();
    }
}
