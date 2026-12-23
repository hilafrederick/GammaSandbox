using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace GammaSandbox.Services;

/// <summary>
/// App-wide 3D viewport rendering preference stored locally outside experiment files.
/// </summary>
public enum Preferred3DBackend
{
    Compatibility,
    Auto,
    Gpu,
    Software
}

/// <summary>
/// App-wide default 2D schematic renderer stored locally outside experiment files.
/// Individual viewports still expose an independent per-host Vector schematic toggle.
/// </summary>
public enum Preferred2DBackend
{
    Classic,
    Vector
}

/// <summary>
/// Local machine viewport preferences. Never serialized into .gsx.json, templates or detector files.
/// </summary>
public sealed record ViewportPreferences(
    int SchemaVersion = 1,
    Preferred3DBackend ThreeDBackend = Preferred3DBackend.Auto,
    Preferred2DBackend TwoDBackend = Preferred2DBackend.Vector,
    string PreferredAdapter = "",
    int ParticleTrackOpacityPercent = ViewportPreferencesService.DefaultParticleTrackOpacityPercent)
{
    public SurfaceFillOpacities SurfaceFillByStyle { get; init; } = SurfaceFillOpacities.Defaults;
}

public sealed record SurfaceFillOpacities(int Lit = 30, int Scientific = 30, int SolidShaded = 100)
{
    internal static SurfaceFillOpacities Defaults { get; } = new();
}

/// <summary>
/// Persists local, app-wide renderer preferences and tracks startup-safe GPU recovery sentinels.
/// Tolerates corrupt files and unknown/unavailable backend or adapter values.
/// </summary>
public static class ViewportPreferencesService
{
    public const string EnvPreferencesPath = "GS_PREFERENCES_PATH";
    internal const int DefaultParticleTrackOpacityPercent = 75;
    private const int CurrentSchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly ViewportPreferences LaunchDefaults = new();

    internal static ViewportPreferences CompatibilityDefaults { get; } = new(
        ThreeDBackend: Preferred3DBackend.Compatibility, TwoDBackend: Preferred2DBackend.Classic);

    public static string? LastLoadWarning { get; private set; }

