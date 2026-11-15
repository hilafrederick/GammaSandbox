using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.Services;

internal static class PresetCatalogValidation
{
    private static readonly HashSet<string> Materials = new(
        CustomMaterialLibrary.BuiltinMaterials.Select(m => m.Id)
            .Concat(DetectorLibrary.Materials.Keys)
            .Concat(CustomMaterialLibrary.CreateDefaultLibrary().SelectMany(m => new[] { m.Id, m.Name }))
            .Concat(new[]
            {
                "Air", "Epoxy", "Stainless Steel", "FilterPaper", "G4_Galactic", "G4_SILICON_DIOXIDE", "G4_KAPTON",
                "G4_MYLAR", "G4_PLEXIGLASS", "G4_TEFLON", "G4_Pyrex_Glass", "G4_STAINLESS-STEEL", "G4_Pt",
                "G4_CELLULOSE_CELLOPHANE", "G4_CALCIUM_SULFATE", "G4_W", "G4_Fe", "G4_Cd", "G4_Zn", "G4_Ni"
            }), StringComparer.Ordinal);

    internal static void Detectors(List<DetectorPreset> presets)
    {
        Entries(presets, "Data", p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Check(DetectorLibrary.Categories.Contains(p.Family), nameof(p.Family), "must be a supported detector family.");
            Check(DetectorLibrary.Materials.ContainsKey(p.Material), nameof(p.Material), "must be a supported crystal material ID.");
            Material(p.WindowMaterial, nameof(p.WindowMaterial));
            Material(p.Well.LinerMaterial, "Well.LinerMaterial");
            Material(p.Scintillator.OpticalWindowMaterial, "Scintillator.OpticalWindowMaterial");
            Positive((p.WidthMm, nameof(p.WidthMm)), (p.HeightMm, nameof(p.HeightMm)),
                (p.ThicknessMm, nameof(p.ThicknessMm)), (p.ReferenceEnergyKeV, nameof(p.ReferenceEnergyKeV)));
            Nonnegative((p.Well.RadiusMm, "Well.RadiusMm"), (p.Well.DepthMm, "Well.DepthMm"),
                (p.Well.LinerThicknessMm, "Well.LinerThicknessMm"), (p.Coaxial.CoreRadiusMm, "Coaxial.CoreRadiusMm"),
                (p.Coaxial.CoreDepthMm, "Coaxial.CoreDepthMm"), (p.Coaxial.OuterDeadLayerMm, "Coaxial.OuterDeadLayerMm"),
                (p.Coaxial.InnerDeadLayerMm, "Coaxial.InnerDeadLayerMm"), (p.Coaxial.BulletRadiusMm, "Coaxial.BulletRadiusMm"),
                (p.Coaxial.BoreTipRadiusMm, "Coaxial.BoreTipRadiusMm"), (p.Coaxial.ContactPinRadiusMm, "Coaxial.ContactPinRadiusMm"),
                (p.Coaxial.ContactPinLengthMm, "Coaxial.ContactPinLengthMm"), (p.Coaxial.CopperCupThicknessMm, "Coaxial.CopperCupThicknessMm"),
                (p.Coaxial.CopperCupLengthMm, "Coaxial.CopperCupLengthMm"), (p.Coaxial.CopperCupBottomMm, "Coaxial.CopperCupBottomMm"),
                (p.Scintillator.PmtDensityGcm3, "Scintillator.PmtDensityGcm3"));
            if (p.WindowThicknessMm != -1)
                Nonnegative((p.WindowThicknessMm, nameof(p.WindowThicknessMm)));
            Check(p.Shape is "cylindrical" or "rectangular", nameof(p.Shape), "must be cylindrical or rectangular.");
            Check(p.Topology is "solid_cylinder" or "well_type" or "coaxial", nameof(p.Topology), "is unsupported.");
            Check(!p.UseExpandedCoaxial || p.Topology == "coaxial", nameof(p.UseExpandedCoaxial), "requires coaxial topology.");
            Positive((p.DensityGcm3, nameof(p.DensityGcm3)), (p.RadiusMm, nameof(p.RadiusMm)), (p.LengthMm, nameof(p.LengthMm)));
            Positive((p.ResolutionMinKeV, nameof(p.ResolutionMinKeV)), (p.ResolutionMaxKeV, nameof(p.ResolutionMaxKeV)));
            Check(p.ResolutionMaxKeV >= p.ResolutionMinKeV, nameof(p.ResolutionMaxKeV), "must be at least ResolutionMinKeV.");
            Check(double.IsFinite(p.CoeffA) && double.IsFinite(p.CoeffB) && double.IsFinite(p.CoeffC),
                "CoeffA/CoeffB/CoeffC", "must be finite.");
            Nonnegative((p.ReflectorThicknessMm, nameof(p.ReflectorThicknessMm)), (p.CasingThicknessMm, nameof(p.CasingThicknessMm)),
                (p.LightGuideThicknessMm, nameof(p.LightGuideThicknessMm)), (p.FrontDeadLayerMm, nameof(p.FrontDeadLayerMm)),
                (p.SideDeadLayerMm, nameof(p.SideDeadLayerMm)), (p.RearDeadLayerMm, nameof(p.RearDeadLayerMm)),
                (p.Scintillator.OpticalWindowThicknessMm, "Scintillator.OpticalWindowThicknessMm"),
                (p.Scintillator.PmtLengthMm, "Scintillator.PmtLengthMm"));

            // Use the same cross-field geometry and resolution rules as simulation configuration.
            DetectorValidation.Validate(new SimulationConfig
            {
                DetectorPresetId = p.Id, DetectorMaterial = p.Material, CrystalShape = p.Shape, Topology = p.Topology,
                DetectorRadiusMm = p.RadiusMm, DetectorLengthMm = p.LengthMm, DetectorDensityGcm3 = p.DensityGcm3,
                WidthMm = p.WidthMm, HeightMm = p.HeightMm, ThicknessMm = p.ThicknessMm,
                UseIndependentGeometry = p.UseIndependentGeometry, UseExpandedCoaxial = p.UseExpandedCoaxial,
                FrontDeadLayerMm = p.FrontDeadLayerMm, SideDeadLayerMm = p.SideDeadLayerMm, RearDeadLayerMm = p.RearDeadLayerMm,
                ReflectorThicknessMm = p.ReflectorThicknessMm, CasingThicknessMm = p.CasingThicknessMm,
                WindowThicknessMm = p.WindowThicknessMm, LightGuideThicknessMm = p.LightGuideThicknessMm,
                Well = p.Well, Coaxial = p.Coaxial, Scintillator = p.Scintillator,
                ResolutionCoeffA = p.CoeffA, ResolutionCoeffB = p.CoeffB, ResolutionCoeffC = p.CoeffC,
                ResolutionMinKeV = p.ResolutionMinKeV, ResolutionMaxKeV = p.ResolutionMaxKeV
            });
        });
    }

    internal static void Environments(EnvironmentCatalog catalog)
    {
        Entries(catalog.Presets, nameof(catalog.Presets), p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            ShieldDimensions(p.LeadThicknessMm, p.TinThicknessMm, p.CopperThicknessMm, p.CavityRadiusMm, p.CavityHeightMm);
            RoomDimensions(p.TableThicknessMm, p.TableWidthMm, p.TableHeightMm, p.RoomDistanceM, p.CeilingHeightM, p.WallThicknessMm);
            Check(p.DefaultDetectorTiltDeg is >= 0 and <= 180, nameof(p.DefaultDetectorTiltDeg), "must be between 0 and 180.");
        });
        Entries(catalog.ShieldEnclosures, nameof(catalog.ShieldEnclosures), p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Check(p.Id is "none" or "lead_castle" or "graded_cave", nameof(p.Id), "is not a supported shield mode.");
            ShieldDimensions(p.LeadThicknessMm, p.TinThicknessMm, p.CopperThicknessMm, p.CavityRadiusMm, p.CavityHeightMm);
            Check(p.Id == "none" ? p.LeadThicknessMm == 0 : p.LeadThicknessMm > 0,
                nameof(p.LeadThicknessMm), "must be zero for none and positive for a shield.");
            Material(p.ShieldMaterial, nameof(p.ShieldMaterial));
            Material(p.TinLinerMaterial, nameof(p.TinLinerMaterial));
            Material(p.CopperLinerMaterial, nameof(p.CopperLinerMaterial));
        });
        Entries(catalog.Surroundings, nameof(catalog.Surroundings), p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Check(p.Id is "open_atmosphere" or "vacuum_chamber" or "counting_room", nameof(p.Id), "is not a supported surroundings mode.");
            Check(p.Atmosphere == (p.Id == "vacuum_chamber" ? "vacuum" : "air"), nameof(p.Atmosphere), "must match the surroundings mode.");
            RoomDimensions(p.TableThicknessMm, p.TableWidthMm, p.TableHeightMm, p.RoomDistanceM, p.CeilingHeightM, p.WallThicknessMm);
            Material(p.TableMaterial, nameof(p.TableMaterial));
            Material(p.WallMaterial, nameof(p.WallMaterial));
        });
        RequireIds(catalog.Presets.Select(p => p.Id), nameof(catalog.Presets), "bare", "lead_shield", "counting_room");
        RequireIds(catalog.ShieldEnclosures.Select(p => p.Id), nameof(catalog.ShieldEnclosures), "none", "lead_castle", "graded_cave");
        RequireIds(catalog.Surroundings.Select(p => p.Id), nameof(catalog.Surroundings), "open_atmosphere", "vacuum_chamber", "counting_room");

        static void ShieldDimensions(double lead, double tin, double copper, double radius, double height)
        {
            Nonnegative((lead, "LeadThicknessMm"), (tin, "TinThicknessMm"), (copper, "CopperThicknessMm"));
            Positive((radius, "CavityRadiusMm"), (height, "CavityHeightMm"));
        }

        static void RoomDimensions(double thickness, double width, double height, double distance, double ceiling, double wall)
        {
            Positive((thickness, "TableThicknessMm"), (width, "TableWidthMm"), (height, "TableHeightMm"),
                (distance, "RoomDistanceM"), (ceiling, "CeilingHeightM"), (wall, "WallThicknessMm"));
            Check(height > thickness, "TableHeightMm", "must exceed TableThicknessMm.");
            Check(ceiling * 1000 > height, "CeilingHeightM", "must exceed the table height.");
        }
    }

    internal static void Containers(List<ContainerPreset> presets)
    {
        Entries(presets, "Data", p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Material(p.MatrixMaterial, nameof(p.MatrixMaterial));
            Material(p.ContainerWallMaterial, nameof(p.ContainerWallMaterial));
            Positive((p.MatrixDensityGcm3, nameof(p.MatrixDensityGcm3)), (p.MatrixFillHeightMm, nameof(p.MatrixFillHeightMm)),
                (p.VialOuterRadiusMm, nameof(p.VialOuterRadiusMm)), (p.VialHeightMm, nameof(p.VialHeightMm)),
                (p.MarinelliOuterRadiusMm, nameof(p.MarinelliOuterRadiusMm)), (p.MarinelliTotalHeightMm, nameof(p.MarinelliTotalHeightMm)),
                (p.MarinelliWellDepthMm, nameof(p.MarinelliWellDepthMm)));
            Nonnegative((p.ContainerWallMm, nameof(p.ContainerWallMm)), (p.MarinelliAnnularGapMm, nameof(p.MarinelliAnnularGapMm)));
            Check(p.Geometry is "point_disk" or "cylinder_vial" or "marinelli", nameof(p.Geometry), "is unsupported.");
            if (p.Geometry == "cylinder_vial")
            {
                Check(p.ContainerWallMm < p.VialOuterRadiusMm, nameof(p.ContainerWallMm), "must be smaller than the vial radius.");
                Check(p.MatrixFillHeightMm + p.ContainerWallMm <= p.VialHeightMm, nameof(p.MatrixFillHeightMm), "must fit inside the vial.");
            }
            if (p.Geometry == "marinelli")
            {
                Check(p.MarinelliWellDepthMm < p.MarinelliTotalHeightMm, nameof(p.MarinelliWellDepthMm), "must fit inside the beaker.");
                Check(p.MatrixFillHeightMm <= p.MarinelliTotalHeightMm, nameof(p.MatrixFillHeightMm), "must fit inside the beaker.");
            }
        });
        RequireIds(presets.Select(p => p.Geometry), "Data.Geometry", "point_disk", "cylinder_vial", "marinelli");
    }

    internal static void Encapsulations(List<EncapsulationPreset> presets)
    {
        Entries(presets, "Data", p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Material(p.BodyMaterial, nameof(p.BodyMaterial));
            Material(p.WindowMaterial, nameof(p.WindowMaterial));
            Material(p.PlugMaterial, nameof(p.PlugMaterial));
            Material(p.BackingMaterial, nameof(p.BackingMaterial));
            Positive((p.BodyDiameterMm, nameof(p.BodyDiameterMm)), (p.BodyThicknessMm, nameof(p.BodyThicknessMm)),
                (p.ActiveDiameterMm, nameof(p.ActiveDiameterMm)));
            Nonnegative((p.WellDiameterMm, nameof(p.WellDiameterMm)), (p.WindowThicknessMm, nameof(p.WindowThicknessMm)),
                (p.ActiveThicknessMm, nameof(p.ActiveThicknessMm)), (p.BackingThicknessMm, nameof(p.BackingThicknessMm)));
            Check(p.ActiveThicknessMm > 0 || p.Id == TypeMFoilDisk.PresetId, nameof(p.ActiveThicknessMm), "must be positive for this geometry.");
            Check(p.WellDiameterMm <= p.BodyDiameterMm, nameof(p.WellDiameterMm), "must fit inside the body.");
            Check(p.ActiveDiameterMm <= p.BodyDiameterMm, nameof(p.ActiveDiameterMm), "must fit inside the body.");
            Check(p.ActiveThicknessMm <= p.BodyThicknessMm, nameof(p.ActiveThicknessMm), "must fit inside the body.");
        });
        RequireIds(presets.Select(p => p.Id), "Data", "bare");
        Check(!presets.First(p => p.Id == "bare").Enabled, "bare.Enabled", "must be false.");
    }

    internal static void Sources(SourceCatalog catalog)
    {
        Entries(catalog.Cocktails, nameof(catalog.Cocktails), p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Entries(p.Components, nameof(p.Components), c => c.NuclideId, c =>
            {
                Nuclide(c.NuclideId, nameof(c.NuclideId));
                Positive((c.ActivityKBq, nameof(c.ActivityKBq)));
            });
            Check(double.IsFinite(p.Components.Sum(c => c.ActivityKBq)), nameof(p.Components), "must have finite total activity.");
            if (p.Support is { } support)
            {
                Check(support.PresetId == p.Id, "Support.PresetId", "must match the cocktail ID.");
                Check(support.Revision >= 1, "Support.Revision", "must be positive.");
                Nuclide(support.ParentNuclideId, "Support.ParentNuclideId");
                Positive((support.ParentHalfLifeSeconds, "Support.ParentHalfLifeSeconds"));
                Text(support.NuclearData, "Support.NuclearData");
            }
            else if (p.Id is ExtendedDecaySeries.ThoriumId or ExtendedDecaySeries.UraniumId)
                Check(false, nameof(p.Support), "is required for an extended series.");
        });
        Entries(catalog.PhotonLines, nameof(catalog.PhotonLines), p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Items(p.Lines, nameof(p.Lines), line =>
            {
                Positive((line.EnergyKeV, nameof(line.EnergyKeV)));
                Nonnegative((line.Intensity, nameof(line.Intensity)));
            });
            Positive((p.Lines.Sum(l => l.Intensity), "Lines total Intensity"));
        });
        Entries(catalog.SpectrumBins, nameof(catalog.SpectrumBins), p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Items(p.Bins, nameof(p.Bins), bin =>
            {
                Nonnegative((bin.EMinKeV, nameof(bin.EMinKeV)), (bin.Weight, nameof(bin.Weight)));
                Check(double.IsFinite(bin.EMaxKeV) && bin.EMaxKeV > bin.EMinKeV, nameof(bin.EMaxKeV), "must exceed EMinKeV.");
            });
            Positive((p.Bins.Sum(b => b.Weight), "Bins total Weight"));
        });
        Entries(catalog.EquilibriumPhotons, nameof(catalog.EquilibriumPhotons), p => p.Id, p =>
        {
            Text(p.Name, nameof(p.Name));
            Nuclide(p.ParentNuclideId, nameof(p.ParentNuclideId));
            Positive((p.ParentHalfLifeSeconds, nameof(p.ParentHalfLifeSeconds)));
            Check(p.Revision >= 1, nameof(p.Revision), "must be positive.");
            Text(p.RatioProvenance, nameof(p.RatioProvenance));
            Items(p.Lines, nameof(p.Lines), line =>
            {
                Nuclide(line.EmitterId, nameof(line.EmitterId));
                Positive((line.EnergyKeV, nameof(line.EnergyKeV)), (line.ActivityRatio, nameof(line.ActivityRatio)));
                Check(line.PhotonsPerEmitterDecay is > 0 and <= 1, nameof(line.PhotonsPerEmitterDecay), "must be in (0, 1].");
                Nonnegative((line.YieldStandardUncertainty, nameof(line.YieldStandardUncertainty)));
                Check(line.PdfPage >= 1, nameof(line.PdfPage), "must be positive.");
                Text(line.EvaluationDate, nameof(line.EvaluationDate));
                Text(line.ReferenceUrl, nameof(line.ReferenceUrl));
            });
            Positive((p.SelectedYield, "Lines total parent yield"));
        });
        RequireIds(catalog.EquilibriumPhotons.Select(p => p.Id), nameof(catalog.EquilibriumPhotons),
            "th232_eq_photon_lines_5", "ra226_eq_lower_photon_lines_7");
        RequireIds(catalog.Cocktails.Select(p => p.Id), nameof(catalog.Cocktails),
            ExtendedDecaySeries.ThoriumId, ExtendedDecaySeries.UraniumId);
        var photonIds = catalog.PhotonLines.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in catalog.EquilibriumPhotons)
            Check(!photonIds.Contains(preset.Id), nameof(catalog.EquilibriumPhotons), $"duplicates photon preset ID '{preset.Id}'.");
    }

    private static void Entries<T>(IReadOnlyList<T> items, string field, Func<T, string> getId, Action<T> validate) where T : class
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Items(items, field, item =>
        {
            string id = getId(item);
            Text(id, "Id");
            Check(id == id.Trim(), "Id", "must not have leading or trailing spaces.");
            Check(ids.Add(id), "Id", $"duplicate ID '{id}'.");
            try { validate(item); }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                throw new InvalidDataException($"Preset '{id}': {ex.Message}", ex);
            }
        });
    }

    private static void Items<T>(IReadOnlyList<T> items, string field, Action<T> validate) where T : class
    {
        Check(items.Count > 0, field, "must contain at least one entry.");
        for (int i = 0; i < items.Count; i++)
        {
            try
            {
                var item = items[i] ?? throw new InvalidDataException("Entry is null.");
                validate(item);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{field}[{i}]: {ex.Message}", ex);
            }
        }
    }

    private static void Check(bool valid, string field, string reason)
    {
        if (!valid) throw new InvalidDataException($"{field} {reason}");
    }

    private static void Text(string value, string field) => Check(!string.IsNullOrWhiteSpace(value), field, "is required.");

    private static void Material(string value, string field) => Check(Materials.Contains(value), field, $"has unknown material '{value}'.");

    private static void Nuclide(string id, string field)
    {
        var nuclide = RadionuclideLibraryService.Instance.FindById(id);
        Check(nuclide?.Id == id && nuclide.SourceType == NuclideSourceType.RadioactiveIon, field, $"has unknown physical nuclide ID '{id}'.");
    }

    private static void RequireIds(IEnumerable<string> ids, string field, params string[] required)
    {
        var present = ids.ToHashSet(StringComparer.Ordinal);
        foreach (string id in required)
            Check(present.Contains(id), field, $"is missing required ID '{id}'.");
    }

    private static void Positive(params (double Value, string Field)[] values)
    {
        foreach (var (value, field) in values)
            Check(double.IsFinite(value) && value > 0, field, "must be finite and positive.");
    }

    private static void Nonnegative(params (double Value, string Field)[] values)
    {
        foreach (var (value, field) in values)
            Check(double.IsFinite(value) && value >= 0, field, "must be finite and nonnegative.");
    }
}
