using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace GammaSandbox.Scene;

public static class SceneContractVersions
{
    public const int CanonicalGeometrySchemaVersion = 1;
    public const int SceneContractVersion = 1;
    public const int WorldDescriptorVersion = 1;
}

/// <summary>
/// Deterministic, platform-independent canonical byte encoder for SHA-256 scene and cache keys.
/// Normalizes signed zero (-0.0 -> +0.0) and strictly rejects non-finite floating-point values.
/// </summary>
public sealed class CanonicalByteWriter : IDisposable
{
    private readonly MemoryStream _stream = new(512);
    private readonly byte[] _scratch = new byte[8];

    public CanonicalByteWriter(string domainTag, int schemaVersion)
    {
        if (string.IsNullOrWhiteSpace(domainTag))
            throw new ArgumentException("Domain tag must not be empty.", nameof(domainTag));
        WriteString("GS_CANONICAL_V1");
        WriteString(domainTag);
        WriteInt32(schemaVersion);
    }

    public void WriteBool(bool value) => _stream.WriteByte(value ? (byte)1 : (byte)0);

    public void WriteByte(byte value) => _stream.WriteByte(value);

    public void WriteInt32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_scratch, value);
        _stream.Write(_scratch, 0, 4);
    }

    public void WriteUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_scratch, value);
        _stream.Write(_scratch, 0, 4);
    }

    public void WriteInt64(long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(_scratch, value);
        _stream.Write(_scratch, 0, 8);
    }

    public void WriteSingle(float value, string? fieldName = null)
    {
        if (!float.IsFinite(value))
            throw new ArgumentException($"Non-finite float value in canonical encoding{(fieldName != null ? $" ({fieldName})" : string.Empty)}.");
        float normalized = value == 0.0f ? 0.0f : value;
        BinaryPrimitives.WriteInt32LittleEndian(_scratch, BitConverter.SingleToInt32Bits(normalized));
        _stream.Write(_scratch, 0, 4);
    }

    public void WriteDouble(double value, string? fieldName = null)
    {
        if (!double.IsFinite(value))
            throw new ArgumentException($"Non-finite double value in canonical encoding{(fieldName != null ? $" ({fieldName})" : string.Empty)}.");
        double normalized = NormalizeSignedZero(value);
        BinaryPrimitives.WriteInt64LittleEndian(_scratch, BitConverter.DoubleToInt64Bits(normalized));
        _stream.Write(_scratch, 0, 8);
    }

    public void WriteNullableDouble(double? value, string? fieldName = null)
    {
        WriteBool(value.HasValue);
        if (value.HasValue) WriteDouble(value.Value, fieldName);
    }

    public void WriteVec3D(Vec3D v, string? fieldName = null)
    {
        WriteDouble(v.X, fieldName != null ? fieldName + ".X" : null);
        WriteDouble(v.Y, fieldName != null ? fieldName + ".Y" : null);
        WriteDouble(v.Z, fieldName != null ? fieldName + ".Z" : null);
    }

    public void WriteString(string? value)
    {
        if (value is null)
        {
            WriteInt32(-1);
            return;
        }
        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        WriteInt32(utf8.Length);
        if (utf8.Length > 0)
            _stream.Write(utf8, 0, utf8.Length);
    }

    public static double NormalizeSignedZero(double value) => value == 0.0 ? 0.0 : value;

    public byte[] ToArray() => _stream.ToArray();

    public string ComputeSha256Hex()
    {
        ReadOnlySpan<byte> payload = _stream.TryGetBuffer(out ArraySegment<byte> seg)
            ? seg.AsSpan()
            : _stream.ToArray();
        byte[] hash = SHA256.HashData(payload);
        return Convert.ToHexString(hash);
    }

    public void Dispose() => _stream.Dispose();
}
