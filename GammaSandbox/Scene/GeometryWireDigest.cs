using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GammaSandbox.Scene;

// Mirrors the Stage 02 schema 1 native JSON encoding for integrity checks.
internal static class GeometryWireDigest
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly HashSet<string> NonPhysicalFields = new(StringComparer.Ordinal)
    {
        "name", "setupFieldId", "classification", "provenance", "worldTransform",
        "worldBoundsMm", "localBoundsMm", "semanticPartId", "meshId", "meshStatus",
        "meshReason", "meshRotationSteps", "degenerateTrianglesSkipped"
    };

    internal static string Compute(JsonElement value, bool physicalDescriptor = false)
    {
        var output = new StringBuilder();
        Append(output, value, physicalDescriptor ? "descriptor" : "");
        return Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(output.ToString())));
    }

    private static void Append(StringBuilder output, JsonElement value, string context)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                output.Append('{');
                bool comma = false;
                // Schema property names are ASCII. The native key ordering is UTF-8 byte order.
                foreach (var field in value.EnumerateObject().OrderBy(field => field.Name, StringComparer.Ordinal))
                {
                    if (context == "placement" && NonPhysicalFields.Contains(field.Name))
                        continue;
                    if (comma) output.Append(',');
                    comma = true;
                    Quote(output, field.Name);
                    output.Append(':');
                    string childContext = (context, field.Name) switch
                    {
                        ("descriptor", "placements") => "placements",
                        ("placement", "daughterIds") => "daughterIds",
                        _ => ""
                    };
                    Append(output, field.Value, childContext);
                }
                output.Append('}');
                break;
            case JsonValueKind.Array:
                IEnumerable<JsonElement> members = value.EnumerateArray();
                // Placement IDs use the native ASCII path encoding.
                if (context == "placements")
                    members = members.OrderBy(item => item.GetProperty("id").GetString(), StringComparer.Ordinal);
                else if (context == "daughterIds")
                    members = members.OrderBy(item => item.GetString(), StringComparer.Ordinal);
                output.Append('[');
                bool next = false;
                foreach (var member in members)
                {
                    if (next) output.Append(',');
                    next = true;
                    Append(output, member, context == "placements" ? "placement" : "");
                }
                output.Append(']');
                break;
            case JsonValueKind.String:
                Quote(output, value.GetString()!);
                break;
            case JsonValueKind.Number:
                double number = value.GetDouble();
                if (!double.IsFinite(number))
                    throw new FormatException("Geometry JSON contains a nonfinite number.");
                if (Math.Abs(number) <= 9007199254740991.0 && Math.Truncate(number) == number)
                    output.Append(((long)number).ToString(CultureInfo.InvariantCulture));
                else
                {
                    string formatted = number.ToString("e16", CultureInfo.InvariantCulture);
                    int exponent = formatted.IndexOf('e') + 2;
                    if (formatted[exponent] == '0')
                        formatted = formatted.Remove(exponent, 1);
                    output.Append(formatted);
                }
                break;
            default:
                output.Append(value.GetRawText());
                break;
        }
    }

    private static void Quote(StringBuilder output, string value)
    {
        output.Append('"');
        foreach (char c in value)
        {
            if (c < ' ')
                output.Append("\\u00").Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else
            {
                if (c is '"' or '\\') output.Append('\\');
                output.Append(c);
            }
        }
        output.Append('"');
    }
}