    public static string GetPreferencesDirectory()
    {
        string? envPath = Environment.GetEnvironmentVariable(EnvPreferencesPath);
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(envPath));
            if (!string.IsNullOrEmpty(dir)) return dir;
        }

        try
        {
            string localConfigDir = Path.Combine(AppContext.BaseDirectory, "config");
            if (Directory.Exists(localConfigDir))
                return localConfigDir;
        }
        catch
        {
            // Ignore filesystem errors probing portable directory.
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(AppContext.BaseDirectory, "config")
            : Path.Combine(appData, "GammaSandbox");
    }

    public static string GetPreferencesFilePath()
    {
        string? envPath = Environment.GetEnvironmentVariable(EnvPreferencesPath);
        if (!string.IsNullOrWhiteSpace(envPath))
            return Path.GetFullPath(envPath);
        return Path.Combine(GetPreferencesDirectory(), "viewport_preferences.json");
    }

    public static string GetStartupSentinelPath() =>
        Path.Combine(GetPreferencesDirectory(), "gpu_startup_pending.json");

    public static ViewportPreferences Load()
    {
        LastLoadWarning = null;
        string path = GetPreferencesFilePath();
        try
        {
            if (!File.Exists(path))
                return LaunchDefaults;

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return LaunchDefaults;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                LastLoadWarning = $"Viewport preferences at '{path}' had an unexpected root format; using Compatibility defaults.";
                return CompatibilityDefaults;
            }

            var root = doc.RootElement;
            var warnings = new List<string>();
            int schema = CurrentSchemaVersion;
            if (root.TryGetProperty("schemaVersion", out var sProp) || root.TryGetProperty("SchemaVersion", out sProp))
            {
                if (sProp.ValueKind == JsonValueKind.Number && sProp.TryGetInt32(out int parsedSchema) && parsedSchema > 0)
                    schema = parsedSchema;
                else
                    warnings.Add("Invalid schemaVersion; treated as 1.");
            }

            Preferred3DBackend mode3D = LaunchDefaults.ThreeDBackend;
            if (TryGetPropertyIgnoreCase(root, "threeDBackend", out var m3Prop))
            {
                if (m3Prop.ValueKind == JsonValueKind.String && TryParse3DBackend(m3Prop.GetString(), out var parsed3D))
                    mode3D = parsed3D;
                else
                {
                    mode3D = CompatibilityDefaults.ThreeDBackend;
                    warnings.Add($"Unavailable 3D backend '{DescribeElement(m3Prop)}'; defaulted to Compatibility.");
                }
            }

            Preferred2DBackend mode2D = LaunchDefaults.TwoDBackend;
            if (TryGetPropertyIgnoreCase(root, "twoDBackend", out var m2Prop))
            {
                if (m2Prop.ValueKind == JsonValueKind.String && TryParse2DBackend(m2Prop.GetString(), out var parsed2D))
                    mode2D = parsed2D;
                else
                {
                    mode2D = CompatibilityDefaults.TwoDBackend;
                    warnings.Add($"Unavailable 2D backend '{DescribeElement(m2Prop)}'; defaulted to Classic.");
                }
            }

            string adapter = "";
            if (TryGetPropertyIgnoreCase(root, "preferredAdapter", out var adProp))
            {
                if (adProp.ValueKind == JsonValueKind.String)
                    adapter = (adProp.GetString() ?? "").Trim();
                else if (adProp.ValueKind != JsonValueKind.Null)
                    warnings.Add("Invalid preferredAdapter value; defaulted to System default.");
            }

            int particleTrackOpacity = ReadOpacityPercent(root, "particleTrackOpacityPercent", LaunchDefaults.ParticleTrackOpacityPercent, warnings);
            var surfaceFill = ReadSurfaceFillOpacities(root, warnings);

            if (warnings.Count > 0)
                LastLoadWarning = string.Join(" ", warnings);

            return new ViewportPreferences(schema, mode3D, mode2D, adapter, particleTrackOpacity)
            {
                SurfaceFillByStyle = surfaceFill
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LastLoadWarning = $"Could not read viewport preferences ({ex.Message}); using Compatibility defaults.";
            Trace.WriteLine(LastLoadWarning, "GammaSandbox Preferences");
            return CompatibilityDefaults;
        }
    }

    public static bool Save(ViewportPreferences preferences, out string? error)
    {
        error = null;
        string path = GetPreferencesFilePath();
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var payload = new
            {
                schemaVersion = CurrentSchemaVersion,
                threeDBackend = preferences.ThreeDBackend.ToString(),
                twoDBackend = preferences.TwoDBackend.ToString(),
                preferredAdapter = (preferences.PreferredAdapter ?? "").Trim(),
                particleTrackOpacityPercent = Math.Clamp(preferences.ParticleTrackOpacityPercent, 0, 100),
                surfaceFillOpacityByStyle = new
                {
                    lit = Math.Clamp(preferences.SurfaceFillByStyle.Lit, 0, 100),
                    scientific = Math.Clamp(preferences.SurfaceFillByStyle.Scientific, 0, 100),
                    solidShaded = Math.Clamp(preferences.SurfaceFillByStyle.SolidShaded, 0, 100)
                }
            };
            string json = JsonSerializer.Serialize(payload, JsonOptions);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            Trace.WriteLine($"Failed to save viewport preferences: {ex.Message}", "GammaSandbox Preferences");
            return false;
        }
    }

    public static bool HasPendingGpuStartupSentinel(out string? previousAttemptInfo)
    {
        previousAttemptInfo = null;
        string path = GetStartupSentinelPath();
        try
        {
            if (!File.Exists(path)) return false;
            previousAttemptInfo = File.ReadAllText(path).Trim();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            previousAttemptInfo = ex.Message;
            return false;
        }
    }

    public static void WriteGpuStartupSentinel(string backend, string? adapter)
    {
        string path = GetStartupSentinelPath();
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var payload = new
            {
                startedUtc = DateTimeOffset.UtcNow.ToString("O"),
                pid = Environment.ProcessId,
                backend,
                adapter = adapter ?? "default"
            };
            File.WriteAllText(path, JsonSerializer.Serialize(payload, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Failed to write GPU startup sentinel: {ex.Message}", "GammaSandbox Preferences");
        }
    }

    public static void ClearGpuStartupSentinel()
    {
        string path = GetStartupSentinelPath();
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Failed to clear GPU startup sentinel: {ex.Message}", "GammaSandbox Preferences");
        }
    }

    public static bool TryParse3DBackend(string? value, out Preferred3DBackend mode)
    {
        mode = Preferred3DBackend.Compatibility;
        if (string.IsNullOrWhiteSpace(value)) return false;
        switch (value.Trim().ToLowerInvariant())
        {
            case "compatibility":
            case "classic":
                mode = Preferred3DBackend.Compatibility;
                return true;
            case "auto":
                mode = Preferred3DBackend.Auto;
                return true;
            case "gpu":
            case "angle":
                mode = Preferred3DBackend.Gpu;
                return true;
            case "software":
            case "native-software":
            case "software3d":
                mode = Preferred3DBackend.Software;
                return true;
            default:
                return false;
        }
    }

    public static bool TryParse2DBackend(string? value, out Preferred2DBackend mode)
    {
        mode = Preferred2DBackend.Classic;
        if (string.IsNullOrWhiteSpace(value)) return false;
        switch (value.Trim().ToLowerInvariant())
        {
            case "classic":
                mode = Preferred2DBackend.Classic;
                return true;
            case "vector":
                mode = Preferred2DBackend.Vector;
                return true;
            default:
                return false;
        }
    }

    public static string Describe3DBackend(Preferred3DBackend mode) => mode switch
    {
        Preferred3DBackend.Compatibility => "Compatibility (Classic reference)",
        Preferred3DBackend.Auto => "Auto (GPU with native software fallback)",
        Preferred3DBackend.Gpu => "GPU (OpenGL ES / ANGLE)",
        Preferred3DBackend.Software => "Software 3D (native Geant4 mesh on CPU)",
        _ => mode.ToString()
    };

    public static string Describe2DBackend(Preferred2DBackend mode) => mode switch
    {
        Preferred2DBackend.Classic => "Classic schematic",
        Preferred2DBackend.Vector => "Vector schematic (analytical + native)",
        _ => mode.ToString()
    };

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static SurfaceFillOpacities ReadSurfaceFillOpacities(JsonElement root, List<string> warnings)
    {
        var defaults = SurfaceFillOpacities.Defaults;
        if (TryGetPropertyIgnoreCase(root, "surfaceFillOpacityByStyle", out var styles))
        {
            if (styles.ValueKind == JsonValueKind.Object)
                return new SurfaceFillOpacities(
                    ReadOpacityPercent(styles, "lit", defaults.Lit, warnings),
                    ReadOpacityPercent(styles, "scientific", defaults.Scientific, warnings),
                    ReadOpacityPercent(styles, "solidShaded", defaults.SolidShaded, warnings));

            warnings.Add("Invalid surfaceFillOpacityByStyle; using style defaults.");
            return defaults;
        }

        // The old file wrote 100% even when the user only changed a different preference.
        // Carry a custom shared value into Lit, the style selected when the viewport opens.
        const int legacyDefault = 100;
        int legacy = ReadOpacityPercent(root, "surfaceFillOpacityPercent", legacyDefault, warnings);
        return legacy == legacyDefault ? defaults : defaults with { Lit = legacy };
    }

    private static int ReadOpacityPercent(JsonElement root, string name, int defaultPercent, List<string> warnings)
    {
        if (!TryGetPropertyIgnoreCase(root, name, out var prop))
            return defaultPercent;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out double raw) && double.IsFinite(raw))
        {
            double rounded = Math.Round(raw);
            if (rounded < 0 || rounded > 100)
            {
                warnings.Add($"Out-of-range {name} '{raw}'; clamped to {Math.Clamp(rounded, 0, 100)}%.");
                return (int)Math.Clamp(rounded, 0, 100);
            }
            return (int)rounded;
        }
        warnings.Add($"Invalid {name} '{DescribeElement(prop)}'; defaulted to {defaultPercent}%.");
        return defaultPercent;
    }

    private static string DescribeElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        _ => element.GetRawText()
    };
}
