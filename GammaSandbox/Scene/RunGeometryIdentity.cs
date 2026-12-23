using System;
using System.Collections.Immutable;
using System.Text.Json;

namespace GammaSandbox.Scene;

internal static class RunGeometryIdentity
{
    public static ConstructedWorldIdentity Read(JsonElement metadata)
    {
        if (metadata.ValueKind != JsonValueKind.Object)
            return ConstructedWorldIdentity.Unknown("Invalid run metadata.");
        JsonElement identity = default;
        foreach (var property in metadata.EnumerateObject())
        {
            if (property.Name != "geometryIdentity") continue;
            if (identity.ValueKind != JsonValueKind.Undefined)
                return ConstructedWorldIdentity.Unknown("Duplicate geometry identity in run metadata.");
            identity = property.Value;
        }
        if (identity.ValueKind == JsonValueKind.Undefined)
            return ConstructedWorldIdentity.Unknown("This worker result has no geometry identity.");
        if (identity.ValueKind != JsonValueKind.Object || !HasUniqueFields(identity))
            return ConstructedWorldIdentity.Unknown("Malformed run geometry identity.");
        if (!identity.TryGetProperty("descriptorVersion", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int descriptorVersion))
            return ConstructedWorldIdentity.Unknown("Malformed run geometry descriptor version.");
        if (descriptorVersion != SceneContractVersions.WorldDescriptorVersion)
            return ConstructedWorldIdentity.Unknown($"Unsupported run geometry descriptor version {descriptorVersion}.");

        string digest = ReadText(identity, "physicalDigest");
        string build = ReadText(identity, "geometryBuild");
        string toolkit = ReadText(identity, "toolkitVersion");
        var coverage = ReadText(identity, "coverage") switch
        {
            "complete" => GeometryCoverageStatus.Complete,
            "partial" => GeometryCoverageStatus.Partial,
            "unsupported" => GeometryCoverageStatus.Unsupported,
            _ => GeometryCoverageStatus.Unknown
        };
        if (digest.Length != 64 || !IsHex(digest) || build.Length == 0 || toolkit.Length == 0 ||
            coverage == GeometryCoverageStatus.Unknown)
            return ConstructedWorldIdentity.Unknown("Malformed run geometry identity fields.");

        var reasons = coverage == GeometryCoverageStatus.Complete
            ? ImmutableArray<string>.Empty
            : ImmutableArray.Create("The worker reported incomplete physical coverage.");
        return new ConstructedWorldIdentity(descriptorVersion, digest, build, toolkit, coverage, reasons);
    }

    private static string ReadText(JsonElement identity, string name) =>
        identity.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        value.GetString() is { Length: > 0 and <= 256 } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : string.Empty;

    private static bool HasUniqueFields(JsonElement identity)
    {
        var names = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var property in identity.EnumerateObject())
            if (!names.Add(property.Name)) return false;
        return true;
    }

    private static bool IsHex(string text)
    {
        foreach (char digit in text)
            if (!Uri.IsHexDigit(digit)) return false;
        return true;
    }
}
