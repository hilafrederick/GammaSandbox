using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Services;

public sealed record PresetCatalogDiagnostic(string FilePath, string Reason)
{
    public override string ToString() => $"'{FilePath}': {Reason} Using the built-in defaults for this catalog.";
}

public static class PresetCatalogs
{
    private static readonly Lazy<PresetCatalogSet> Effective = new(() => PresetCatalogSet.Load(FindCatalogDirectory()));

    internal static List<DetectorPreset> Detectors => Effective.Value.Detectors;
    internal static EnvironmentCatalog Environments => Effective.Value.Environments;
    internal static IReadOnlyList<ContainerPreset> Containers => Effective.Value.Containers;
    internal static IReadOnlyList<EncapsulationPreset> Encapsulations => Effective.Value.Encapsulations;
    internal static SourceCatalog Sources => Effective.Value.Sources;

    public static string DirectoryPath => Effective.Value.DirectoryPath;
    public static IReadOnlyList<PresetCatalogDiagnostic> Diagnostics => Effective.Value.Diagnostics;

    private static string FindCatalogDirectory()
    {
        string appData = Path.Combine(AppContext.BaseDirectory, "data");
        if (Path.Exists(appData))
            return Path.Combine(appData, "presets");

        // Only source trees qualify as development fallbacks. Once a directory is
        // chosen, missing individual files always use their C# defaults.
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var parent = new DirectoryInfo(start); parent != null; parent = parent.Parent)
            {
                foreach (string project in new[] { parent.FullName, Path.Combine(parent.FullName, "GammaSandbox") })
                {
                    if (File.Exists(Path.Combine(project, "GammaSandbox.csproj")))
                        return Path.Combine(project, "data", "presets");
                }
            }
        }

        return Path.Combine(appData, "presets");
    }
}

internal sealed record EnvironmentCatalog(
    List<EnvironmentPreset> Presets, List<ShieldEnclosureOption> ShieldEnclosures, List<SurroundingsOption> Surroundings)
{
    internal static EnvironmentCatalog CreateDefaults() => new(
        EnvironmentPresetLibrary.CreateDefaults(),
        EnvironmentOptionsLibrary.CreateDefaultShieldEnclosures(),
        EnvironmentOptionsLibrary.CreateDefaultSurroundings());
}

internal sealed record SourceCatalog(
    List<NuclideCocktailPreset> Cocktails, List<DiscreteLinesPreset> PhotonLines, List<SpectrumBinsPreset> SpectrumBins,
    List<EquilibriumPhotonDefinition> EquilibriumPhotons)
{
    internal IReadOnlyList<DiscreteLinesPreset> DiscreteLines { get; private set; } = Array.Empty<DiscreteLinesPreset>();
    internal IReadOnlyList<NuclideCocktailPreset> ExtendedSeries { get; private set; } = Array.Empty<NuclideCocktailPreset>();

    internal void BuildPresetViews()
    {
        DiscreteLines = PhotonLines.Concat(EquilibriumPhotons.Select(p => p.ToPreset())).ToList();
        ExtendedSeries = Cocktails.Where(p => p.Id is ExtendedDecaySeries.ThoriumId or ExtendedDecaySeries.UraniumId).ToList();
    }

    internal static SourceCatalog CreateDefaults() => new(
        NuclideCocktailPresetLibrary.CreateDefaults(), DiscreteLinesPresetLibrary.CreateDefaults(),
        SpectrumBinsPresetLibrary.CreateDefaults(), EquilibriumPhotonLibrary.CreateDefaults());
}

internal sealed class PresetCatalogSet
{
    private const string Schema = "gammasandbox.preset_catalog";
    private const int SchemaVersion = 1;

    private sealed record Document<T>(string Schema, int SchemaVersion, string Catalog, T Data);

    internal List<DetectorPreset> Detectors { get; }
    internal EnvironmentCatalog Environments { get; }
    internal List<ContainerPreset> Containers { get; }
    internal List<EncapsulationPreset> Encapsulations { get; }
    internal SourceCatalog Sources { get; }
    internal string DirectoryPath { get; }
    internal IReadOnlyList<PresetCatalogDiagnostic> Diagnostics { get; }

