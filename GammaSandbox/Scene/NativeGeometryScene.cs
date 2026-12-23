using System;
using System.Collections.Immutable;
using System.Text.Json;

namespace GammaSandbox.Scene;

internal readonly record struct GeometryBufferRange(int Offset, int Count, int Stride)
{
    public int ByteLength => checked(Count * Stride);
    public int End => checked(Offset + ByteLength);
}

internal sealed record NativeGeometryMesh(
    int Id, int RotationSteps, GeometryBufferRange Vertices, GeometryBufferRange Triangles, GeometryBufferRange Edges);

internal sealed record NativeGeometryPlacement(
    string Id, string? ParentId, ImmutableArray<string> DaughterIds, string PartId,
    int? MeshId, RigidTransform3D LocalTransform, RigidTransform3D WorldTransform,
    BoundingBox3D LocalBounds, BoundingBox3D WorldBounds, JsonElement Descriptor);

internal sealed record NativeGeometryScene(
    GeometryMeshCacheKey MeshKey,
    string NativeInputDigest,
    ConstructedWorldIdentity Identity,
    SceneAvailabilityStatus Status,
    BoundingBox3D Bounds,
    ImmutableArray<NativeGeometryPlacement> Placements,
    ImmutableArray<NativeGeometryMesh> Meshes,
    JsonElement Parts,
    JsonElement EmissionRegions,
    JsonElement Warnings,
    ImmutableArray<byte> MeshBuffer,
    int ManifestByteLength)
{
    public long CacheBytes => (long)MeshBuffer.Length + ManifestByteLength;

    public ReadOnlySpan<byte> Read(GeometryBufferRange range) => MeshBuffer.AsSpan(range.Offset, range.ByteLength);
}

internal sealed record PreparedGeometryExport(
    GeometryRequest Preview, Guid RequestId, MeshDetailPolicy Detail, byte[] Json, string NativeInputDigest)
{
    public static PreparedGeometryExport Create(GeometryRequest preview, Models.SimulationConfig config, MeshDetailPolicy detail)
    {
        const int maxRequestBytes = 1024 * 1024;
        if (detail.ProfileName.Length > 64 || detail.ProfileName.AnyInvalidProfileCharacter())
            throw new ArgumentException("Invalid tessellation profile.");
        var requestId = Guid.NewGuid();
        var bytes = GeometryExportRequest.Serialize(config, preview, requestId, detail);
        if (bytes.Length > maxRequestBytes)
            throw new ArgumentException("Geometry request exceeds the exporter byte limit.");
        using var document = JsonDocument.Parse(bytes);
        return new(preview, requestId, detail, bytes, GeometryWireDigest.Compute(document.RootElement.GetProperty("geometry")));
    }
}

internal static class GeometryProfileName
{
    internal static bool AnyInvalidProfileCharacter(this string name)
    {
        foreach (char c in name)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) return true;
        return false;
    }
}
