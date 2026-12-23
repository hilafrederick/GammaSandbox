using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace GammaSandbox.Scene;

internal static class GeometryPackageReader
{
    private const int MaxManifestBytes = 32 * 1024 * 1024;
    private const int MaxMeshBytes = 64 * 1024 * 1024;
    private const int MaxPlacements = 4096;
    private const string TransformConvention = "columnVector_localToParent_RpPlusT_rowMajorStorage";
    private const string Axes = "rightHandedXYZ_ZUp";

    public static NativeGeometryScene Read(string directory, PreparedGeometryExport request, CancellationToken cancellation)
    {
        try
        {
            using var manifest = Open(directory, "manifest.json");
            Require(manifest.Length is > 0 and <= MaxManifestBytes, "Manifest byte limit.");
            using var document = JsonDocument.Parse(manifest, new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            ValidateJson(root, cancellation);
            Require(Int(root, "schemaVersion", 1, 1) == request.Preview.SchemaVersion &&
                Int(root, "canonicalSchemaVersion", 1, 1) == request.Preview.Digest.CanonicalSchemaVersion,
                "Unsupported geometry schema.");
            Require(Text(root, "requestId") == request.RequestId.ToString("N") &&
                Digest(root, "requestDigest") == request.Preview.Digest.Value &&
                Digest(root, "nativeInputDigest") == request.NativeInputDigest, "Geometry request correlation failed.");
            var detail = root.GetProperty("tessellation");
            Require(Text(detail, "profileName") == request.Detail.ProfileName &&
                Int(detail, "rotationSteps", 8, 192) == request.Detail.RotationSteps &&
                detail.GetProperty("includeBoundaryEdges").GetBoolean() == request.Detail.IncludeBoundaryEdges &&
                detail.GetProperty("chordToleranceMm").GetDouble() == request.Detail.ChordToleranceMm,
                "Tessellation policy mismatch.");

            var exporter = Text(root, "exporterVersion");
            var build = Text(root, "geometryBuild");
            var toolkit = Text(root, "toolkitVersion");
            Require(exporter == "1" && IsHexDigest(build) &&
                toolkit.StartsWith("$Name: geant4-", StringComparison.Ordinal) &&
                toolkit.EndsWith('$') && toolkit.Length <= 128, "Unsupported exporter or invalid native version.");
            int descriptorVersion = Int(root, "descriptorVersion", 1, 1);
            var physicalDigest = Digest(root, "physicalDigest");
            var physicalCoverage = Coverage(root, "physicalCoverage");
            var packageCoverage = Coverage(root, "coverage");
            Require(Text(root, "lengthUnit") == "mm" && Text(root, "angleUnit") == "rad" &&
                Text(root, "axes") == Axes && Text(root, "transformConvention") == TransformConvention,
                "Unknown coordinate or transform convention.");
            var bounds = Bounds(root.GetProperty("boundsMm"));

            var descriptor = root.GetProperty("descriptor");
            Require(Int(descriptor, "descriptorVersion", 1, 1) == descriptorVersion &&
                Text(descriptor, "lengthUnit") == "mm" && Text(descriptor, "angleUnit") == "rad" &&
                Coverage(descriptor, "coverage") == physicalCoverage, "Descriptor envelope mismatch.");
            var placementsJson = descriptor.GetProperty("placements");
            var meshesJson = root.GetProperty("meshes");
            Require(placementsJson.GetArrayLength() == Int(root, "placementCount", 1, MaxPlacements) &&
                meshesJson.GetArrayLength() == Int(root, "meshCount", 0, MaxPlacements), "Invalid placement or mesh count.");

            var binary = root.GetProperty("binary");
            Require(Text(binary, "file") == "meshes.bin" && Text(binary, "byteOrder") == "little",
                "Unknown binary file or byte order.");
            int byteLength = Int(binary, "byteLength", 0, MaxMeshBytes);
            using var meshStream = Open(directory, "meshes.bin");
            Require(meshStream.Length == byteLength, "Binary byte length mismatch.");
            var meshes = ReadMeshes(meshesJson, byteLength, request.Detail.RotationSteps);
            var placements = ReadPlacements(placementsJson, meshes, bounds);
            var parts = root.GetProperty("parts");
            var affected = ValidateParts(parts, placements);
            var regions = descriptor.GetProperty("emissionRegions");
            Require(regions.GetArrayLength() <= MaxPlacements, "Too many source regions.");
            foreach (var region in regions.EnumerateArray()) ValidateRegion(region);
            Require(packageCoverage == (physicalCoverage == GeometryCoverageStatus.Complete && placements.All(p => p.MeshId.HasValue)
                ? GeometryCoverageStatus.Complete : GeometryCoverageStatus.Partial), "Inconsistent scene coverage.");
            Require(physicalCoverage != GeometryCoverageStatus.Complete ||
                (regions.GetArrayLength() > 0 && placements.All(p => p.Descriptor.GetProperty("analyticComplete").GetBoolean())),
                "Inconsistent physical coverage.");
            Require(GeometryWireDigest.Compute(descriptor, physicalDescriptor: true) == physicalDigest,
                "Constructed-world fingerprint mismatch.");

            var warnings = root.GetProperty("warnings");
            Require(warnings.GetArrayLength() <= MaxPlacements * 8, "Too many geometry diagnostics.");
            var reasons = ImmutableArray.CreateBuilder<string>();
            foreach (var warning in warnings.EnumerateArray())
            {
                var code = Text(warning, "code");
                if (warning.TryGetProperty("placementId", out var id))
                    Require(placements.Any(p => p.Id == id.GetString()), "Unknown diagnostic placement.");
                if (warning.TryGetProperty("message", out var message) && reasons.Count < 8)
                {
                    string detailText = message.GetString() ?? code;
                    reasons.Add(detailText[..Math.Min(detailText.Length, 512)]);
                }
            }

            ValidateBinary(meshStream, meshes, request.Detail.IncludeBoundaryEdges, cancellation);
            meshStream.Position = 0;
            var meshBytes = new byte[byteLength];
            meshStream.ReadExactly(meshBytes);
            cancellation.ThrowIfCancellationRequested();

            var identity = new ConstructedWorldIdentity(descriptorVersion, physicalDigest, build, toolkit,
                physicalCoverage, physicalCoverage == GeometryCoverageStatus.Partial ? reasons.ToImmutable() : []);
            var status = packageCoverage == GeometryCoverageStatus.Complete
                ? SceneAvailabilityStatus.NativePreview(identity)
                : new SceneAvailabilityStatus(SceneTrustState.Partial, SceneSourceKind.NativeExport,
                    reasons.Count > 0 ? $"Partial native geometry. {string.Join(" · ", reasons)}" : "Partial native geometry.",
                    affected, identity);
            var meshKey = GeometryMeshCacheKey.Create(request.Preview.Digest, request.Detail, exporter, build, toolkit,
                nativeInputDigest: request.NativeInputDigest);
            return new(meshKey, request.NativeInputDigest, identity, status, bounds, placements, meshes,
                parts.Clone(), regions.Clone(), warnings.Clone(), ImmutableCollectionsMarshal.AsImmutableArray(meshBytes),
                checked((int)manifest.Length));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException
            or ArgumentException or FormatException or OverflowException or EndOfStreamException)
        {
            throw new InvalidDataException($"Invalid geometry package. {ex.Message}", ex);
        }
    }

    private static FileStream Open(string directory, string file)
    {
        string path = Path.Combine(directory, file);
        Require((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0,
            "Geometry package must contain regular files.");
        return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static ImmutableArray<NativeGeometryMesh> ReadMeshes(JsonElement source, int byteLength, int requestedSteps)
    {
        var meshes = ImmutableArray.CreateBuilder<NativeGeometryMesh>(source.GetArrayLength());
        int offset = 0;
        foreach (var entry in source.EnumerateArray())
        {
            int id = Int(entry, "id", 0, MaxPlacements - 1);
            int steps = Int(entry, "rotationSteps", requestedSteps, requestedSteps + 16);
            Require(id == meshes.Count && steps - requestedSteps is 0 or 1 or 2 or 4 or 8 or 16, "Invalid mesh ID or detail.");
            // The native cap counts input facets. Each quad can yield two triangles and each corner
            // can need a separate output vertex when normals differ.
            var vertices = Range(entry, "vertices", "float32x3PositionMm_float32x3Normal", 24, 1_500_000);
            var triangles = Range(entry, "triangles", "uint32x3Triangle", 12, 500_000);
            var edges = Range(entry, "edges", "uint8TriangleEdgeMask", 1, 500_000);
            Require(vertices.Offset == ((offset + 3) & ~3) && triangles.Offset == vertices.End &&
                edges.Offset == triangles.End && edges.Count == triangles.Count && edges.End <= byteLength,
                "Invalid mesh buffer alignment, ranges or counts.");
            Int(entry, "degenerateTrianglesSkipped", 0, 500_000);
            offset = edges.End;
            meshes.Add(new(id, steps, vertices, triangles, edges));
        }
        Require(offset == byteLength, "Unclaimed bytes in mesh buffer.");
        return meshes.MoveToImmutable();
    }

    private static GeometryBufferRange Range(JsonElement entry, string key, string format, int stride, int maxCount)
    {
        var value = entry.GetProperty(key);
        var range = new GeometryBufferRange(Int(value, "offsetBytes", 0, MaxMeshBytes), Int(value, "count", 1, maxCount), stride);
        Require(Text(value, "format") == format && Int(value, "strideBytes", stride, stride) == stride &&
            range.ByteLength == Int(value, "byteLength", 0, MaxMeshBytes), $"Invalid {key} buffer format.");
        return range;
    }

    private static void ValidateBinary(FileStream stream, ImmutableArray<NativeGeometryMesh> meshes, bool edges, CancellationToken cancellation)
    {
        Span<byte> row = stackalloc byte[24];
        foreach (var mesh in meshes)
        {
            while (stream.Position < mesh.Vertices.Offset) Require(stream.ReadByte() == 0, "Invalid binary alignment padding.");
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                stream.ReadExactly(row);
                for (int j = 0; j < 24; j += 4)
                    Require(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(row[j..])), "Nonfinite mesh vertex or normal.");
            }
            for (int i = 0; i < mesh.Triangles.Count; i++)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                stream.ReadExactly(row[..12]);
                uint a = BinaryPrimitives.ReadUInt32LittleEndian(row);
                uint b = BinaryPrimitives.ReadUInt32LittleEndian(row[4..]);
                uint c = BinaryPrimitives.ReadUInt32LittleEndian(row[8..]);
                Require(a < mesh.Vertices.Count && b < mesh.Vertices.Count && c < mesh.Vertices.Count &&
                    a != b && b != c && c != a, "Invalid triangle index.");
            }
            for (int i = 0; i < mesh.Edges.Count; i++)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                int mask = stream.ReadByte();
                Require(mask >= 0 && mask <= (edges ? 7 : 0), "Invalid mesh edge mask.");
            }
        }
    }

    private static ImmutableArray<NativeGeometryPlacement> ReadPlacements(
        JsonElement placements, ImmutableArray<NativeGeometryMesh> meshes, BoundingBox3D bounds)
    {
        // Own one detached document for all returned placement elements.
        placements = placements.Clone();
        var result = ImmutableArray.CreateBuilder<NativeGeometryPlacement>(placements.GetArrayLength());
        var byId = new Dictionary<string, (NativeGeometryPlacement Placement, int Depth)>(StringComparer.Ordinal);
        foreach (var placement in placements.EnumerateArray())
        {
            string id = Text(placement, "id");
            string? parent = placement.GetProperty("parentId").GetString();
            Require(id.StartsWith('/') && id.All(char.IsAscii), "Invalid native placement ID.");
            var local = Transform(placement.GetProperty("localTransform"));
            var world = Transform(placement.GetProperty("worldTransform"));
            var worldBounds = Bounds(placement.GetProperty("worldBoundsMm"));
            int depth = 0;
            if (parent is null)
                Require(result.Count == 0 && Near(local, world) && worldBounds == bounds, "Invalid world root.");
            else
            {
                Require(byId.TryGetValue(parent, out var ancestor), "Unknown or out-of-order placement parent.");
                depth = ancestor.Depth + 1;
                Require(depth < 64 && Near(RigidTransform3D.Compose(ancestor.Placement.WorldTransform, local), world),
                    "Invalid placement depth or inconsistent world transform.");
            }
            var daughterIds = placement.GetProperty("daughterIds");
            Require(daughterIds.GetArrayLength() <= placements.GetArrayLength(), "Invalid daughter count.");
            var daughters = daughterIds.EnumerateArray().Select(child => child.GetString() ?? "").ToImmutableArray();
            int? meshId = null;
            if (placement.GetProperty("meshId").ValueKind != JsonValueKind.Null)
            {
                meshId = Int(placement, "meshId", 0, meshes.Length - 1);
                Require(Text(placement, "meshStatus") == "complete" &&
                    Int(placement, "meshRotationSteps", 8, 208) == meshes[meshId.Value].RotationSteps,
                    "Invalid placement mesh reference.");
            }
            else
                Require(Text(placement, "meshStatus") == "unavailable" && Text(placement, "meshReason").Length > 0,
                    "Missing mesh diagnostic.");
            var record = new NativeGeometryPlacement(id, parent, daughters, Text(placement, "semanticPartId"), meshId,
                local, world, Bounds(placement.GetProperty("localBoundsMm")), worldBounds, placement);
            Require(byId.TryAdd(id, (record, depth)), "Duplicate placement ID.");
            result.Add(record);
        }
        var linked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in result)
            foreach (string daughter in item.DaughterIds)
                Require(linked.Add(daughter) && byId.TryGetValue(daughter, out var child) && child.Placement.ParentId == item.Id,
                    "Inconsistent daughter reference.");
        Require(linked.Count == result.Count - 1, "Missing daughter reference.");
        Require(result.Where(p => p.MeshId.HasValue).Select(p => p.MeshId).Distinct().Count() == meshes.Length,
            "Unreferenced geometry mesh.");
        return result.MoveToImmutable();
    }

    private static ImmutableArray<string> ValidateParts(JsonElement parts, ImmutableArray<NativeGeometryPlacement> placements)
    {
        Require(parts.GetArrayLength() <= placements.Length, "Too many semantic parts.");
        var byId = placements.ToDictionary(placement => placement.Id, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var partIds = new HashSet<string>(StringComparer.Ordinal);
        var affected = ImmutableArray.CreateBuilder<string>();
        foreach (var part in parts.EnumerateArray())
        {
            string id = Text(part, "id");
            Require(partIds.Add(id), "Duplicate semantic part.");
            var references = part.GetProperty("placementIds");
            Require(references.GetArrayLength() is > 0 && references.GetArrayLength() <= placements.Length,
                "Invalid part placement count.");
            bool analytic = true;
            bool mesh = true;
            foreach (var reference in references.EnumerateArray())
            {
                string placementId = reference.GetString() ?? "";
                Require(seen.Add(placementId), "Repeated part placement.");
                if (!byId.TryGetValue(placementId, out var found) || found.PartId != id)
                    throw new InvalidDataException("Unknown or mismatched part placement.");
                analytic &= found.Descriptor.GetProperty("analyticComplete").GetBoolean();
                mesh &= found.MeshId.HasValue;
            }
            Require(analytic == part.GetProperty("analyticComplete").GetBoolean() &&
                mesh == part.GetProperty("meshComplete").GetBoolean(), "Inconsistent part coverage.");
            if (!analytic || !mesh) affected.Add(id);
        }
        Require(seen.Count == placements.Length, "Missing semantic part.");
        return affected.ToImmutable();
    }

    private static void ValidateRegion(JsonElement value)
    {
        Vec(value.GetProperty("centerMm"));
        var normal = Vec(value.GetProperty("normal"));
        double inner = value.GetProperty("innerRadiusMm").GetDouble();
        double outer = value.GetProperty("radiusMm").GetDouble();
        double height = value.GetProperty("heightMm").GetDouble();
        Require(Math.Abs(normal.Dot(normal) - 1) <= 1e-8 && inner >= 0 && inner <= outer && height >= 0,
            "Invalid source emission region.");
        Require(Text(value, "kind") switch
        {
            "disk" => height == 0 && inner == 0,
            "point" => height == 0 && outer == 0,
            "cylinder" => height > 0 && inner == 0,
            "annulus" => height > 0 && outer > inner,
            _ => false
        }, "Unknown or inconsistent source emission region.");
    }

    private static RigidTransform3D Transform(JsonElement value)
    {
        var r = value.GetProperty("rotation");
        Require(r.GetArrayLength() == 9, "Invalid rotation layout.");
        var m = new Mat3D(r[0].GetDouble(), r[1].GetDouble(), r[2].GetDouble(), r[3].GetDouble(),
            r[4].GetDouble(), r[5].GetDouble(), r[6].GetDouble(), r[7].GetDouble(), r[8].GetDouble());
        Require(Near(Mat3D.Multiply(m.Transpose(), m), Mat3D.Identity) &&
            m.Col0.Cross(m.Col1).Dot(m.Col2) > 0, "Rotation is not right-handed and orthonormal.");
        return new(Vec(value.GetProperty("translationMm")), m);
    }

    private static bool Near(RigidTransform3D a, RigidTransform3D b) =>
        Near(a.Rotation, b.Rotation) && Near(a.TranslationMm, b.TranslationMm, 1e-7);
    private static bool Near(Mat3D a, Mat3D b) =>
        Near(a.Col0, b.Col0, 1e-8) && Near(a.Col1, b.Col1, 1e-8) && Near(a.Col2, b.Col2, 1e-8);
    private static bool Near(Vec3D a, Vec3D b, double tolerance) =>
        Math.Abs(a.X - b.X) <= tolerance && Math.Abs(a.Y - b.Y) <= tolerance && Math.Abs(a.Z - b.Z) <= tolerance;

    private static Vec3D Vec(JsonElement value)
    {
        Require(value.GetArrayLength() == 3, "Invalid XYZ layout.");
        return new(value[0].GetDouble(), value[1].GetDouble(), value[2].GetDouble());
    }

    private static BoundingBox3D Bounds(JsonElement value)
    {
        var box = new BoundingBox3D(Vec(value.GetProperty("min")), Vec(value.GetProperty("max")));
        Require(!box.IsEmpty, "Inverted geometry bounds.");
        return box;
    }

    private static void ValidateJson(JsonElement value, CancellationToken cancellation)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                cancellation.ThrowIfCancellationRequested();
                var fields = new HashSet<string>(StringComparer.Ordinal);
                foreach (var member in value.EnumerateObject())
                {
                    Require(fields.Add(member.Name) && member.Name.All(char.IsAscii), "Duplicate or invalid geometry JSON key.");
                    ValidateJson(member.Value, cancellation);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) ValidateJson(item, cancellation);
                break;
            case JsonValueKind.Number:
                Require(double.IsFinite(value.GetDouble()), "Nonfinite geometry value.");
                break;
            case JsonValueKind.String:
                // GetString validates UTF-8 and escapes in strings even for unconsumed diagnostic fields.
                Require(value.GetString()!.Length <= 65536, "Geometry string exceeds limit.");
                break;
        }
    }

    private static string Text(JsonElement value, string key) =>
        value.GetProperty(key).GetString() ?? throw new InvalidDataException($"Missing {key}.");
    private static int Int(JsonElement value, string key, int min, int max)
    {
        Require(value.GetProperty(key).TryGetInt32(out int number) && number >= min && number <= max, $"Invalid {key}.");
        return number;
    }

    private static string Digest(JsonElement value, string key)
    {
        string digest = Text(value, key);
        Require(IsHexDigest(digest) && digest == digest.ToUpperInvariant(), $"Invalid {key}.");
        return digest;
    }

    private static bool IsHexDigest(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigit);
    private static GeometryCoverageStatus Coverage(JsonElement value, string key) => Text(value, key) switch
    {
        "complete" => GeometryCoverageStatus.Complete,
        "partial" => GeometryCoverageStatus.Partial,
        _ => throw new InvalidDataException($"Invalid {key}.")
    };

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidDataException(reason);
    }
}
