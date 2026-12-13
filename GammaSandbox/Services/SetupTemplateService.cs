using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Services;

/// <summary>
/// Manages creation, validation, JSON serialization, library/file persistence, material bundling,
/// conflict resolution, and transactional application of full and scoped setup templates.
/// </summary>
public sealed class SetupTemplateService
{
    private const double DensityComparisonTolerance = 1e-6;
    private const double ElementFractionComparisonTolerance = 1e-4;

    private enum FileWriteMode { Overwrite, Create, Replace }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Returns the default app-managed templates folder matching <see cref="WindowSettingsService"/> storage discovery
    /// (portable <c>./config/templates</c> if <c>./config</c> exists, otherwise <c>%APPDATA%/GammaSandbox/templates</c>).
    /// </summary>
    public static string GetDefaultTemplatesDirectory()
    {
        string portableConfigDir = Path.Combine(AppContext.BaseDirectory, "config");
        string baseDir = Directory.Exists(portableConfigDir)
            ? portableConfigDir
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) is { Length: > 0 } appData
                ? Path.Combine(appData, "GammaSandbox")
                : portableConfigDir;
        return Path.Combine(baseDir, "templates");
    }

    /// <summary>
    /// Creates a versioned template document from a live or working-copy <see cref="MainViewModel"/>.
    /// </summary>
    public SetupTemplateDocument CreateFromViewModel(
        MainViewModel viewModel,
        SetupTemplateScope scope,
        string name,
        string? description = null,
        string? author = null,
        IEnumerable<string>? tags = null,
        string? templateId = null)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        return CreateFromSnapshot(
            viewModel.CreateConfigurationSnapshot(),
            scope,
            name,
            description,
            author,
            tags,
            templateId);
    }

    /// <summary>
    /// Creates a versioned template document from an <see cref="ExperimentSetupSnapshot"/>.
    /// Scoped templates bundle only the custom materials referenced by that section.
    /// </summary>
    public SetupTemplateDocument CreateFromSnapshot(
        ExperimentSetupSnapshot snapshot,
        SetupTemplateScope scope,
        string name,
        string? description = null,
        string? author = null,
        IEnumerable<string>? tags = null,
        string? templateId = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Template name is required.", nameof(name));

        DateTimeOffset now = DateTimeOffset.UtcNow;
        string trimmedName = name.Trim();
        string resolvedId = string.IsNullOrWhiteSpace(templateId)
            ? GenerateTemplateId(trimmedName)
            : SanitizeIdentifier(templateId.Trim());

        var source = IncludesScope(scope, SetupTemplateScope.Source) ? ExtractSourceData(snapshot) : null;
        var detector = IncludesScope(scope, SetupTemplateScope.Detector) ? ExtractDetectorData(snapshot) : null;
        var environment = IncludesScope(scope, SetupTemplateScope.Environment) ? ExtractEnvironmentData(snapshot) : null;
        var acquisition = IncludesScope(scope, SetupTemplateScope.Acquisition) ? ExtractAcquisitionData(snapshot) : null;
        var physics = IncludesScope(scope, SetupTemplateScope.Physics) ? ExtractPhysicsData(snapshot) : null;

        var customMaterials = BundleCustomMaterials(
            snapshot.CustomMaterials,
            scope,
            source,
            detector,
            environment);

        return new SetupTemplateDocument
        {
            Schema = SetupTemplateDocument.CurrentSchemaId,
            SchemaVersion = SetupTemplateDocument.CurrentSchemaVersion,
            Id = resolvedId,
            Name = trimmedName,
            Description = description?.Trim() ?? string.Empty,
            Author = author?.Trim() ?? string.Empty,
            Tags = NormalizeTags(tags),
            Scope = scope,
            CreatedUtc = now,
            ModifiedUtc = now,
            AppVersion = AppVersion.Informational,
            Source = source,
            Detector = detector,
            Environment = environment,
            Acquisition = acquisition,
            Physics = physics,
            CustomMaterials = customMaterials
        };
    }

    /// <summary>
    /// Validates structural correctness, schema version, required sections, and custom material integrity of a template.
    /// </summary>
    public IReadOnlyList<string> ValidateTemplate(SetupTemplateDocument? template, bool allowMaterialNormalization = true)
    {
        var errors = new List<string>();
        if (template == null)
        {
            errors.Add("Template document is null.");
            return errors;
        }

        if (!string.Equals(template.Schema, SetupTemplateDocument.CurrentSchemaId, StringComparison.Ordinal))
        {
            errors.Add($"Unsupported template schema '{template.Schema}'. Expected '{SetupTemplateDocument.CurrentSchemaId}'.");
        }

        if (template.SchemaVersion != SetupTemplateDocument.CurrentSchemaVersion)
        {
            errors.Add($"Unsupported template schema version {template.SchemaVersion}. Supported version: {SetupTemplateDocument.CurrentSchemaVersion}.");
        }

        if (string.IsNullOrWhiteSpace(template.Name))
        {
            errors.Add("Template name is required.");
        }

        if (template.Tags == null || template.Tags.Any(tag => tag == null))
            errors.Add("Template tags must be a list of strings.");

        if (template.Source is { } source &&
            (source.ActiveNuclides == null || source.ActiveNuclides.Any(n => n == null) ||
             source.DiscreteLines == null || source.DiscreteLines.Any(line => line == null) ||
             source.SpectrumBins == null || source.SpectrumBins.Any(bin => bin == null)))
        {
            errors.Add("Source nuclides, discrete lines, and spectrum bins must be lists without null entries.");
        }

        if (!Enum.IsDefined(template.Scope))
        {
            errors.Add($"Unsupported template scope '{template.Scope}'.");
        }
        else
        {
            if (IncludesScope(template.Scope, SetupTemplateScope.Source) && template.Source == null)
                errors.Add($"Template scope '{template.Scope}' requires a 'Source' section.");
            if (IncludesScope(template.Scope, SetupTemplateScope.Detector) && template.Detector == null)
                errors.Add($"Template scope '{template.Scope}' requires a 'Detector' section.");
            if (IncludesScope(template.Scope, SetupTemplateScope.Environment) && template.Environment == null)
                errors.Add($"Template scope '{template.Scope}' requires an 'Environment' section.");
            if (IncludesScope(template.Scope, SetupTemplateScope.Acquisition) && template.Acquisition == null)
                errors.Add($"Template scope '{template.Scope}' requires an 'Acquisition' section.");
            if (IncludesScope(template.Scope, SetupTemplateScope.Physics) && template.Physics == null)
                errors.Add($"Template scope '{template.Scope}' requires a 'Physics' section.");
        }

        if (template.Source?.PhotonSource != null)
        {
            try
            {
                var lines = template.Source.DiscreteLines
                    .Select(d => new DiscreteLineItem(d.EnergyKeV, d.Intensity, d.Description))
                    .ToList();
                template.Source.PhotonSource.Validate(lines);
            }
            catch (Exception ex)
            {
                errors.Add("Source photon preset validation failed: " + ex.Message);
            }
        }

        if (template.Environment?.FitToAssembly is { } layout &&
            (template.Scope != SetupTemplateScope.Environment || !Enum.IsDefined(layout)))
            errors.Add("FitToAssembly requires an Environment template with a supported layout.");
        if (template.Environment?.Accessory is { } accessory &&
            (!Enum.IsDefined(accessory) || accessory == EnvironmentSetupLayout.LeadBrickCave))
            errors.Add("The environment contains an unsupported experiment accessory.");

        if (template.Physics != null)
        {
            try
            {
                template.Physics.Physics.Validate();
            }
            catch (Exception ex)
            {
                errors.Add("Physics configuration is invalid: " + ex.Message);
            }

            if (template.Physics.CoincidenceWindowMicroseconds <= 0 ||
                !double.IsFinite(template.Physics.CoincidenceWindowMicroseconds))
            {
                errors.Add("Coincidence window must be finite and positive.");
            }
        }

        if (template.Environment?.CustomObjects != null)
        {
            foreach (var obj in template.Environment.CustomObjects)
            {
                if (obj == null)
                {
                    errors.Add("Template contains a null environment custom object entry.");
                    continue;
                }

                foreach (var objError in obj.ValidateParameters(knownMaterials: null))
                {
                    errors.Add(objError.Message);
                }
            }
        }

        if (template.CustomMaterials == null)
        {
            errors.Add("Custom materials must be a list.");
            return errors;
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var material in template.CustomMaterials)
        {
            if (material == null)
            {
                errors.Add("Template contains a null custom material entry.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(material.Id))
            {
                errors.Add("Custom material entry is missing an ID.");
            }
            else if (!seenIds.Add(material.Id))
            {
                errors.Add($"Duplicate custom material ID '{material.Id}' in template.");
            }

            foreach (string matErr in material.ValidationErrors(allowNormalization: allowMaterialNormalization))
            {
                errors.Add($"Custom material '{material.Id}': {matErr}");
            }
        }

        return errors;
    }

    /// <summary>
    /// Serializes a validated <see cref="SetupTemplateDocument"/> to JSON.
    /// </summary>
    public string Serialize(SetupTemplateDocument template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var errors = ValidateTemplate(template, allowMaterialNormalization: true);
        if (errors.Count > 0)
            throw new ArgumentException("Cannot serialize invalid template: " + string.Join("; ", errors), nameof(template));

        return JsonSerializer.Serialize(template, SerializerOptions);
    }

    /// <summary>
    /// Deserializes a template document from JSON, optionally importing legacy <c>detector.json</c> files.
    /// </summary>
    public SetupTemplateDocument Deserialize(string json, bool allowLegacyDetectorJson = true)
        => Deserialize(json, allowLegacyDetectorJson, sharedFileName: null);

    internal SetupTemplateDocument DeserializeSharedFile(string json, string fileName)
        => Deserialize(json, allowLegacyDetectorJson: false, sharedFileName: fileName);

    private SetupTemplateDocument Deserialize(string json, bool allowLegacyDetectorJson, string? sharedFileName)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("Template JSON content is empty.");

        JsonDocument jsonDoc;
        try
        {
            jsonDoc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid JSON template format: " + ex.Message, ex);
        }

        using (jsonDoc)
        {
            if (jsonDoc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Template root JSON value must be an object.");

            bool hasSchema = HasPropertyIgnoreCase(jsonDoc.RootElement, "Schema");
            bool hasVersion = HasPropertyIgnoreCase(jsonDoc.RootElement, "SchemaVersion");

            if (!hasSchema && !hasVersion && LooksLikeLegacyDetectorConfig(jsonDoc.RootElement))
            {
                if (!allowLegacyDetectorJson)
                {
                    throw new InvalidDataException(sharedFileName != null
                        ? "This is a legacy detector configuration. Open it with File > Open setup file…."
                        : "Legacy detector configuration. Use Import to Library to convert it.");
                }

                try
                {
                    return ImportLegacyDetectorConfiguration(json);
                }
                catch (Exception ex) when (ex is ArgumentException or JsonException)
                {
                    throw new InvalidDataException("Invalid legacy detector configuration: " + ex.Message, ex);
                }
            }

            if (sharedFileName != null && !sharedFileName.EndsWith(".gsx.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Opening a shared template this way requires a .gsx.json file.");

            if (!hasSchema || !hasVersion)
                throw new InvalidDataException("Versioned templates require both Schema and SchemaVersion fields.");
        }

        SetupTemplateDocument? template;
        try
        {
            template = JsonSerializer.Deserialize<SetupTemplateDocument>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Failed to deserialize setup template: " + ex.Message, ex);
        }
        catch (NullReferenceException ex)
        {
            // Model setters can reject null entries while the serializer populates nested objects.
            throw new InvalidDataException("Setup template contains an invalid null value in its data.", ex);
        }

        var errors = ValidateTemplate(template, allowMaterialNormalization: true);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid setup template: " + string.Join("; ", errors));
        }

        return template!;
    }

    /// <summary>
    /// Converts a legacy v1 <c>detector.json</c> string (<see cref="DetectorConfigurationPersistence"/>)
    /// into a versioned <see cref="SetupTemplateScope.Detector"/> template document.
    /// </summary>
    public SetupTemplateDocument ImportLegacyDetectorConfiguration(string json, string? templateName = null)
    {
        SimulationConfig config = DetectorConfigurationPersistence.Load(json);
        int presetIdx = MainViewModel.Presets.FindIndex(
            p => string.Equals(p.Id, config.DetectorPresetId, StringComparison.OrdinalIgnoreCase));
        var preset = presetIdx >= 0 ? MainViewModel.Presets[presetIdx] : null;
        bool isEdited = string.IsNullOrEmpty(config.DetectorPresetId) ||
                        string.Equals(config.DetectorPresetId, "custom", StringComparison.OrdinalIgnoreCase) ||
                        preset == null ||
                        preset.IsCustom;

        string name = !string.IsNullOrWhiteSpace(templateName)
            ? templateName.Trim()
            : preset != null && !preset.IsCustom
                ? $"{preset.Name} (Imported)"
                : "Imported Detector Configuration";

        var detector = new DetectorTemplateData
        {
            DetectorCategory = preset?.Family ?? (!string.IsNullOrWhiteSpace(config.DetectorFamily)
                ? config.DetectorFamily
                : DetectorLibrary.Categories[2]),
            SelectedPresetIndex = Math.Max(0, presetIdx),
            SelectedDetectorPresetId = preset?.Id ?? (string.IsNullOrWhiteSpace(config.DetectorPresetId) ? null : config.DetectorPresetId),
            DetectorEdited = isEdited,
            ResolutionMinKeV = config.ResolutionMinKeV,
            ResolutionMaxKeV = config.ResolutionMaxKeV,
            CrystalShape = config.CrystalShape,
            WidthMm = config.WidthMm,
            HeightMm = config.HeightMm,
            ThicknessMm = config.ThicknessMm,
            FrontDeadLayerMm = config.FrontDeadLayerMm,
            SideDeadLayerMm = config.SideDeadLayerMm,
            RearDeadLayerMm = config.RearDeadLayerMm,
            IndependentGeometry = config.UseIndependentGeometry,
            UseMaterialDensityOverride = config.UseMaterialDensityOverride,
            ExpandedCoaxial = config.UseExpandedCoaxial,
            Topology = config.Topology,
            DetectorMaterial = config.DetectorMaterial,
            DetectorRadiusMm = config.DetectorRadiusMm,
            DetectorLengthMm = config.DetectorLengthMm,
            DetectorDensityGcm3 = config.DetectorDensityGcm3,
            CasingThicknessMm = config.CasingThicknessMm,
            WindowThicknessMm = config.WindowThicknessMm,
            WindowMaterial = config.WindowMaterial,
            ReflectorThicknessMm = config.ReflectorThicknessMm,
            OpticalWindowThicknessMm = config.Scintillator.OpticalWindowThicknessMm > 0 || config.LightGuideThicknessMm == 0
                ? config.Scintillator.OpticalWindowThicknessMm
                : config.LightGuideThicknessMm,
            OpticalWindowMaterial = config.Scintillator.OpticalWindowMaterial,
            EnablePmtBackscatter = config.Scintillator.EnablePmtBackscatter,
            PmtLengthMm = config.Scintillator.PmtLengthMm,
            PmtDensityGcm3 = config.Scintillator.PmtDensityGcm3,
            WellRadiusMm = config.Well.RadiusMm,
            WellDepthMm = config.Well.DepthMm,
            WellLinerThicknessMm = config.Well.LinerThicknessMm,
            WellLinerMaterial = config.Well.LinerMaterial,
            CoaxialCoreRadiusMm = config.Coaxial.CoreRadiusMm,
            CoaxialCoreDepthMm = config.Coaxial.CoreDepthMm,
            CoaxialBoreTipRadiusMm = config.Coaxial.BoreTipRadiusMm,
            CoaxialBulletRadiusMm = config.Coaxial.BulletRadiusMm,
            CoaxialOuterDeadLayerMm = config.Coaxial.OuterDeadLayerMm,
            CoaxialInnerDeadLayerMm = config.Coaxial.InnerDeadLayerMm,
            CoaxialContactPinRadiusMm = config.Coaxial.ContactPinRadiusMm,
            CoaxialContactPinLengthMm = config.Coaxial.ContactPinLengthMm,
            CoaxialCopperCupThicknessMm = config.Coaxial.CopperCupThicknessMm,
            CoaxialCopperCupLengthMm = config.Coaxial.CopperCupLengthMm,
            CoaxialCopperCupBottomMm = config.Coaxial.CopperCupBottomMm,
            DetectorXMm = config.DetectorXMm,
            DetectorYMm = config.DetectorYMm,
            DetectorZMm = config.DetectorZMm,
            DetectorTiltThetaDeg = config.DetectorTiltThetaDeg,
            DetectorAzimuthPhiDeg = config.DetectorAzimuthPhiDeg,
            CoeffA = config.ResolutionCoeffA,
            CoeffB = config.ResolutionCoeffB,
            CoeffC = config.ResolutionCoeffC
        };

        var bundledMaterials = BundleCustomMaterials(
            config.CustomMaterials ?? new List<CustomMaterialDefinition>(),
            SetupTemplateScope.Detector,
            source: null,
            detector: detector,
            environment: null);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new SetupTemplateDocument
        {
            Schema = SetupTemplateDocument.CurrentSchemaId,
            SchemaVersion = SetupTemplateDocument.CurrentSchemaVersion,
            Id = GenerateTemplateId(name),
            Name = name,
            Description = "Imported from legacy detector.json configuration.",
            Scope = SetupTemplateScope.Detector,
            CreatedUtc = now,
            ModifiedUtc = now,
            AppVersion = AppVersion.Informational,
            Detector = detector,
            CustomMaterials = bundledMaterials
        };
    }

    public void SaveToFile(SetupTemplateDocument template, string filePath)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Target file path is required.", nameof(filePath));

        string json = Serialize(template);
        WriteAtomicTextFile(filePath, json);
    }

    public async Task SaveToFileAsync(SetupTemplateDocument template, string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Target file path is required.", nameof(filePath));

        string json = Serialize(template);
        await WriteAtomicTextFileAsync(filePath, json, cancellationToken).ConfigureAwait(false);
    }

    public SetupTemplateDocument LoadFromFile(string filePath, bool allowLegacyDetectorJson = true)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Source file path is required.", nameof(filePath));

        string json = File.ReadAllText(filePath, Encoding.UTF8);
        return Deserialize(json, allowLegacyDetectorJson);
    }

    internal IReadOnlyList<SetupTemplateDocument> LoadMeasurementStarters()
    {
        var assembly = typeof(SetupTemplateService).Assembly;
        var resourceNames = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("GammaSandbox.MeasurementStarters.", StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal);

        var starters = new List<SetupTemplateDocument>();
        foreach (string resourceName in resourceNames)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resourceName)!);
            starters.Add(Deserialize(reader.ReadToEnd(), allowLegacyDetectorJson: false));
        }

        return starters;
    }

    public async Task<SetupTemplateDocument> LoadFromFileAsync(
        string filePath,
        bool allowLegacyDetectorJson = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Source file path is required.", nameof(filePath));

        string json = await File.ReadAllTextAsync(filePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return Deserialize(json, allowLegacyDetectorJson);
    }

    /// <summary>
    /// Enumerates valid setup templates, optionally filtered by scope.
    /// </summary>
    public IReadOnlyList<SetupTemplateSummary> ListTemplates(
        SetupTemplateScope? scopeFilter = null,
        string? templatesDirectory = null)
        => ScanLibrary(templatesDirectory).Templates
            .Where(s => scopeFilter == null || s.Scope == scopeFilter)
            .ToArray();

    /// <summary>
    /// Discovers versioned JSON templates and reports failures without hiding valid files.
    /// </summary>
    public SetupTemplateLibraryListing ScanLibrary(string? templatesDirectory = null)
    {
        string root = ResolveDirectory(templatesDirectory);
        var summaries = new List<SetupTemplateSummary>();
        var issues = new List<SetupTemplateLibraryIssue>();
        ScanDirectory(root);

        return new SetupTemplateLibraryListing(
            summaries.OrderByDescending(s => s.ModifiedUtc)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.FilePath, LibraryPathComparer)
                .ToArray(),
            issues.OrderBy(i => i.FilePath, LibraryPathComparer).ToArray());

        void ScanDirectory(string directory)
        {
            string[] entries;
            try
            {
                entries = Directory.GetFileSystemEntries(directory);
            }
            catch (DirectoryNotFoundException) when (LibraryPathComparer.Equals(directory, root))
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                issues.Add(new SetupTemplateLibraryIssue(directory, ex.Message));
                return;
            }

            foreach (string path in entries)
            {
                try
                {
                    var attributes = File.GetAttributes(path);
                    bool isDirectory = attributes.HasFlag(FileAttributes.Directory);
                    if (!isDirectory && !IsTemplateFile(path))
                        continue;

                    EnsureNotLinked(path, attributes);
                    if (isDirectory)
                    {
                        ScanDirectory(path);
                        continue;
                    }

                    var doc = ReadLibraryFile(path);
                    summaries.Add(new SetupTemplateSummary(
                        doc.Id, doc.Name, doc.Description ?? string.Empty, doc.Author ?? string.Empty,
                        doc.Tags.ToArray(), doc.Scope, doc.SchemaVersion, doc.CreatedUtc, doc.ModifiedUtc,
                        path, doc.CustomMaterials.Count, doc.CustomMaterials.Select(m => m.Name).ToArray()));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    issues.Add(new SetupTemplateLibraryIssue(path, ex.Message));
                }
            }
        }
    }

    /// <summary>
    /// Saves or updates a template in the app library directory, returning the saved document and file path.
    /// </summary>
    public (SetupTemplateDocument SavedDocument, string FilePath) SaveToLibrary(
        SetupTemplateDocument template,
        string? templatesDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        string dir = ResolveDirectory(templatesDirectory);
        var errors = ValidateTemplate(template);
        if (errors.Count > 0)
            throw new ArgumentException("Cannot save invalid template: " + string.Join("; ", errors), nameof(template));

        var toSave = template.Clone();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(toSave.Id))
            toSave.Id = GenerateTemplateId(toSave.Name);

        if (toSave.CreatedUtc == default)
            toSave.CreatedUtc = now;
        toSave.ModifiedUtc = now;

        string? existingPath = FindLibraryFileById(dir, toSave.Id);
        if (existingPath == null)
            return (toSave, SaveNewLibraryFile(toSave, dir));

        WriteAtomicTextFile(ResolveLibraryFilePath(existingPath, dir), Serialize(toSave), FileWriteMode.Replace);
        return (toSave, existingPath);
    }

    /// <summary>
    /// Saves a validated copy of a shared template or a converted legacy detector configuration.
    /// </summary>
    public (SetupTemplateDocument SavedDocument, string FilePath) ImportToLibrary(
        string json,
        string? templatesDirectory = null)
    {
        var doc = Deserialize(json, allowLegacyDetectorJson: true);
        string dir = ResolveDirectory(templatesDirectory);
        var usedIds = ScanLibrary(dir).Templates.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(doc.Id) || usedIds.Contains(doc.Id))
        {
            do { doc.Id = GenerateTemplateId(doc.Name); } while (usedIds.Contains(doc.Id));
        }

        return (doc, SaveNewLibraryFile(doc, dir));
    }

    public SetupTemplateDocument LoadFromLibrary(string templateId, string? templatesDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(templateId))
            throw new ArgumentException("Template ID is required.", nameof(templateId));

        string dir = ResolveDirectory(templatesDirectory);
        string? path = FindLibraryFileById(dir, templateId);
        if (path == null)
            throw new FileNotFoundException($"Setup template '{templateId}' was not found in '{dir}'.");

        return LoadLibraryFile(path, dir);
    }

    public bool DeleteFromLibrary(string templateId, string? templatesDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(templateId))
            return false;

        string dir = ResolveDirectory(templatesDirectory);
        string? path = FindLibraryFileById(dir, templateId);
        if (path == null)
            return false;

        DeleteLibraryFile(path, dir);
        return true;
    }

    public SetupTemplateDocument RenameInLibrary(
        string templateId,
        string newName,
        string? newDescription = null,
        string? templatesDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(templateId))
            throw new ArgumentException("Template ID is required.", nameof(templateId));
        if (string.IsNullOrWhiteSpace(newName))
            throw new ArgumentException("New template name is required.", nameof(newName));

        string dir = ResolveDirectory(templatesDirectory);
        string path = FindLibraryFileById(dir, templateId)
            ?? throw new FileNotFoundException($"Setup template '{templateId}' was not found in '{dir}'.");
        return RenameLibraryFile(path, newName, newDescription, templatesDirectory: dir);
    }

    public SetupTemplateDocument LoadLibraryFile(string filePath, string? templatesDirectory = null)
        => ReadLibraryFile(ResolveLibraryFilePath(filePath, templatesDirectory));

    public void DeleteLibraryFile(string filePath, string? templatesDirectory = null)
        => File.Delete(ResolveLibraryFilePath(filePath, templatesDirectory));

    public SetupTemplateDocument RenameLibraryFile(
        string filePath,
        string newName,
        string? newDescription = null,
        string? author = null,
        IEnumerable<string>? tags = null,
        string? templatesDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(newName))
            throw new ArgumentException("New template name is required.", nameof(newName));

        string path = ResolveLibraryFilePath(filePath, templatesDirectory);
        var doc = ReadLibraryFile(path);
        doc.Name = newName.Trim();
        if (newDescription != null)
            doc.Description = newDescription.Trim();
        if (author != null)
            doc.Author = author.Trim();
        if (tags != null)
            doc.Tags = NormalizeTags(tags);
        doc.ModifiedUtc = DateTimeOffset.UtcNow;
        WriteAtomicTextFile(path, Serialize(doc), FileWriteMode.Replace);
        return doc;
    }

    /// <summary>
    /// Compares custom materials bundled in a template against the target workspace custom material list.
    /// Equivalent definitions match silently; differing same-ID definitions are reported as conflicts.
    /// </summary>
    public MaterialConflictAnalysis AnalyzeMaterialConflicts(
        IReadOnlyList<CustomMaterialDefinition> workspaceMaterials,
        SetupTemplateDocument template)
    {
        ArgumentNullException.ThrowIfNull(workspaceMaterials);
        ArgumentNullException.ThrowIfNull(template);

        var existingById = new Dictionary<string, CustomMaterialDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in workspaceMaterials)
        {
            if (existing != null && !string.IsNullOrWhiteSpace(existing.Id))
                existingById[existing.Id] = existing;
        }

        var identical = new List<CustomMaterialDefinition>();
        var added = new List<CustomMaterialDefinition>();
        var conflicts = new List<MaterialConflict>();

        foreach (var incoming in template.CustomMaterials)
        {
            if (incoming == null || string.IsNullOrWhiteSpace(incoming.Id))
                continue;

            var normalizedIncoming = CloneMaterialNormalized(incoming, normalize: true);
            if (!existingById.TryGetValue(normalizedIncoming.Id, out var existing))
            {
                added.Add(normalizedIncoming);
                continue;
            }

            var normalizedExisting = CloneMaterialNormalized(existing, normalize: true);
            var diffs = DescribeMaterialDifferences(normalizedExisting, normalizedIncoming);
            if (diffs.Count == 0)
            {
                identical.Add(normalizedIncoming);
            }
            else
            {
                conflicts.Add(new MaterialConflict(
                    normalizedExisting.Id,
                    normalizedExisting,
                    normalizedIncoming,
                    diffs));
            }
        }

        return new MaterialConflictAnalysis(identical, added, conflicts);
    }

    /// <summary>
    /// Checks whether two <see cref="CustomMaterialDefinition"/> instances define the same physical material
    /// (case-insensitive ID, name, category, density, and normalized elemental composition).
    /// </summary>
    public static bool AreMaterialsEquivalent(CustomMaterialDefinition a, CustomMaterialDefinition b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        var normA = CloneMaterialNormalized(a, normalize: true);
        var normB = CloneMaterialNormalized(b, normalize: true);
        return DescribeMaterialDifferences(normA, normB).Count == 0;
    }

    /// <summary>
    /// Applies a template onto a <see cref="MainViewModel"/>.
    /// Live view models validate on an isolated copy and commit transactionally via <see cref="MainViewModel.CommitConfigurationFromWorkingCopy"/>;
    /// working copies (<see cref="MainViewModel.IsWorkingCopy"/>) update in-place after pre-validation with full rollback on error.
    /// </summary>
    public SetupTemplateApplyResult ApplyToViewModel(
        MainViewModel targetViewModel,
        SetupTemplateDocument template,
        SetupTemplateApplyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(targetViewModel);
        ArgumentNullException.ThrowIfNull(template);
        options ??= new SetupTemplateApplyOptions();

        if (!targetViewModel.CanEditParameters)
        {
            return new SetupTemplateApplyResult
            {
                Succeeded = false,
                ErrorMessage = "Cannot apply a setup template while a simulation or acquisition is running."
            };
        }

        ExperimentSetupSnapshot currentSnapshot = targetViewModel.CreateConfigurationSnapshot();
        var (applyResult, mergedSnapshot) = ApplyToSnapshot(currentSnapshot, template, options);
        if (!applyResult.Succeeded || mergedSnapshot == null)
            return applyResult;

        MainViewModel verificationCopy = targetViewModel.CreateConfigurationWorkingCopy();
        bool hasOnlyGeometryWarnings = false;
        try
        {
            verificationCopy.ApplyConfigurationSnapshot(mergedSnapshot);
            if (options.ValidateResult)
            {
                // Draft-only fits must preserve existing relative amounts. The live commit still validates its normalized clone.
                bool draftFit = targetViewModel.IsWorkingCopy && template.Environment?.FitToAssembly != null;
                var configErrors = verificationCopy.ValidateConfiguration(allowMaterialNormalization: draftFit);
                if (configErrors.Count > 0)
                {
                    if (options.AllowGeometryWarnings)
                    {
                        var warningMessages = verificationCopy.GetGeometryWarningSummary().Messages
                            .ToHashSet(StringComparer.Ordinal);
                        var nonGeometryErrors = configErrors
                            .Where(e => !warningMessages.Contains(e.Message))
                            .Select(e => e.Message)
                            .ToArray();
                        if (nonGeometryErrors.Length == 0)
                        {
                            hasOnlyGeometryWarnings = true;
                        }
                        else
                        {
                            return new SetupTemplateApplyResult
                            {
                                Succeeded = false,
                                ValidationErrors = nonGeometryErrors,
                                MaterialResolutions = applyResult.MaterialResolutions,
                                RemappedMaterialIds = applyResult.RemappedMaterialIds,
                                ErrorMessage = "Template produced an invalid configuration: " + string.Join("; ", nonGeometryErrors)
                            };
                        }
                    }
                    else
                    {
                        var messages = configErrors.Select(e => e.Message).ToArray();
                        return new SetupTemplateApplyResult
                        {
                            Succeeded = false,
                            ValidationErrors = messages,
                            MaterialResolutions = applyResult.MaterialResolutions,
                            RemappedMaterialIds = applyResult.RemappedMaterialIds,
                            ErrorMessage = "Template produced an invalid configuration: " + string.Join("; ", messages)
                        };
                    }
                }
            }
        }
        catch (Exception ex)
        {
            return new SetupTemplateApplyResult
            {
                Succeeded = false,
                ValidationErrors = new[] { ex.Message },
                MaterialResolutions = applyResult.MaterialResolutions,
                RemappedMaterialIds = applyResult.RemappedMaterialIds,
                ErrorMessage = ex.Message
            };
        }

        if (!targetViewModel.IsWorkingCopy && options.CommitChanges)
        {
            if (hasOnlyGeometryWarnings)
                targetViewModel.CommitWithGeometryWarnings(verificationCopy);
            else
                targetViewModel.CommitConfigurationFromWorkingCopy(verificationCopy);
        }
        else
        {
            targetViewModel.ApplyConfigurationSnapshot(mergedSnapshot);
            if (mergedSnapshot.HasGeometryChanges(currentSnapshot))
            {
                targetViewModel.NotifyGeometryChanged();
            }
        }

        return applyResult;
    }

    /// <summary>
    /// Produces an updated <see cref="ExperimentSetupSnapshot"/> by merging only the sections covered by <paramref name="template"/>
    /// and resolving bundled custom materials according to <paramref name="options"/>. Never mutates <paramref name="baseSnapshot"/> on failure.
    /// </summary>
    public (SetupTemplateApplyResult Result, ExperimentSetupSnapshot? UpdatedSnapshot) ApplyToSnapshot(
        ExperimentSetupSnapshot baseSnapshot,
        SetupTemplateDocument template,
        SetupTemplateApplyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        ArgumentNullException.ThrowIfNull(template);
        options ??= new SetupTemplateApplyOptions();

        var templateErrors = ValidateTemplate(template, allowMaterialNormalization: options.AutoNormalizeMaterials);
        if (templateErrors.Count > 0)
        {
            return (new SetupTemplateApplyResult
            {
                Succeeded = false,
                ValidationErrors = templateErrors,
                ErrorMessage = "Template validation failed: " + string.Join("; ", templateErrors)
            }, null);
        }

        var doc = template.Clone();
        TemplateMaterialMergeMode mergeMode = ResolveEffectiveMergeMode(doc.Scope, options);
        var resolutions = new List<MaterialResolutionRecord>();
        var unresolvedConflicts = new List<MaterialConflict>();
        var remappedIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sectionRefRewrites = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        List<CustomMaterialDefinition> nextMaterials;
        if (doc.Scope is SetupTemplateScope.Acquisition or SetupTemplateScope.Physics)
        {
            nextMaterials = baseSnapshot.CustomMaterials.Select(m => m.Clone()).ToList();
        }
        else if (mergeMode == TemplateMaterialMergeMode.ReplaceWorkspace)
        {
            nextMaterials = new List<CustomMaterialDefinition>(doc.CustomMaterials.Count);
            foreach (var incoming in doc.CustomMaterials)
            {
                var prepared = CloneMaterialNormalized(incoming, options.AutoNormalizeMaterials);
                nextMaterials.Add(prepared);
                resolutions.Add(new MaterialResolutionRecord(
                    prepared.Id,
                    prepared.Id,
                    prepared.Name,
                    MaterialResolutionAction.ReplacedWorkspace));
            }
        }
        else
        {
            nextMaterials = ResolveAndMergeMaterials(
                baseSnapshot.CustomMaterials,
                doc.CustomMaterials,
                options,
                resolutions,
                unresolvedConflicts,
                remappedIds,
                sectionRefRewrites);

            if (unresolvedConflicts.Count > 0)
            {
                string summary = string.Join(", ", unresolvedConflicts.Select(c => c.MaterialId));
                return (new SetupTemplateApplyResult
                {
                    Succeeded = false,
                    AbortedDueToMaterialConflicts = true,
                    UnresolvedConflicts = unresolvedConflicts,
                    MaterialResolutions = resolutions,
                    RemappedMaterialIds = remappedIds,
                    ErrorMessage = $"Material conflict(s) aborted template apply: {summary}"
                }, null);
            }
        }

        if (sectionRefRewrites.Count > 0)
        {
            RemapDocumentMaterialReferences(doc, sectionRefRewrites);
        }

        double? adjustedStandoff = null;
        if (doc.Environment is { FitToAssembly: { } layout } environment)
        {
            var candidate = new MainViewModel(isWorkingCopy: true);
            candidate.ApplyConfigurationSnapshot(baseSnapshot);
            try
            {
                if (layout == EnvironmentSetupLayout.LeadBrickCave)
                    candidate.ApplyEnvironmentEnclosureDefaults(EnvironmentPresetLibrary.ResolvePresetIndex(EnvironmentPresetLibrary.LeadBrickCaveId));
                else
                    candidate.ActiveEnvironmentAccessory = layout;

                adjustedStandoff = EnvironmentSetupFitter.Compose(candidate, environment);
                baseSnapshot = candidate.CreateConfigurationSnapshot();
                doc.Environment = ExtractEnvironmentData(baseSnapshot);
            }
            catch (InvalidDataException ex)
            {
                return (new SetupTemplateApplyResult { ErrorMessage = ex.Message }, null);
            }
        }
        else if (doc.Environment is { } savedEnvironment)
        {
            // Earlier templates stored the insert as the entire environment preset.
            if (EnvironmentAccessoryLibrary.ResolveLegacyPreset(savedEnvironment.EnvironmentPresetId) is { } legacyAccessory)
            {
                savedEnvironment.EnvironmentPresetId = "bare";
                savedEnvironment.Accessory ??= legacyAccessory;
                foreach (var obj in savedEnvironment.CustomObjects.Where(obj => obj.IsPresetObject)) obj.IsAccessoryObject = true;
            }
            else if (string.Equals(savedEnvironment.EnvironmentPresetId, "lead-brick-cave", StringComparison.OrdinalIgnoreCase))
            {
                savedEnvironment.EnvironmentPresetId = EnvironmentPresetLibrary.LeadBrickCaveId;
            }
        }

        var updated = MergeSnapshot(baseSnapshot, doc, nextMaterials);
        return (new SetupTemplateApplyResult
        {
            Succeeded = true,
            AdjustedSourceStandoffMm = adjustedStandoff,
            MaterialResolutions = resolutions,
            RemappedMaterialIds = remappedIds
        }, updated);
    }

    private static bool IncludesScope(SetupTemplateScope templateScope, SetupTemplateScope section)
        => templateScope == SetupTemplateScope.FullSetup || templateScope == section;

    private static TemplateMaterialMergeMode ResolveEffectiveMergeMode(
        SetupTemplateScope scope,
        SetupTemplateApplyOptions options)
    {
        if (scope is SetupTemplateScope.FullSetup or SetupTemplateScope.Materials)
        {
            if (options.MaterialMergeMode.HasValue)
                return options.MaterialMergeMode.Value;
            return scope == SetupTemplateScope.FullSetup
                ? TemplateMaterialMergeMode.ReplaceWorkspace
                : TemplateMaterialMergeMode.MergeWithWorkspace;
        }

        // Scoped component templates must never delete unrelated workspace materials.
        return TemplateMaterialMergeMode.MergeWithWorkspace;
    }

    private static List<CustomMaterialDefinition> ResolveAndMergeMaterials(
        IReadOnlyList<CustomMaterialDefinition> existingMaterials,
        IReadOnlyList<CustomMaterialDefinition> incomingMaterials,
        SetupTemplateApplyOptions options,
        List<MaterialResolutionRecord> resolutions,
        List<MaterialConflict> unresolvedConflicts,
        Dictionary<string, string> remappedIds,
        Dictionary<string, string> sectionRefRewrites)
    {
        var merged = existingMaterials.Where(m => m != null).Select(m => m.Clone()).ToList();
        var usedIds = new HashSet<string>(merged.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
        var usedNames = new HashSet<string>(merged.Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
        var incomingIds = new HashSet<string>(
            incomingMaterials.Where(m => m != null && !string.IsNullOrWhiteSpace(m.Id)).Select(m => m.Id),
            StringComparer.OrdinalIgnoreCase);

        foreach (var rawIncoming in incomingMaterials)
        {
            if (rawIncoming == null || string.IsNullOrWhiteSpace(rawIncoming.Id))
                continue;

            var incoming = CloneMaterialNormalized(rawIncoming, options.AutoNormalizeMaterials);
            int existingIdx = merged.FindIndex(
                m => string.Equals(m.Id, incoming.Id, StringComparison.OrdinalIgnoreCase));

            if (existingIdx < 0)
            {
                merged.Add(incoming);
                usedIds.Add(incoming.Id);
                usedNames.Add(incoming.Name);
                resolutions.Add(new MaterialResolutionRecord(
                    incoming.Id, incoming.Id, incoming.Name, MaterialResolutionAction.Added));
                continue;
            }

            var existing = merged[existingIdx];
            var diffs = DescribeMaterialDifferences(
                CloneMaterialNormalized(existing, normalize: true),
                CloneMaterialNormalized(incoming, normalize: true));

            if (diffs.Count == 0)
            {
                resolutions.Add(new MaterialResolutionRecord(
                    incoming.Id, existing.Id, existing.Name, MaterialResolutionAction.MatchedIdentical));
                RegisterRewriteAliases(sectionRefRewrites, incoming.Id, incoming.Name, existing.Id, incomingIds);
                continue;
            }

            var conflict = new MaterialConflict(
                existing.Id,
                existing.Clone(),
                incoming.Clone(),
                diffs);

            MaterialConflictResolution strategy = ResolveConflictStrategy(conflict, options);
            switch (strategy)
            {
                case MaterialConflictResolution.Abort:
                    unresolvedConflicts.Add(conflict);
                    break;

                case MaterialConflictResolution.KeepExisting:
                    resolutions.Add(new MaterialResolutionRecord(
                        incoming.Id, existing.Id, existing.Name, MaterialResolutionAction.KeptExisting));
                    RegisterRewriteAliases(sectionRefRewrites, incoming.Id, incoming.Name, existing.Id, incomingIds);
                    break;

                case MaterialConflictResolution.OverwriteExisting:
                    merged[existingIdx] = incoming;
                    usedNames.Add(incoming.Name);
                    resolutions.Add(new MaterialResolutionRecord(
                        incoming.Id, incoming.Id, incoming.Name, MaterialResolutionAction.OverwroteExisting));
                    RegisterRewriteAliases(sectionRefRewrites, incoming.Id, incoming.Name, incoming.Id, incomingIds);
                    break;

                case MaterialConflictResolution.ImportAsCopy:
                    string newId = GenerateUniqueValue(incoming.Id + "_imported", usedIds);
                    string baseName = string.IsNullOrWhiteSpace(incoming.Name) ? incoming.Id : incoming.Name;
                    string newName = GenerateUniqueName(baseName, usedNames);

                    var copy = incoming.Clone();
                    copy.Id = newId;
                    copy.Name = newName;

                    merged.Add(copy);
                    usedIds.Add(newId);
                    usedNames.Add(newName);
                    remappedIds[incoming.Id] = newId;
                    RegisterRewriteAliases(sectionRefRewrites, incoming.Id, incoming.Name, newId, incomingIds);
                    resolutions.Add(new MaterialResolutionRecord(
                        incoming.Id, newId, newName, MaterialResolutionAction.ImportedAsCopy));
                    break;

                default:
                    unresolvedConflicts.Add(conflict);
                    break;
            }
        }

        return merged;
    }

    private static MaterialConflictResolution ResolveConflictStrategy(
        MaterialConflict conflict,
        SetupTemplateApplyOptions options)
    {
        if (options.PerMaterialResolutions.TryGetValue(conflict.MaterialId, out var explicitStrategy))
            return explicitStrategy;
        if (options.ConflictResolver != null)
            return options.ConflictResolver(conflict);
        return options.ConflictResolution;
    }

    private static void RegisterRewriteAliases(
        Dictionary<string, string> rewrites,
        string incomingId,
        string incomingName,
        string targetId,
        HashSet<string> incomingIds)
    {
        if (!string.IsNullOrWhiteSpace(incomingId) &&
            !string.Equals(incomingId, targetId, StringComparison.OrdinalIgnoreCase))
        {
            rewrites[incomingId] = targetId;
        }

        if (!string.IsNullOrWhiteSpace(incomingName) &&
            !string.Equals(incomingName, targetId, StringComparison.OrdinalIgnoreCase) &&
            !incomingIds.Contains(incomingName))
        {
            rewrites[incomingName] = targetId;
        }
    }

    private static void RemapDocumentMaterialReferences(
        SetupTemplateDocument doc,
        IReadOnlyDictionary<string, string> rewrites)
    {
        string Rewrite(string value)
            => !string.IsNullOrWhiteSpace(value) && rewrites.TryGetValue(value, out string? replacement)
                ? replacement
                : value;

        if (doc.Source != null)
        {
            doc.Source.MatrixMaterial = Rewrite(doc.Source.MatrixMaterial);
            doc.Source.ContainerWallMaterial = Rewrite(doc.Source.ContainerWallMaterial);
            doc.Source.EncapsulationBodyMaterial = Rewrite(doc.Source.EncapsulationBodyMaterial);
            doc.Source.EncapsulationWindowMaterial = Rewrite(doc.Source.EncapsulationWindowMaterial);
            doc.Source.EncapsulationPlugMaterial = Rewrite(doc.Source.EncapsulationPlugMaterial);
            doc.Source.EncapsulationBackingMaterial = Rewrite(doc.Source.EncapsulationBackingMaterial);
        }

        if (doc.Detector != null)
        {
            doc.Detector.DetectorMaterial = Rewrite(doc.Detector.DetectorMaterial);
            doc.Detector.WindowMaterial = Rewrite(doc.Detector.WindowMaterial);
            doc.Detector.WellLinerMaterial = Rewrite(doc.Detector.WellLinerMaterial);
            doc.Detector.OpticalWindowMaterial = Rewrite(doc.Detector.OpticalWindowMaterial);
        }

        if (doc.Environment != null)
        {
            doc.Environment.EnvironmentShieldMaterial = Rewrite(doc.Environment.EnvironmentShieldMaterial);
            doc.Environment.EnvironmentTinLinerMaterial = Rewrite(doc.Environment.EnvironmentTinLinerMaterial);
            doc.Environment.EnvironmentCopperLinerMaterial = Rewrite(doc.Environment.EnvironmentCopperLinerMaterial);
            doc.Environment.EnvironmentTableMaterial = Rewrite(doc.Environment.EnvironmentTableMaterial);
            doc.Environment.EnvironmentWallMaterial = Rewrite(doc.Environment.EnvironmentWallMaterial);
            if (doc.Environment.CustomObjects != null)
            {
                foreach (var obj in doc.Environment.CustomObjects)
                {
                    if (obj != null)
                        obj.MaterialId = Rewrite(obj.MaterialId);
                }
            }
        }
    }

    private static List<CustomMaterialDefinition> BundleCustomMaterials(
        IReadOnlyList<CustomMaterialDefinition> workspaceMaterials,
        SetupTemplateScope scope,
        SourceTemplateData? source,
        DetectorTemplateData? detector,
        EnvironmentTemplateData? environment)
    {
        var bundled = new List<CustomMaterialDefinition>();
        var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (scope is SetupTemplateScope.FullSetup or SetupTemplateScope.Materials)
        {
            foreach (var material in workspaceMaterials)
            {
                if (material != null && !string.IsNullOrWhiteSpace(material.Id) && addedIds.Add(material.Id))
                    bundled.Add(CloneMaterialNormalized(material, normalize: true));
            }
            return bundled;
        }

        var referencedTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectMaterialReferences(source, detector, environment, referencedTokens);
        if (referencedTokens.Count == 0)
            return bundled;

        foreach (var material in workspaceMaterials)
        {
            if (material == null || string.IsNullOrWhiteSpace(material.Id))
                continue;

            bool isReferenced = referencedTokens.Contains(material.Id) ||
                                (!string.IsNullOrWhiteSpace(material.Name) && referencedTokens.Contains(material.Name));

            if (isReferenced && addedIds.Add(material.Id))
                bundled.Add(CloneMaterialNormalized(material, normalize: true));
        }

        return bundled;
    }

    private static void CollectMaterialReferences(
        SourceTemplateData? source,
        DetectorTemplateData? detector,
        EnvironmentTemplateData? environment,
        HashSet<string> tokens)
    {
        static void AddIfPresent(HashSet<string> set, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                set.Add(value.Trim());
        }

        if (source != null)
        {
            AddIfPresent(tokens, source.MatrixMaterial);
            AddIfPresent(tokens, source.ContainerWallMaterial);
            AddIfPresent(tokens, source.EncapsulationBodyMaterial);
            AddIfPresent(tokens, source.EncapsulationWindowMaterial);
            AddIfPresent(tokens, source.EncapsulationPlugMaterial);
            AddIfPresent(tokens, source.EncapsulationBackingMaterial);
        }

        if (detector != null)
        {
            AddIfPresent(tokens, detector.DetectorMaterial);
            AddIfPresent(tokens, detector.WindowMaterial);
            AddIfPresent(tokens, detector.WellLinerMaterial);
            AddIfPresent(tokens, detector.OpticalWindowMaterial);
        }

        if (environment != null)
        {
            AddIfPresent(tokens, environment.EnvironmentShieldMaterial);
            AddIfPresent(tokens, environment.EnvironmentTinLinerMaterial);
            AddIfPresent(tokens, environment.EnvironmentCopperLinerMaterial);
            AddIfPresent(tokens, environment.EnvironmentTableMaterial);
            AddIfPresent(tokens, environment.EnvironmentWallMaterial);
            if (environment.CustomObjects != null)
            {
                foreach (var obj in environment.CustomObjects)
                {
                    if (obj != null)
                        AddIfPresent(tokens, obj.MaterialId);
                }
            }
        }
    }

    private static SourceTemplateData ExtractSourceData(ExperimentSetupSnapshot s)
    {
        var containersForGeom = ContainerPresetLibrary.Presets
            .Where(p => string.Equals(p.Geometry, s.SourceGeometry, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return new SourceTemplateData
        {
            SelectedEmissionMode = s.SelectedEmissionMode,
            SelectedCocktailPresetIndex = s.SelectedCocktailPresetIndex,
            SelectedCocktailPresetId = s.SelectedCocktailPresetId ?? ResolvePresetIdByIndex(NuclideCocktailPresetLibrary.Presets, s.SelectedCocktailPresetIndex, p => p.Id),
            SelectedAddNuclideIndex = s.SelectedAddNuclideIndex,
            SelectedAddNuclideId = s.SelectedAddNuclideId ?? ResolvePresetIdByIndex(RadionuclideLibrary.All, s.SelectedAddNuclideIndex, n => n.Id),
            SelectedNuclideIndex = s.SelectedNuclideIndex,
            SelectedNuclideId = s.SelectedNuclideId ?? ResolvePresetIdByIndex(RadionuclideLibrary.All, s.SelectedNuclideIndex, n => n.Id),
            ActivityKBq = s.ActivityKBq ?? 37.0,
            CoolingTimeMinutes = s.CoolingTimeMinutes,
            LiveTimeSeconds = s.LiveTimeSeconds ?? 60.0,
            ActiveNuclides = s.ActiveNuclides.Select(n => new TemplateNuclideItem(
                n.NuclideId, n.NuclideName, n.ActivityKBq, n.IsEnabled, n.CoolingTimeMinutes, n.LiveTimeSeconds, n.Support)).ToList(),

            SelectedDiscretePresetIndex = s.SelectedDiscretePresetIndex,
            SelectedDiscretePresetId = s.SelectedDiscretePresetId ?? ResolvePresetIdByIndex(DiscreteLinesPresetLibrary.Presets, s.SelectedDiscretePresetIndex, p => p.Id),
            PhotonSource = s.PhotonSource,
            NewLineEnergyKeV = s.NewLineEnergyKeV,
            NewLineIntensity = s.NewLineIntensity,
            NewLineDescription = s.NewLineDescription,
            DiscreteLinesTextInput = s.DiscreteLinesTextInput,
            DiscreteLines = s.DiscreteLines.Select(d => new TemplateDiscreteLineItem(
                d.EnergyKeV, d.Intensity, d.Description)).ToList(),

            SelectedSpectrumPresetIndex = s.SelectedSpectrumPresetIndex,
            SelectedSpectrumPresetId = ResolvePresetIdByIndex(SpectrumBinsPresetLibrary.Presets, s.SelectedSpectrumPresetIndex, p => p.Id),
            SpectrumBinsTextInput = s.SpectrumBinsTextInput,
            SpectrumBins = s.SpectrumBins.Select(b => new TemplateSpectrumBinItem(
                b.MinEnergyKeV, b.MaxEnergyKeV, b.Weight)).ToList(),

            SourceGeometry = s.SourceGeometry,
            SelectedSourceGeometryIndex = s.SelectedSourceGeometryIndex,
            SelectedContainerPresetIndex = s.SelectedContainerPresetIndex,
            SelectedContainerPresetId = ResolvePresetIdByIndex(containersForGeom, s.SelectedContainerPresetIndex, p => p.Id),
            SourceInWell = s.SourceInWell,
            StandoffDistanceMm = s.StandoffDistanceMm,
            SourceDiskRadiusMm = s.SourceDiskRadiusMm,
            VialOuterRadiusMm = s.VialOuterRadiusMm,
            VialHeightMm = s.VialHeightMm,
            MatrixFillHeightMm = s.MatrixFillHeightMm,
            MarinelliOuterRadiusMm = s.MarinelliOuterRadiusMm,
            MarinelliTotalHeightMm = s.MarinelliTotalHeightMm,
            MarinelliWellDepthMm = s.MarinelliWellDepthMm,
            MarinelliAnnularGapMm = s.MarinelliAnnularGapMm,
            MatrixMaterial = s.MatrixMaterial,
            MatrixDensityGcm3 = s.MatrixDensityGcm3,
            ContainerWallMm = s.ContainerWallMm,
            ContainerWallMaterial = s.ContainerWallMaterial,

            SelectedEncapsulationPresetIndex = s.SelectedEncapsulationPresetIndex,
            SelectedEncapsulationPresetId = ResolvePresetIdByIndex(EncapsulationPresetLibrary.Presets, s.SelectedEncapsulationPresetIndex, p => p.Id),
            EncapsulationEnabled = s.EncapsulationEnabled,
            EncapsulationPreset = s.EncapsulationPreset,
            EncapsulationInverted = s.EncapsulationInverted,
            EncapsulationBodyMaterial = s.EncapsulationBodyMaterial,
            EncapsulationBodyDiameterMm = s.EncapsulationBodyDiameterMm,
            EncapsulationBodyThicknessMm = s.EncapsulationBodyThicknessMm,
            EncapsulationWellDiameterMm = s.EncapsulationWellDiameterMm,
            EncapsulationWindowThicknessMm = s.EncapsulationWindowThicknessMm,
            EncapsulationWindowMaterial = s.EncapsulationWindowMaterial,
            EncapsulationPlugMaterial = s.EncapsulationPlugMaterial,
            EncapsulationActiveDiameterMm = s.EncapsulationActiveDiameterMm,
            EncapsulationActiveThicknessMm = s.EncapsulationActiveThicknessMm,
            EncapsulationBackingMaterial = s.EncapsulationBackingMaterial,
            EncapsulationBackingThicknessMm = s.EncapsulationBackingThicknessMm,
            EncapsulationEdited = s.EncapsulationEdited,
            SourceXMm = s.SourceXMm,
            SourceYMm = s.SourceYMm,
            SourceZMm = s.SourceZMm,
            SourceTiltThetaDeg = s.SourceTiltThetaDeg,
            SourceAzimuthPhiDeg = s.SourceAzimuthPhiDeg
        };
    }

    private static DetectorTemplateData ExtractDetectorData(ExperimentSetupSnapshot s)
    {
        return new DetectorTemplateData
        {
            DetectorCategory = s.DetectorCategory,
            SelectedPresetIndex = s.SelectedPresetIndex,
            SelectedDetectorPresetId = ResolvePresetIdByIndex(MainViewModel.Presets, s.SelectedPresetIndex, p => p.Id),
            DetectorEdited = s.DetectorEdited,
            ResolutionMinKeV = s.ResolutionMinKeV,
            ResolutionMaxKeV = s.ResolutionMaxKeV,
            CrystalShape = s.CrystalShape,
            WidthMm = s.WidthMm,
            HeightMm = s.HeightMm,
            ThicknessMm = s.ThicknessMm,
            FrontDeadLayerMm = s.FrontDeadLayerMm,
            SideDeadLayerMm = s.SideDeadLayerMm,
            RearDeadLayerMm = s.RearDeadLayerMm,
            IndependentGeometry = s.IndependentGeometry,
            UseMaterialDensityOverride = s.UseMaterialDensityOverride,
            ExpandedCoaxial = s.ExpandedCoaxial,
            Topology = s.Topology,
            DetectorMaterial = s.DetectorMaterial,
            DetectorRadiusMm = s.DetectorRadiusMm,
            DetectorLengthMm = s.DetectorLengthMm,
            DetectorDensityGcm3 = s.DetectorDensityGcm3,
            CasingThicknessMm = s.CasingThicknessMm,
            WindowThicknessMm = s.WindowThicknessMm,
            WindowMaterial = s.WindowMaterial,
            ReflectorThicknessMm = s.ReflectorThicknessMm,
            OpticalWindowThicknessMm = s.OpticalWindowThicknessMm,
            OpticalWindowMaterial = s.OpticalWindowMaterial,
            EnablePmtBackscatter = s.EnablePmtBackscatter,
            PmtLengthMm = s.PmtLengthMm,
            PmtDensityGcm3 = s.PmtDensityGcm3,
            WellRadiusMm = s.WellRadiusMm,
            WellDepthMm = s.WellDepthMm,
            WellLinerThicknessMm = s.WellLinerThicknessMm,
            WellLinerMaterial = s.WellLinerMaterial,
            CoaxialCoreRadiusMm = s.CoaxialCoreRadiusMm,
            CoaxialCoreDepthMm = s.CoaxialCoreDepthMm,
            CoaxialBoreTipRadiusMm = s.CoaxialBoreTipRadiusMm,
            CoaxialBulletRadiusMm = s.CoaxialBulletRadiusMm,
            CoaxialOuterDeadLayerMm = s.CoaxialOuterDeadLayerMm,
            CoaxialInnerDeadLayerMm = s.CoaxialInnerDeadLayerMm,
            CoaxialContactPinRadiusMm = s.CoaxialContactPinRadiusMm,
            CoaxialContactPinLengthMm = s.CoaxialContactPinLengthMm,
            CoaxialCopperCupThicknessMm = s.CoaxialCopperCupThicknessMm,
            CoaxialCopperCupLengthMm = s.CoaxialCopperCupLengthMm,
            CoaxialCopperCupBottomMm = s.CoaxialCopperCupBottomMm,
            DetectorXMm = s.DetectorXMm,
            DetectorYMm = s.DetectorYMm,
            DetectorZMm = s.DetectorZMm,
            DetectorTiltThetaDeg = s.DetectorTiltThetaDeg,
            DetectorAzimuthPhiDeg = s.DetectorAzimuthPhiDeg,
            CoeffA = s.CoeffA,
            CoeffB = s.CoeffB,
            CoeffC = s.CoeffC
        };
    }

    private static EnvironmentTemplateData ExtractEnvironmentData(ExperimentSetupSnapshot s)
    {
        return new EnvironmentTemplateData
        {
            EnvironmentPresetId = s.EnvironmentPresetId,
            Accessory = s.EnvironmentAccessory,
            ShieldEnclosureMode = s.ShieldEnclosureMode,
            SurroundingsMode = s.SurroundingsMode,
            SelectedEnvironmentPresetIndex = s.SelectedEnvironmentPresetIndex,
            SelectedAtmosphereIndex = s.SelectedAtmosphereIndex,
            EnvironmentEdited = s.EnvironmentEdited,
            EnvironmentProvenance = s.EnvironmentProvenance,
            IsGradedShieldEnabled = s.IsGradedShieldEnabled,
            RememberedTinThicknessMm = s.RememberedTinThicknessMm,
            RememberedCopperThicknessMm = s.RememberedCopperThicknessMm,
            EnvironmentLeadThicknessMm = s.EnvironmentLeadThicknessMm,
            EnvironmentCavityRadiusMm = s.EnvironmentCavityRadiusMm,
            EnvironmentCavityHeightMm = s.EnvironmentCavityHeightMm,
            EnvironmentTinThicknessMm = s.EnvironmentTinThicknessMm,
            EnvironmentCopperThicknessMm = s.EnvironmentCopperThicknessMm,
            EnvironmentTableThicknessMm = s.EnvironmentTableThicknessMm,
            EnvironmentTableHeightMm = s.EnvironmentTableHeightMm,
            EnvironmentRoomDistanceM = s.EnvironmentRoomDistanceM,
            EnvironmentCeilingHeightM = s.EnvironmentCeilingHeightM,
            EnvironmentTableWidthMm = s.EnvironmentTableWidthMm,
            EnvironmentWallThicknessMm = s.EnvironmentWallThicknessMm,
            EnvironmentShieldMaterial = s.EnvironmentShieldMaterial,
            EnvironmentTinLinerMaterial = s.EnvironmentTinLinerMaterial,
            EnvironmentCopperLinerMaterial = s.EnvironmentCopperLinerMaterial,
            EnvironmentTableMaterial = s.EnvironmentTableMaterial,
            EnvironmentWallMaterial = s.EnvironmentWallMaterial,
            CustomObjects = (s.EnvironmentCustomObjects ?? new List<EnvironmentCustomObject>())
                .Where(o => o != null)
                .Select(o => o.Clone())
                .ToList()
        };
    }

    private static AcquisitionTemplateData ExtractAcquisitionData(ExperimentSetupSnapshot s)
    {
        return new AcquisitionTemplateData
        {
            BatchIncrementUsesTime = s.BatchIncrementUsesTime,
            RequestedBatchTime = s.RequestedBatchTime,
            TotalEvents = s.TotalEvents,
            EffectiveEmissionRate = s.EffectiveEmissionRate,
            Threads = s.Threads,
            Channels = s.Channels,
            MaxEnergyKeV = s.MaxEnergyKeV,
            Seed = s.Seed,
            RoiBackgroundWidthChannels = s.RoiBackgroundWidthChannels
        };
    }

    private static PhysicsTemplateData ExtractPhysicsData(ExperimentSetupSnapshot s)
    {
        return new PhysicsTemplateData
        {
            Physics = s.Physics,
            DecayTimingMode = s.DecayTimingMode,
            CoincidenceWindowMicroseconds = s.CoincidenceWindowMicroseconds
        };
    }

    private static ExperimentSetupSnapshot MergeSnapshot(
        ExperimentSetupSnapshot b,
        SetupTemplateDocument doc,
        List<CustomMaterialDefinition> mergedMaterials)
    {
        var src = IncludesScope(doc.Scope, SetupTemplateScope.Source) ? doc.Source : null;
        var det = IncludesScope(doc.Scope, SetupTemplateScope.Detector) ? doc.Detector : null;
        var env = IncludesScope(doc.Scope, SetupTemplateScope.Environment) ? doc.Environment : null;
        var acq = IncludesScope(doc.Scope, SetupTemplateScope.Acquisition) ? doc.Acquisition : null;
        var phy = IncludesScope(doc.Scope, SetupTemplateScope.Physics) ? doc.Physics : null;

        int resolvedCocktailIdx = src != null
            ? ResolvePresetIndex(NuclideCocktailPresetLibrary.Presets, src.SelectedCocktailPresetId, src.SelectedCocktailPresetIndex, p => p.Id, allowNegative: true)
            : b.SelectedCocktailPresetIndex;
        int resolvedAddNuclideIdx = src != null
            ? ResolvePresetIndex(RadionuclideLibrary.All, src.SelectedAddNuclideId, src.SelectedAddNuclideIndex, n => n.Id, allowNegative: false)
            : b.SelectedAddNuclideIndex;
        int resolvedNuclideIdx = src != null
            ? ResolvePresetIndex(RadionuclideLibrary.All, src.SelectedNuclideId, src.SelectedNuclideIndex, n => n.Id, allowNegative: false)
            : b.SelectedNuclideIndex;
        int resolvedDiscreteIdx = src != null
            ? ResolvePresetIndex(DiscreteLinesPresetLibrary.Presets, src.SelectedDiscretePresetId, src.SelectedDiscretePresetIndex, p => p.Id, allowNegative: true)
            : b.SelectedDiscretePresetIndex;
        int resolvedSpectrumIdx = src != null
            ? ResolvePresetIndex(SpectrumBinsPresetLibrary.Presets, src.SelectedSpectrumPresetId, src.SelectedSpectrumPresetIndex, p => p.Id, allowNegative: true)
            : b.SelectedSpectrumPresetIndex;
        int resolvedContainerIdx = src != null
            ? ResolvePresetIndex(
                ContainerPresetLibrary.Presets.Where(p => string.Equals(p.Geometry, src.SourceGeometry, StringComparison.OrdinalIgnoreCase)).ToList(),
                src.SelectedContainerPresetId,
                src.SelectedContainerPresetIndex,
                p => p.Id,
                allowNegative: true)
            : b.SelectedContainerPresetIndex;
        int resolvedEncapIdx = src != null
            ? ResolvePresetIndex(EncapsulationPresetLibrary.Presets, src.SelectedEncapsulationPresetId, src.SelectedEncapsulationPresetIndex, p => p.Id, allowNegative: false)
            : b.SelectedEncapsulationPresetIndex;

        int resolvedDetectorIdx = det != null
            ? ResolvePresetIndex(MainViewModel.Presets, det.SelectedDetectorPresetId, det.SelectedPresetIndex, p => p.Id, allowNegative: false)
            : b.SelectedPresetIndex;
        int resolvedEnvIdx = env != null
            ? EnvironmentPresetLibrary.ResolvePresetIndex(env.EnvironmentPresetId, env.SelectedEnvironmentPresetIndex)
            : b.SelectedEnvironmentPresetIndex;

        return new ExperimentSetupSnapshot
        {
            // 1. Source & Nuclide Mixture
            SelectedEmissionMode = src?.SelectedEmissionMode ?? b.SelectedEmissionMode,
            SelectedEmissionModeIndex = (int)(src?.SelectedEmissionMode ?? b.SelectedEmissionMode),
            SelectedCocktailPresetIndex = resolvedCocktailIdx,
            SelectedCocktailPresetId = src != null ? src.SelectedCocktailPresetId : b.SelectedCocktailPresetId,
            SelectedAddNuclideIndex = resolvedAddNuclideIdx,
            SelectedAddNuclideId = src != null ? (src.SelectedAddNuclideId ?? ResolvePresetIdByIndex(RadionuclideLibrary.All, resolvedAddNuclideIdx, n => n.Id)) : b.SelectedAddNuclideId,
            SelectedNuclideIndex = resolvedNuclideIdx,
            SelectedNuclideId = src != null ? (src.SelectedNuclideId ?? ResolvePresetIdByIndex(RadionuclideLibrary.All, resolvedNuclideIdx, n => n.Id)) : b.SelectedNuclideId,
            ActivityKBq = src != null ? src.ActivityKBq : b.ActivityKBq,
            CoolingTimeMinutes = src?.CoolingTimeMinutes ?? b.CoolingTimeMinutes,
            LiveTimeSeconds = src != null ? src.LiveTimeSeconds : b.LiveTimeSeconds,
            DecayTimingMode = phy?.DecayTimingMode ?? b.DecayTimingMode,
            CoincidenceWindowMicroseconds = phy?.CoincidenceWindowMicroseconds ?? b.CoincidenceWindowMicroseconds,
            ActiveNuclides = src != null
                ? src.ActiveNuclides.Select(n => new SourceNuclideItemSnapshot(
                    n.NuclideId, n.NuclideName, n.ActivityKBq, n.IsEnabled, n.CoolingTimeMinutes, n.LiveTimeSeconds, n.Support)).ToList()
                : b.ActiveNuclides.ToList(),

            // 2. Discrete Lines
            SelectedDiscretePresetIndex = resolvedDiscreteIdx,
            SelectedDiscretePresetId = src != null ? src.SelectedDiscretePresetId : b.SelectedDiscretePresetId,
            PhotonSource = src != null ? src.PhotonSource : b.PhotonSource,
            NewLineEnergyKeV = src?.NewLineEnergyKeV ?? b.NewLineEnergyKeV,
            NewLineIntensity = src?.NewLineIntensity ?? b.NewLineIntensity,
            NewLineDescription = src?.NewLineDescription ?? b.NewLineDescription,
            DiscreteLinesTextInput = src?.DiscreteLinesTextInput ?? b.DiscreteLinesTextInput,
            DiscreteLines = src != null
                ? src.DiscreteLines.Select(d => new DiscreteLineItemSnapshot(d.EnergyKeV, d.Intensity, d.Description)).ToList()
                : b.DiscreteLines.ToList(),

            // 3. Continuous Spectrum Bins
            SelectedSpectrumPresetIndex = resolvedSpectrumIdx,
            SpectrumBinsTextInput = src?.SpectrumBinsTextInput ?? b.SpectrumBinsTextInput,
            SpectrumBins = src != null
                ? src.SpectrumBins.Select(x => new SpectrumBinItemSnapshot(x.MinEnergyKeV, x.MaxEnergyKeV, x.Weight)).ToList()
                : b.SpectrumBins.ToList(),

            // 4. Sample Container & Source Geometry
            SourceGeometry = src?.SourceGeometry ?? b.SourceGeometry,
            SelectedSourceGeometryIndex = src?.SelectedSourceGeometryIndex ?? b.SelectedSourceGeometryIndex,
            SelectedContainerPresetIndex = resolvedContainerIdx,
            SourceInWell = src?.SourceInWell ?? b.SourceInWell,
            StandoffDistanceMm = src?.StandoffDistanceMm ?? b.StandoffDistanceMm,
            SourceDiskRadiusMm = src?.SourceDiskRadiusMm ?? b.SourceDiskRadiusMm,
            VialOuterRadiusMm = src?.VialOuterRadiusMm ?? b.VialOuterRadiusMm,
            VialHeightMm = src?.VialHeightMm ?? b.VialHeightMm,
            MatrixFillHeightMm = src?.MatrixFillHeightMm ?? b.MatrixFillHeightMm,
            MarinelliOuterRadiusMm = src?.MarinelliOuterRadiusMm ?? b.MarinelliOuterRadiusMm,
            MarinelliTotalHeightMm = src?.MarinelliTotalHeightMm ?? b.MarinelliTotalHeightMm,
            MarinelliWellDepthMm = src?.MarinelliWellDepthMm ?? b.MarinelliWellDepthMm,
            MarinelliAnnularGapMm = src?.MarinelliAnnularGapMm ?? b.MarinelliAnnularGapMm,
            MatrixMaterial = src?.MatrixMaterial ?? b.MatrixMaterial,
            MatrixDensityGcm3 = src?.MatrixDensityGcm3 ?? b.MatrixDensityGcm3,
            ContainerWallMm = src?.ContainerWallMm ?? b.ContainerWallMm,
            ContainerWallMaterial = src?.ContainerWallMaterial ?? b.ContainerWallMaterial,
            SelectedEncapsulationPresetIndex = resolvedEncapIdx,
            EncapsulationEnabled = src?.EncapsulationEnabled ?? b.EncapsulationEnabled,
            EncapsulationPreset = src?.EncapsulationPreset ?? b.EncapsulationPreset,
            EncapsulationInverted = src?.EncapsulationInverted ?? b.EncapsulationInverted,
            EncapsulationBodyMaterial = src?.EncapsulationBodyMaterial ?? b.EncapsulationBodyMaterial,
            EncapsulationBodyDiameterMm = src?.EncapsulationBodyDiameterMm ?? b.EncapsulationBodyDiameterMm,
            EncapsulationBodyThicknessMm = src?.EncapsulationBodyThicknessMm ?? b.EncapsulationBodyThicknessMm,
            EncapsulationWellDiameterMm = src?.EncapsulationWellDiameterMm ?? b.EncapsulationWellDiameterMm,
            EncapsulationWindowThicknessMm = src?.EncapsulationWindowThicknessMm ?? b.EncapsulationWindowThicknessMm,
            EncapsulationWindowMaterial = src?.EncapsulationWindowMaterial ?? b.EncapsulationWindowMaterial,
            EncapsulationPlugMaterial = src?.EncapsulationPlugMaterial ?? b.EncapsulationPlugMaterial,
            EncapsulationActiveDiameterMm = src?.EncapsulationActiveDiameterMm ?? b.EncapsulationActiveDiameterMm,
            EncapsulationActiveThicknessMm = src?.EncapsulationActiveThicknessMm ?? b.EncapsulationActiveThicknessMm,
            EncapsulationBackingMaterial = src?.EncapsulationBackingMaterial ?? b.EncapsulationBackingMaterial,
            EncapsulationBackingThicknessMm = src?.EncapsulationBackingThicknessMm ?? b.EncapsulationBackingThicknessMm,
            EncapsulationEdited = src?.EncapsulationEdited ?? b.EncapsulationEdited,
            SourceXMm = src?.SourceXMm ?? b.SourceXMm,
            SourceYMm = src?.SourceYMm ?? b.SourceYMm,
            SourceZMm = src?.SourceZMm ?? b.SourceZMm,
            SourceTiltThetaDeg = src?.SourceTiltThetaDeg ?? b.SourceTiltThetaDeg,
            SourceAzimuthPhiDeg = src?.SourceAzimuthPhiDeg ?? b.SourceAzimuthPhiDeg,

            // 5. Detector Assembly
            DetectorCategory = det?.DetectorCategory ?? b.DetectorCategory,
            SelectedPresetIndex = resolvedDetectorIdx,
            DetectorEdited = det?.DetectorEdited ?? b.DetectorEdited,
            ResolutionMinKeV = det?.ResolutionMinKeV ?? b.ResolutionMinKeV,
            ResolutionMaxKeV = det?.ResolutionMaxKeV ?? b.ResolutionMaxKeV,
            CrystalShape = det?.CrystalShape ?? b.CrystalShape,
            WidthMm = det?.WidthMm ?? b.WidthMm,
            HeightMm = det?.HeightMm ?? b.HeightMm,
            ThicknessMm = det?.ThicknessMm ?? b.ThicknessMm,
            FrontDeadLayerMm = det?.FrontDeadLayerMm ?? b.FrontDeadLayerMm,
            SideDeadLayerMm = det?.SideDeadLayerMm ?? b.SideDeadLayerMm,
            RearDeadLayerMm = det?.RearDeadLayerMm ?? b.RearDeadLayerMm,
            IndependentGeometry = det?.IndependentGeometry ?? b.IndependentGeometry,
            UseMaterialDensityOverride = det?.UseMaterialDensityOverride ?? b.UseMaterialDensityOverride,
            ExpandedCoaxial = det?.ExpandedCoaxial ?? b.ExpandedCoaxial,
            Topology = det?.Topology ?? b.Topology,
            DetectorMaterial = det?.DetectorMaterial ?? b.DetectorMaterial,
            DetectorRadiusMm = det?.DetectorRadiusMm ?? b.DetectorRadiusMm,
            DetectorLengthMm = det?.DetectorLengthMm ?? b.DetectorLengthMm,
            DetectorDensityGcm3 = det?.DetectorDensityGcm3 ?? b.DetectorDensityGcm3,
            CasingThicknessMm = det?.CasingThicknessMm ?? b.CasingThicknessMm,
            WindowThicknessMm = det?.WindowThicknessMm ?? b.WindowThicknessMm,
            WindowMaterial = det?.WindowMaterial ?? b.WindowMaterial,
            ReflectorThicknessMm = det?.ReflectorThicknessMm ?? b.ReflectorThicknessMm,
            OpticalWindowThicknessMm = det?.OpticalWindowThicknessMm ?? b.OpticalWindowThicknessMm,
            OpticalWindowMaterial = det?.OpticalWindowMaterial ?? b.OpticalWindowMaterial,
            EnablePmtBackscatter = det?.EnablePmtBackscatter ?? b.EnablePmtBackscatter,
            PmtLengthMm = det?.PmtLengthMm ?? b.PmtLengthMm,
            PmtDensityGcm3 = det?.PmtDensityGcm3 ?? b.PmtDensityGcm3,
            WellRadiusMm = det?.WellRadiusMm ?? b.WellRadiusMm,
            WellDepthMm = det?.WellDepthMm ?? b.WellDepthMm,
            WellLinerThicknessMm = det?.WellLinerThicknessMm ?? b.WellLinerThicknessMm,
            WellLinerMaterial = det?.WellLinerMaterial ?? b.WellLinerMaterial,
            CoaxialCoreRadiusMm = det?.CoaxialCoreRadiusMm ?? b.CoaxialCoreRadiusMm,
            CoaxialCoreDepthMm = det?.CoaxialCoreDepthMm ?? b.CoaxialCoreDepthMm,
            CoaxialBoreTipRadiusMm = det?.CoaxialBoreTipRadiusMm ?? b.CoaxialBoreTipRadiusMm,
            CoaxialBulletRadiusMm = det?.CoaxialBulletRadiusMm ?? b.CoaxialBulletRadiusMm,
            CoaxialOuterDeadLayerMm = det?.CoaxialOuterDeadLayerMm ?? b.CoaxialOuterDeadLayerMm,
            CoaxialInnerDeadLayerMm = det?.CoaxialInnerDeadLayerMm ?? b.CoaxialInnerDeadLayerMm,
            CoaxialContactPinRadiusMm = det?.CoaxialContactPinRadiusMm ?? b.CoaxialContactPinRadiusMm,
            CoaxialContactPinLengthMm = det?.CoaxialContactPinLengthMm ?? b.CoaxialContactPinLengthMm,
            CoaxialCopperCupThicknessMm = det?.CoaxialCopperCupThicknessMm ?? b.CoaxialCopperCupThicknessMm,
            CoaxialCopperCupLengthMm = det?.CoaxialCopperCupLengthMm ?? b.CoaxialCopperCupLengthMm,
            CoaxialCopperCupBottomMm = det?.CoaxialCopperCupBottomMm ?? b.CoaxialCopperCupBottomMm,
            DetectorXMm = det?.DetectorXMm ?? b.DetectorXMm,
            DetectorYMm = det?.DetectorYMm ?? b.DetectorYMm,
            DetectorZMm = det?.DetectorZMm ?? b.DetectorZMm,
            DetectorTiltThetaDeg = det?.DetectorTiltThetaDeg ?? b.DetectorTiltThetaDeg,
            DetectorAzimuthPhiDeg = det?.DetectorAzimuthPhiDeg ?? b.DetectorAzimuthPhiDeg,
            CoeffA = det?.CoeffA ?? b.CoeffA,
            CoeffB = det?.CoeffB ?? b.CoeffB,
            CoeffC = det?.CoeffC ?? b.CoeffC,

            // 6. Shielding & Environment
            EnvironmentPresetId = env?.EnvironmentPresetId ?? b.EnvironmentPresetId,
            EnvironmentAccessory = env != null ? env.Accessory : b.EnvironmentAccessory,
            ShieldEnclosureMode = env?.ShieldEnclosureMode ?? b.ShieldEnclosureMode,
            SurroundingsMode = env?.SurroundingsMode ?? b.SurroundingsMode,
            SelectedEnvironmentPresetIndex = resolvedEnvIdx,
            SelectedAtmosphereIndex = env?.SelectedAtmosphereIndex ?? b.SelectedAtmosphereIndex,
            EnvironmentEdited = env?.EnvironmentEdited ?? b.EnvironmentEdited,
            EnvironmentProvenance = env?.EnvironmentProvenance ?? b.EnvironmentProvenance,
            IsGradedShieldEnabled = env?.IsGradedShieldEnabled ?? b.IsGradedShieldEnabled,
            RememberedTinThicknessMm = env?.RememberedTinThicknessMm ?? b.RememberedTinThicknessMm,
            RememberedCopperThicknessMm = env?.RememberedCopperThicknessMm ?? b.RememberedCopperThicknessMm,
            EnvironmentLeadThicknessMm = env?.EnvironmentLeadThicknessMm ?? b.EnvironmentLeadThicknessMm,
            EnvironmentCavityRadiusMm = env?.EnvironmentCavityRadiusMm ?? b.EnvironmentCavityRadiusMm,
            EnvironmentCavityHeightMm = env?.EnvironmentCavityHeightMm ?? b.EnvironmentCavityHeightMm,
            EnvironmentTinThicknessMm = env?.EnvironmentTinThicknessMm ?? b.EnvironmentTinThicknessMm,
            EnvironmentCopperThicknessMm = env?.EnvironmentCopperThicknessMm ?? b.EnvironmentCopperThicknessMm,
            EnvironmentTableThicknessMm = env?.EnvironmentTableThicknessMm ?? b.EnvironmentTableThicknessMm,
            EnvironmentTableHeightMm = env?.EnvironmentTableHeightMm ?? b.EnvironmentTableHeightMm,
            EnvironmentRoomDistanceM = env?.EnvironmentRoomDistanceM ?? b.EnvironmentRoomDistanceM,
            EnvironmentCeilingHeightM = env?.EnvironmentCeilingHeightM ?? b.EnvironmentCeilingHeightM,
            EnvironmentTableWidthMm = env?.EnvironmentTableWidthMm ?? b.EnvironmentTableWidthMm,
            EnvironmentWallThicknessMm = env?.EnvironmentWallThicknessMm ?? b.EnvironmentWallThicknessMm,
            EnvironmentShieldMaterial = env?.EnvironmentShieldMaterial ?? b.EnvironmentShieldMaterial,
            EnvironmentTinLinerMaterial = env?.EnvironmentTinLinerMaterial ?? b.EnvironmentTinLinerMaterial,
            EnvironmentCopperLinerMaterial = env?.EnvironmentCopperLinerMaterial ?? b.EnvironmentCopperLinerMaterial,
            EnvironmentTableMaterial = env?.EnvironmentTableMaterial ?? b.EnvironmentTableMaterial,
            EnvironmentWallMaterial = env?.EnvironmentWallMaterial ?? b.EnvironmentWallMaterial,
            EnvironmentCustomObjects = env != null
                ? (env.CustomObjects ?? new List<EnvironmentCustomObject>()).Where(o => o != null).Select(o => o.Clone()).ToList()
                : (b.EnvironmentCustomObjects ?? new List<EnvironmentCustomObject>()).Where(o => o != null).Select(o => o.Clone()).ToList(),

            // Custom Materials
            CustomMaterials = mergedMaterials,

            // 7. Acquisition & MCA
            BatchIncrementUsesTime = acq?.BatchIncrementUsesTime ?? b.BatchIncrementUsesTime,
            RequestedBatchTime = acq?.RequestedBatchTime ?? b.RequestedBatchTime,
            TotalEvents = acq?.TotalEvents ?? b.TotalEvents,
            EffectiveEmissionRate = acq?.EffectiveEmissionRate ?? b.EffectiveEmissionRate,
            Threads = acq?.Threads ?? b.Threads,
            Channels = acq?.Channels ?? b.Channels,
            MaxEnergyKeV = acq?.MaxEnergyKeV ?? b.MaxEnergyKeV,
            Seed = acq?.Seed ?? b.Seed,
            RoiBackgroundWidthChannels = acq?.RoiBackgroundWidthChannels ?? b.RoiBackgroundWidthChannels,

            // 8. Physics Settings
            Physics = phy?.Physics ?? b.Physics
        };
    }

    private static string? ResolvePresetIdByIndex<T>(IReadOnlyList<T> items, int index, Func<T, string> idSelector)
    {
        if (index < 0 || index >= items.Count)
            return null;
        return idSelector(items[index]);
    }

    private static int ResolvePresetIndex<T>(
        IReadOnlyList<T> items,
        string? id,
        int fallbackIndex,
        Func<T, string> idSelector,
        bool allowNegative)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(idSelector(items[i]), id, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }

        if (allowNegative && fallbackIndex < 0)
            return -1;

        return items.Count == 0 ? (allowNegative ? -1 : 0) : Math.Clamp(fallbackIndex, 0, items.Count - 1);
    }

    private static CustomMaterialDefinition CloneMaterialNormalized(CustomMaterialDefinition material, bool normalize)
    {
        var clone = material.Clone();
        if (normalize && clone.CanNormalize && !clone.IsNormalized)
            clone.AutoNormalize();
        return clone;
    }

    private static List<string> DescribeMaterialDifferences(CustomMaterialDefinition a, CustomMaterialDefinition b)
    {
        var diffs = new List<string>();
        if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal))
            diffs.Add($"Name: '{a.Name}' vs '{b.Name}'");
        if (!string.Equals(a.Category, b.Category, StringComparison.OrdinalIgnoreCase))
            diffs.Add($"Category: '{a.Category}' vs '{b.Category}'");
        if (Math.Abs(a.DensityGcm3 - b.DensityGcm3) > DensityComparisonTolerance)
            diffs.Add($"Density: {a.DensityGcm3:G6} vs {b.DensityGcm3:G6} g/cm3");

        var elemA = CanonicalizeElements(a.Elements);
        var elemB = CanonicalizeElements(b.Elements);
        if (elemA.Count != elemB.Count || elemA.Any(kv =>
                !elemB.TryGetValue(kv.Key, out double fb) ||
                Math.Abs(kv.Value - fb) > ElementFractionComparisonTolerance))
        {
            diffs.Add("Elemental composition differs");
        }

        return diffs;
    }

    private static Dictionary<string, double> CanonicalizeElements(IEnumerable<MaterialElementFraction> elements)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in elements)
        {
            string sym = (el.ElementSymbol ?? string.Empty).Trim();
            if (sym.Length == 0)
                continue;
            map[sym] = map.GetValueOrDefault(sym) + el.MassFractionPercent;
        }
        return map;
    }

    private static string ResolveDirectory(string? overrideDir)
        => Path.TrimEndingDirectorySeparator(Path.GetFullPath(
            string.IsNullOrWhiteSpace(overrideDir) ? GetDefaultTemplatesDirectory() : overrideDir));

    internal static StringComparer LibraryPathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static bool IsTemplateFile(string path)
        => string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase);

    private static void EnsureNotLinked(string path, FileAttributes attributes)
    {
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"Linked entries are skipped in the template library: '{path}'.");
    }

    private static string ResolveLibraryFilePath(string filePath, string? templatesDirectory)
    {
        string root = ResolveDirectory(templatesDirectory);
        string path = Path.GetFullPath(filePath, root);
        string relativePath = Path.GetRelativePath(root, path);
        var segments = relativePath.Split(Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(relativePath) || segments[0] == ".." || !IsTemplateFile(path))
            throw new ArgumentException($"Template file must be a JSON file within '{root}'.", nameof(filePath));

        string entry = root;
        try
        {
            FileAttributes attributes = default;
            foreach (string segment in segments)
            {
                entry = Path.Combine(entry, segment);
                attributes = File.GetAttributes(entry);
                EnsureNotLinked(entry, attributes);
            }

            if (attributes.HasFlag(FileAttributes.Directory))
                throw new FileNotFoundException();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new FileNotFoundException($"Setup template file '{path}' was not found.", path, ex);
        }

        return path;
    }

    private SetupTemplateDocument ReadLibraryFile(string path)
    {
        var doc = LoadFromFile(path, allowLegacyDetectorJson: false);
        if (string.IsNullOrWhiteSpace(doc.Id))
            throw new InvalidDataException("Template ID is required.");
        return doc;
    }

    private string? FindLibraryFileById(string dir, string templateId)
    {
        var matches = ScanLibrary(dir).Templates
            .Where(t => string.Equals(t.Id, templateId, StringComparison.OrdinalIgnoreCase))
            .Select(t => t.FilePath)
            .ToArray();

        if (matches.Length > 1)
            throw new InvalidOperationException($"Template ID '{templateId}' is ambiguous. Matching files: {string.Join(", ", matches)}.");
        return matches.FirstOrDefault();
    }

    private string SaveNewLibraryFile(SetupTemplateDocument doc, string dir)
    {
        string json = Serialize(doc);
        string stem = SanitizeFileName(doc.Id);
        string path = Path.Combine(dir, stem + ".gsx.json");
        while (true)
        {
            try
            {
                WriteAtomicTextFile(path, json, FileWriteMode.Create);
                return path;
            }
            catch (IOException) when (Path.Exists(path))
            {
                path = Path.Combine(dir, $"{stem}-{Guid.NewGuid():N}.gsx.json");
            }
        }
    }

    private static bool HasPropertyIgnoreCase(JsonElement obj, string name)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static bool LooksLikeLegacyDetectorConfig(JsonElement root)
        => HasPropertyIgnoreCase(root, "Configuration") ||
           HasPropertyIgnoreCase(root, "DetectorMaterial") ||
           HasPropertyIgnoreCase(root, "DetectorPresetId");

    private static List<string> NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags == null)
            return new List<string>();

        return tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string GenerateTemplateId(string name)
    {
        string slug = SanitizeIdentifier(name);
        if (slug.Length == 0)
            slug = "template";
        return $"{slug}-{Guid.NewGuid().ToString("N")[..8]}";
    }

    private static string SanitizeIdentifier(string value)
    {
        var sb = new StringBuilder(value.Length);
        bool prevDash = false;
        foreach (char ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if ((ch is '-' or '_' or ' ') && sb.Length > 0 && !prevDash)
            {
                sb.Append(ch == '_' ? '_' : '-');
                prevDash = true;
            }
        }
        return sb.ToString().Trim('-', '_');
    }

    private static string SanitizeFileName(string value)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);
        foreach (char ch in value)
        {
            sb.Append(Array.IndexOf(invalid, ch) >= 0 || ch is '.' or ' ' ? '_' : ch);
        }
        string clean = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(clean) ? "template" : clean;
    }

    private static string GenerateUniqueValue(string baseValue, HashSet<string> used)
    {
        if (used.Add(baseValue))
            return baseValue;

        for (int i = 2; ; i++)
        {
            string candidate = $"{baseValue}_{i}";
            if (used.Add(candidate))
                return candidate;
        }
    }

    private static string GenerateUniqueName(string baseName, HashSet<string> usedNames)
    {
        string firstCandidate = $"{baseName} (Imported)";
        if (usedNames.Add(firstCandidate))
            return firstCandidate;

        for (int i = 2; ; i++)
        {
            string candidate = $"{baseName} (Imported {i})";
            if (usedNames.Add(candidate))
                return candidate;
        }
    }

    private static void WriteAtomicTextFile(
        string filePath, string content, FileWriteMode mode = FileWriteMode.Overwrite)
    {
        string fullPath = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (mode != FileWriteMode.Replace && !string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tempPath = Path.Combine(
            dir ?? ".",
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (mode == FileWriteMode.Replace)
                File.Replace(tempPath, fullPath, destinationBackupFileName: null);
            else
                File.Move(tempPath, fullPath, overwrite: mode == FileWriteMode.Overwrite);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private static async Task WriteAtomicTextFileAsync(string filePath, string content, CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tempPath = Path.Combine(
            dir ?? ".",
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await File.WriteAllTextAsync(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken)
                .ConfigureAwait(false);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}