    private PresetCatalogSet(string directory, bool useFiles)
    {
        DirectoryPath = directory;
        var diagnostics = new List<PresetCatalogDiagnostic>();
        Detectors = Read("detectors", MainViewModel.CreateDefaultDetectorPresets, PresetCatalogValidation.Detectors);
        Environments = Read("environments", EnvironmentCatalog.CreateDefaults, PresetCatalogValidation.Environments);
        Containers = Read("containers", ContainerPresetLibrary.CreateDefaults, PresetCatalogValidation.Containers);
        Encapsulations = Read("encapsulations", EncapsulationPresetLibrary.CreateDefaults, PresetCatalogValidation.Encapsulations);
        Sources = Read("source_presets", SourceCatalog.CreateDefaults, PresetCatalogValidation.Sources);
        Sources.BuildPresetViews();
        Diagnostics = diagnostics.AsReadOnly();

        T Read<T>(string name, Func<T> defaults, Action<T> validate)
        {
            if (!useFiles) return defaults();

            string path = Path.Combine(directory, name + ".json");
            try
            {
                using var file = File.OpenRead(path);
                using var json = JsonDocument.Parse(file, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
                var document = json.Deserialize<Document<JsonElement>>(JsonOptions)
                    ?? throw new InvalidDataException("Expected a catalog document.");
                if (document.Schema != Schema)
                    throw new InvalidDataException($"Schema must be '{Schema}'.");
                if (document.SchemaVersion != SchemaVersion)
                    throw new InvalidDataException($"Unsupported SchemaVersion {document.SchemaVersion}. Expected {SchemaVersion}.");
                if (document.Catalog != name)
                    throw new InvalidDataException($"Catalog must be '{name}'.");

                T data;
                try
                {
                    data = document.Data.Deserialize<T>(JsonOptions)
                        ?? throw new InvalidDataException("Data is required.");
                }
                catch (JsonException ex)
                {
                    string? id = FindPresetId(document.Data, ex.Path);
                    throw new InvalidDataException(id == null ? ex.Message : $"Preset '{id}': {ex.Message}", ex);
                }
                validate(data);
                return data;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                diagnostics.Add(new(path, ex.Message));
                return defaults();
            }
        }
    }

    private static string? FindPresetId(JsonElement data, string? jsonPath)
    {
        if (jsonPath == null) return null;
        int bracket = jsonPath.IndexOf('[');
        if (bracket < 0) return null;
        int end = jsonPath.IndexOf(']', bracket);
        if (end < 0 || !int.TryParse(jsonPath.AsSpan(bracket + 1, end - bracket - 1), out int index))
            return null;

        if (bracket > 1)
        {
            if (data.ValueKind != JsonValueKind.Object) return null;
            string field = jsonPath[2..bracket];
            data = data.EnumerateObject().FirstOrDefault(p => p.Name.Equals(field, StringComparison.OrdinalIgnoreCase)).Value;
        }
        if (data.ValueKind != JsonValueKind.Array || index < 0 || index >= data.GetArrayLength() ||
            data[index].ValueKind != JsonValueKind.Object)
            return null;

        foreach (var property in data[index].EnumerateObject())
        {
            if (property.Name.Equals("Id", StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }
        return null;
    }

    internal static PresetCatalogSet Load(string directory) => new(Path.GetFullPath(directory), useFiles: true);

    internal static PresetCatalogSet CreateDefaults() => new(string.Empty, useFiles: false);

    internal void WriteFiles(string directory)
    {
        Directory.CreateDirectory(directory);
        Write("detectors", Detectors);
        Write("environments", Environments);
        Write("containers", Containers);
        Write("encapsulations", Encapsulations);
        Write("source_presets", Sources);

        void Write<T>(string name, T data) => File.WriteAllText(Path.Combine(directory, name + ".json"),
            JsonSerializer.Serialize(new Document<T>(Schema, SchemaVersion, name, data), JsonOptions));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNameCaseInsensitive = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    if (info.Kind != JsonTypeInfoKind.Object) return;
                    for (int i = info.Properties.Count - 1; i >= 0; i--)
                    {
                        var property = info.Properties[i];
                        if (property.Set == null)
                            info.Properties.RemoveAt(i);
                        else
                            property.IsRequired = true;
                    }
                }
            }
        }
    };
}
