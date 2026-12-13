using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Threading;

namespace GammaSandbox.Models
{
    public class WellConfig
    {
        public double RadiusMm { get; set; } = 8.0;
        public double DepthMm { get; set; } = 40.0;
        public double LinerThicknessMm { get; set; } = 0.5;
        public string LinerMaterial { get; set; } = "G4_Al";
    }

    public class CoaxialConfig
    {
        public double CoreRadiusMm { get; set; } = 4.35;
        public double CoreDepthMm { get; set; } = 32.6;
        public double OuterDeadLayerMm { get; set; } = 1.3;
        public double InnerDeadLayerMm { get; set; } = 0.3;
        public double BulletRadiusMm { get; set; } = 8.0;
        public double BoreTipRadiusMm { get; set; } = 5.0; // Rounded inner bore tip radius: r_round >= core_radius_mm
        public double ContactPinRadiusMm { get; set; } = 1.2; // Central copper contact pin radius (mm)
        public double ContactPinLengthMm { get; set; } = 32.0; // Central copper contact pin length (mm, clears rounded bore tip)
        public double CopperCupThicknessMm { get; set; } = 0.8; // Electrolytic copper cup mantle thickness (mm)
        public double CopperCupLengthMm { get; set; } = 105.0; // Electrolytic copper cup length (mm)
        public double CopperCupBottomMm { get; set; } = 3.0; // Copper cup bottom hook/flange thickness (mm)
    }

    public class ScintillatorConfig
    {
        public double OpticalWindowThicknessMm { get; set; } = 3.0; // ~3 mm SiO2 quartz window
        public string OpticalWindowMaterial { get; set; } = "G4_SILICON_DIOXIDE";
        public bool EnablePmtBackscatter { get; set; } = true; // PMT dynode array electron multiplier mass
        public double PmtLengthMm { get; set; } = 20.0; // 15-25 mm PMT envelope depth
        public double PmtDensityGcm3 { get; set; } = 0.6; // Low-density dynode structure
    }

    public class SourceMatrixConfig
    {
        public string Material { get; set; } = "G4_WATER";
        public double DensityGcm3 { get; set; } = 1.0;
        public double FillHeightMm { get; set; } = 40.0;
        public double ContainerWallMm { get; set; } = 1.0;
        [JsonPropertyName("container_wall_material")]
        public string ContainerWallMaterial { get; set; } = "G4_POLYETHYLENE";
    }

    public class VialConfig
    {
        public double OuterRadiusMm { get; set; } = 12.0;
        public double HeightMm { get; set; } = 50.0;
    }

    public class MarinelliConfig
    {
        public double OuterRadiusMm { get; set; } = 65.0;
        public double TotalHeightMm { get; set; } = 100.0;
        public double WellDepthMm { get; set; } = 65.0;
        public double AnnularGapMm { get; set; } = 2.0;
    }

    public class ContainerPreset
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Geometry { get; set; } = "point_disk"; // "point_disk", "cylinder_vial", "marinelli"
        public string MatrixMaterial { get; set; } = "G4_WATER";
        public double MatrixDensityGcm3 { get; set; } = 1.0;
        public double MatrixFillHeightMm { get; set; } = 40.0;
        public double ContainerWallMm { get; set; } = 1.0;
        public string ContainerWallMaterial { get; set; } = "G4_POLYETHYLENE";
        public double VialOuterRadiusMm { get; set; } = 12.0;
        public double VialHeightMm { get; set; } = 50.0;
        public double MarinelliOuterRadiusMm { get; set; } = 65.0;
        public double MarinelliTotalHeightMm { get; set; } = 100.0;
        public double MarinelliWellDepthMm { get; set; } = 65.0;
        public double MarinelliAnnularGapMm { get; set; } = 2.0;
        public bool IsCustom { get; set; } = false;
        public string BadgeText => Geometry switch
        {
            "point_disk" => "Disk",
            "cylinder_vial" => "Vial",
            "marinelli" => "Marinelli",
            _ => string.Empty
        };
    }

    public static class ContainerPresetLibrary
    {
        public static IReadOnlyList<ContainerPreset> Presets => Services.PresetCatalogs.Containers;

        internal static List<ContainerPreset> CreateDefaults() => new()
        {
            new ContainerPreset
            {
                Id = "point_disk",
                Name = "Point / Thin Disk Check Source",
                Geometry = "point_disk",
                MatrixMaterial = "G4_AIR",
                MatrixDensityGcm3 = 0.0012,
                MatrixFillHeightMm = 1.0,
                ContainerWallMm = 0.5
            },
            new ContainerPreset
            {
                Id = "vial_20ml_water",
                Name = "20 mL Scintillation Vial (Water Matrix)",
                Geometry = "cylinder_vial",
                MatrixMaterial = "G4_WATER",
                MatrixDensityGcm3 = 1.00,
                MatrixFillHeightMm = 45.0,
                ContainerWallMm = 1.2,
                VialOuterRadiusMm = 14.0,
                VialHeightMm = 60.0
            },
            new ContainerPreset
            {
                Id = "tube_50ml_well",
                Name = "Test Tube / Well Counter Vial (Water Matrix)",
                Geometry = "cylinder_vial",
                MatrixMaterial = "G4_WATER",
                MatrixDensityGcm3 = 1.00,
                MatrixFillHeightMm = 35.0,
                ContainerWallMm = 0.8,
                VialOuterRadiusMm = 7.5,
                VialHeightMm = 75.0
            },
            new ContainerPreset
            {
                Id = "marinelli_500ml_water",
                Name = "500 mL Marinelli Beaker (Water Matrix)",
                Geometry = "marinelli",
                MatrixMaterial = "G4_WATER",
                MatrixDensityGcm3 = 1.00,
                MatrixFillHeightMm = 95.0,
                ContainerWallMm = 2.0,
                MarinelliOuterRadiusMm = 65.0,
                MarinelliTotalHeightMm = 105.0,
                MarinelliWellDepthMm = 70.0,
                MarinelliAnnularGapMm = 2.0
            },
            new ContainerPreset
            {
                Id = "marinelli_500ml_soil",
                Name = "500 mL Marinelli Beaker (Soil / Sediment Matrix)",
                Geometry = "marinelli",
                MatrixMaterial = "G4_SILICON_DIOXIDE",
                MatrixDensityGcm3 = 1.50,
                MatrixFillHeightMm = 95.0,
                ContainerWallMm = 2.0,
                MarinelliOuterRadiusMm = 65.0,
                MarinelliTotalHeightMm = 105.0,
                MarinelliWellDepthMm = 70.0,
                MarinelliAnnularGapMm = 2.0
            },
            new ContainerPreset
            {
                Id = "filter_air",
                Name = "Aerosol Filter Disk (Air Matrix)",
                Geometry = "cylinder_vial",
                MatrixMaterial = "G4_AIR",
                MatrixDensityGcm3 = 0.0012,
                MatrixFillHeightMm = 5.0,
                ContainerWallMm = 0.5,
                VialOuterRadiusMm = 25.0,
                VialHeightMm = 8.0
            }
        };
    }

    public sealed record SourceFoilLayer(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("material")] string Material,
        [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
        [property: JsonPropertyName("density_g_cm3")] double DensityGcm3);

    // Benchmark definition: ordered from rear (+Z) to detector-facing front (-Z).
    // Only the specified bulk strata are modeled; no unprovided coating
    // thickness or extra active material is invented.
    public static class TypeMFoilDisk
    {
        // Keep this legacy protocol ID stable for saved configurations.
        public const string PresetId = "ez_type_m_foil_disk";
        public const string DisplayName = "Multi-Layer Composite Foil Disc Standard";
        public const string Subtitle = "Precision 1-inch multi-layer foil mount (Pt backing, Kapton substrate, 2D active plane, Al cover, Mylar window)";
        public const double RadiusMm = 12.7;
        public const double ActiveRadiusMm = 1.5;
        public const double ThicknessMm = 0.3698;
        public const double ActivePlaneFromFrontMm = 0.2794;
        public const double BenchmarkFrontZMm = 54.06;
        public const double BenchmarkActiveZMm = 54.3394;
        public static IReadOnlyList<SourceFoilLayer> Layers { get; } = Array.AsReadOnly(new[]
        {
            new SourceFoilLayer("Platinum backing", "G4_Pt", 0.0254, 21.45),
            new SourceFoilLayer("Kapton substrate", "G4_KAPTON", 0.0650, 1.42),
            new SourceFoilLayer("Aluminum cover", "G4_Al", 0.0254, 2.6989),
            new SourceFoilLayer("Aluminized Mylar window", "G4_MYLAR", 0.2540, 1.38)
        });
    }

    public class EncapsulationConfig
    {
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; } = false;

        [JsonPropertyName("preset")]
        public string Preset { get; set; } = "bare";

        [JsonPropertyName("inverted")]
        public bool Inverted { get; set; } = false;

        [JsonPropertyName("body_material")]
        public string BodyMaterial { get; set; } = "G4_PLEXIGLASS";

        [JsonPropertyName("body_diameter_mm")]
        public double BodyDiameterMm { get; set; } = 25.4;

        [JsonPropertyName("body_thickness_mm")]
        public double BodyThicknessMm { get; set; } = 3.18;

        [JsonPropertyName("well_diameter_mm")]
        public double WellDiameterMm { get; set; } = 6.35;

        [JsonPropertyName("window_thickness_mm")]
        public double WindowThicknessMm { get; set; } = 0.38;

        [JsonPropertyName("window_material")]
        public string WindowMaterial { get; set; } = "G4_PLEXIGLASS";

        [JsonPropertyName("plug_material")]
        public string PlugMaterial { get; set; } = "Epoxy";

        [JsonPropertyName("active_diameter_mm")]
        public double ActiveDiameterMm { get; set; } = 5.0;

        [JsonPropertyName("active_thickness_mm")]
        public double ActiveThicknessMm { get; set; } = 0.10;

        [JsonPropertyName("backing_material")]
        public string BackingMaterial { get; set; } = "G4_PLEXIGLASS";

        [JsonPropertyName("backing_thickness_mm")]
        public double BackingThicknessMm { get; set; } = 0.0;

        [JsonIgnore]
        public bool IsCompositeFoil => Enabled && Preset == TypeMFoilDisk.PresetId;

        [JsonPropertyName("foil_layers")]
        public IReadOnlyList<SourceFoilLayer> FoilLayers => IsCompositeFoil ? TypeMFoilDisk.Layers : Array.Empty<SourceFoilLayer>();

        [JsonPropertyName("active_plane_from_front_mm")]
        public double ActivePlaneFromFrontMm => IsCompositeFoil ? TypeMFoilDisk.ActivePlaneFromFrontMm : 0;

        public EncapsulationConfig Clone() => new()
        {
            Enabled = Enabled,
            Preset = Preset,
            Inverted = Inverted,
            BodyMaterial = BodyMaterial,
            BodyDiameterMm = BodyDiameterMm,
            BodyThicknessMm = BodyThicknessMm,
            WellDiameterMm = WellDiameterMm,
            WindowThicknessMm = WindowThicknessMm,
            WindowMaterial = WindowMaterial,
            PlugMaterial = PlugMaterial,
            ActiveDiameterMm = ActiveDiameterMm,
            ActiveThicknessMm = ActiveThicknessMm,
            BackingMaterial = BackingMaterial,
            BackingThicknessMm = BackingThicknessMm
        };
    }

    public class EncapsulationPreset
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public string BodyMaterial { get; set; } = "G4_PLEXIGLASS";
        public double BodyDiameterMm { get; set; } = 25.4;
        public double BodyThicknessMm { get; set; } = 3.18;
        public double WellDiameterMm { get; set; } = 6.35;
        public double WindowThicknessMm { get; set; } = 0.38;
        public string WindowMaterial { get; set; } = "G4_PLEXIGLASS";
        public string PlugMaterial { get; set; } = "Epoxy";
        public double ActiveDiameterMm { get; set; } = 5.0;
        public double ActiveThicknessMm { get; set; } = 0.10;
        public string BackingMaterial { get; set; } = "G4_PLEXIGLASS";
        public double BackingThicknessMm { get; set; } = 0.0;
        public bool IsCustom { get; set; } = false;

        public string BadgeText => Id switch
        {
            TypeMFoilDisk.PresetId => "4-foil standard",
            "bare" => "Bare",
            "acrylic_coin_well" => "1\" Acrylic",
            "plastic_capsule" => "1\" Capsule",
            "thin_window_ring" => "Thin Window",
            "solid_substrate_mount" => "SS Mount",
            "planchet_smear" => "2\" Planchet",
            _ => "Check Source"
        };
    }

    public static class EncapsulationPresetLibrary
    {
        public static IReadOnlyList<EncapsulationPreset> Presets => Services.PresetCatalogs.Encapsulations;

        internal static List<EncapsulationPreset> CreateDefaults() => new()
        {
            new EncapsulationPreset
            {
                Id = "bare",
                Name = "Bare Point / Thin Disk (Unencapsulated)",
                Subtitle = "Ideal bare deposit with no encapsulation or backing.",
                Enabled = false,
                BodyMaterial = "G4_PLEXIGLASS",
                BodyDiameterMm = 25.4,
                BodyThicknessMm = 3.18,
                WellDiameterMm = 6.35,
                WindowThicknessMm = 0.0,
                WindowMaterial = "G4_PLEXIGLASS",
                PlugMaterial = "Air",
                ActiveDiameterMm = 5.0,
                ActiveThicknessMm = 0.05,
                BackingMaterial = "G4_PLEXIGLASS",
                BackingThicknessMm = 0.0,
                IsCustom = false
            },
            new EncapsulationPreset
            {
                Id = "acrylic_coin_well",
                Name = "Standard 1\" Acrylic Coin (Epoxy Well)",
                Subtitle = "Standard 1-inch acrylic check mount with an active spot sealed in epoxy",
                Enabled = true,
                BodyMaterial = "G4_PLEXIGLASS",
                BodyDiameterMm = 25.4,
                BodyThicknessMm = 3.18,
                WellDiameterMm = 6.35,
                WindowThicknessMm = 0.38,
                WindowMaterial = "G4_PLEXIGLASS",
                PlugMaterial = "Epoxy",
                ActiveDiameterMm = 5.0,
                ActiveThicknessMm = 0.10,
                BackingMaterial = "G4_PLEXIGLASS",
                BackingThicknessMm = 0.0,
                IsCustom = false
            },
            new EncapsulationPreset
            {
                Id = "plastic_capsule",
                Name = "1\" Heavy-Duty Plastic Capsule",
                Subtitle = "Protective plastic calibration capsule with a recessed active plug",
                Enabled = true,
                BodyMaterial = "G4_POLYETHYLENE",
                BodyDiameterMm = 25.4,
                BodyThicknessMm = 6.35,
                WellDiameterMm = 6.35,
                WindowThicknessMm = 2.77,
                WindowMaterial = "G4_POLYETHYLENE",
                PlugMaterial = "Epoxy",
                ActiveDiameterMm = 5.0,
                ActiveThicknessMm = 0.40,
                BackingMaterial = "G4_POLYETHYLENE",
                BackingThicknessMm = 3.18,
                IsCustom = false
            },
            new EncapsulationPreset
            {
                Id = "thin_window_ring",
                Name = "1\" Thin Window / Low-Scatter Ring Mount",
                Subtitle = "Low-scatter foil ring for precision alpha/beta/gamma calibration",
                Enabled = true,
                BodyMaterial = "G4_Al",
                BodyDiameterMm = 25.4,
                BodyThicknessMm = 3.18,
                WellDiameterMm = 19.05,
                WindowThicknessMm = 0.006, // ~0.9 mg/cm2 Mylar
                WindowMaterial = "G4_MYLAR",
                PlugMaterial = "Air",
                ActiveDiameterMm = 3.0,
                ActiveThicknessMm = 0.05,
                BackingMaterial = "G4_MYLAR",
                BackingThicknessMm = 0.065, // ~9 mg/cm2 Mylar substrate
                IsCustom = false
            },
            new EncapsulationPreset
            {
                Id = "solid_substrate_mount",
                Name = "1\" Solid Substrate Mount",
                Subtitle = "Metal-backed calibration disc standard with a protective thin window",
                Enabled = true,
                BodyMaterial = "G4_Al",
                BodyDiameterMm = 25.4,
                BodyThicknessMm = 3.18,
                WellDiameterMm = 19.05,
                WindowThicknessMm = 0.006, // 0.9 mg/cm2 aluminized Mylar
                WindowMaterial = "G4_MYLAR",
                PlugMaterial = "Air",
                ActiveDiameterMm = 5.0,
                ActiveThicknessMm = 0.05,
                BackingMaterial = "Stainless Steel",
                BackingThicknessMm = 0.25,
                IsCustom = false
            },
            new EncapsulationPreset
            {
                Id = "planchet_smear",
                Name = "2\" Planchet / Filter Paper Smear",
                Subtitle = "Large-area planchet for air-filter and surface-smear counting",
                Enabled = true,
                BodyMaterial = "Stainless Steel",
                BodyDiameterMm = 50.8,
                BodyThicknessMm = 3.18,
                WellDiameterMm = 47.0,
                WindowThicknessMm = 0.006,
                WindowMaterial = "G4_MYLAR",
                PlugMaterial = "Air",
                ActiveDiameterMm = 45.0,
                ActiveThicknessMm = 0.15,
                BackingMaterial = "FilterPaper",
                BackingThicknessMm = 0.50,
                IsCustom = false
            },
            new EncapsulationPreset
            {
                Id = TypeMFoilDisk.PresetId,
                Name = TypeMFoilDisk.DisplayName,
                Subtitle = TypeMFoilDisk.Subtitle,
                BodyMaterial = "G4_Al", BodyDiameterMm = 25.4, BodyThicknessMm = TypeMFoilDisk.ThicknessMm,
                WellDiameterMm = 3, ActiveDiameterMm = 3, ActiveThicknessMm = 0,
                WindowMaterial = "G4_MYLAR", WindowThicknessMm = TypeMFoilDisk.ActivePlaneFromFrontMm,
                PlugMaterial = "Air", BackingMaterial = "G4_Al", BackingThicknessMm = 0.0904
            }

        };
    }

    public class EnvironmentConfig
    {
        public string Preset { get; set; } = "bare";
        [JsonPropertyName("shield_enclosure")]
        public string ShieldEnclosure { get; set; } = "none";
        [JsonPropertyName("surroundings")]
        public string Surroundings { get; set; } = "open_atmosphere";
        public string Atmosphere { get; set; } = "air"; // "air" or "vacuum" / "void"
        [JsonPropertyName("shield_material")]
        public string ShieldMaterial { get; set; } = "G4_Pb";
        [JsonPropertyName("tin_liner_material")]
        public string TinLinerMaterial { get; set; } = "G4_Sn";
        [JsonPropertyName("copper_liner_material")]
        public string CopperLinerMaterial { get; set; } = "G4_Cu";
        [JsonPropertyName("table_material")]
        public string TableMaterial { get; set; } = "G4_Al";
        [JsonPropertyName("wall_material")]
        public string WallMaterial { get; set; } = "G4_CONCRETE";
        public double LeadThicknessMm { get; set; } = 100.0;
        public double TinThicknessMm { get; set; } = 0.0;
        public double CopperThicknessMm { get; set; } = 0.0;
        public double CavityRadiusMm { get; set; } = 100.0;
        public double CavityHeightMm { get; set; } = 350.0;
        public double TableThicknessMm { get; set; } = 25.0;
        public double TableWidthMm { get; set; } = 800.0;
        public double TableHeightMm { get; set; } = 750.0;
        public double RoomDistanceM { get; set; } = 1.8;
        public double CeilingHeightM { get; set; } = 3.6;
        public double WallThicknessMm { get; set; } = 150.0;
        public string Provenance { get; set; } = "preset";

        [JsonPropertyName("custom_objects")]
        public List<EnvironmentCustomObject> CustomObjects { get; set; } = new();

        public EnvironmentConfig Clone()
        {
            var copy = (EnvironmentConfig)MemberwiseClone();
            copy.CustomObjects = CustomObjects?.Select(o => o.Clone()).ToList() ?? new List<EnvironmentCustomObject>();
            return copy;
        }

        public bool IsShieldEnclosure => ShieldEnclosure is "lead_castle" or "graded_cave" or "lead_shield" or "graded_shield"
            || (ShieldEnclosure != "none" && ShieldEnclosure != "bare" && LeadThicknessMm > 0.0)
            || Preset == "lead_shield" || Preset == "graded_shield"
            || (Preset == "custom" && LeadThicknessMm > 0.0);

        public bool IsGraded => ShieldEnclosure is "graded_cave" or "graded_shield"
            || (IsShieldEnclosure && (TinThicknessMm > 0.0 || CopperThicknessMm > 0.0))
            || Preset == "graded_shield"
            || (Preset == "custom" && (TinThicknessMm > 0.0 || CopperThicknessMm > 0.0));

        public bool IsCountingRoom => Surroundings == "counting_room" || Preset == "counting_room";
    }

    public class ShieldEnclosureOption
    {
        public string Id { get; set; } = "none";
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public double LeadThicknessMm { get; set; } = 100.0;
        public double TinThicknessMm { get; set; } = 0.0;
        public double CopperThicknessMm { get; set; } = 0.0;
        public double CavityRadiusMm { get; set; } = 100.0;
        public double CavityHeightMm { get; set; } = 350.0;
        public string ShieldMaterial { get; set; } = "G4_Pb";
        public string TinLinerMaterial { get; set; } = "G4_Sn";
        public string CopperLinerMaterial { get; set; } = "G4_Cu";
    }

    public class SurroundingsOption
    {
        public string Id { get; set; } = "open_atmosphere";
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Atmosphere { get; set; } = "air"; // "air" or "vacuum"
        public double TableThicknessMm { get; set; } = 25.0;
        public double TableWidthMm { get; set; } = 800.0;
        public double TableHeightMm { get; set; } = 750.0;
        public double RoomDistanceM { get; set; } = 1.8;
        public double CeilingHeightM { get; set; } = 3.6;
        public double WallThicknessMm { get; set; } = 150.0;
        public string TableMaterial { get; set; } = "G4_Al";
        public string WallMaterial { get; set; } = "G4_CONCRETE";
    }

    public static class EnvironmentOptionsLibrary
    {
        public static IReadOnlyList<ShieldEnclosureOption> ShieldEnclosures => Services.PresetCatalogs.Environments.ShieldEnclosures;
        public static IReadOnlyList<SurroundingsOption> Surroundings => Services.PresetCatalogs.Environments.Surroundings;

        internal static List<ShieldEnclosureOption> CreateDefaultShieldEnclosures() => new()
        {
            new ShieldEnclosureOption
            {
                Id = "none",
                Name = "None (Bare / Floating)",
                Description = "Open cavity without heavy shield walls or graded liners.",
                LeadThicknessMm = 0.0,
                TinThicknessMm = 0.0,
                CopperThicknessMm = 0.0,
                CavityRadiusMm = 100.0,
                CavityHeightMm = 350.0
            },
            new ShieldEnclosureOption
            {
                Id = "lead_castle",
                Name = "Standard Lead Castle (100 mm Pb)",
                Description = "Heavy cylindrical virgin lead enclosure suppressing external ambient gamma background.",
                LeadThicknessMm = 100.0,
                TinThicknessMm = 0.0,
                CopperThicknessMm = 0.0,
                CavityRadiusMm = 100.0,
                CavityHeightMm = 350.0
            },
            new ShieldEnclosureOption
            {
                Id = "graded_cave",
                Name = "Graded Shield Cave (Pb + Sn + Cu)",
                Description = "Ultra-low background cave with 100 mm Pb outer shell + 1.5 mm Sn + 1.0 mm Cu liners to suppress lead fluorescence X-rays.",
                LeadThicknessMm = 100.0,
                TinThicknessMm = 1.5,
                CopperThicknessMm = 1.0,
                CavityRadiusMm = 100.0,
                CavityHeightMm = 350.0
            }
        };

        internal static List<SurroundingsOption> CreateDefaultSurroundings() => new()
        {
            new SurroundingsOption
            {
                Id = "open_atmosphere",
                Name = "Open Atmosphere (Air)",
                Description = "Standard room-temperature air (1.205 mg/cm³) with no concrete walls or floor.",
                Atmosphere = "air"
            },
            new SurroundingsOption
            {
                Id = "vacuum_chamber",
                Name = "Ideal Vacuum",
                Description = "Galactic vacuum medium for in-vacuo low-energy alpha/beta/gamma spectrometry.",
                Atmosphere = "vacuum"
            },
            new SurroundingsOption
            {
                Id = "counting_room",
                Name = "Counting Room & Bench",
                Description = "Aluminum counting table supporting setup inside a concrete counting room with adjustable table height, wall distance, and ceiling height.",
                Atmosphere = "air",
                TableThicknessMm = 25.0,
                TableWidthMm = 800.0,
                TableHeightMm = 750.0,
                RoomDistanceM = 1.8,
                CeilingHeightM = 3.6,
                WallThicknessMm = 150.0
            }
        };
    }

    public class EnvironmentPreset
    {
        internal SetupTemplateDocument? Template { get; init; }
        public string Id { get; set; } = "bare";
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string PhysicsNote { get; set; } = string.Empty;
        public double LeadThicknessMm { get; set; } = 100.0;
        public double TinThicknessMm { get; set; } = 0.0;
        public double CopperThicknessMm { get; set; } = 0.0;
        public double CavityRadiusMm { get; set; } = 100.0;
        public double CavityHeightMm { get; set; } = 350.0;
        public double TableThicknessMm { get; set; } = 25.0;
        public double TableWidthMm { get; set; } = 800.0;
        public double TableHeightMm { get; set; } = 750.0;
        public double RoomDistanceM { get; set; } = 1.8;
        public double CeilingHeightM { get; set; } = 3.6;
        public double WallThicknessMm { get; set; } = 150.0;
        public string Provenance { get; set; } = "preset";
        public double DefaultDetectorTiltDeg { get; set; } = 0.0;
        public bool IsCustom { get; set; } = false;
        public string BadgeText => Id switch
        {
            "bare" => "Bare",
            "lead_shield" => "Pb/Sn/Cu",
            "graded_shield" => "Pb/Sn/Cu",
            "counting_room" => "Room",
            "custom" => "Custom",
            _ => string.Empty
        };
    }

    public static class EnvironmentPresetLibrary
    {
        internal const string LeadBrickCaveId = "lead_brick_cave";
        internal static IReadOnlyList<SetupTemplateDocument> FittedTemplates => s_templates.Value;
        private static readonly Lazy<IReadOnlyList<SetupTemplateDocument>> s_templates = new(() =>
            new Services.SetupTemplateService().LoadMeasurementStarters());
        private static readonly Lazy<IReadOnlyList<EnvironmentPreset>> s_presets = new(() =>
            Services.PresetCatalogs.Environments.Presets.Concat(FittedTemplates
                .Where(template => template.Environment?.FitToAssembly == EnvironmentSetupLayout.LeadBrickCave)
                .Select(template => new EnvironmentPreset
                {
                    Id = LeadBrickCaveId,
                    Name = template.Name,
                    Description = template.Description,
                    PhysicsNote = template.Description,
                    LeadThicknessMm = 0.0,
                    Template = template
                })).ToArray());

        public static IReadOnlyList<EnvironmentPreset> Presets => s_presets.Value;

        internal static int ResolvePresetIndex(string? id, int fallbackIndex = 0)
        {
            if (string.Equals(id, "lead-brick-cave", StringComparison.OrdinalIgnoreCase)) id = LeadBrickCaveId;
            for (int i = 0; i < Presets.Count; i++)
            {
                if (string.Equals(Presets[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
            }

            // Legacy templates without a recognized ID only addressed the parameter catalog.
            return Math.Clamp(fallbackIndex, 0, Services.PresetCatalogs.Environments.Presets.Count - 1);
        }

        internal static List<EnvironmentPreset> CreateDefaults() => new()
        {
            new EnvironmentPreset
            {
                Id = "bare",
                Name = "Bare / Floating",
                Description = "Detector and source in open air with no nearby scatterers.",
                PhysicsNote = "Clean photopeak-to-Compton ratio with minimal backscatter continuum. Zero lead characteristic X-rays.",
                LeadThicknessMm = 0.0,
                TinThicknessMm = 0.0,
                CopperThicknessMm = 0.0,
                CavityRadiusMm = 100.0
            },
            new EnvironmentPreset
            {
                Id = "lead_shield",
                Name = "Lead Shield Castle (Cylindrical, Pb / Sn / Cu)",
                Description = "Heavy cylindrical virgin lead castle with graded Sn + Cu Z-liners enabled by default (toggle off or set liner thicknesses to 0 for pure Pb) and configurable cavity dimensions.",
                PhysicsNote = "Graded Z-liner (100 mm Pb outer + 1.5 mm Sn intermediate + 1.0 mm Cu inner) suppresses 74.9/84.9 keV Pb K X-rays and lowers 180° backscatter. Toggle off Graded Shielding or set Sn/Cu to 0 for ungraded pure Pb.",
                LeadThicknessMm = 100.0,
                TinThicknessMm = 1.5,
                CopperThicknessMm = 1.0,
                CavityRadiusMm = 100.0,
                CavityHeightMm = 350.0
            },
            new EnvironmentPreset
            {
                Id = "counting_room",
                Name = "Counting Room on Table (Concrete + Al Bench)",
                Description = "Aluminum counting bench supporting detector inside a concrete counting room (adjustable wall distance, ceiling height, and bench height).",
                PhysicsNote = "Tabletop produces immediate backscatter under detector; concrete floor, walls, and ceiling contribute room return scatter.",
                LeadThicknessMm = 0.0,
                TinThicknessMm = 0.0,
                CopperThicknessMm = 0.0,
                TableThicknessMm = 25.0,
                TableWidthMm = 800.0,
                TableHeightMm = 750.0,
                RoomDistanceM = 1.8,
                CeilingHeightM = 3.6,
                WallThicknessMm = 150.0,
                DefaultDetectorTiltDeg = 90.0
            }
        };
    }

    public sealed record EnvironmentAccessoryOption(string Id, string Name, string Description, EnvironmentSetupLayout? Layout)
    {
        internal SetupTemplateDocument? Template { get; init; }
    }

    public static class EnvironmentAccessoryLibrary
    {
        private static readonly Lazy<IReadOnlyList<EnvironmentAccessoryOption>> s_options = new(() =>
            new[] { new EnvironmentAccessoryOption("none", "None", string.Empty, null) }
                .Concat(EnvironmentPresetLibrary.FittedTemplates
                    .Where(template => template.Environment?.FitToAssembly is not (null or EnvironmentSetupLayout.LeadBrickCave))
                    .OrderBy(template => template.Environment!.FitToAssembly)
                    .Select(template => new EnvironmentAccessoryOption(template.Id, template.Name, template.Description, template.Environment!.FitToAssembly)
                    {
                        Template = template
                    })).ToArray());

        public static IReadOnlyList<EnvironmentAccessoryOption> Options => s_options.Value;

        internal static int IndexOf(EnvironmentSetupLayout? layout)
        {
            for (int i = 0; i < Options.Count; i++)
            {
                if (Options[i].Layout == layout) return i;
            }
            return 0;
        }

        internal static EnvironmentSetupLayout? ResolveLegacyPreset(string id) =>
            Options.FirstOrDefault(option => string.Equals(option.Id, id, StringComparison.OrdinalIgnoreCase))?.Layout;
    }

    public class DetectorPreset
    {
        public string Id { get; set; } = string.Empty;
        public string Family { get; set; } = string.Empty;
        public string Shape { get; set; } = "cylindrical";
        public double WidthMm { get; set; } = 15;
        public double HeightMm { get; set; } = 15;
        public double ThicknessMm { get; set; } = 10;
        public bool UseIndependentGeometry { get; set; }
        public bool UseMaterialDensityOverride { get; set; }
        public bool UseExpandedCoaxial { get; set; }
        public double FrontDeadLayerMm { get; set; }
        public double SideDeadLayerMm { get; set; }
        public double RearDeadLayerMm { get; set; }
        public double ResolutionMinKeV { get; set; } = 1;
        public double ResolutionMaxKeV { get; set; } = 3000;
        public double ReferenceEnergyKeV { get; set; } = 662;
        public string Provenance { get; set; } = "representative";
        public string ResolutionProvenance { get; set; } = string.Empty;
        public string Assumptions { get; set; } = string.Empty;
        public string PassiveSummary => Topology=="coaxial"
            ? $"Outer/inner inactive Ge: {Coaxial.OuterDeadLayerMm:G5}/{Coaxial.InnerDeadLayerMm:G5} mm; window {WindowThicknessMm:G5} mm {WindowMaterial}; housing {CasingThicknessMm:G5} mm; Cu cup {Coaxial.CopperCupLengthMm:G5} mm."
            : $"Front/side/rear inactive host: {FrontDeadLayerMm:G5}/{SideDeadLayerMm:G5}/{RearDeadLayerMm:G5} mm; reflector {ReflectorThicknessMm:G5} mm; Al housing {CasingThicknessMm:G5} mm; entrance {WindowThicknessMm:G5} mm {WindowMaterial}; rear interface {Scintillator.OpticalWindowThicknessMm:G5} mm{(Scintillator.OpticalWindowThicknessMm > 0.001 ? $" {Scintillator.OpticalWindowMaterial}" : "")}; PMT mass {(Scintillator.EnablePmtBackscatter ? "enabled" : "disabled")}.";
        public string DimensionsLabel => Shape == "rectangular" ? $"{WidthMm:G5} × {HeightMm:G5} × {ThicknessMm:G5} mm" : Id == "hpge-large-coaxial" ? $"Ø{2*(RadiusMm+Coaxial.OuterDeadLayerMm):G5} × {LengthMm+Coaxial.OuterDeadLayerMm:G5} mm (outer Ge)" : $"Ø{2*RadiusMm:G5} × {LengthMm:G5} mm";
        public string TechnicalSummary => BuildTechnicalSummary();
        public string BuildTechnicalSummary(string? materialLabelOverride = null, string? geometryLabel = null)
        {
            string materialLabel = !string.IsNullOrWhiteSpace(materialLabelOverride)
                ? materialLabelOverride
                : DetectorLibrary.TryGetMaterial(Material, out var info)
                    ? info.Label
                    : Material;
            geometryLabel ??= $"{DimensionsLabel} · {Shape}/{Topology}";
            return $"{materialLabel} · {DensityGcm3:G5} g/cm³ · {geometryLabel}\n{CalculateFwhmKeV(ReferenceEnergyKeV):F3} keV FWHM ({CalculateResolutionPct(ReferenceEnergyKeV):F2}%) at {ReferenceEnergyKeV:G5} keV · {Provenance}\n{ResolutionProvenance} Range: {ResolutionMinKeV:G5}–{ResolutionMaxKeV:G5} keV.\n{PassiveSummary}\n{Assumptions}";
        }
        public string Name { get; set; } = string.Empty;
        public string Topology { get; set; } = "solid_cylinder"; // "solid_cylinder", "well_type", "coaxial"
        public string Material { get; set; } = "G4_SODIUM_IODIDE";
        public double DensityGcm3 { get; set; } = 3.67;
        public double RadiusMm { get; set; } = 38.1;
        public double LengthMm { get; set; } = 76.2;
        public double ReflectorThicknessMm { get; set; } = 0.5;
        public double CasingThicknessMm { get; set; } = 0.8;
        public double WindowThicknessMm { get; set; } = -1.0;
        public string WindowMaterial { get; set; } = "G4_Al";
        public double LightGuideThicknessMm { get; set; } = 3.0;
        public WellConfig Well { get; set; } = new();
        public CoaxialConfig Coaxial { get; set; } = new();
        public ScintillatorConfig Scintillator { get; set; } = new();

        // Three-parameter empirical resolution model: FWHM(E_MeV) = a + b * sqrt(max(0, E + c * E^2))
        public double CoeffA { get; set; } = 0.0;
        public double CoeffB { get; set; } = 0.05599;
        public double CoeffC { get; set; } = 0.289452;

        public bool IsCustom { get; set; } = false;
        public string BadgeText => Topology == "coaxial" ? "HPGe" : Topology == "well_type" ? (Material == "G4_Ge" ? "HPGe Well" : "Well") : (DetectorLibrary.TryGetMaterial(Material, out var info) ? info.Label : Material);

        public double CalculateFwhmKeV(double energyKeV = 661.657) => McaSpectrum.CalculateFwhmKeV(energyKeV, CoeffA, CoeffB, CoeffC);
        public double CalculateResolutionPct(double energyKeV = 661.657) => McaSpectrum.CalculateResolutionPct(energyKeV, CoeffA, CoeffB, CoeffC);
    }

    public enum SourceEmissionMode
    {
        RadioactiveDecay,
        DiscreteLines,
        HistogramSpectrum
    }

    public class SourceNuclideItem : INotifyPropertyChanged
    {
        private NuclideDefinition _nuclide;
        private double _activityKBq;
        private bool _isEnabled = true;
        private double _coolingTimeMinutes = 0.0;
        private double _liveTimeSeconds = 60.0;

        internal Func<bool>? CanEditConfiguration { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        public NuclideDefinition Nuclide
        {
            get => _nuclide;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (_nuclide != value)
                {
                    _nuclide = value;
                    // An edited identity no longer belongs to the original supported inventory.
                    Support = null;
                    OnPropertyChanged(nameof(Nuclide));
                    NotifyCalculated();
                }
            }
        }

        public double ActivityKBq
        {
            get => _activityKBq;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_activityKBq - value) > 1e-9)
                {
                    _activityKBq = value;
                    OnPropertyChanged(nameof(ActivityKBq));
                    OnPropertyChanged(nameof(ActivityMicroCi));
                    NotifyCalculated();
                }
            }
        }

        public double ActivityMicroCi
        {
            get => Math.Round(_activityKBq / 37.0, 4);
            set => ActivityKBq = Math.Round(value * 37.0, 3);
        }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    OnPropertyChanged(nameof(IsEnabled));
                    NotifyCalculated();
                }
            }
        }

        public double CoolingTimeMinutes
        {
            get => _coolingTimeMinutes;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_coolingTimeMinutes - value) > 1e-6)
                {
                    _coolingTimeMinutes = value;
                    OnPropertyChanged(nameof(CoolingTimeMinutes));
                    NotifyCalculated();
                }
            }
        }

        public double LiveTimeSeconds
        {
            get => _liveTimeSeconds;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_liveTimeSeconds - value) > 1e-6)
                {
                    _liveTimeSeconds = value;
                    OnPropertyChanged(nameof(LiveTimeSeconds));
                    NotifyCalculated();
                }
            }
        }

        public double CurrentActivityKBq
        {
            get
            {
                if (!IsEnabled || Nuclide == null) return 0.0;
                double halfLife = ActivityHalfLifeSeconds;
                return NuclideDefinition.CalculateActivityAtTime(_activityKBq * 1000.0, halfLife, CoolingTimeMinutes * 60.0) / 1000.0;
            }
        }

        public double ExpectedDecays
        {
            get
            {
                if (!IsEnabled || Nuclide == null) return 0.0;
                double halfLife = ActivityHalfLifeSeconds;
                return NuclideDefinition.CalculateExpectedDecays(_activityKBq * 1000.0, halfLife, CoolingTimeMinutes * 60.0, LiveTimeSeconds);
            }
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ActivitySupport? Support { get; private set; }
        [JsonIgnore]
        public double ActivityHalfLifeSeconds => Support?.ParentHalfLifeSeconds ?? Nuclide.HalfLifeSeconds;
        [JsonIgnore]
        public string ActivityModel => Support == null ? "independent_inventory" : "supported_equilibrium";
        public string CurrentActivityDisplay => $"{CurrentActivityKBq:N2} kBq ({CurrentActivityKBq / 37.0:N3} μCi)" +
            (Support == null ? "" : $" • supported by {Support.ParentNuclideId}");
        public string ExpectedDecaysDisplay => $"{ExpectedDecays:N0} decays";

        public SourceNuclideItem(NuclideDefinition nuclide, double activityKBq = 37.0, ActivitySupport? support = null)
        {
            support?.Validate();
            _nuclide = nuclide;
            _activityKBq = activityKBq;
            Support = support;
        }

        public void UpdateTiming(double coolingMinutes, double liveSeconds)
        {
            if (CanEditConfiguration?.Invoke() == false) return;
            _coolingTimeMinutes = coolingMinutes;
            _liveTimeSeconds = liveSeconds;
            NotifyCalculated();
        }

        public void NotifyCalculated()
        {
            OnPropertyChanged(nameof(CurrentActivityKBq));
            OnPropertyChanged(nameof(ExpectedDecays));
            OnPropertyChanged(nameof(CurrentActivityDisplay));
            OnPropertyChanged(nameof(ExpectedDecaysDisplay));
        }

        protected virtual void OnPropertyChanged(string propertyName)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public class DiscreteLineItem : INotifyPropertyChanged
    {
        private double _energyKeV = 661.657;
        private double _intensity = 1.0;
        private string _description = string.Empty;

        internal Func<bool>? CanEditConfiguration { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        public double EnergyKeV
        {
            get => _energyKeV;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_energyKeV - value) > 1e-6)
                {
                    _energyKeV = value;
                    OnPropertyChanged(nameof(EnergyKeV));
                }
            }
        }

        public double Intensity
        {
            get => _intensity;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_intensity - value) > 1e-6)
                {
                    _intensity = value;
                    OnPropertyChanged(nameof(Intensity));
                }
            }
        }

        public string Description
        {
            get => _description;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (_description != value)
                {
                    _description = value;
                    OnPropertyChanged(nameof(Description));
                }
            }
        }

        public double SamplingWeight => double.IsFinite(EnergyKeV) && EnergyKeV > 0 &&
            double.IsFinite(Intensity) && Intensity > 0 ? Intensity : 0;

        public DiscreteLineItem() { }

        [JsonConstructor]
        public DiscreteLineItem(double energyKeV, double intensity, string description = "")
        {
            _energyKeV = energyKeV;
            _intensity = intensity;
            _description = description;
        }

        protected virtual void OnPropertyChanged(string propertyName)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public class SpectrumBinItem : INotifyPropertyChanged
    {
        private double _eMinKeV = 10.0;
        private double _eMaxKeV = 50.0;
        private double _weight = 1.0;

        internal Func<bool>? CanEditConfiguration { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        public double EMinKeV
        {
            get => _eMinKeV;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_eMinKeV - value) > 1e-6)
                {
                    _eMinKeV = value;
                    OnPropertyChanged(nameof(EMinKeV));
                    OnPropertyChanged(nameof(RangeDisplay));
                }
            }
        }

        public double EMaxKeV
        {
            get => _eMaxKeV;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_eMaxKeV - value) > 1e-6)
                {
                    _eMaxKeV = value;
                    OnPropertyChanged(nameof(EMaxKeV));
                    OnPropertyChanged(nameof(RangeDisplay));
                }
            }
        }

        public double Weight
        {
            get => _weight;
            set
            {
                if (CanEditConfiguration?.Invoke() == false) return;
                if (Math.Abs(_weight - value) > 1e-6)
                {
                    _weight = value;
                    OnPropertyChanged(nameof(Weight));
                }
            }
        }

        public string RangeDisplay => $"{EMinKeV:F1} – {EMaxKeV:F1} keV";

        public SpectrumBinItem() { }

        [JsonConstructor]
        public SpectrumBinItem(double eMinKeV, double eMaxKeV, double weight)
        {
            _eMinKeV = eMinKeV;
            _eMaxKeV = eMaxKeV;
            _weight = weight;
        }

        protected virtual void OnPropertyChanged(string propertyName)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public class DiscreteLinesPreset
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<DiscreteLineItem> Lines { get; set; } = new();
    }

    public static class DiscreteLinesPresetLibrary
    {
        public static IReadOnlyList<DiscreteLinesPreset> Presets => Services.PresetCatalogs.Sources.DiscreteLines;

        internal static List<DiscreteLinesPreset> CreateDefaults() => new()
        {
            new DiscreteLinesPreset
            {
                Id = "cs137_mono",
                Name = "Cs-137 Photopeak (661.66 keV)",
                Description = "Pure single photon emission at 661.66 keV for standard peak efficiency calibration.",
                Lines = new()
                {
                    new DiscreteLineItem(661.657, 1.0, "Cs-137 661.7 keV")
                }
            },
            new DiscreteLinesPreset
            {
                Id = "co60_uncoded",
                Name = "Co-60 Discrete Lines (1173.2 + 1332.5 keV, No Summing)",
                Description = "Independent, uncorrelated single photons sampled from Co-60 lines. Prevents true coincidence summing.",
                Lines = new()
                {
                    new DiscreteLineItem(1173.228, 0.9985, "Co-60 γ₁ (1173.2 keV)"),
                    new DiscreteLineItem(1332.492, 0.9998, "Co-60 γ₂ (1332.5 keV)")
                }
            },
            new DiscreteLinesPreset
            {
                Id = "multi_calib",
                Name = "Standard Broad-Range Efficiency Set (60 – 1836 keV)",
                Description = "Widely used 7-line calibration set: Am-241, Co-57, Ba-133, Cs-137, Co-60, and Y-88.",
                Lines = new()
                {
                    new DiscreteLineItem(59.54, 1.0, "Am-241 (59.5 keV)"),
                    new DiscreteLineItem(122.06, 1.0, "Co-57 (122.1 keV)"),
                    new DiscreteLineItem(356.01, 1.0, "Ba-133 (356.0 keV)"),
                    new DiscreteLineItem(661.66, 1.0, "Cs-137 (661.7 keV)"),
                    new DiscreteLineItem(1173.23, 1.0, "Co-60 γ₁ (1173.2 keV)"),
                    new DiscreteLineItem(1332.49, 1.0, "Co-60 γ₂ (1332.5 keV)"),
                    new DiscreteLineItem(1836.06, 1.0, "Y-88 (1836.1 keV)")
                }
            },
            new DiscreteLinesPreset
            {
                Id = "eu152_lines",
                Name = "Eu-152 Line Calibration (121.8 – 1408.0 keV)",
                Description = "Europium-152 multi-line standard without coincidence summing cascades.",
                Lines = new()
                {
                    new DiscreteLineItem(121.78, 0.286, "121.8 keV (28.6%)"),
                    new DiscreteLineItem(244.70, 0.076, "244.7 keV (7.6%)"),
                    new DiscreteLineItem(344.28, 0.265, "344.3 keV (26.5%)"),
                    new DiscreteLineItem(778.90, 0.129, "778.9 keV (12.9%)"),
                    new DiscreteLineItem(964.08, 0.146, "964.1 keV (14.6%)"),
                    new DiscreteLineItem(1112.07, 0.136, "1112.1 keV (13.6%)"),
                    new DiscreteLineItem(1408.01, 0.210, "1408.0 keV (21.0%)")
                }
            },
            new DiscreteLinesPreset
            {
                Id = "xray_fluorescence",
                Name = "Characteristic X-Ray Fluorescence Series (6 – 75 keV)",
                Description = "Low-energy calibration lines from characteristic K-shell fluorescence: Fe, Cu, Ag, Cs, and Pb.",
                Lines = new()
                {
                    new DiscreteLineItem(6.40, 1.0, "Fe Kα (6.4 keV)"),
                    new DiscreteLineItem(8.04, 1.0, "Cu Kα (8.0 keV)"),
                    new DiscreteLineItem(22.16, 1.0, "Ag Kα (22.2 keV)"),
                    new DiscreteLineItem(30.85, 1.0, "Cs Kα (30.9 keV)"),
                    new DiscreteLineItem(74.97, 1.0, "Pb Kα₁ (75.0 keV)")
                }
            }
        };
    }

    public class SpectrumBinsPreset
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<SpectrumBinItem> Bins { get; set; } = new();
    }

    public static class SpectrumBinsPresetLibrary
    {
        public static IReadOnlyList<SpectrumBinsPreset> Presets => Services.PresetCatalogs.Sources.SpectrumBins;

        internal static List<SpectrumBinsPreset> CreateDefaults() => new()
        {
            new SpectrumBinsPreset
            {
                Id = "xray_100kvp",
                Name = "100 kVp X-Ray Tube Bremsstrahlung (W target, 2.5 mm Al filter)",
                Description = "Realistic diagnostic X-ray tube spectrum: Kramers bremsstrahlung continuum attenuated by 2.5 mm Al inherent filtration.",
                Bins = new()
                {
                    new SpectrumBinItem(20.0, 30.0, 3.2),
                    new SpectrumBinItem(30.0, 40.0, 9.8),
                    new SpectrumBinItem(40.0, 50.0, 15.4),
                    new SpectrumBinItem(50.0, 60.0, 18.6),
                    new SpectrumBinItem(60.0, 70.0, 24.1),
                    new SpectrumBinItem(70.0, 80.0, 16.5),
                    new SpectrumBinItem(80.0, 90.0, 9.2),
                    new SpectrumBinItem(90.0, 100.0, 3.2)
                }
            },
            new SpectrumBinsPreset
            {
                Id = "xray_50kvp",
                Name = "50 kVp Soft X-Ray Tube (Be window)",
                Description = "Low-energy X-ray source with minimal filtration, peak emission around 25–35 keV.",
                Bins = new()
                {
                    new SpectrumBinItem(5.0, 15.0, 5.0),
                    new SpectrumBinItem(15.0, 25.0, 18.0),
                    new SpectrumBinItem(25.0, 35.0, 28.0),
                    new SpectrumBinItem(35.0, 45.0, 16.0),
                    new SpectrumBinItem(45.0, 50.0, 4.0)
                }
            },
            new SpectrumBinsPreset
            {
                Id = "white_continuum",
                Name = "Uniform Flat Continuum (50 – 1500 keV)",
                Description = "Constant spectral density flat white photon background across entire gamma detector range.",
                Bins = new()
                {
                    // Weights are integrated bin probabilities, proportional to width.
                    new SpectrumBinItem(50.0, 300.0, 25.0),
                    new SpectrumBinItem(300.0, 600.0, 30.0),
                    new SpectrumBinItem(600.0, 900.0, 30.0),
                    new SpectrumBinItem(900.0, 1200.0, 30.0),
                    new SpectrumBinItem(1200.0, 1500.0, 30.0)
                }
            },
            new SpectrumBinsPreset
            {
                Id = "beta_brems_sr90",
                Name = "Sr-90 / Y-90 Beta Bremsstrahlung Continuum (0 – 2280 keV)",
                Description = "Exponentially decreasing bremsstrahlung continuum generated by high-energy beta stopping in shielding.",
                Bins = new()
                {
                    new SpectrumBinItem(20.0, 100.0, 45.0),
                    new SpectrumBinItem(100.0, 300.0, 30.0),
                    new SpectrumBinItem(300.0, 600.0, 16.0),
                    new SpectrumBinItem(600.0, 1000.0, 8.0),
                    new SpectrumBinItem(1000.0, 1600.0, 3.5),
                    new SpectrumBinItem(1600.0, 2280.0, 1.0)
                }
            }
        };
    }

    public sealed record NuclideCocktailComponent(string NuclideId, double ActivityKBq)
    {
        public static implicit operator NuclideCocktailComponent((string NuclideId, double ActivityKBq) value)
            => new(value.NuclideId, value.ActivityKBq);
    }

    public class NuclideCocktailPreset
    {
        public string Id { get; set; } = string.Empty;
        public ActivitySupport? Support { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<NuclideCocktailComponent> Components { get; set; } = new();
    }

    public static class NuclideCocktailPresetLibrary
    {
        public static IReadOnlyList<NuclideCocktailPreset> Presets => Services.PresetCatalogs.Sources.Cocktails;

        internal static List<NuclideCocktailPreset> CreateDefaults() => new List<NuclideCocktailPreset>
        {
            new NuclideCocktailPreset
            {
                Id = "cs137_co60",
                Name = "Cs-137 + Co-60 Standard Benchmark",
                Description = "Cs-137 (37 kBq) + Co-60 (18.5 kBq) standard calibration mixture.",
                Components = new() { ("Cs137", 37.0), ("Co60", 18.5) }
            },
            new NuclideCocktailPreset
            {
                Id = "triple_calibration",
                Name = "Triple Calibration Standard (Am-241 + Cs-137 + Co-60)",
                Description = "Full-range 59.5, 661.7, 1173.2, 1332.5 keV laboratory calibration standard.",
                Components = new() { ("Am241", 37.0), ("Cs137", 37.0), ("Co60", 18.5) }
            },
            new NuclideCocktailPreset
            {
                Id = "th232_eq_gamma_roots",
                Name = "Th-232 Equilibrium: Selected Gamma Emitters",
                Description = "Ac-228, Pb-212 and Tl-208 supported by 100 kBq parent-equivalent Th-232; ratios 1:1:0.3594. Reduced gamma inventory with local decay-block timing; no random pileup.",
                Support = new("th232_eq_gamma_roots", 2, "Th232", 4.43e17, "RadioactiveDecay6.1.2; Bi-212 alpha branch=0.3594"),
                Components = new() { ("Ac228", 100.0), ("Pb212", 100.0), ("Tl208", 35.94) }
            },
            new NuclideCocktailPreset
            {
                Id = "ra226_eq_lower_gamma_roots",
                Name = "Ra-226 Equilibrium: Selected Lower-Chain Gamma Emitters",
                Description = "Ra-226, Pb-214 and Bi-214 supported by 100 kBq parent-equivalent Ra-226; assumes retained radon and established equilibrium. Reduced lower-chain inventory with local decay-block timing; no random pileup.",
                Support = new("ra226_eq_lower_gamma_roots", 2, "Ra226", 5.049e10, "RadioactiveDecay6.1.2"),
                Components = new() { ("Ra226", 100.0), ("Pb214", 100.0), ("Bi214", 100.0) }
            },
            new NuclideCocktailPreset
            {
                Id = "environmental_mix",
                Name = "Environmental Mix (K-40 + Cs-137 + Tl-208)",
                Description = "Common natural and anthropogenic isotopes in soil and environmental samples.",
                Components = new() { ("K40", 50.0), ("Cs137", 20.0), ("Tl208", 10.0) }
            }
        }.Concat(ExtendedDecaySeries.CreateDefaults()).ToList();
    }

    public class GammaLine
    {
        public double EnergyKeV { get; set; }
        public double Yield { get; set; } = 1.0; // Emission probability per decay (0.0 to 1.0)
        public string Description { get; set; } = string.Empty;
        public bool IsXRay { get; set; } = false;
        public bool IsAnnihilation { get; set; } = false;

        public GammaLine() { }

        public GammaLine(double energyKeV, double yield, string description = "", bool isXRay = false, bool isAnnihilation = false)
        {
            EnergyKeV = energyKeV;
            Yield = yield;
            Description = description;
            IsXRay = isXRay || TargetLine.DetectXRayLabel(description);
            IsAnnihilation = isAnnihilation || TargetLine.DetectAnnihilationLine(energyKeV, description);
        }
    }

    public class NuclidePeak
    {
        public double EnergyKeV { get; set; }
        public string Label { get; set; } = string.Empty;

        public NuclidePeak() { }

        public NuclidePeak(double energyKeV, string label)
        {
            EnergyKeV = energyKeV;
            Label = label;
        }
    }

    public class TargetLine
    {
        [JsonPropertyName("energyKeV")]
        public double EnergyKeV { get; set; }

        [JsonPropertyName("intensity")]
        public double Intensity { get; set; }

        [JsonPropertyName("isSumPeak")]
        public bool IsSumPeak { get; set; } = false;

        [JsonPropertyName("isXRay")]
        public bool IsXRay { get; set; } = false;

        [JsonPropertyName("isAnnihilation")]
        public bool IsAnnihilation { get; set; } = false;

        [JsonPropertyName("label")]
        public string Label { get; set; } = string.Empty;

        [JsonIgnore]
        public bool IsGammaRay => !IsSumPeak && !IsXRay && !IsAnnihilation && EnergyKeV > 0.0 && Intensity > 0.0;

        public TargetLine() { }

        public TargetLine(double energyKeV, double intensity, bool isSumPeak = false, string label = "", bool isXRay = false, bool isAnnihilation = false)
        {
            EnergyKeV = energyKeV;
            Intensity = intensity;
            IsSumPeak = isSumPeak || (!string.IsNullOrEmpty(label) && label.Contains("Sum", StringComparison.OrdinalIgnoreCase));
            Label = string.IsNullOrEmpty(label) ? $"{energyKeV:F1} keV" : label;
            IsXRay = isXRay || DetectXRayLabel(Label);
            IsAnnihilation = isAnnihilation || DetectAnnihilationLine(energyKeV, Label);
        }

        public static bool DetectXRayLabel(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return false;
            return label.Contains("Kα", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Kβ", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Lα", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Lβ", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Lγ", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("X-ray", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("X ray", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("Xray", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("K-alpha", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("K-beta", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("L-alpha", StringComparison.OrdinalIgnoreCase) ||
                   label.Contains("L-beta", StringComparison.OrdinalIgnoreCase);
        }

        public static bool DetectAnnihilationLine(double energyKeV, string? label)
        {
            if (Math.Abs(energyKeV - 511.0) < 0.05) return true;
            if (!string.IsNullOrWhiteSpace(label) && Math.Abs(energyKeV - 511.0) <= 0.5)
            {
                if (label.Contains("Annihilation", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }

    public class ExpectedEmissionLineItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }

        public int Id { get; set; }
        public string NuclideId { get; set; } = string.Empty;
        public string NuclideName { get; set; } = string.Empty;
        public double EnergyKeV { get; set; }
        public string EnergyDisplay => $"{EnergyKeV:F2} keV";
        public string Label { get; set; } = string.Empty;
        public string TransitionType { get; set; } = "Photopeak"; // Photopeak, X-Ray, Annihilation, Cascade Sum
        public double YieldPercent { get; set; }
        public string YieldDisplay => YieldPercent > 0.0 ? $"{YieldPercent:F2}%" : (TransitionType == "Cascade Sum" ? "Coincidence" : "—");
        private double _expectedDecays;
        public double ExpectedDecays
        {
            get => _expectedDecays;
            set
            {
                if (Math.Abs(_expectedDecays - value) > 1e-9)
                {
                    _expectedDecays = value;
                    OnPropertyChanged();
                }
            }
        }

        private double _emittedPhotons;
        public double EmittedPhotons
        {
            get => _emittedPhotons;
            set
            {
                if (Math.Abs(_emittedPhotons - value) > 1e-9)
                {
                    _emittedPhotons = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(EmittedPhotonsDisplay));
                    OnPropertyChanged(nameof(FepePercent));
                    OnPropertyChanged(nameof(FepeUncertainty));
                    OnPropertyChanged(nameof(FepeDisplay));
                    OnPropertyChanged(nameof(CanReportFepe));
                    OnPropertyChanged(nameof(FepeUnavailableReason));
                    NotifyEfficiencyChanged();
                }
            }
        }

        // The table can distinguish an acquired zero from a missing tally.
        // Keep the existing report fields and their formatting independent.
        [System.Text.Json.Serialization.JsonIgnore]
        public string PhotonTallyDisplay => !HasAcquisition || TransitionType == "Cascade Sum" ? "—"
            : EmittedPhotons > 0 && EmittedPhotons < 1 ? $"{EmittedPhotons:G4}" : $"{EmittedPhotons:N0}";

        public string EmittedPhotonsDisplay => EmittedPhotons > 0.0 ? $"{EmittedPhotons:N0}" : "—";

        public void NotifyMetricsChanged()
        {
            OnPropertyChanged(nameof(MatchingRoi));
            OnPropertyChanged(nameof(MatchingRoiDisplay));
            OnPropertyChanged(nameof(HasMatchingRoi));
            OnPropertyChanged(nameof(DetectedNetCounts));
            OnPropertyChanged(nameof(DetectedNetCountsUncertainty));
            OnPropertyChanged(nameof(DetectedNetCountsDisplay));
            OnPropertyChanged(nameof(FepePercent));
            OnPropertyChanged(nameof(FepeUncertainty));
            OnPropertyChanged(nameof(FepeDisplay));
            OnPropertyChanged(nameof(CanReportFepe));
            OnPropertyChanged(nameof(FepeUnavailableReason));
            NotifyEfficiencyChanged();
        }

        private RoiRecord? _matchingRoi;
        public RoiRecord? MatchingRoi
        {
            get => _matchingRoi;
            set
            {
                if (_matchingRoi != value)
                {
                    _matchingRoi = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(MatchingRoiDisplay));
                    OnPropertyChanged(nameof(DetectedNetCountsDisplay));
                    OnPropertyChanged(nameof(FepeDisplay));
                    OnPropertyChanged(nameof(CanReportFepe));
                    OnPropertyChanged(nameof(FepeUnavailableReason));
                    NotifyEfficiencyChanged();
                    OnPropertyChanged(nameof(HasMatchingRoi));
                    OnPropertyChanged(nameof(FepePercent));
                    OnPropertyChanged(nameof(FepeUncertainty));
                }
            }
        }

        public bool HasMatchingRoi => _matchingRoi != null;
        public bool HasDetectedPeak => _matchingRoi != null && (_matchingRoi.IsLibrarySeeded
            ? _matchingRoi.IsLibraryLineDetected(EnergyKeV) : _matchingRoi.HasDetectedPeak);

        public string MatchingRoiDisplay => _matchingRoi != null
            ? $"{(_matchingRoi.IsLibrarySeeded && !_matchingRoi.IsLibraryLineDetected(EnergyKeV) ? "Expected ROI" : "ROI")} #{_matchingRoi.Id} ({_matchingRoi.LowerEnergyKeV:F1}–{_matchingRoi.UpperEnergyKeV:F1} keV)"
            : "—";

        private bool HasIndividualPeakArea => _matchingRoi != null && !_matchingRoi.IsGroupedLibraryRegion
            && (!_matchingRoi.IsLibrarySeeded || _matchingRoi.IsLibraryLineDetected(EnergyKeV));
        public double? DetectedNetCounts => HasIndividualPeakArea ? _matchingRoi!.NetCounts : null;
        public double? DetectedNetCountsUncertainty => HasIndividualPeakArea ? _matchingRoi!.NetCountsUncertainty : null;

        public string DetectedNetCountsDisplay => HasIndividualPeakArea
            ? $"{_matchingRoi!.NetCounts:N0} ± {_matchingRoi.NetCountsUncertainty:F0}"
            : _matchingRoi?.IsGroupedLibraryRegion == true ? "Grouped ROI" : "—";

        private bool _hasAcquisition;
        public bool HasAcquisition
        {
            get => _hasAcquisition;
            set
            {
                if (_hasAcquisition == value) return;
                _hasAcquisition = value;
                OnPropertyChanged();
                NotifyEfficiencyChanged();
            }
        }

        public EfficiencyAssessment Efficiency
        {
            get
            {
                if (!HasAcquisition) return EfficiencyAssessment.AwaitingAcquisition;
                if (_matchingRoi?.IsLibrarySeeded == true && !_matchingRoi.IsLibraryLineDetected(EnergyKeV))
                    return EfficiencyAssessment.Unavailable("Expected / not detected", "A library region covers this line, but no qualifying peak was detected at its energy.");
                if (_matchingRoi?.IsGroupedLibraryRegion == true)
                    return EfficiencyAssessment.Unavailable("Grouped ROI", "This region contains multiple library lines. An individual peak area and efficiency require separation of their contributions.");
                if (TransitionType != "Photopeak")
                    return EfficiencyAssessment.Unavailable("Not a gamma photopeak", "Individual FEPE requires an identified full-energy gamma line; this row is an X-ray, annihilation or sum emission.");
                if (EmittedPhotons <= 0) return EfficiencyAssessment.Unavailable("No emitted photons", "No emitted photons are available to normalize this gamma line.");
                if (_matchingRoi == null) return EfficiencyAssessment.Unavailable("No measured ROI", "No measured ROI covers this emission line.");
                var assessment = _matchingRoi.Efficiency;
                if (!assessment.CanCalculate) return assessment;
                if (Math.Abs(assessment.EnergyKeV - EnergyKeV) >= .05)
                    return EfficiencyAssessment.Unavailable("Different gamma line", "The ROI normalization belongs to a different gamma line.");
                return assessment.EmittedPhotons == EmittedPhotons ? assessment
                    : assessment with { EmittedPhotons = EmittedPhotons };
            }
        }
        public string EfficiencyKindDisplay => Efficiency.KindDisplay;
        public double? EfficiencyPercent => _matchingRoi == null ? null : Efficiency.Percent(_matchingRoi.NetCounts);
        public double? EfficiencyUncertaintyPercent => _matchingRoi == null ? null : Efficiency.UncertaintyPercent(_matchingRoi.NetCountsUncertainty);
        public string EfficiencyDisplay => _matchingRoi == null ? "—" : Efficiency.Display(_matchingRoi.NetCounts, _matchingRoi.NetCountsUncertainty);
        public string EfficiencyStatusDisplay => Efficiency.StatusDisplay(_matchingRoi?.NetCounts ?? 0, _matchingRoi?.NetCountsUncertainty ?? 0, _matchingRoi?.IsManual ?? false);
        public string EfficiencyDetails => Efficiency.DetailsDisplay(_matchingRoi?.NetCounts ?? 0, _matchingRoi?.NetCountsUncertainty ?? 0, _matchingRoi?.IsManual ?? false);
        public string EfficiencyBadgeBackground => Efficiency.BadgeBackground;
        public string EfficiencyBadgeForeground => Efficiency.BadgeForeground;

        private void NotifyEfficiencyChanged()
        {
            OnPropertyChanged(nameof(Efficiency));
            OnPropertyChanged(nameof(PhotonTallyDisplay));
            OnPropertyChanged(nameof(EfficiencyKindDisplay));
            OnPropertyChanged(nameof(EfficiencyPercent));
            OnPropertyChanged(nameof(EfficiencyUncertaintyPercent));
            OnPropertyChanged(nameof(EfficiencyDisplay));
            OnPropertyChanged(nameof(EfficiencyStatusDisplay));
            OnPropertyChanged(nameof(EfficiencyDetails));
            OnPropertyChanged(nameof(EfficiencyBadgeBackground));
            OnPropertyChanged(nameof(EfficiencyBadgeForeground));
        }

        public bool CanReportFepe => _matchingRoi != null && EmittedPhotons > 0 &&
            TransitionType == "Photopeak" && _matchingRoi.HasIsolatedGammaLine &&
            Math.Abs(_matchingRoi.IsolatedGammaEnergyKeV - EnergyKeV) < .05;

        public string FepeUnavailableReason => CanReportFepe ? string.Empty
            : EmittedPhotons <= 0 ? "Acquire a spectrum before reporting FEPE."
            : _matchingRoi == null ? "No measured ROI covers this emission line."
            : TransitionType != "Photopeak" ? "FEPE is reported only for an isolated full-energy gamma peak."
            : !_matchingRoi.HasIsolatedGammaLine ? _matchingRoi.FepeUnavailableReason
            : "The matched ROI does not isolate this gamma line.";

        public double? FepePercent
        {
            get
            {
                if (!CanReportFepe) return null;
                return Math.Max(0.0, (_matchingRoi!.NetCounts / EmittedPhotons) * 100.0);
            }
        }

        public double? FepeUncertainty
        {
            get
            {
                if (!CanReportFepe) return null;
                return Math.Max(0.0, (_matchingRoi!.NetCountsUncertainty / EmittedPhotons) * 100.0);
            }
        }

        public string FepeDisplay
        {
            get
            {
                if (!CanReportFepe) return "—";
                double val = FepePercent ?? 0.0;
                double unc = FepeUncertainty ?? 0.0;
                if (val >= 1.0)
                    return $"{val:F2}% ± {unc:F2}%";
                if (val >= 0.01 || val <= 0.0)
                    return $"{val:F3}% ± {unc:F3}%";
                return $"{val:E2}% ± {unc:E2}%";
            }
        }

        public string LineColorHex => TransitionType switch
        {
            "Annihilation" => "#A855F7", // Purple/Magenta
            "X-Ray" => "#F59E0B",        // Orange/Amber
            "Cascade Sum" => "#94A3B8",  // Slate/Grey
            _ => "#06B6D4"               // Cyan/Blue (Photopeak)
        };

        public string TypeBadgeBackground => TransitionType switch
        {
            "Annihilation" => "#FAF5FF",
            "X-Ray" => "#FFFBEB",
            "Cascade Sum" => "#F8FAFC",
            _ => "#ECFEFF"
        };

        public string TypeBadgeBorder => TransitionType switch
        {
            "Annihilation" => "#E9D5FF",
            "X-Ray" => "#FDE68A",
            "Cascade Sum" => "#CBD5E1",
            _ => "#A5F3FC"
        };

        public string TypeBadgeForeground => TransitionType switch
        {
            "Annihilation" => "#7E22CE",
            "X-Ray" => "#B45309",
            "Cascade Sum" => "#475569",
            _ => "#0E7490"
        };
    }

    public enum NuclideSourceType
    {
        DiscreteLines,
        RadioactiveIon
    }

    public static class NuclideCategories
    {
        public const string All = "All Categories";
        public const string Calibration = "Calibration Standards";
        public const string NaturalSeries = "Natural Decay Series";
        public const string FissionProducts = "Fission Products";
        public const string ActivationFoils = "Activation & Foils";
        public const string MedicalTracers = "Medical & Tracers";
        public const string Actinides = "Actinides";

        public static readonly IReadOnlyList<string> OrderedGroups = new[]
        {
            Calibration,
            NaturalSeries,
            FissionProducts,
            ActivationFoils,
            MedicalTracers,
            Actinides
        };

        public static string ShortBadgeLabel(string? category) => category switch
        {
            Calibration => "Calib",
            NaturalSeries => "Natural",
            FissionProducts => "Fission",
            ActivationFoils => "Activ",
            MedicalTracers => "Medical",
            Actinides => "Actinide",
            _ => "Nuclide"
        };
    }

    public class NuclideDefinition
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonPropertyName("category")]
        public string Category { get; set; } = string.Empty;

        [JsonPropertyName("emissionSummary")]
        public string EmissionSummary { get; set; } = string.Empty;

        [JsonPropertyName("tags")]
        public List<string> Tags { get; set; } = new();

        [JsonPropertyName("sourceType")]
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public NuclideSourceType SourceType { get; set; } = NuclideSourceType.DiscreteLines;

        [JsonPropertyName("halfLifeSeconds")]
        public double HalfLifeSeconds { get; set; }

        [JsonPropertyName("halfLifeDisplay")]
        public string HalfLifeDisplay { get; set; } = string.Empty;

        [JsonPropertyName("specificActivityBqPerG")]
        public double SpecificActivityBqPerG { get; set; }

        [JsonPropertyName("specificActivityDisplay")]
        public string SpecificActivityDisplay { get; set; } = string.Empty;

        [JsonPropertyName("isCascade")]
        public bool IsCascade { get; set; } = false;

        // Mode A: Discrete lines
        [JsonPropertyName("discreteLines")]
        public List<GammaLine> DiscreteLines { get; set; } = new();

        // Mode B: Radioactive Ion parameters
        [JsonPropertyName("z")]
        public int Z { get; set; }

        [JsonPropertyName("a")]
        public int A { get; set; }

        [JsonPropertyName("isomerLevel")]
        public int IsomerLevel { get; set; } = 0;

        [JsonPropertyName("isomerEnergyKeV")]
        public double IsomerEnergyKeV { get; set; } = 0.0;

        [JsonPropertyName("floatLevelBase")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FloatLevelBase { get; set; }

        // Unified Target / Characteristic Photopeak Lines for Automated ROI Seeding
        [JsonPropertyName("targetLines")]
        public List<TargetLine> TargetLines { get; set; } = new();

        // Characteristic peaks to annotate on spectrum
        [JsonPropertyName("characteristicPeaks")]
        public List<NuclidePeak> CharacteristicPeaks { get; set; } = new();

        // Default suggested max energy range for MCA display
        [JsonPropertyName("defaultMaxEnergyKeV")]
        public double DefaultMaxEnergyKeV { get; set; } = 3000.0;

        public void SynchronizeCollections()
        {
            if (string.IsNullOrEmpty(Name)) Name = Id;

            if (SpecificActivityBqPerG <= 0 && HalfLifeSeconds > 0 && A > 0)
            {
                double lambda = Math.Log(2.0) / HalfLifeSeconds;
                SpecificActivityBqPerG = (lambda * 6.02214076e23) / A;
            }

            if (string.IsNullOrEmpty(SpecificActivityDisplay) && SpecificActivityBqPerG > 0)
            {
                double saBq = SpecificActivityBqPerG;
                double saCi = saBq / 3.7e10;
                if (saBq >= 1e15)
                    SpecificActivityDisplay = $"{saBq / 1e15:F2} PBq/g ({saCi:E2} Ci/g)";
                else if (saBq >= 1e12)
                    SpecificActivityDisplay = $"{saBq / 1e12:F2} TBq/g ({saCi:F1} Ci/g)";
                else if (saBq >= 1e9)
                    SpecificActivityDisplay = $"{saBq / 1e9:F2} GBq/g ({saCi:F2} Ci/g)";
                else if (saBq >= 1e6)
                    SpecificActivityDisplay = $"{saBq / 1e6:F2} MBq/g ({saCi * 1e3:F2} mCi/g)";
                else if (saBq >= 1e3)
                    SpecificActivityDisplay = $"{saBq / 1e3:F2} kBq/g ({saCi * 1e6:F2} µCi/g)";
                else
                    SpecificActivityDisplay = $"{saBq:F1} Bq/g";
            }

            if (TargetLines.Count > 0)
            {
                foreach (var tl in TargetLines)
                {
                    if (!tl.IsSumPeak && !string.IsNullOrEmpty(tl.Label) && tl.Label.Contains("Sum", StringComparison.OrdinalIgnoreCase))
                        tl.IsSumPeak = true;
                    if (!tl.IsXRay && TargetLine.DetectXRayLabel(tl.Label))
                        tl.IsXRay = true;
                    if (!tl.IsAnnihilation && TargetLine.DetectAnnihilationLine(tl.EnergyKeV, tl.Label))
                        tl.IsAnnihilation = true;
                }

                if (CharacteristicPeaks.Count == 0)
                {
                    CharacteristicPeaks = TargetLines.Select(tl => new NuclidePeak(tl.EnergyKeV, tl.Label)).ToList();
                }

                if (DiscreteLines.Count == 0)
                {
                    DiscreteLines = TargetLines
                        .Where(tl => !tl.IsSumPeak)
                        .Select(tl => new GammaLine(
                            tl.EnergyKeV,
                            tl.Intensity / 100.0,
                            tl.Label,
                            tl.IsXRay,
                            tl.IsAnnihilation))
                        .ToList();
                }
            }
            else if (DiscreteLines.Count > 0 || CharacteristicPeaks.Count > 0)
            {
                var combined = new List<TargetLine>();
                foreach (var dl in DiscreteLines)
                {
                    bool isSum = !string.IsNullOrEmpty(dl.Description) && dl.Description.Contains("Sum", StringComparison.OrdinalIgnoreCase);
                    combined.Add(new TargetLine(dl.EnergyKeV, dl.Yield * 100.0, isSum, dl.Description, dl.IsXRay, dl.IsAnnihilation));
                }
                foreach (var cp in CharacteristicPeaks)
                {
                    if (!combined.Any(t => Math.Abs(t.EnergyKeV - cp.EnergyKeV) < 1.0))
                    {
                        var dl = DiscreteLines.FirstOrDefault(l => Math.Abs(l.EnergyKeV - cp.EnergyKeV) < 1.0);
                        double intensity = dl != null ? dl.Yield * 100.0 : 0.0;
                        bool isSum = cp.Label.Contains("Sum", StringComparison.OrdinalIgnoreCase);
                        combined.Add(new TargetLine(cp.EnergyKeV, intensity, isSum, cp.Label));
                    }
                }
                TargetLines = combined;
            }

            foreach (var dl in DiscreteLines)
            {
                dl.IsXRay = dl.IsXRay || TargetLine.DetectXRayLabel(dl.Description);
                dl.IsAnnihilation = dl.IsAnnihilation || TargetLine.DetectAnnihilationLine(dl.EnergyKeV, dl.Description);
            }

            if (string.IsNullOrEmpty(HalfLifeDisplay) && HalfLifeSeconds > 0)
            {
                HalfLifeDisplay = FormatHalfLifeDisplay(HalfLifeSeconds);
            }

            if (string.IsNullOrWhiteSpace(Category))
            {
                Category = NuclideCategories.Calibration;
            }

            if (string.IsNullOrWhiteSpace(EmissionSummary))
            {
                var topPeaks = TargetLines
                    .Where(t => !t.IsSumPeak && !t.IsXRay && t.EnergyKeV > 0)
                    .OrderByDescending(t => t.Intensity)
                    .Take(2)
                    .Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.EnergyKeV:F1}"))
                    .ToList();

                if (topPeaks.Count > 0)
                {
                    EmissionSummary = $"{string.Join(" + ", topPeaks)} keV" + (IsCascade ? " Cascade" : "");
                }
                else
                {
                    EmissionSummary = IsCascade ? "Cascade" : "Radioactive Decay";
                }
            }

            if (string.IsNullOrWhiteSpace(DisplayName))
            {
                DisplayName = string.IsNullOrWhiteSpace(HalfLifeDisplay)
                    ? $"{Name} ({EmissionSummary})"
                    : $"{Name} ({EmissionSummary}; {HalfLifeDisplay})";
            }
        }

        public static string FormatHalfLifeDisplay(double halfLifeSeconds)
        {
            if (halfLifeSeconds <= 0.0 || double.IsNaN(halfLifeSeconds) || double.IsInfinity(halfLifeSeconds))
                return string.Empty;

            if (halfLifeSeconds < 1.0)
                return string.Create(CultureInfo.InvariantCulture, $"{halfLifeSeconds:F3} s");
            if (halfLifeSeconds < 10.0)
                return string.Create(CultureInfo.InvariantCulture, $"{halfLifeSeconds:F2} s");
            if (halfLifeSeconds < 60.0)
                return string.Create(CultureInfo.InvariantCulture, $"{halfLifeSeconds:F1} s");
            if (halfLifeSeconds < 7200.0)
                return string.Create(CultureInfo.InvariantCulture, $"{halfLifeSeconds / 60.0:F2} min");
            if (halfLifeSeconds < 86400.0)
                return string.Create(CultureInfo.InvariantCulture, $"{halfLifeSeconds / 3600.0:F2} h");

            const double secPerYear = 365.25 * 86400.0;
            if (halfLifeSeconds < secPerYear)
            {
                double days = halfLifeSeconds / 86400.0;
                return days < 100.0
                    ? string.Create(CultureInfo.InvariantCulture, $"{days:F2} d")
                    : string.Create(CultureInfo.InvariantCulture, $"{days:F1} d");
            }

            double years = halfLifeSeconds / secPerYear;
            if (years < 100.0)
                return string.Create(CultureInfo.InvariantCulture, $"{years:F2} y");
            if (years < 1e4)
                return string.Create(CultureInfo.InvariantCulture, $"{years:F1} y");

            int exp = (int)Math.Floor(Math.Log10(years));
            double mant = years / Math.Pow(10.0, exp);
            return string.Create(CultureInfo.InvariantCulture, $"{mant:F3}e{exp} y");
        }

        /// <summary>
        /// Calculates the expected number of physical nuclear decays occurring during acquisition live time T_live
        /// after a cooling/decay time t_cool has elapsed:
        /// N_expected = (A0 / lambda) * exp(-lambda * t_cool) * (1 - exp(-lambda * T_live))
        /// </summary>
        public static double CalculateExpectedDecays(
            double activityBq,
            double halfLifeSeconds,
            double coolingTimeSeconds,
            double liveTimeSeconds)
        {
            if (activityBq <= 0.0 || liveTimeSeconds <= 0.0) return 0.0;
            if (halfLifeSeconds <= 0.0 || double.IsPositiveInfinity(halfLifeSeconds) || double.IsNaN(halfLifeSeconds))
            {
                return activityBq * liveTimeSeconds;
            }

            double lambda = Math.Log(2.0) / halfLifeSeconds;

            // Stable or extremely long half-life: linear approximation avoids numeric precision loss
            if (lambda * liveTimeSeconds < 1e-6 && lambda * coolingTimeSeconds < 1e-6)
            {
                double actAtCool = activityBq * Math.Exp(-lambda * coolingTimeSeconds);
                return actAtCool * liveTimeSeconds;
            }

            double nExpected = (activityBq / lambda) * Math.Exp(-lambda * coolingTimeSeconds) * (1.0 - Math.Exp(-lambda * liveTimeSeconds));
            return Math.Max(0.0, nExpected);
        }

        /// <summary>
        /// Calculates remaining activity after elapsed cooling time: A(t) = A0 * exp(-lambda * t)
        /// </summary>
        public static double CalculateActivityAtTime(double activityBq, double halfLifeSeconds, double elapsedSeconds)
        {
            if (activityBq <= 0.0) return 0.0;
            if (halfLifeSeconds <= 0.0 || double.IsPositiveInfinity(halfLifeSeconds) || double.IsNaN(halfLifeSeconds))
            {
                return activityBq;
            }

            double lambda = Math.Log(2.0) / halfLifeSeconds;
            return activityBq * Math.Exp(-lambda * elapsedSeconds);
        }
    }

    public static class RadionuclideLibrary
    {
        public static IReadOnlyList<NuclideDefinition> All => Services.RadionuclideLibraryService.Instance.Nuclides;

        public static NuclideDefinition GetById(string id) => Services.RadionuclideLibraryService.Instance.GetById(id);

        public static readonly IReadOnlyList<NuclideDefinition> FallbackNuclides = new List<NuclideDefinition>
        {
            // 1. Cs-137
            new NuclideDefinition
            {
                Id = "Cs-137",
                Name = "Cs-137",
                DisplayName = "Cs-137 (661.7 keV; 30.08 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "661.7 keV",
                Tags = new() { "calibration", "check source", "fission", "efficiency" },
                SourceType = NuclideSourceType.RadioactiveIon,
                Z = 55,
                A = 137,
                HalfLifeSeconds = 30.08 * 365.25 * 86400.0, // 30.08 years
                HalfLifeDisplay = "30.08 y",
                IsCascade = false,
                DefaultMaxEnergyKeV = 1000.0,
                DiscreteLines = new()
                {
                    new GammaLine(661.657, 0.851, "661.7 keV (85.1%)"),
                    new GammaLine(32.19, 0.058, "32.2 keV (Ba Kα)", isXRay: true)
                },
                TargetLines = new()
                {
                    new TargetLine(661.657, 85.1, false, "661.7 keV (Photopeak)"),
                    new TargetLine(32.19, 5.8, false, "32.2 keV (Ba Kα)", isXRay: true)
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(661.7, "661.7 keV (Photopeak)"),
                    new NuclidePeak(32.2, "32.2 keV (Ba Kα)")
                }
            },

            // 2. Co-60
            new NuclideDefinition
            {
                Id = "Co-60",
                Name = "Co-60",
                DisplayName = "Co-60 (1173.2 + 1332.5 keV Cascade; 5.27 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "1173.2 + 1332.5 keV Cascade",
                Tags = new() { "calibration", "cascade", "efficiency", "sum peak" },
                SourceType = NuclideSourceType.RadioactiveIon,
                Z = 27,
                A = 60,
                HalfLifeSeconds = 5.2714 * 365.25 * 86400.0, // 5.2714 years
                HalfLifeDisplay = "5.27 y",
                IsCascade = true,
                DefaultMaxEnergyKeV = 3000.0,
                DiscreteLines = new()
                {
                    new GammaLine(1173.228, 0.9985, "1173.2 keV (99.85%)"),
                    new GammaLine(1332.492, 0.9998, "1332.5 keV (99.98%)")
                },
                TargetLines = new()
                {
                    new TargetLine(1173.228, 99.85, false, "1173.2 keV (γ₁)"),
                    new TargetLine(1332.492, 99.98, false, "1332.5 keV (γ₂)"),
                    new TargetLine(2505.72, 0.0, true, "2505.7 keV (Sum Peak)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(1173.2, "1173.2 keV (γ₁)"),
                    new NuclidePeak(1332.5, "1332.5 keV (γ₂)"),
                    new NuclidePeak(2505.7, "2505.7 keV (Sum Peak)")
                }
            },

            // 3. Ba-133
            new NuclideDefinition
            {
                Id = "Ba-133",
                Name = "Ba-133",
                DisplayName = "Ba-133 (81.0 - 383.8 keV Cascade; 10.55 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "81.0 - 383.8 keV Cascade",
                Tags = new() { "calibration", "multi-line", "cascade", "efficiency" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 10.551 * 365.25 * 86400.0, // 10.551 years
                HalfLifeDisplay = "10.55 y",
                SpecificActivityBqPerG = 9.40e12,
                SpecificActivityDisplay = "9.40 TBq/g (254.1 Ci/g)",
                IsCascade = true,
                Z = 56,
                A = 133,
                DefaultMaxEnergyKeV = 600.0,
                DiscreteLines = new()
                {
                    new GammaLine(31.0, 0.64, "31.0 keV (Cs Kα)", isXRay: true),
                    new GammaLine(80.997, 0.329, "81.0 keV (32.9%)"),
                    new GammaLine(276.398, 0.0716, "276.4 keV (7.16%)"),
                    new GammaLine(302.858, 0.1834, "302.9 keV (18.34%)"),
                    new GammaLine(356.012, 0.6205, "356.0 keV (62.05%)"),
                    new GammaLine(383.848, 0.0894, "383.8 keV (8.94%)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(81.0, "81.0 keV"),
                    new NuclidePeak(276.4, "276.4 keV"),
                    new NuclidePeak(302.9, "302.9 keV"),
                    new NuclidePeak(356.0, "356.0 keV (Main)"),
                    new NuclidePeak(383.8, "383.8 keV")
                }
            },

            // 4. Eu-152
            new NuclideDefinition
            {
                Id = "Eu-152",
                Name = "Eu-152",
                DisplayName = "Eu-152 (121.8 - 1408.0 keV Cascade; 13.52 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "121.8 - 1408.0 keV Cascade",
                Tags = new() { "calibration", "multi-line", "wide-band", "efficiency", "cascade" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 13.517 * 365.25 * 86400.0, // 13.517 years
                HalfLifeDisplay = "13.52 y",
                SpecificActivityBqPerG = 6.50e12,
                SpecificActivityDisplay = "6.50 TBq/g (175.7 Ci/g)",
                IsCascade = true,
                Z = 63,
                A = 152,
                DefaultMaxEnergyKeV = 1600.0,
                DiscreteLines = new()
                {
                    new GammaLine(40.1, 0.58, "40.1 keV (Sm Kα)", isXRay: true),
                    new GammaLine(121.78, 0.286, "121.8 keV (28.6%)"),
                    new GammaLine(244.70, 0.076, "244.7 keV (7.6%)"),
                    new GammaLine(344.28, 0.265, "344.3 keV (26.5%)"),
                    new GammaLine(778.90, 0.129, "778.9 keV (12.9%)"),
                    new GammaLine(964.08, 0.146, "964.1 keV (14.6%)"),
                    new GammaLine(1112.07, 0.136, "1112.1 keV (13.6%)"),
                    new GammaLine(1408.01, 0.210, "1408.0 keV (21.0%)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(121.8, "121.8 keV"),
                    new NuclidePeak(344.3, "344.3 keV"),
                    new NuclidePeak(778.9, "778.9 keV"),
                    new NuclidePeak(964.1, "964.1 keV"),
                    new NuclidePeak(1112.1, "1112.1 keV"),
                    new NuclidePeak(1408.0, "1408.0 keV")
                }
            },

            // 5. Am-241
            new NuclideDefinition
            {
                Id = "Am-241",
                Name = "Am-241",
                DisplayName = "Am-241 (59.54 keV; 432.6 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "59.54 keV",
                Tags = new() { "calibration", "low-energy", "x-ray", "actinide" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 432.6 * 365.25 * 86400.0, // 432.6 years
                HalfLifeDisplay = "432.6 y",
                SpecificActivityBqPerG = 1.27e11,
                SpecificActivityDisplay = "127.0 GBq/g (3.43 Ci/g)",
                IsCascade = false,
                Z = 95,
                A = 241,
                DefaultMaxEnergyKeV = 200.0,
                DiscreteLines = new()
                {
                    new GammaLine(59.54, 0.359, "59.54 keV (35.9%)"),
                    new GammaLine(26.34, 0.024, "26.34 keV (2.4%)"),
                    new GammaLine(13.9, 0.096, "13.9 keV (Np Lα)", isXRay: true)
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(59.5, "59.5 keV (Photopeak)"),
                    new NuclidePeak(26.3, "26.3 keV"),
                    new NuclidePeak(13.9, "13.9 keV (Np Lα)")
                }
            },

            // 6. Ra-226
            new NuclideDefinition
            {
                Id = "Ra-226",
                Name = "Ra-226",
                DisplayName = "Ra-226 (186.2 keV, α decay; 1600 y)",
                Category = NuclideCategories.NaturalSeries,
                EmissionSummary = "186.2 keV, α decay",
                Tags = new() { "natural", "uranium", "radium", "4n+2 chain", "alpha" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 1600.0 * 365.25 * 86400.0,
                HalfLifeDisplay = "1600 y",
                SpecificActivityBqPerG = 3.66e10,
                SpecificActivityDisplay = "36.6 GBq/g (0.989 Ci/g)",
                IsCascade = true,
                Z = 88,
                A = 226,
                DefaultMaxEnergyKeV = 2000.0,
                DiscreteLines = new()
                {
                    new GammaLine(186.21, 0.0359, "186.2 keV (Ra-226)"),
                    new GammaLine(295.22, 0.1842, "295.2 keV (Pb-214)"),
                    new GammaLine(351.93, 0.3560, "351.9 keV (Pb-214)"),
                    new GammaLine(609.32, 0.4549, "609.3 keV (Bi-214)"),
                    new GammaLine(1120.29, 0.1492, "1120.3 keV (Bi-214)"),
                    new GammaLine(1764.49, 0.1530, "1764.5 keV (Bi-214)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(186.2, "186.2 keV (Ra-226)"),
                    new NuclidePeak(295.2, "295.2 keV (Pb-214)"),
                    new NuclidePeak(351.9, "351.9 keV (Pb-214)"),
                    new NuclidePeak(609.3, "609.3 keV (Bi-214)"),
                    new NuclidePeak(1120.3, "1120.3 keV (Bi-214)"),
                    new NuclidePeak(1764.5, "1764.5 keV (Bi-214)")
                }
            },

            // 7. K-40
            new NuclideDefinition
            {
                Id = "K-40",
                Name = "K-40",
                DisplayName = "K-40 (1460.8 keV; 1.248e9 y)",
                Category = NuclideCategories.NaturalSeries,
                EmissionSummary = "1460.8 keV",
                Tags = new() { "natural", "primordial", "environmental", "background" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 1.248e9 * 365.25 * 86400.0,
                HalfLifeDisplay = "1.248e9 y",
                SpecificActivityBqPerG = 2.62e5,
                SpecificActivityDisplay = "262.0 kBq/g (7.08 µCi/g)",
                IsCascade = false,
                Z = 19,
                A = 40,
                DefaultMaxEnergyKeV = 2000.0,
                DiscreteLines = new()
                {
                    new GammaLine(1460.82, 0.1066, "1460.8 keV (Photopeak)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(1460.8, "1460.8 keV (Photopeak)")
                }
            },

            // 8. I-131
            new NuclideDefinition
            {
                Id = "I-131",
                Name = "I-131",
                DisplayName = "I-131 (364.5 keV; 8.03 d)",
                Category = NuclideCategories.MedicalTracers,
                EmissionSummary = "364.5 keV",
                Tags = new() { "medical", "therapy", "fission", "iodine" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 8.0252 * 86400.0,
                HalfLifeDisplay = "8.03 d",
                SpecificActivityBqPerG = 4.60e15,
                SpecificActivityDisplay = "4.60 PBq/g (1.24e5 Ci/g)",
                IsCascade = true,
                Z = 53,
                A = 131,
                DefaultMaxEnergyKeV = 1000.0,
                DiscreteLines = new()
                {
                    new GammaLine(364.49, 0.817, "364.5 keV (Photopeak)"),
                    new GammaLine(636.99, 0.0717, "637.0 keV"),
                    new GammaLine(284.31, 0.0614, "284.3 keV"),
                    new GammaLine(80.19, 0.0262, "80.2 keV"),
                    new GammaLine(722.91, 0.0180, "722.9 keV"),
                    new GammaLine(29.8, 0.040, "29.8 keV (Xe Kα)", isXRay: true)
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(364.5, "364.5 keV (Photopeak)"),
                    new NuclidePeak(637.0, "637.0 keV"),
                    new NuclidePeak(284.3, "284.3 keV"),
                    new NuclidePeak(80.2, "80.2 keV")
                }
            },

            // 9. Cs-134
            new NuclideDefinition
            {
                Id = "Cs-134",
                Name = "Cs-134",
                DisplayName = "Cs-134 (604.7 + 795.8 keV Cascade; 2.07 y)",
                Category = NuclideCategories.FissionProducts,
                EmissionSummary = "604.7 + 795.8 keV Cascade",
                Tags = new() { "fission", "reactor", "cascade", "burnup" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 2.0652 * 365.25 * 86400.0,
                HalfLifeDisplay = "2.07 y",
                SpecificActivityBqPerG = 4.79e13,
                SpecificActivityDisplay = "47.9 TBq/g (1.29 kCi/g)",
                IsCascade = true,
                Z = 55,
                A = 134,
                DefaultMaxEnergyKeV = 1800.0,
                DiscreteLines = new()
                {
                    new GammaLine(604.72, 0.976, "604.7 keV (97.6%)"),
                    new GammaLine(795.86, 0.855, "795.9 keV (85.5%)"),
                    new GammaLine(569.33, 0.154, "569.3 keV (15.4%)"),
                    new GammaLine(563.25, 0.083, "563.3 keV (8.3%)"),
                    new GammaLine(801.95, 0.087, "802.0 keV (8.7%)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(604.7, "604.7 keV"),
                    new NuclidePeak(795.9, "795.9 keV"),
                    new NuclidePeak(1400.6, "1400.6 keV (Sum Peak)")
                }
            },

            // 10. In-116m (Radioactive Ion Decay)
            new NuclideDefinition
            {
                Id = "In-116m",
                Name = "In-116m",
                DisplayName = "In-116m (1293.6 + 1097.3 keV; 54.29 min)",
                Category = NuclideCategories.ActivationFoils,
                EmissionSummary = "1293.6 + 1097.3 keV",
                Tags = new() { "activation", "foil", "indium foil", "naa", "isomer" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 54.29 * 60.0, // 54.29 min = 3257.4 s
                HalfLifeDisplay = "54.29 min",
                SpecificActivityBqPerG = 1.19e16,
                SpecificActivityDisplay = "11.9 PBq/g (3.22e5 Ci/g)",
                IsCascade = true,
                Z = 49,
                A = 116,
                IsomerLevel = 1,
                IsomerEnergyKeV = 127.267,
                DefaultMaxEnergyKeV = 2500.0,
                DiscreteLines = new()
                {
                    new GammaLine(138.29, 0.0329, "138.3 keV (3.3%)"),
                    new GammaLine(416.86, 0.277, "416.9 keV (27.7%)"),
                    new GammaLine(818.7, 0.115, "818.7 keV (11.5%)"),
                    new GammaLine(1097.3, 0.562, "1097.3 keV (56.2%)"),
                    new GammaLine(1293.56, 0.844, "1293.6 keV (84.4%)"),
                    new GammaLine(1507.4, 0.100, "1507.4 keV (10.0%)"),
                    new GammaLine(2112.3, 0.155, "2112.3 keV (15.5%)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(138.3, "138.3 keV"),
                    new NuclidePeak(416.9, "416.9 keV"),
                    new NuclidePeak(1097.3, "1097.3 keV"),
                    new NuclidePeak(1293.6, "1293.6 keV"),
                    new NuclidePeak(2112.3, "2112.3 keV")
                }
            },

            // 11. Na-22 (Radioactive Ion Decay / β+ annihilation + prompt gamma)
            new NuclideDefinition
            {
                Id = "Na-22",
                Name = "Na-22",
                DisplayName = "Na-22 (511.0 + 1274.5 keV β+; 2.60 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "511.0 + 1274.5 keV β+",
                Tags = new() { "calibration", "positron", "annihilation", "cascade" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 2.6018 * 365.25 * 86400.0, // 2.6018 years
                HalfLifeDisplay = "2.60 y",
                SpecificActivityBqPerG = 2.31e14,
                SpecificActivityDisplay = "231.0 TBq/g (6.24 kCi/g)",
                IsCascade = true,
                Z = 11,
                A = 22,
                IsomerLevel = 0,
                DefaultMaxEnergyKeV = 2000.0,
                DiscreteLines = new()
                {
                    new GammaLine(511.0, 1.798, "511.0 keV (Annihilation)", isAnnihilation: true),
                    new GammaLine(1274.53, 0.9994, "1274.5 keV (Prompt γ)")
                },
                TargetLines = new()
                {
                    new TargetLine(511.0, 179.8, false, "511.0 keV (Annihilation)", isAnnihilation: true),
                    new TargetLine(1274.53, 99.94, false, "1274.5 keV (Prompt γ)"),
                    new TargetLine(1785.53, 0.0, true, "1785.5 keV (Coincidence Sum)")
                },
                CharacteristicPeaks = new()
                {
                    new NuclidePeak(511.0, "511.0 keV (Annihilation)"),
                    new NuclidePeak(1274.5, "1274.5 keV (Prompt γ)"),
                    new NuclidePeak(1785.5, "1785.5 keV (Coincidence Sum)")
                }
            },

            // 12. Na-24 (Cascade Standard)
            new NuclideDefinition
            {
                Id = "Na-24",
                Name = "Na-24",
                DisplayName = "Na-24 (1368.6 + 2754.0 keV Cascade; 15.00 h)",
                Category = NuclideCategories.ActivationFoils,
                EmissionSummary = "1368.6 + 2754.0 keV Cascade",
                Tags = new() { "activation", "foil", "naa", "high-energy", "cascade" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 14.997 * 3600.0,
                HalfLifeDisplay = "15.00 h",
                IsCascade = true,
                Z = 11,
                A = 24,
                DefaultMaxEnergyKeV = 3500.0,
                TargetLines = new()
                {
                    new TargetLine(1368.63, 99.99, false, "1368.6 keV (γ₁ Cascade)"),
                    new TargetLine(2754.01, 99.85, false, "2754.0 keV (γ₂ Cascade)"),
                    new TargetLine(4122.64, 0.0, true, "4122.6 keV (Sum Peak)")
                }
            },

            // 13. Bi-207 (Cascade Standard)
            new NuclideDefinition
            {
                Id = "Bi-207",
                Name = "Bi-207",
                DisplayName = "Bi-207 (569.7 + 1063.7 keV Cascade; 31.55 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "569.7 + 1063.7 keV Cascade",
                Tags = new() { "calibration", "cascade", "high-energy" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 31.55 * 365.25 * 86400.0,
                HalfLifeDisplay = "31.55 y",
                IsCascade = true,
                Z = 83,
                A = 207,
                DefaultMaxEnergyKeV = 2000.0,
                TargetLines = new()
                {
                    new TargetLine(12.5, 36.4, false, "12.5 keV (Pb L X-ray multiplet)", isXRay: true),
                    new TargetLine(72.81, 21.6, false, "72.81 keV (Pb Kα2 X-ray)", isXRay: true),
                    new TargetLine(74.97, 36.2, false, "74.97 keV (Pb Kα1 X-ray)", isXRay: true),
                    new TargetLine(84.96, 12.1, false, "84.96 keV (Pb Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(87.62, 3.4, false, "87.62 keV (Pb Kβ2 X-ray)", isXRay: true),
                    new TargetLine(569.70, 97.75, false, "569.7 keV (Photopeak)"),
                    new TargetLine(1063.66, 74.5, false, "1063.7 keV (Photopeak)"),
                    new TargetLine(1770.23, 6.87, false, "1770.2 keV")
                }
            },

            // 14. Au-198
            new NuclideDefinition
            {
                Id = "Au-198",
                Name = "Au-198",
                DisplayName = "Au-198 (411.8 keV; 2.70 d)",
                Category = NuclideCategories.ActivationFoils,
                EmissionSummary = "411.8 keV",
                Tags = new() { "activation", "foil", "gold foil", "naa", "standard", "calibration" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 2.695 * 86400.0,
                HalfLifeDisplay = "2.70 d",
                IsCascade = false,
                Z = 79,
                A = 198,
                DefaultMaxEnergyKeV = 1200.0,
                TargetLines = new()
                {
                    new TargetLine(11.5, 2.3, false, "11.5 keV (Hg L X-ray multiplet)", isXRay: true),
                    new TargetLine(68.90, 0.78, false, "68.90 keV (Hg Kα2 X-ray)", isXRay: true),
                    new TargetLine(70.82, 1.34, false, "70.82 keV (Hg Kα1 X-ray)", isXRay: true),
                    new TargetLine(80.29, 0.44, false, "80.29 keV (Hg Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(82.73, 0.12, false, "82.73 keV (Hg Kβ2 X-ray)", isXRay: true),
                    new TargetLine(411.80, 95.62, false, "411.8 keV (Principal Photopeak)"),
                    new TargetLine(675.88, 0.80, false, "675.9 keV"),
                    new TargetLine(1087.68, 0.16, false, "1087.7 keV")
                }
            },

            // 15. Fe-55
            new NuclideDefinition
            {
                Id = "Fe-55",
                Name = "Fe-55",
                DisplayName = "Fe-55 (5.9 keV Mn K X-rays, EC; 2.74 y)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "5.9 keV Mn K X-rays, EC",
                Tags = new() { "calibration", "x-ray", "low-energy", "electron capture" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 2.737 * 365.25 * 86400.0,
                HalfLifeDisplay = "2.74 y",
                IsCascade = false,
                Z = 26,
                A = 55,
                DefaultMaxEnergyKeV = 20.0,
                TargetLines = new()
                {
                    new TargetLine(5.89, 8.2, false, "5.89 keV (Mn Kα2 X-ray)", isXRay: true),
                    new TargetLine(5.90, 16.2, false, "5.90 keV (Mn Kα1 X-ray)", isXRay: true),
                    new TargetLine(6.52, 3.4, false, "6.52 keV (Mn Kβ X-rays)", isXRay: true)
                }
            },

            // 16. Ga-66
            new NuclideDefinition
            {
                Id = "Ga-66",
                Name = "Ga-66",
                DisplayName = "Ga-66 (1039.2 - 4806.0 keV β+; 9.49 h)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "1039.2 - 4806.0 keV β+",
                Tags = new() { "calibration", "high-energy", "positron", "efficiency" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 9.49 * 3600.0,
                HalfLifeDisplay = "9.49 h",
                IsCascade = false,
                Z = 31,
                A = 66,
                DefaultMaxEnergyKeV = 5000.0,
                TargetLines = new()
                {
                    new TargetLine(8.62, 0.65, false, "8.62 keV (Zn Kα2 X-ray)", isXRay: true),
                    new TargetLine(8.64, 1.28, false, "8.64 keV (Zn Kα1 X-ray)", isXRay: true),
                    new TargetLine(9.61, 0.26, false, "9.61 keV (Zn Kβ X-rays)", isXRay: true),
                    new TargetLine(511.0, 112.0, false, "511.0 keV (Annihilation)", isAnnihilation: true),
                    new TargetLine(833.53, 5.9, false, "833.5 keV"),
                    new TargetLine(1039.22, 37.0, false, "1039.2 keV (Principal)"),
                    new TargetLine(1333.11, 1.2, false, "1333.1 keV"),
                    new TargetLine(1418.75, 0.4, false, "1418.8 keV"),
                    new TargetLine(1508.16, 0.3, false, "1508.2 keV"),
                    new TargetLine(1898.82, 0.4, false, "1898.8 keV"),
                    new TargetLine(1918.33, 2.1, false, "1918.3 keV"),
                    new TargetLine(2189.62, 5.6, false, "2189.6 keV"),
                    new TargetLine(2422.53, 1.9, false, "2422.5 keV"),
                    new TargetLine(2751.84, 22.7, false, "2751.8 keV"),
                    new TargetLine(3228.80, 1.5, false, "3228.8 keV"),
                    new TargetLine(3380.85, 1.4, false, "3380.9 keV"),
                    new TargetLine(3422.04, 0.6, false, "3422.0 keV"),
                    new TargetLine(3791.00, 0.9, false, "3791.0 keV"),
                    new TargetLine(4085.85, 1.2, false, "4085.9 keV"),
                    new TargetLine(4295.19, 3.6, false, "4295.2 keV"),
                    new TargetLine(4461.20, 0.7, false, "4461.2 keV"),
                    new TargetLine(4806.01, 1.5, false, "4806.0 keV")
                }
            },

            // 17. I-125
            new NuclideDefinition
            {
                Id = "I-125",
                Name = "I-125",
                DisplayName = "I-125 (35.5 keV + Te K X-rays; 59.41 d)",
                Category = NuclideCategories.MedicalTracers,
                EmissionSummary = "35.5 keV + Te K X-rays",
                Tags = new() { "medical", "brachytherapy", "low-energy", "x-ray" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 59.41 * 86400.0,
                HalfLifeDisplay = "59.41 d",
                IsCascade = false,
                Z = 53,
                A = 125,
                DefaultMaxEnergyKeV = 80.0,
                TargetLines = new()
                {
                    new TargetLine(4.1, 11.0, false, "4.1 keV (Te L X-ray multiplet)", isXRay: true),
                    new TargetLine(27.20, 39.8, false, "27.20 keV (Te Kα2 X-ray)", isXRay: true),
                    new TargetLine(27.47, 74.1, false, "27.47 keV (Te Kα1 X-ray)", isXRay: true),
                    new TargetLine(31.09, 20.2, false, "31.09 keV (Te Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(31.76, 4.3, false, "31.76 keV (Te Kβ2 X-ray)", isXRay: true),
                    new TargetLine(35.49, 6.68, false, "35.5 keV (Photopeak)")
                }
            },

            // 18. Ir-192
            new NuclideDefinition
            {
                Id = "Ir-192",
                Name = "Ir-192",
                DisplayName = "Ir-192 (316.5 + 468.1 keV Cascade; 73.83 d)",
                Category = NuclideCategories.ActivationFoils,
                EmissionSummary = "316.5 + 468.1 keV Cascade",
                Tags = new() { "activation", "foil", "industrial", "brachytherapy", "cascade" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 73.83 * 86400.0,
                HalfLifeDisplay = "73.83 d",
                IsCascade = true,
                Z = 77,
                A = 192,
                DefaultMaxEnergyKeV = 800.0,
                TargetLines = new()
                {
                    new TargetLine(10.4, 2.0, false, "10.4 keV (Os/Pt L X-ray multiplet)", isXRay: true),
                    new TargetLine(61.49, 1.2, false, "61.49 keV (Os Kα2 X-ray)", isXRay: true),
                    new TargetLine(63.00, 2.1, false, "63.00 keV (Os Kα1 X-ray)", isXRay: true),
                    new TargetLine(65.12, 2.6, false, "65.12 keV (Pt Kα2 X-ray)", isXRay: true),
                    new TargetLine(66.83, 4.5, false, "66.83 keV (Pt Kα1 X-ray)", isXRay: true),
                    new TargetLine(71.49, 0.7, false, "71.49 keV (Os Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(73.60, 0.2, false, "73.60 keV (Os Kβ2 X-ray)", isXRay: true),
                    new TargetLine(75.80, 1.5, false, "75.80 keV (Pt Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(78.06, 0.4, false, "78.06 keV (Pt Kβ2 X-ray)", isXRay: true),
                    new TargetLine(205.79, 3.3, false, "205.8 keV"),
                    new TargetLine(295.96, 28.7, false, "296.0 keV"),
                    new TargetLine(308.46, 29.7, false, "308.5 keV"),
                    new TargetLine(316.51, 82.7, false, "316.5 keV (Principal)"),
                    new TargetLine(468.07, 47.8, false, "468.1 keV"),
                    new TargetLine(484.58, 3.18, false, "484.6 keV"),
                    new TargetLine(588.58, 4.52, false, "588.6 keV"),
                    new TargetLine(604.41, 8.20, false, "604.4 keV"),
                    new TargetLine(612.46, 5.34, false, "612.5 keV")
                }
            },

            // 19. Mo-99
            new NuclideDefinition
            {
                Id = "Mo-99",
                Name = "Mo-99",
                DisplayName = "Mo-99 (140.5 + 739.5 keV Tc-99m; 65.98 h)",
                Category = NuclideCategories.MedicalTracers,
                EmissionSummary = "140.5 + 739.5 keV Tc-99m",
                Tags = new() { "medical", "generator", "tc-99m", "fission" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 65.98 * 3600.0,
                HalfLifeDisplay = "65.98 h",
                IsCascade = false,
                Z = 42,
                A = 99,
                DefaultMaxEnergyKeV = 1000.0,
                TargetLines = new()
                {
                    new TargetLine(2.48, 1.0, false, "2.48 keV (Tc L X-ray multiplet)", isXRay: true),
                    new TargetLine(18.25, 1.8, false, "18.25 keV (Tc Kα2 X-ray)", isXRay: true),
                    new TargetLine(18.37, 3.4, false, "18.37 keV (Tc Kα1 X-ray)", isXRay: true),
                    new TargetLine(20.70, 0.9, false, "20.70 keV (Tc Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(21.02, 0.15, false, "21.02 keV (Tc Kβ2 X-ray)", isXRay: true),
                    new TargetLine(40.58, 1.0, false, "40.6 keV"),
                    new TargetLine(140.51, 89.1, false, "140.5 keV (Tc-99m Principal Photopeak)"),
                    new TargetLine(181.09, 6.0, false, "181.1 keV"),
                    new TargetLine(366.42, 1.2, false, "366.4 keV"),
                    new TargetLine(739.50, 12.2, false, "739.5 keV"),
                    new TargetLine(777.92, 4.3, false, "777.9 keV")
                }
            },

            // 20. Sn-113
            new NuclideDefinition
            {
                Id = "Sn-113",
                Name = "Sn-113",
                DisplayName = "Sn-113 (391.7 keV + In K X-rays; 115.09 d)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "391.7 keV + In K X-rays",
                Tags = new() { "calibration", "efficiency", "in-113m", "x-ray" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 115.09 * 86400.0,
                HalfLifeDisplay = "115.09 d",
                IsCascade = false,
                Z = 50,
                A = 113,
                DefaultMaxEnergyKeV = 600.0,
                TargetLines = new()
                {
                    new TargetLine(3.56, 5.0, false, "3.56 keV (In L X-ray multiplet)", isXRay: true),
                    new TargetLine(24.00, 25.1, false, "24.00 keV (In Kα2 X-ray)", isXRay: true),
                    new TargetLine(24.21, 46.8, false, "24.21 keV (In Kα1 X-ray)", isXRay: true),
                    new TargetLine(27.37, 12.9, false, "27.37 keV (In Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(27.90, 2.2, false, "27.90 keV (In Kβ2 X-ray)", isXRay: true),
                    new TargetLine(255.13, 2.11, false, "255.1 keV"),
                    new TargetLine(391.70, 64.9, false, "391.7 keV (In-113m Photopeak)")
                }
            },

            // 21. Yb-169
            new NuclideDefinition
            {
                Id = "Yb-169",
                Name = "Yb-169",
                DisplayName = "Yb-169 (63.1 - 307.7 keV Cascade; 32.02 d)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "63.1 - 307.7 keV Cascade",
                Tags = new() { "calibration", "multi-line", "low-energy", "cascade" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 32.02 * 86400.0,
                HalfLifeDisplay = "32.02 d",
                IsCascade = true,
                Z = 70,
                A = 169,
                DefaultMaxEnergyKeV = 400.0,
                TargetLines = new()
                {
                    new TargetLine(8.06, 8.0, false, "8.06 keV (Tm L X-ray multiplet)", isXRay: true),
                    new TargetLine(49.77, 28.5, false, "49.77 keV (Tm Kα2 X-ray)", isXRay: true),
                    new TargetLine(50.74, 51.7, false, "50.74 keV (Tm Kα1 X-ray)", isXRay: true),
                    new TargetLine(57.61, 16.5, false, "57.61 keV (Tm Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(59.23, 4.3, false, "59.23 keV (Tm Kβ2 X-ray)", isXRay: true),
                    new TargetLine(63.12, 43.6, false, "63.1 keV"),
                    new TargetLine(93.61, 2.57, false, "93.6 keV"),
                    new TargetLine(109.78, 17.4, false, "109.8 keV"),
                    new TargetLine(118.19, 1.87, false, "118.2 keV"),
                    new TargetLine(130.52, 11.3, false, "130.5 keV"),
                    new TargetLine(177.21, 22.3, false, "177.2 keV"),
                    new TargetLine(197.96, 35.9, false, "198.0 keV"),
                    new TargetLine(261.08, 1.69, false, "261.1 keV"),
                    new TargetLine(307.74, 10.05, false, "307.7 keV")
                }
            },

            // 22. Ce-144
            new NuclideDefinition
            {
                Id = "Ce-144",
                Name = "Ce-144",
                DisplayName = "Ce-144 (133.5 + 2185.7 keV Pr-144; 284.9 d)",
                Category = NuclideCategories.FissionProducts,
                EmissionSummary = "133.5 + 2185.7 keV Pr-144",
                Tags = new() { "fission", "reactor", "pr-144", "high-energy" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 284.9 * 86400.0,
                HalfLifeDisplay = "284.9 d",
                IsCascade = false,
                Z = 58,
                A = 144,
                DefaultMaxEnergyKeV = 2500.0,
                TargetLines = new()
                {
                    new TargetLine(5.5, 1.2, false, "5.5 keV (Pr L X-ray multiplet)", isXRay: true),
                    new TargetLine(33.57, 0.22, false, "33.57 keV"),
                    new TargetLine(35.55, 3.2, false, "35.55 keV (Pr Kα2 X-ray)", isXRay: true),
                    new TargetLine(36.03, 5.9, false, "36.03 keV (Pr Kα1 X-ray)", isXRay: true),
                    new TargetLine(40.85, 1.8, false, "40.85 keV (Pr Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(41.87, 0.4, false, "41.87 keV (Pr Kβ2 X-ray)", isXRay: true),
                    new TargetLine(80.12, 1.36, false, "80.12 keV"),
                    new TargetLine(133.52, 11.09, false, "133.5 keV (Ce-144)"),
                    new TargetLine(696.51, 1.34, false, "696.5 keV (Pr-144)"),
                    new TargetLine(1489.15, 0.28, false, "1489.2 keV (Pr-144)"),
                    new TargetLine(2185.65, 0.70, false, "2185.7 keV (Pr-144)")
                }
            },

            // 23. Co-57
            new NuclideDefinition
            {
                Id = "Co-57",
                Name = "Co-57",
                DisplayName = "Co-57 (122.1 + 136.5 keV; 271.7 d)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "122.1 + 136.5 keV",
                Tags = new() { "calibration", "low-energy", "mossbauer" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 271.7 * 86400.0,
                HalfLifeDisplay = "271.7 d",
                IsCascade = false,
                Z = 27,
                A = 57,
                DefaultMaxEnergyKeV = 200.0,
                TargetLines = new()
                {
                    new TargetLine(6.39, 16.8, false, "6.39 keV (Fe Kα2 X-ray)", isXRay: true),
                    new TargetLine(6.40, 33.2, false, "6.40 keV (Fe Kα1 X-ray)", isXRay: true),
                    new TargetLine(7.08, 6.9, false, "7.08 keV (Fe Kβ X-rays)", isXRay: true),
                    new TargetLine(14.41, 9.16, false, "14.4 keV"),
                    new TargetLine(122.06, 85.6, false, "122.1 keV (Principal Photopeak)"),
                    new TargetLine(136.47, 10.68, false, "136.5 keV")
                }
            },

            // 24. Cd-109
            new NuclideDefinition
            {
                Id = "Cd-109",
                Name = "Cd-109",
                DisplayName = "Cd-109 (88.0 keV + Ag K X-rays; 461.4 d)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "88.0 keV + Ag K X-rays",
                Tags = new() { "calibration", "low-energy", "x-ray" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 461.4 * 86400.0,
                HalfLifeDisplay = "461.4 d",
                IsCascade = false,
                Z = 48,
                A = 109,
                DefaultMaxEnergyKeV = 150.0,
                TargetLines = new()
                {
                    new TargetLine(3.2, 11.0, false, "3.2 keV (Ag L X-ray multiplet)", isXRay: true),
                    new TargetLine(21.99, 29.3, false, "21.99 keV (Ag Kα2 X-ray)", isXRay: true),
                    new TargetLine(22.16, 54.4, false, "22.16 keV (Ag Kα1 X-ray)", isXRay: true),
                    new TargetLine(25.03, 14.8, false, "25.03 keV (Ag Kβ1,3 X-rays)", isXRay: true),
                    new TargetLine(25.48, 2.5, false, "25.48 keV (Ag Kβ2 X-ray)", isXRay: true),
                    new TargetLine(88.03, 3.63, false, "88.0 keV (Photopeak)")
                }
            },

            // 25. Mn-54
            new NuclideDefinition
            {
                Id = "Mn-54",
                Name = "Mn-54",
                DisplayName = "Mn-54 (834.8 keV; 312.2 d)",
                Category = NuclideCategories.Calibration,
                EmissionSummary = "834.8 keV",
                Tags = new() { "calibration", "efficiency", "activation", "single-peak" },
                SourceType = NuclideSourceType.RadioactiveIon,
                HalfLifeSeconds = 312.2 * 86400.0,
                HalfLifeDisplay = "312.2 d",
                IsCascade = false,
                Z = 25,
                A = 54,
                DefaultMaxEnergyKeV = 1200.0,
                TargetLines = new()
                {
                    new TargetLine(5.41, 22.4, false, "5.41 keV (Cr Kα X-rays)", isXRay: true),
                    new TargetLine(5.95, 2.9, false, "5.95 keV (Cr Kβ X-ray)", isXRay: true),
                    new TargetLine(834.84, 99.98, false, "834.8 keV (Photopeak)")
                }
            }
        };
    }

    public class TrajectoryStep
    {
        [JsonPropertyName("x")]
        public double X { get; set; }

        [JsonPropertyName("y")]
        public double Y { get; set; }

        [JsonPropertyName("z")]
        public double Z { get; set; }

        [JsonPropertyName("edep_keV")]
        public double EdepKeV { get; set; }

        [JsonPropertyName("process")]
        public string Process { get; set; } = string.Empty;

        [JsonPropertyName("volume")]
        public string Volume { get; set; } = string.Empty;
    }

    public class TrackTrajectory
    {
        [JsonPropertyName("track_id")]
        public int TrackId { get; set; }

        [JsonPropertyName("parent_id")]
        public int ParentId { get; set; }

        [JsonPropertyName("particle")]
        public string Particle { get; set; } = string.Empty;

        [JsonPropertyName("charge")]
        public double Charge { get; set; }

        [JsonPropertyName("initial_energy_keV")]
        public double InitialEnergyKeV { get; set; }

        [JsonPropertyName("steps")]
        public List<TrajectoryStep> Steps { get; set; } = new();
    }

    public class EventTrajectory
    {
        public static readonly EventTrajectory AllEventsSentinel = new EventTrajectory
        {
            EventId = 0,
            TotalEdepKeV = 0,
            Tracks = new()
        };

        [JsonPropertyName("event_id")]
        public long EventId { get; set; }

        [JsonPropertyName("total_edep_keV")]
        public double TotalEdepKeV { get; set; }

        [JsonPropertyName("tracks")]
        public List<TrackTrajectory> Tracks { get; set; } = new();

        // Geant4 event IDs start at zero; only this dedicated instance means "all".
        [JsonIgnore]
        public bool IsAllEvents => ReferenceEquals(this, AllEventsSentinel);

        public string DisplayName => IsAllEvents
            ? "All Events (Overlaid)" 
            : $"Event #{EventId} ({TotalEdepKeV:G7} keV, {Tracks.Count} track{(Tracks.Count == 1 ? "" : "s")})";
    }

    public class SimulationConfig
    {
        // Diagnostic benchmark control; does not change the physical source or persisted experiment.
        [JsonIgnore]
        public bool ProfileTransport { get; set; }
        [JsonIgnore]
        public bool RecordDecayPhotons { get; set; }
        public PhysicsConfiguration Physics { get; init; } = PhysicsConfiguration.Default;
        public long TotalEvents { get; set; } = 100_000;
        public long AcquisitionHistoryOffset { get; set; }
        public AcquisitionClock? AcquisitionClock { get; set; }
        public bool RecordPulses { get; set; }
        public int Threads { get; set; } = Math.Max(1, (int)Math.Floor(System.Environment.ProcessorCount * 0.80));
        public int Channels { get; set; } = 2048;
        public double MaxEnergyKeV { get; set; } = 3000.0;
        public double EnergyBinWidthKeV => Channels > 0 ? MaxEnergyKeV / Channels : 0.0;
        public string Source { get; set; } = "Co-60";
        public double MonoEnergyKeV { get; set; } = 1332.5;
        public long Seed { get; set; } = 42;
        public string? OutputPath { get; set; }
        public string? SaveEngineStatusPath { get; set; }
        public string? RestoreEngineStatusPath { get; set; }
        public bool PreservePrngState { get; set; } = false;
        public bool RestorePrngAfterRun { get; set; } = false;
        public bool RecordTrajectories { get; set; } = false;
        public int MaxRecordedTrajectories { get; set; } = 0;
        public double CoincidenceWindowSeconds { get; set; } = 10.0e-6;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public DecayTimingMode DecayTimingMode { get; set; }

        // Nuclide and Activity Modeling
        public NuclideDefinition? Nuclide { get; set; }
        public double ActivityKBq { get; set; } = 37.0; // 37 kBq = 1.0 uCi
        public double CoolingTimeSeconds { get; set; } = 0.0;
        public double LiveTimeSeconds { get; set; } = 60.0;
        public double EffectiveEmissionRate { get; set; } = 10_000.0;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public PhotonSourceSettings? PhotonSource { get; set; }
        public double StandoffDistanceMm { get; set; } = 10.0;
        public double SourceDiskRadiusMm { get; set; } = 2.5;

        // Source Spatial Offsets & Angular Transformations (X, Y, Z in mm; theta: polar tilt, phi: azimuth in deg)
        public double SourceXMm { get; set; } = 0.0;
        public double SourceYMm { get; set; } = 0.0;
        public double SourceZMm { get; set; } = 0.0;
        public double SourceTiltThetaDeg { get; set; } = 0.0;
        public double SourceAzimuthPhiDeg { get; set; } = 0.0;
        public double SourceThetaDeg { get => SourceTiltThetaDeg; set => SourceTiltThetaDeg = value; }
        public double SourcePhiDeg { get => SourceAzimuthPhiDeg; set => SourceAzimuthPhiDeg = value; }

        // Source Emission Mode & Multi-Nuclide / Continuous Configurations
        public SourceEmissionMode EmissionMode { get; set; } = SourceEmissionMode.RadioactiveDecay;
        public List<SourceNuclideItem> NuclideMixture { get; set; } = new();
        public List<DiscreteLineItem> DiscreteLines { get; set; } = new();
        public List<SpectrumBinItem> SpectrumBins { get; set; } = new();

        // Volumetric Container & Matrix Modeling
        public string SourceGeometry { get; set; } = "point_disk"; // "point_disk", "cylinder_vial", "marinelli"
        public SourceMatrixConfig Matrix { get; set; } = new();
        [JsonPropertyName("encapsulation")]
        public EncapsulationConfig Encapsulation { get; set; } = new();
        public VialConfig Vial { get; set; } = new();
        public MarinelliConfig Marinelli { get; set; } = new();

        // Parameterized detector properties
        public string DetectorPresetId { get; set; } = string.Empty;
        public bool UseMaterialDensityOverride { get; set; }
        public bool UseExpandedCoaxial { get; set; }
        public string DetectorFamily { get; set; } = string.Empty;
        public string CrystalShape { get; set; } = "cylindrical";
        public double WidthMm { get; set; } = 15;
        public double HeightMm { get; set; } = 15;
        public double ThicknessMm { get; set; } = 10;
        public bool UseIndependentGeometry { get; set; }
        public double FrontDeadLayerMm { get; set; }
        public double SideDeadLayerMm { get; set; }
        public double RearDeadLayerMm { get; set; }
        public double ResolutionMinKeV { get; set; } = 1;
        public double ResolutionMaxKeV { get; set; } = 3000;
        public string DetectorProvenance { get; set; } = string.Empty;
        public string DetectorAssumptions { get; set; } = string.Empty;
        public string Topology { get; set; } = "solid_cylinder";
        public string DetectorMaterial { get; set; } = "G4_SODIUM_IODIDE";
        public double DetectorDensityGcm3 { get; set; } = 3.67;
        public double DetectorRadiusMm { get; set; } = 38.1;
        public double DetectorLengthMm { get; set; } = 76.2;
        public double ReflectorThicknessMm { get; set; } = 0.5;
        public double CasingThicknessMm { get; set; } = 0.8;
        public double WindowThicknessMm { get; set; } = -1.0;
        public string WindowMaterial { get; set; } = "G4_Al";
        public double LightGuideThicknessMm { get; set; } = 3.0;
        public WellConfig Well { get; set; } = new();
        public CoaxialConfig Coaxial { get; set; } = new();
        public ScintillatorConfig Scintillator { get; set; } = new();
        public bool SourceInWell { get; set; } = false;

        // Detector Spatial Offsets & Angular Transformations (X, Y, Z in mm; theta: polar tilt, phi: azimuth in deg)
        public double DetectorXMm { get; set; } = 0.0;
        public double DetectorYMm { get; set; } = 0.0;
        public double DetectorZMm { get; set; } = 0.0;
        public double DetectorTiltThetaDeg { get; set; } = 0.0;
        public double DetectorAzimuthPhiDeg { get; set; } = 0.0;
        public double DetectorThetaDeg { get => DetectorTiltThetaDeg; set => DetectorTiltThetaDeg = value; }
        public double DetectorPhiDeg { get => DetectorAzimuthPhiDeg; set => DetectorAzimuthPhiDeg = value; }

        // Measurement Environment & Shielding Configuration
        public EnvironmentConfig Environment { get; set; } = new();

        // Custom Materials & Elemental Compositions
        [JsonPropertyName("custom_materials")]
        public List<CustomMaterialDefinition> CustomMaterials { get; set; } = new();

        // Empirical three-parameter energy resolution: FWHM(E_MeV) = a + b * sqrt(max(0, E + c * E^2))
        public double ResolutionCoeffA { get; set; } = 0.0;
        public double ResolutionCoeffB { get; set; } = 0.05599;
        public double ResolutionCoeffC { get; set; } = 0.289452;

        public double ResolutionPct662 => McaSpectrum.CalculateResolutionPct(661.657, ResolutionCoeffA, ResolutionCoeffB, ResolutionCoeffC);

        public SimulationConfig DetectorSnapshot()
        {
            var copy=(SimulationConfig)MemberwiseClone();
            // Source inventories can contain infinite half-lives and have their own spectrum metadata.
            copy.AcquisitionClock=null; copy.Nuclide=null; copy.PhotonSource=null;
            copy.NuclideMixture=new(); copy.DiscreteLines=new(); copy.SpectrumBins=new();
            copy.CustomMaterials=CustomMaterials?.Select(m => m.Clone()).ToList() ?? new();
            copy.Well=DetectorLibrary.Clone(Well); copy.Coaxial=DetectorLibrary.Clone(Coaxial); copy.Scintillator=DetectorLibrary.Clone(Scintillator);
            copy.Matrix=DetectorLibrary.Clone(Matrix); copy.Vial=DetectorLibrary.Clone(Vial); copy.Marinelli=DetectorLibrary.Clone(Marinelli); copy.Environment=Environment?.Clone() ?? new EnvironmentConfig();
            return copy;
        }
    }

    public class SpectrumMetadata
    {
        [JsonPropertyName("decayPhotons")]
        public List<DecayPhotonTally>? DecayPhotons { get; set; }
        [JsonPropertyName("transportProfile")]
        public TransportProfile? TransportProfile { get; set; }
        [JsonPropertyName("timingDiagnostics")]
        public TimingDiagnostics? TimingDiagnostics { get; set; }
        [JsonPropertyName("decayOwnershipPolicy")]
        public string DecayOwnershipPolicy { get; set; } = string.Empty;
        [JsonPropertyName("coincidenceWindowSeconds")]
        public double CoincidenceWindowSeconds { get; set; }
        [JsonPropertyName("primaryPhotonHistories")]
        public List<PhotonLineHistory>? PrimaryPhotonHistories { get; set; }
        [JsonPropertyName("photonSource")]
        public PhotonSourceSettings? PhotonSource { get; set; }
        [JsonPropertyName("photonEvaluation")]
        public EquilibriumPhotonDefinition? PhotonEvaluation { get; set; }
        [JsonPropertyName("foilGeometryVersion")]
        public int FoilGeometryVersion { get; set; }
        [JsonPropertyName("sourceModelVersion")]
        public int SourceModelVersion { get; set; }
        [JsonPropertyName("sourceSignature")]
        public string SourceSignature { get; set; } = string.Empty;
        [JsonPropertyName("timingPolicy")]
        public string TimingPolicy { get; set; } = string.Empty;
        [JsonPropertyName("transportPolicy")]
        public string TransportPolicy { get; set; } = string.Empty;
        public SimulationConfig? DetectorConfiguration { get; set; }
        [JsonPropertyName("physics")]
        public PhysicsProvenance? Physics { get; init; }
        [JsonPropertyName("primaryNuclideHistories")]
        public Dictionary<string, long> PrimaryNuclideHistories { get; set; } = new();

        [JsonPropertyName("acquisitionClockVersion")]
        public int AcquisitionClockVersion { get; set; }
        [JsonPropertyName("totalEvents")]
        public long TotalEvents { get; set; }

        [JsonPropertyName("scoredEvents")]
        public long ScoredEvents { get; set; }

        [JsonPropertyName("elapsedSeconds")]
        public double ElapsedSeconds { get; set; }

        [JsonPropertyName("threads")]
        public int Threads { get; set; }

        [JsonPropertyName("channels")]
        public int Channels { get; set; }

        [JsonPropertyName("maxEnergy_keV")]
        public double MaxEnergyKeV { get; set; }

        [JsonPropertyName("keVPerChannel")]
        public double KeVPerChannel { get; set; }

        [JsonPropertyName("source")]
        public string Source { get; set; } = string.Empty;

        [JsonPropertyName("detector")]
        public string Detector { get; set; } = string.Empty;

        [JsonPropertyName("environment")]
        public string Environment { get; set; } = string.Empty;

        [JsonPropertyName("atmosphere")]
        public string Atmosphere { get; set; } = "air";
    }

    public class SimulationResult
    {
        [JsonPropertyName("pulses")]
        public int[][]? Pulses { get; set; }

        [JsonPropertyName("metadata")]
        public SpectrumMetadata Metadata { get; set; } = new();

        [JsonPropertyName("edep_raw")]
        public long[] EdepRaw { get; set; } = Array.Empty<long>();

        [JsonPropertyName("edep_smeared")]
        public long[]? EdepSmeared { get; set; }

        [JsonPropertyName("trajectories")]
        public List<EventTrajectory>? Trajectories { get; set; }
    }

    public class RoiRecord : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public void NotifyAllPropertiesChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        public void CopyFrom(RoiRecord other)
        {
            if (other == null) return;
            Id = other.Id;
            Label = other.Label;
            LowerChannel = other.LowerChannel;
            UpperChannel = other.UpperChannel;
            LowerEnergyKeV = other.LowerEnergyKeV;
            UpperEnergyKeV = other.UpperEnergyKeV;
            NominalLowerEnergyKeV = other.NominalLowerEnergyKeV;
            NominalUpperEnergyKeV = other.NominalUpperEnergyKeV;
            IsManual = other.IsManual;
            SnapToValleys = other.SnapToValleys;
            LibraryLineEnergies = (double[])other.LibraryLineEnergies.Clone();
            DetectedLibraryEnergies = (double[])other.DetectedLibraryEnergies.Clone();
            HasDetectedPeak = other.HasDetectedPeak;
            BackgroundGapChannels = other.BackgroundGapChannels;
            LeftBackgroundStartChannel = other.LeftBackgroundStartChannel;
            LeftBackgroundEndChannel = other.LeftBackgroundEndChannel;
            RightBackgroundStartChannel = other.RightBackgroundStartChannel;
            RightBackgroundEndChannel = other.RightBackgroundEndChannel;
            BackgroundStatus = other.BackgroundStatus;

            GrossCounts = other.GrossCounts;
            BackgroundCounts = other.BackgroundCounts;
            LeftBaselineCounts = other.LeftBaselineCounts;
            RightBaselineCounts = other.RightBaselineCounts;
            NetCounts = other.NetCounts;
            NetCountsUncertainty = other.NetCountsUncertainty;

            CentroidChannel = other.CentroidChannel;
            CentroidEnergyKeV = other.CentroidEnergyKeV;
            FwhmChannels = other.FwhmChannels;
            FwhmKeV = other.FwhmKeV;
            ResolutionPercent = other.ResolutionPercent;

            FitAmplitude = other.FitAmplitude;
            FitMeanEnergyKeV = other.FitMeanEnergyKeV;
            FitSigmaKeV = other.FitSigmaKeV;
            FitArea = other.FitArea;
            FitChiSquare = other.FitChiSquare;

            PhysicalNetCounts = other.PhysicalNetCounts;
            PhysicalNetUncertainty = other.PhysicalNetUncertainty;
            NetCPS = other.NetCPS;
            NetCPSUncertainty = other.NetCPSUncertainty;

            HasIsolatedGammaLine = other.HasIsolatedGammaLine;
            FepeUnavailableReason = other.FepeUnavailableReason;
            Efficiency = other.Efficiency;
            IsolatedGammaEnergyKeV = other.IsolatedGammaEnergyKeV;
            IsolatedGammaYield = other.IsolatedGammaYield;
            ExpectedPhotonsEmitted = other.ExpectedPhotonsEmitted;
            Fepe = other.Fepe;
            FepeUncertainty = other.FepeUncertainty;

            ColorHex = other.ColorHex;

            NotifyAllPropertiesChanged();
        }

        public int Id { get; set; }
        public string Label { get; set; } = string.Empty;
        public int LowerChannel { get; set; }
        public int UpperChannel { get; set; }
        public double LowerEnergyKeV { get; set; }
        public double UpperEnergyKeV { get; set; }
        public double NominalLowerEnergyKeV { get; set; }
        public double NominalUpperEnergyKeV { get; set; }
        public bool IsManual { get; set; }
        public bool SnapToValleys { get; set; }
        public double[] LibraryLineEnergies { get; set; } = Array.Empty<double>();
        public double[] DetectedLibraryEnergies { get; set; } = Array.Empty<double>();
        public bool IsLibrarySeeded => LibraryLineEnergies.Length > 0;
        public bool IsGroupedLibraryRegion => LibraryLineEnergies.Length > 1;
        public bool HasDetectedPeak { get; set; }
        public bool CanShowPeakShape => !IsLibrarySeeded || (HasDetectedPeak && !IsGroupedLibraryRegion);
        public string PeakStatusDisplay => HasDetectedPeak
            ? (IsGroupedLibraryRegion ? "Detected group" : "Detected peak")
            : IsManual ? "Manual ROI" : IsLibrarySeeded ? "Expected region" : "Unverified ROI";
        public bool IsLibraryLineDetected(double energyKeV) =>
            DetectedLibraryEnergies.Any(e => Math.Abs(e - energyKeV) < 0.05);
        public int BackgroundGapChannels { get; set; }
        public int LeftBackgroundStartChannel { get; set; } = -1;
        public int LeftBackgroundEndChannel { get; set; } = -1;
        public int RightBackgroundStartChannel { get; set; } = -1;
        public int RightBackgroundEndChannel { get; set; } = -1;
        public string BackgroundStatus { get; set; } = string.Empty;
        public string BackgroundRegionsDisplay =>
            $"Background (channel indices): left {ChannelRange(LeftBackgroundStartChannel, LeftBackgroundEndChannel)}, " +
            $"right {ChannelRange(RightBackgroundStartChannel, RightBackgroundEndChannel)}. {BackgroundStatus}";

        private static string ChannelRange(int start, int end) => start >= 0 && end >= start ? $"{start}–{end}" : "unavailable";

        public double GrossCounts { get; set; }
        public double BackgroundCounts { get; set; }
        public double LeftBaselineCounts { get; set; }
        public double RightBaselineCounts { get; set; }
        public double NetCounts { get; set; }
        public double NetCountsUncertainty { get; set; }

        public double CentroidChannel { get; set; }
        public double CentroidEnergyKeV { get; set; }
        public double FwhmChannels { get; set; }
        public double FwhmKeV { get; set; }
        public double ResolutionPercent { get; set; }

        public double FitAmplitude { get; set; }
        public double FitMeanEnergyKeV { get; set; }
        public double FitSigmaKeV { get; set; }
        public double FitFwhmKeV => FitSigmaKeV * 2.354820045;
        public double FitArea { get; set; }
        public double FitChiSquare { get; set; }

        public double PhysicalNetCounts { get; set; }
        public double PhysicalNetUncertainty { get; set; }
        public double NetCPS { get; set; }
        public double NetCPSUncertainty { get; set; }
        public double NetCpsUncertainty
        {
            get => NetCPSUncertainty;
            set => NetCPSUncertainty = value;
        }

        // Full-Energy Peak Efficiency (FEPE) & Expected Photons Emitted for isolated single gamma-ray lines
        public bool HasIsolatedGammaLine { get; set; }
        public bool HasFepe => HasIsolatedGammaLine;
        public string FepeUnavailableReason { get; set; } = "Acquire a spectrum and select an isolated gamma-peak ROI before reporting FEPE.";
        public double IsolatedGammaEnergyKeV { get; set; }
        public double IsolatedGammaYield { get; set; }
        public double ExpectedPhotonsEmitted { get; set; }
        public double Fepe { get; set; }
        public double FepeUncertainty { get; set; }
        public double FepePercent => Fepe * 100.0;
        public double FepePercentUncertainty => FepeUncertainty * 100.0;

        public EfficiencyAssessment Efficiency { get; set; } = EfficiencyAssessment.AwaitingAcquisition;
        public string EfficiencyKindDisplay => Efficiency.KindDisplay;
        public double? EfficiencyPercent => Efficiency.Percent(NetCounts);
        public double? EfficiencyUncertaintyPercent => Efficiency.UncertaintyPercent(NetCountsUncertainty);
        public string EfficiencyDisplay => Efficiency.Display(NetCounts, NetCountsUncertainty);
        public string EfficiencyStatusDisplay => (IsLibrarySeeded ? PeakStatusDisplay + " · " : "")
            + Efficiency.StatusDisplay(NetCounts, NetCountsUncertainty, IsManual);
        public string EfficiencyDetails => Efficiency.DetailsDisplay(NetCounts, NetCountsUncertainty, IsManual);
        public string EfficiencyBadgeBackground => Efficiency.BadgeBackground;
        public string EfficiencyBadgeForeground => Efficiency.BadgeForeground;

        public string ColorHex { get; set; } = "#38BDF8";

        public string RangeDisplay => $"{LowerEnergyKeV:F1} – {UpperEnergyKeV:F1}";
        public string CentroidDisplay => CanShowPeakShape ? $"{CentroidEnergyKeV:F1} keV" : "—";
        public string FwhmDisplay => CanShowPeakShape ? $"{FwhmKeV:F1} keV" : "—";
        public string ResolutionDisplay => CanShowPeakShape ? $"{ResolutionPercent:F2}%" : "—";
        public string GrossDisplay => $"{GrossCounts:N0}";
        public string NetAreaDisplay => $"{NetCounts:N0} ± {NetCountsUncertainty:F0}";
        public string PhysicalNetAreaDisplay => $"{PhysicalNetCounts:N0} ± {PhysicalNetUncertainty:F0}";
        public string NetCpsDisplay => (Math.Abs(NetCPS) < 10.0 && Math.Abs(NetCPSUncertainty) < 10.0)
            ? $"{NetCPS:F2} ± {NetCPSUncertainty:F2} CPS"
            : $"{NetCPS:F1} ± {NetCPSUncertainty:F1} CPS";

        public string ExpectedPhotonsDisplay => !Efficiency.CanCalculate || ExpectedPhotonsEmitted <= 0.0
            ? "—"
            : (ExpectedPhotonsEmitted >= 100.0 ? $"{ExpectedPhotonsEmitted:N0}" : $"{ExpectedPhotonsEmitted:F1}");

        public string FepeDisplay
        {
            get
            {
                if (!HasIsolatedGammaLine || ExpectedPhotonsEmitted <= 0.0)
                    return "—";
                if (FepePercent >= 1.0)
                    return $"{FepePercent:F2}% ± {FepePercentUncertainty:F2}%";
                if (FepePercent >= 0.01 || FepePercent <= 0.0)
                    return $"{FepePercent:F3}% ± {FepePercentUncertainty:F3}%";
                return $"{FepePercent:E2}% ± {FepePercentUncertainty:E2}%";
            }
        }

        public string SummaryDisplay =>
            $"{Label}: {CentroidEnergyKeV:F1} keV | Net Area: {NetCounts:N0} ± {NetCountsUncertainty:F0} | Net CPS: {NetCpsDisplay} | " +
            $"{EfficiencyKindDisplay}: {EfficiencyDisplay} | Status: {EfficiencyStatusDisplay} | FWHM: {FwhmKeV:F1} keV ({ResolutionPercent:F2}%)";

    }

    public class McaSpectrum
    {
        public SpectrumMetadata Metadata { get; }
        public long[] RawCounts { get; }
        public long[] SmearedCounts { get; set; }
        public long[] ConvolvedCounts { get; set; }
        public double[]? FractionalRawCounts { get; set; }
        public double[]? FractionalSmearedCounts { get; set; }
        public double[]? FractionalConvolvedCounts { get; set; }
        public NuclideDefinition? Nuclide { get; }
        public List<EventTrajectory>? Trajectories { get; set; }
        public SourceEmissionMode EmissionMode { get; set; } = SourceEmissionMode.RadioactiveDecay;
        public List<SourceNuclideItem>? NuclideMixture { get; set; }
        public List<DiscreteLineItem>? DiscreteLines { get; set; }
        public List<SpectrumBinItem>? SpectrumBins { get; set; }

        private readonly int _samplingSeed;

        // Resolution Broadening Empirical Coefficients: FWHM(E_MeV) = a + b * sqrt(max(0, E + c * E^2))
        public double CoeffA { get; private set; }
        public double CoeffB { get; private set; }
        public double CoeffC { get; private set; }

        public double FwhmKeV662 => CalculateFwhmKeV(661.657, CoeffA, CoeffB, CoeffC);
        public double ResolutionPct662 => CalculateResolutionPct(661.657, CoeffA, CoeffB, CoeffC);

        // Analytical activity & measurement parameters
        public double ActivityKBq { get; }
        public double CoolingTimeSeconds { get; }
        public AcquisitionClock Clock { get; }
        public long AcquisitionHistoryOffset { get; }
        public int[][]? Pulses { get; }
        public double LiveTimeSeconds => Clock.Duration(AcquisitionHistoryOffset, TotalSimulatedHistories);
        public double InitialEmissionRate => Clock.InitialRate;
        public double EffectiveEmissionRate => Clock.RateAtHistories(AcquisitionHistoryOffset + TotalSimulatedHistories);
        public double StandoffDistanceMm { get; }

        public double ExpectedDecays => TotalSimulatedHistories;
        public double CurrentActivityKBq => EmissionMode == SourceEmissionMode.RadioactiveDecay ? EffectiveEmissionRate / 1000 : 0;


        public int Channels => Metadata.Channels;
        public double MaxEnergyKeV => Metadata.MaxEnergyKeV;
        public double KeVPerChannel => (Metadata.Channels > 0 && Metadata.MaxEnergyKeV > 0) ? (Metadata.MaxEnergyKeV / Metadata.Channels) : (Metadata.KeVPerChannel > 0 ? Metadata.KeVPerChannel : 1.0);
        public long TotalScoredEvents => Metadata.ScoredEvents;

        public double TotalPhysicalCounts => TotalScoredEvents;
        public double TotalCPS => LiveTimeSeconds > 0 ? TotalPhysicalCounts / LiveTimeSeconds : 0.0;
        public double AbsoluteEfficiencyPct => Metadata.TotalEvents > 0 ? (double)TotalScoredEvents / Metadata.TotalEvents * 100.0 : 0.0;
        public long TotalSimulatedHistories => Metadata.TotalEvents;
        public int BaseSeed { get; set; } = 42;

        public McaSpectrum(
            SimulationResult result, 
            double coeffA,
            double coeffB,
            double coeffC,
            NuclideDefinition? nuclide = null,
            double activityKBq = 37.0,
            double coolingTimeSeconds = 0.0,
            double liveTimeSeconds = 60.0,
            double standoffDistanceMm = 10.0,
            SourceEmissionMode emissionMode = SourceEmissionMode.RadioactiveDecay,
            List<SourceNuclideItem>? nuclideMixture = null,
            List<DiscreteLineItem>? discreteLines = null,
            List<SpectrumBinItem>? spectrumBins = null,
            int? samplingSeed = null,
            double effectiveEmissionRate = 10_000.0,
            AcquisitionClock? acquisitionClock = null,
            long acquisitionHistoryOffset = 0,
            CancellationToken cancellationToken = default)
        {
            Metadata = result.Metadata;
            if (Metadata.Channels > 0 && Metadata.MaxEnergyKeV > 0 && (Metadata.KeVPerChannel <= 0 || double.IsNaN(Metadata.KeVPerChannel)))
            {
                Metadata.KeVPerChannel = Metadata.MaxEnergyKeV / Metadata.Channels;
            }
            RawCounts = result.EdepRaw ?? Array.Empty<long>();
            CoeffA = coeffA;
            CoeffB = coeffB;
            CoeffC = coeffC;
            BaseSeed = samplingSeed.HasValue ? (int)(samplingSeed.Value & 0x7FFFFFFF) : 42;
            _samplingSeed = BaseSeed;
            ConvolvedCounts = ConvolveResolution(RawCounts, KeVPerChannel, coeffA, coeffB, coeffC, cancellationToken);

            if (result.EdepSmeared != null && result.EdepSmeared.Length == RawCounts.Length && result.EdepSmeared.Length > 0 && result.EdepSmeared.Any(c => c > 0))
            {
                SmearedCounts = (long[])result.EdepSmeared.Clone();
            }
            else
            {
                SmearedCounts = SampleResolution(RawCounts, KeVPerChannel, coeffA, coeffB, coeffC, BaseSeed, cancellationToken: cancellationToken);
            }
            Nuclide = nuclide ?? RadionuclideLibrary.GetById(Metadata.Source);
            Trajectories = result.Trajectories;

            ActivityKBq = activityKBq;
            CoolingTimeSeconds = coolingTimeSeconds;
            StandoffDistanceMm = standoffDistanceMm;
            EmissionMode = emissionMode;
            NuclideMixture = nuclideMixture;
            DiscreteLines = discreteLines;
            SpectrumBins = spectrumBins;

            Clock = acquisitionClock ?? AcquisitionClock.Create(emissionMode, Nuclide, activityKBq, coolingTimeSeconds, effectiveEmissionRate, nuclideMixture, Metadata.PhotonSource);
            AcquisitionHistoryOffset = acquisitionHistoryOffset;
            Pulses = result.Pulses;
            _ = Clock.TimeAtHistories(AcquisitionHistoryOffset + (double)TotalSimulatedHistories);

        }

        public McaSpectrum(
            SimulationResult result, 
            double resolutionPct662 = 7.0,
            NuclideDefinition? nuclide = null,
            double activityKBq = 37.0,
            double coolingTimeSeconds = 0.0,
            double liveTimeSeconds = 60.0,
            double standoffDistanceMm = 10.0)
            : this(
                result, 
                0.0, 
                (Math.Max(0.001, resolutionPct662) / 100.0) * Math.Sqrt(0.661657), 
                0.0, 
                nuclide, 
                activityKBq, 
                coolingTimeSeconds, 
                liveTimeSeconds, 
                standoffDistanceMm)
        {
        }

        public void EnsureCompatiblePhysics(McaSpectrum additional)
        {
            if (Metadata.Physics != additional.Metadata.Physics)
                throw new ArgumentException("Spectra from different or unknown physics configurations cannot accumulate.", nameof(additional));
        }

        public long? RecordedPhotonsAtEnergy(double energyKeV)
        {
            var records = Metadata.PrimaryPhotonHistories;
            if (EmissionMode != SourceEmissionMode.DiscreteLines || records == null || records.Sum(p => p.Histories) != TotalSimulatedHistories)
                return null; // Partial continuous playback retains an explicitly estimated denominator.
            return records.Where(p => Math.Abs(p.EnergyKeV - energyKeV) < 1e-6).Sum(p => p.Histories);
        }

        public void MergePhotonHistories(McaSpectrum additional)
        {
            if (additional.Metadata.PrimaryPhotonHistories == null) return;
            Metadata.PrimaryPhotonHistories ??= new();
            foreach (var item in additional.Metadata.PrimaryPhotonHistories)
            {
                var existing = Metadata.PrimaryPhotonHistories.FirstOrDefault(p => Math.Abs(p.EnergyKeV - item.EnergyKeV) < 1e-6);
                if (existing == null) Metadata.PrimaryPhotonHistories.Add(new() { EnergyKeV = item.EnergyKeV, Histories = item.Histories });
                else existing.Histories += item.Histories;
            }
        }

        public void MergeTimingDiagnostics(McaSpectrum additional)
        {
            if (additional.Metadata.DecayPhotons != null)
            {
                Metadata.DecayPhotons ??= new();
                foreach (var item in additional.Metadata.DecayPhotons)
                {
                    var target = Metadata.DecayPhotons.FirstOrDefault(p => p.EnergyKeV == item.EnergyKeV);
                    if (target == null) Metadata.DecayPhotons.Add(new() { EnergyKeV = item.EnergyKeV, Photons = item.Photons });
                    else target.Photons += item.Photons;
                }
            }
            if (additional.Metadata.TransportProfile != null)
            {
                Metadata.TransportProfile ??= new();
                Metadata.TransportProfile.Merge(additional.Metadata.TransportProfile);
            }
            if (additional.Metadata.TimingDiagnostics == null) return;
            Metadata.TimingDiagnostics ??= new();
            Metadata.TimingDiagnostics.Merge(additional.Metadata.TimingDiagnostics);
        }

        public void EnsureCompatibleAcquisition(McaSpectrum additional)
        {
            EnsureCompatiblePhysics(additional);
            if (Metadata.SourceModelVersion != additional.Metadata.SourceModelVersion ||
                Metadata.SourceSignature != additional.Metadata.SourceSignature ||
                Metadata.TimingPolicy != additional.Metadata.TimingPolicy ||
                Metadata.TransportPolicy != additional.Metadata.TransportPolicy ||
                Metadata.DecayOwnershipPolicy != additional.Metadata.DecayOwnershipPolicy ||
                Metadata.CoincidenceWindowSeconds != additional.Metadata.CoincidenceWindowSeconds)
                throw new ArgumentException("Spectra from different source or timing models cannot accumulate.", nameof(additional));
        }

        public void Accumulate(McaSpectrum additional, bool updateConvolution = true)
        {
            if (additional == null) return;
            EnsureCompatibleAcquisition(additional);
            if (Channels != additional.Channels || MaxEnergyKeV != additional.MaxEnergyKeV ||
                !Clock.SameSource(additional.Clock))
                throw new ArgumentException("Accumulated spectra must use the same calibration and initial source profile.", nameof(additional));
            if (additional.Metadata.AcquisitionClockVersion == 1 && additional.AcquisitionHistoryOffset != AcquisitionHistoryOffset + TotalSimulatedHistories)
                throw new ArgumentException("The batch must continue at the acquisition's current history offset.", nameof(additional));
            _ = Clock.TimeAtHistories(AcquisitionHistoryOffset + (double)TotalSimulatedHistories + additional.TotalSimulatedHistories);
            int len = Math.Min(RawCounts.Length, additional.RawCounts.Length);

            long[] incomingSmeared = SampleResolution(
                additional.RawCounts, 
                KeVPerChannel, 
                CoeffA, 
                CoeffB, 
                CoeffC, 
                BaseSeed, 
                existingOffset: RawCounts);

            for (int i = 0; i < len; i++)
            {
                RawCounts[i] += additional.RawCounts[i];
                SmearedCounts[i] += incomingSmeared[i];
            }
            foreach (var item in additional.Metadata.PrimaryNuclideHistories)
                Metadata.PrimaryNuclideHistories[item.Key] = Metadata.PrimaryNuclideHistories.GetValueOrDefault(item.Key) + item.Value;
            MergePhotonHistories(additional);
            MergeTimingDiagnostics(additional);
            Metadata.TotalEvents += additional.Metadata.TotalEvents;
            Metadata.ScoredEvents += additional.Metadata.ScoredEvents;
            Metadata.ElapsedSeconds += additional.Metadata.ElapsedSeconds;


            if (additional.Trajectories != null && additional.Trajectories.Count > 0)
            {
                Trajectories ??= new List<EventTrajectory>();
                foreach (var t in additional.Trajectories)
                {
                    if (Trajectories.Count >= 100) break;
                    Trajectories.Add(t);
                }
            }

            if (FractionalRawCounts != null)
            {
                for (int i = 0; i < len; i++)
                {
                    FractionalRawCounts[i] = RawCounts[i];
                }
            }
            if (FractionalSmearedCounts != null)
            {
                for (int i = 0; i < len; i++)
                {
                    FractionalSmearedCounts[i] = SmearedCounts[i];
                }
            }

            if (updateConvolution)
                ConvolvedCounts = ConvolveResolution(RawCounts, KeVPerChannel, CoeffA, CoeffB, CoeffC);
            if (updateConvolution && FractionalConvolvedCounts != null)
            {
                for (int i = 0; i < len; i++)
                {
                    FractionalConvolvedCounts[i] = ConvolvedCounts[i];
                }
            }
        }

        public void RefreshBroadening(int seed = 42)
        {
            ConvolvedCounts = ConvolveResolution(RawCounts, KeVPerChannel, CoeffA, CoeffB, CoeffC);
            SmearedCounts = SampleResolution(RawCounts, KeVPerChannel, CoeffA, CoeffB, CoeffC, seed);
            if (FractionalSmearedCounts != null)
            {
                for (int i = 0; i < SmearedCounts.Length; i++)
                {
                    FractionalSmearedCounts[i] = SmearedCounts[i];
                }
            }
            if (FractionalConvolvedCounts != null)
            {
                for (int i = 0; i < ConvolvedCounts.Length; i++)
                {
                    FractionalConvolvedCounts[i] = ConvolvedCounts[i];
                }
            }
        }

        public void ApplyResolutionBroadening(double a, double b, double c)
        {
            CoeffA = a;
            CoeffB = b;
            CoeffC = c;
            RefreshBroadening(_samplingSeed);
        }

        public void ApplyResolutionBroadening(double resolutionPct662)
        {
            double b = (Math.Max(0.001, resolutionPct662) / 100.0) * Math.Sqrt(0.661657);
            ApplyResolutionBroadening(0.0, b, 0.0);
        }

        public static int GetChannelSeed(int baseSeed, int channel)
        {
            uint h = (uint)baseSeed ^ ((uint)channel * 0x9E3779B9u);
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return (int)(h & 0x7FFFFFFF);
        }

        public static long[] SampleResolution(long[] rawCounts, double keVPerChannel, double resolutionPct662, int? seed = null, long[]? existingOffset = null)
        {
            double b = (Math.Max(0.001, resolutionPct662) / 100.0) * Math.Sqrt(0.661657);
            return SampleResolution(rawCounts, keVPerChannel, 0.0, b, 0.0, seed, existingOffset);
        }

        public static long[] SampleResolution(
            long[] rawCounts, 
            double keVPerChannel, 
            double a, 
            double b, 
            double c, 
            int? seed = null,
            long[]? existingOffset = null,
            CancellationToken cancellationToken = default)
        {
            int n = rawCounts.Length;
            if (n == 0 || keVPerChannel <= 0.0) return Array.Empty<long>();

            double[] sigmas = new double[n];
            const double fwhmToSigma = 2.354820045; // 2 * sqrt(2 * ln 2)

            for (int i = 0; i < n; i++)
            {
                double eKeV = (i + 0.5) * keVPerChannel;
                double fwhmKeV = CalculateFwhmKeV(eKeV, a, b, c);
                sigmas[i] = (fwhmKeV / keVPerChannel) / fwhmToSigma;
            }

            long[] sampled = new long[n];
            int baseSeed = seed ?? 42;

            for (int i = 0; i < n; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long count = rawCounts[i];
                if (count <= 0) continue;

                double sigmaCh = sigmas[i];
                if (sigmaCh < 0.25)
                {
                    sampled[i] += count;
                    continue;
                }

                long offset = (existingOffset != null && i < existingOffset.Length) ? existingOffset[i] : 0;
                var rng = new Random(GetChannelSeed(baseSeed, i));
                bool hasSpare = false;
                double spareZ = 0.0;

                double NextGaussian()
                {
                    if (hasSpare)
                    {
                        hasSpare = false;
                        return spareZ;
                    }
                    double u1 = Math.Max(1e-14, rng.NextDouble());
                    double u2 = rng.NextDouble();
                    double r = Math.Sqrt(-2.0 * Math.Log(u1));
                    double theta = 2.0 * Math.PI * u2;
                    spareZ = r * Math.Sin(theta);
                    hasSpare = true;
                    return r * Math.Cos(theta);
                }

                for (long k = 0; k < offset; k++)
                {
                    if ((k & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                    NextGaussian();
                }

                for (long k = 0; k < count; k++)
                {
                    if ((k & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                    double z = NextGaussian();
                    int j = (int)Math.Round(i + sigmaCh * z);
                    if (j < 0) j = 0;
                    else if (j >= n) j = n - 1;
                    sampled[j]++;
                }
            }

            return sampled;
        }

        public static double CalculateFwhmKeV(double energyKeV, double a, double b, double c)
        {
            if (energyKeV <= 0.0) return 0.0;
            double eMeV = energyKeV / 1000.0;
            double insideSqrt = Math.Max(0.0, eMeV + c * eMeV * eMeV);
            double fwhmMeV = Math.Max(0.0, a + b * Math.Sqrt(insideSqrt));
            return fwhmMeV * 1000.0;
        }

        public static double CalculateResolutionPct(double energyKeV, double a, double b, double c)
        {
            if (energyKeV <= 0.0) return 0.0;
            double fwhmKeV = CalculateFwhmKeV(energyKeV, a, b, c);
            return (fwhmKeV / energyKeV) * 100.0;
        }

        public static long[] ConvolveResolution(long[] rawCounts, double keVPerChannel, double resolutionPct662)
        {
            double b = (Math.Max(0.001, resolutionPct662) / 100.0) * Math.Sqrt(0.661657);
            return ConvolveResolution(rawCounts, keVPerChannel, 0.0, b, 0.0);
        }

        public static long[] ConvolveResolution(long[] rawCounts, double keVPerChannel, double a, double b, double c, CancellationToken cancellationToken = default)
        {
            int n = rawCounts.Length;
            if (n == 0 || keVPerChannel <= 0.0) return Array.Empty<long>();

            double[] smeared = new double[n];
            const double fwhmToSigma = 2.354820045; // 2 * sqrt(2 * ln 2)

            for (int i = 0; i < n; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long count = rawCounts[i];
                if (count <= 0) continue;

                double eKeV = (i + 0.5) * keVPerChannel;
                if (eKeV <= 0.0)
                {
                    smeared[i] += count;
                    continue;
                }

                // Empirical three-parameter formulation:
                // FWHM(E_MeV) = a + b * sqrt(max(0, E_MeV + c * E_MeV^2))
                double eMeV = eKeV / 1000.0;
                double insideSqrt = Math.Max(0.0, eMeV + c * eMeV * eMeV);
                double fwhmMeV = Math.Max(0.0, a + b * Math.Sqrt(insideSqrt));
                double fwhmKeV = fwhmMeV * 1000.0;
                double fwhmCh = fwhmKeV / keVPerChannel;
                double sigmaCh = fwhmCh / fwhmToSigma;

                if (sigmaCh < 0.25)
                {
                    smeared[i] += count;
                    continue;
                }

                int span = (int)Math.Ceiling(4.0 * sigmaCh);
                int minJ = Math.Max(0, i - span);
                int maxJ = Math.Min(n - 1, i + span);

                double twoSigmaSq = 2.0 * sigmaCh * sigmaCh;
                double weightSum = 0.0;

                for (int j = minJ; j <= maxJ; j++)
                {
                    double d = j - i;
                    double w = Math.Exp(-(d * d) / twoSigmaSq);
                    weightSum += w;
                }

                if (weightSum > 0.0)
                {
                    double factor = count / weightSum;
                    for (int j = minJ; j <= maxJ; j++)
                    {
                        double d = j - i;
                        double w = Math.Exp(-(d * d) / twoSigmaSq);
                        smeared[j] += w * factor;
                    }
                }
                else
                {
                    smeared[i] += count;
                }
            }

            long[] result = new long[n];
            for (int i = 0; i < n; i++)
            {
                result[i] = (long)Math.Round(smeared[i]);
            }
            return result;
        }

        private const double FwhmToSigma = 2.354820045;

        private double DetectorSigmaKeV(double energyKeV)
        {
            // The stored coefficients describe FWHM in MeV, just as in SampleResolution.
            // Reusing that model keeps fitted widths consistent with detector presets.
            double sigma = CalculateFwhmKeV(energyKeV, CoeffA, CoeffB, CoeffC) / FwhmToSigma;
            return double.IsFinite(sigma) && sigma > 0
                ? sigma
                : 0.03 * Math.Sqrt(Math.Max(energyKeV, KeVPerChannel) * 662.0);
        }

        private double PeakSigmaPriorKeV(double centroidKeV, double lowerKeV, double upperKeV, out bool isSumPeak)
        {
            double detectorSigma = DetectorSigmaKeV(centroidKeV);
            double prior = detectorSigma;
            bool matchedSum = false;
            bool Matches(double energy) => energy >= lowerKeV && energy <= upperKeV &&
                Math.Abs(centroidKeV - energy) <= Math.Max(FwhmToSigma * detectorSigma, KeVPerChannel);

            if (EmissionMode == SourceEmissionMode.RadioactiveDecay &&
                (Nuclide != null || NuclideMixture?.Any(n => n.IsEnabled) == true))
            {
                foreach (var nuclide in GetActiveNuclidesForRoiLabeling())
                {
                    var components = nuclide.TargetLines.Where(l => !l.IsSumPeak && !l.IsXRay && l.EnergyKeV > 0).ToList();
                    foreach (var sum in nuclide.TargetLines.Where(l => l.IsSumPeak && Matches(l.EnergyKeV)))
                    {
                        matchedSum = true;
                        for (int i = 0; i < components.Count; i++)
                        {
                            for (int j = i; j < components.Count; j++)
                            {
                                if (i == j && !components[i].IsAnnihilation) continue;
                                if (Math.Abs(components[i].EnergyKeV + components[j].EnergyKeV - sum.EnergyKeV) > 1.0) continue;
                                double sigma1 = DetectorSigmaKeV(components[i].EnergyKeV);
                                double sigma2 = DetectorSigmaKeV(components[j].EnergyKeV);
                                prior = Math.Max(prior, Math.Sqrt(sigma1 * sigma1 + sigma2 * sigma2));
                            }
                        }
                    }
                }
            }
            isSumPeak = matchedSum;
            return prior;
        }

        private bool UseFixedPeakWindow(double energyKeV, double fwhmKeV) =>
            fwhmKeV / KeVPerChannel <= 3.0 || fwhmKeV <= 0.02 * energyKeV;

        public RoiRecord CalculateAutomaticRoi(double energyKeV, int bgWidth = 3, bool useSmeared = true)
        {
            double fwhm = CalculateFwhmKeV(energyKeV, CoeffA, CoeffB, CoeffC);
            if (fwhm <= 0) fwhm = 0.075 * energyKeV;
            double fwhmCh = fwhm / KeVPerChannel;
            if (!UseFixedPeakWindow(energyKeV, fwhm))
            {
                // Retain the original valley selection for well-sampled peaks.
                // Broad scintillator peaks can overlap if all windows are widened.
                return CalculateRoiByEnergy(energyKeV - 1.25 * fwhm, energyKeV + 1.25 * fwhm,
                    bgWidth, useSmeared, snapToValleys: true);
            }

            // Narrow responses (at most 2% FWHM/E) get a modest three-FWHM window,
            // with one bin for deposition rounding. Undersampled peaks get at least
            // seven channels. Broad scintillator responses keep the original rule.
            int halfSpan = Math.Max(3, (int)Math.Ceiling(1.5 * fwhmCh) + 1);
            int center = (int)Math.Clamp(Math.Floor(energyKeV / KeVPerChannel), 0, Math.Max(0, Channels - 1));
            return CalculateRoi(Math.Max(0, center - halfSpan), Math.Min(Channels - 1, center + halfSpan),
                bgWidth, useSmeared, snapToValleys: false, backgroundGap: Math.Max(1, (int)Math.Ceiling(0.5 * fwhmCh)));
        }

        public void UpdatePeakDetection(RoiRecord roi, bool useSmeared = true)
        {
            var energies = roi.IsLibrarySeeded ? roi.LibraryLineEnergies : new[] { roi.CentroidEnergyKeV };
            bool significantArea = roi.NetCountsUncertainty > 0 && roi.NetCounts >= 3.0 * roi.NetCountsUncertainty;
            var detected = significantArea ? energies.Where(e => HasLocalPeakEvidence(e, useSmeared, !roi.IsLibrarySeeded)).ToArray() : Array.Empty<double>();
            roi.DetectedLibraryEnergies = roi.IsLibrarySeeded ? detected : Array.Empty<double>();
            roi.HasDetectedPeak = detected.Length > 0;
        }

        private bool HasLocalPeakEvidence(double energyKeV, bool useSmeared, bool centroidCoordinate)
        {
            long[] counts = useSmeared ? SmearedCounts : RawCounts;
            // For a measured centroid, round to the nearest channel center.
            // For a library energy, find the channel whose edges contain it.
            double channel = energyKeV / KeVPerChannel;
            int center = (int)(centroidCoordinate ? Math.Round(channel - 0.5) : Math.Floor(channel));
            double fwhm = CalculateFwhmKeV(energyKeV, CoeffA, CoeffB, CoeffC);
            if (fwhm <= 0) fwhm = 0.075 * energyKeV;
            double fwhmChannels = fwhm / KeVPerChannel;
            int halfWidth = (int)Math.Floor(0.5 * fwhmChannels);
            int offset = Math.Max(2 * halfWidth + 1, (int)Math.Ceiling(1.5 * fwhmChannels));
            // Equal, nonoverlapping bands cancel a linear continuum. Require both
            // flanks so a threshold edge or a monotonic continuum is not a peak.
            if (center - offset - halfWidth < 0 || center + offset + halfWidth >= counts.Length) return false;
            double central = 0, left = 0, right = 0;
            for (int i = -halfWidth; i <= halfWidth; i++)
            {
                central += counts[center + i];
                left += counts[center - offset + i];
                right += counts[center + offset + i];
            }
            double excess = central - 0.5 * (left + right);
            double variance = central + 0.25 * (left + right);
            return variance > 0 && excess >= 3.0 * Math.Sqrt(variance);
        }

        public RoiRecord CalculateRoiByEnergy(double lowerKeV, double upperKeV, int bgWidth = 3, bool useSmeared = true, bool snapToValleys = false, int backgroundGap = 0)
        {
            double minE = Math.Clamp(Math.Min(lowerKeV, upperKeV), 0.0, MaxEnergyKeV > 0 ? MaxEnergyKeV : double.MaxValue);
            double maxE = Math.Clamp(Math.Max(lowerKeV, upperKeV), 0.0, MaxEnergyKeV > 0 ? MaxEnergyKeV : double.MaxValue);
            // Conservatively include the channels at both outward-rounded limits.
            int chLow = (int)Math.Clamp(Math.Floor(minE / KeVPerChannel), 0, Math.Max(0, Channels - 1));
            int chHigh = (int)Math.Clamp(Math.Ceiling(maxE / KeVPerChannel), 0, Math.Max(0, Channels - 1));
            var res = CalculateRoi(chLow, chHigh, bgWidth, useSmeared, snapToValleys, backgroundGap);
            res.NominalLowerEnergyKeV = minE;
            res.NominalUpperEnergyKeV = maxE;
            res.SnapToValleys = snapToValleys;
            if (!snapToValleys)
            {
                res.LowerChannel = chLow;
                res.UpperChannel = chHigh;
                res.LowerEnergyKeV = minE;
                res.UpperEnergyKeV = maxE;
                EvaluateRoiFepe(res);
            }
            return res;
        }

        public RoiRecord CalculateRoi(int lowerCh, int upperCh, int bgWidth = 3, bool useSmeared = true, bool snapToValleys = false, int backgroundGap = 0)
        {
            long[] counts = useSmeared ? SmearedCounts : RawCounts;
            if (counts == null || counts.Length == 0) return new RoiRecord();
            int n = Math.Min(Channels, counts.Length);
            if (n <= 0) return new RoiRecord();
            int L = Math.Clamp(Math.Min(lowerCh, upperCh), 0, n - 1);
            int R = Math.Clamp(Math.Max(lowerCh, upperCh), 0, n - 1);

            if (snapToValleys && R > L + 4)
            {
                // 1. Locate peak maximum within nominal region
                int peakCh = L;
                long peakMax = counts[L];
                for (int i = L + 1; i <= R; i++)
                {
                    if (counts[i] > peakMax)
                    {
                        peakMax = counts[i];
                        peakCh = i;
                    }
                }

                if (peakMax > 0)
                {
                    double peakE = GetChannelCenterEnergy(peakCh);
                    double expFwhm = CalculateFwhmKeV(peakE, CoeffA, CoeffB, CoeffC);
                    if (expFwhm <= 0) expFwhm = 0.075 * peakE;
                    double expFwhmCh = Math.Max(3.0, expFwhm / KeVPerChannel);

                    // Smoothed 3-point moving average to suppress single-bin Poisson noise
                    double Smooth(int idx)
                    {
                        if (idx <= 0) return counts[0];
                        if (idx >= n - 1) return counts[n - 1];
                        return (counts[idx - 1] + counts[idx] + counts[idx + 1]) / 3.0;
                    }

                    // Snap Left Valley: search left of peak
                    int leftSearchStart = Math.Max(1, peakCh - (int)Math.Round(2.2 * expFwhmCh));
                    int leftSearchEnd = Math.Max(leftSearchStart, peakCh - (int)Math.Round(0.75 * expFwhmCh));
                    int bestL = L;
                    double minLeftVal = double.MaxValue;
                    for (int i = leftSearchStart; i <= leftSearchEnd; i++)
                    {
                        double val = Smooth(i);
                        if (val < minLeftVal)
                        {
                            minLeftVal = val;
                            bestL = i;
                        }
                    }

                    // Snap Right Valley: search right of peak
                    int rightSearchStart = Math.Min(n - 2, peakCh + (int)Math.Round(0.75 * expFwhmCh));
                    int rightSearchEnd = Math.Min(n - 2, Math.Max(rightSearchStart, peakCh + (int)Math.Round(2.2 * expFwhmCh)));
                    int bestR = R;
                    double minRightVal = double.MaxValue;
                    for (int i = rightSearchStart; i <= rightSearchEnd; i++)
                    {
                        double val = Smooth(i);
                        if (val < minRightVal)
                        {
                            minRightVal = val;
                            bestR = i;
                        }
                    }

                    if (bestR > bestL + 2)
                    {
                        L = bestL;
                        R = bestR;
                    }
                }
            }

            int W = R - L + 1;
            int m = Math.Clamp(bgWidth, 1, n);
            int gap = Math.Clamp(backgroundGap, 0, n);

            // 1. Gross counts in [L, R]
            double gross = 0;
            for (int i = L; i <= R; i++)
            {
                gross += counts[i];
            }

            // 2. Left baseline average
            double leftSum = 0;
            int leftCount = 0;
            int leftEnd = L - gap - 1;
            int leftStart = Math.Max(0, leftEnd - m + 1);
            for (int i = leftStart; i <= leftEnd; i++)
            {
                leftSum += counts[i];
                leftCount++;
            }
            double cLeftBar = leftCount > 0 ? leftSum / leftCount : 0.0;

            // 3. Right baseline average
            double rightSum = 0;
            int rightCount = 0;
            int rightStart = R + gap + 1;
            int rightEnd = Math.Min(n - 1, rightStart + m - 1);
            for (int i = rightStart; i <= rightEnd; i++)
            {
                rightSum += counts[i];
                rightCount++;
            }
            double cRightBar = rightCount > 0 ? rightSum / rightCount : 0.0;

            // Anchor the continuum at the actual sideband centers. This also handles
            // unequal widths at spectrum edges without reusing any peak channels.
            double leftCenter = (leftStart + leftEnd) / 2.0;
            double rightCenter = (rightStart + rightEnd) / 2.0;
            double peakCenter = (L + R) / 2.0;
            double leftWeight = leftCount == 0 ? 0.0 : rightCount == 0 ? W
                : W * (rightCenter - peakCenter) / (rightCenter - leftCenter);
            double rightWeight = rightCount == 0 ? 0.0 : leftCount == 0 ? W : W - leftWeight;
            double BaselineAt(int channel) => leftCount > 0 && rightCount > 0
                ? cLeftBar + (channel - leftCenter) / (rightCenter - leftCenter) * (cRightBar - cLeftBar)
                : leftCount > 0 ? cLeftBar : cRightBar;
            string backgroundStatus = leftCount > 0 && rightCount > 0 ? "Linear continuum from both sides."
                : leftCount + rightCount > 0 ? "One-sided constant continuum; opposite side is outside the spectrum."
                : "Background unavailable: no external channels; area is gross counts only.";

            // 4. Background counts & Net counts
            double background = leftWeight * cLeftBar + rightWeight * cRightBar;
            double net = gross - background;

            // 5. Independent Poisson propagation of the fixed peak and sideband sums.
            double bgVarFactor = (leftCount > 0 ? leftWeight * leftWeight * leftSum / (leftCount * (double)leftCount) : 0.0)
                + (rightCount > 0 ? rightWeight * rightWeight * rightSum / (rightCount * (double)rightCount) : 0.0);
            double sigmaN = Math.Sqrt(Math.Max(0.0, gross + bgVarFactor));

            // 6. Centroid via first moment over net distribution: mu = sum(i * n_i) / sum(n_i)
            double sumNetMoment = 0.0;
            double sumNet = 0.0;
            double[] netDist = new double[W];
            double maxNet = 0.0;
            int maxNetIdx = 0;

            for (int i = L; i <= R; i++)
            {
                double bi = BaselineAt(i);
                double ni = Math.Max(0.0, counts[i] - bi);
                int idx = i - L;
                netDist[idx] = ni;
                if (ni > maxNet)
                {
                    maxNet = ni;
                    maxNetIdx = idx;
                }
                sumNet += ni;
                sumNetMoment += i * ni;
            }

            double centroidCh = sumNet > 0 ? (sumNetMoment / sumNet) : ((L + R) / 2.0);
            double centroidEnergy = GetChannelCenterEnergy(centroidCh);

            // 7. FWHM: compute both moment-derived Gaussian width and linear interpolation
            double sigmaCh = 0.0;
            if (sumNet > 0)
            {
                double sumSq = 0.0;
                for (int i = L; i <= R; i++)
                {
                    double d = i - centroidCh;
                    sumSq += d * d * netDist[i - L];
                }
                sigmaCh = Math.Sqrt(sumSq / sumNet);
            }
            double fwhmMoment = 2.354820045 * sigmaCh;

            // Half-max linear interpolation
            double fwhmInterp = 0.0;
            if (maxNet > 0)
            {
                double halfMax = maxNet / 2.0;
                double xLeft = -1.0;
                double xRight = -1.0;

                // Left crossing
                for (int j = maxNetIdx; j > 0; j--)
                {
                    if (netDist[j - 1] <= halfMax && netDist[j] >= halfMax)
                    {
                        double denom = netDist[j] - netDist[j - 1];
                        double frac = denom > 1e-9 ? (halfMax - netDist[j - 1]) / denom : 0.5;
                        xLeft = (L + j - 1) + frac;
                        break;
                    }
                }

                // Right crossing
                for (int j = maxNetIdx; j < W - 1; j++)
                {
                    if (netDist[j] >= halfMax && netDist[j + 1] <= halfMax)
                    {
                        double denom = netDist[j] - netDist[j + 1];
                        double frac = denom > 1e-9 ? (netDist[j] - halfMax) / denom : 0.5;
                        xRight = (L + j) + frac;
                        break;
                    }
                }

                if (xLeft >= 0 && xRight >= xLeft)
                {
                    fwhmInterp = xRight - xLeft;
                }
            }

            double fwhmCh = (fwhmInterp > 0.5 && Math.Abs(fwhmInterp - fwhmMoment) < fwhmMoment * 1.5)
                ? fwhmInterp
                : (fwhmMoment > 0.5 ? fwhmMoment : 1.0);

            double sigmaPrior = PeakSigmaPriorKeV(centroidEnergy, L * KeVPerChannel, R * KeVPerChannel, out bool isSumPeak);
            double sigmaMin = (isSumPeak ? 1.0 : 0.75) * sigmaPrior;
            double fitSigmaKeV = fwhmCh * KeVPerChannel / FwhmToSigma;
            bool collapsedWidth = fwhmInterp * KeVPerChannel < FwhmToSigma * sigmaMin;
            if (net < 100 || collapsedWidth)
            {
                // Blend variances toward the detector prior as count statistics weaken.
                // A sub-resolution half-max crossing is noise, regardless of total counts.
                double dataWeight = collapsedWidth ? 0.0 : Math.Clamp(net / 100.0, 0.0, 1.0);
                fitSigmaKeV = Math.Sqrt(dataWeight * fitSigmaKeV * fitSigmaKeV +
                    (1.0 - dataWeight) * sigmaPrior * sigmaPrior);
            }
            fitSigmaKeV = Math.Max(sigmaMin, fitSigmaKeV);
            fwhmCh = FwhmToSigma * fitSigmaKeV / KeVPerChannel;
            double fwhmKeV = fwhmCh * KeVPerChannel;
            double resPct = centroidEnergy > 0 ? (fwhmKeV / centroidEnergy) * 100.0 : 0.0;

            // Gaussian Curve Fitting: y(E) = B(E) + A * exp(-0.5 * ((E - mu) / sigma)^2)
            double fitAmplitude = 0.0;
            double fitMeanKeV = centroidEnergy;
            double fitArea = 0.0;
            double fitChiSq = 0.0;

            if (net > 0 && fitSigmaKeV > 0)
            {
                fitArea = net;
                fitAmplitude = net * KeVPerChannel / (fitSigmaKeV * Math.Sqrt(2.0 * Math.PI));

                for (int i = L; i <= R; i++)
                {
                    double eCh = GetChannelCenterEnergy(i);
                    double g = Math.Exp(-0.5 * Math.Pow((eCh - fitMeanKeV) / fitSigmaKeV, 2));
                    double bi = BaselineAt(i);
                    double model = bi + fitAmplitude * g;
                    double diff = counts[i] - model;
                    fitChiSq += (diff * diff) / Math.Max(1.0, counts[i]);
                }
            }

            // 8. Physical counts retain the integer-count Poisson uncertainty.
            double physNet = net;
            double physSigma = sigmaN;
            double netCPS = LiveTimeSeconds > 0 ? physNet / LiveTimeSeconds : 0.0;
            double netCPSUncertainty = LiveTimeSeconds > 0 ? physSigma / LiveTimeSeconds : 0.0;

            var roiRecord = new RoiRecord
            {
                LowerChannel = L,
                UpperChannel = R,
                LowerEnergyKeV = L * KeVPerChannel,
                UpperEnergyKeV = (R + 1) * KeVPerChannel,
                NominalLowerEnergyKeV = lowerCh * KeVPerChannel,
                NominalUpperEnergyKeV = (R + 1) * KeVPerChannel,
                SnapToValleys = snapToValleys,
                BackgroundGapChannels = gap,
                LeftBackgroundStartChannel = leftCount > 0 ? leftStart : -1,
                LeftBackgroundEndChannel = leftCount > 0 ? leftEnd : -1,
                RightBackgroundStartChannel = rightCount > 0 ? rightStart : -1,
                RightBackgroundEndChannel = rightCount > 0 ? rightEnd : -1,
                BackgroundStatus = backgroundStatus,
                GrossCounts = gross,
                BackgroundCounts = background,
                LeftBaselineCounts = BaselineAt(L),
                RightBaselineCounts = BaselineAt(R),
                NetCounts = net,
                NetCountsUncertainty = sigmaN,
                CentroidChannel = centroidCh,
                CentroidEnergyKeV = centroidEnergy,
                FwhmChannels = fwhmCh,
                FwhmKeV = fwhmKeV,
                ResolutionPercent = resPct,
                FitAmplitude = fitAmplitude,
                FitMeanEnergyKeV = fitMeanKeV,
                FitSigmaKeV = fitSigmaKeV,
                FitArea = fitArea,
                FitChiSquare = fitChiSq,
                PhysicalNetCounts = physNet,
                PhysicalNetUncertainty = physSigma,
                NetCPS = netCPS,
                NetCPSUncertainty = netCPSUncertainty
            };

            EvaluateRoiFepe(roiRecord);
            roiRecord.Label = DetermineRoiLabel(roiRecord);
            return roiRecord;
        }

        private static readonly string[] Geant4ElementSymbols =
        {
            "H", "He",
            "Li", "Be", "B", "C", "N", "O", "F", "Ne",
            "Na", "Mg", "Al", "Si", "P", "S", "Cl", "Ar",
            "K", "Ca", "Sc", "Ti", "V", "Cr", "Mn", "Fe", "Co", "Ni", "Cu", "Zn", "Ga", "Ge", "As", "Se", "Br", "Kr",
            "Rb", "Sr", "Y", "Zr", "Nb", "Mo", "Tc", "Ru", "Rh", "Pd", "Ag", "Cd", "In", "Sn", "Sb", "Te", "I", "Xe",
            "Cs", "Ba",
            "La", "Ce", "Pr", "Nd", "Pm", "Sm", "Eu", "Gd", "Tb", "Dy", "Ho", "Er", "Tm", "Yb", "Lu",
            "Hf", "Ta", "W", "Re", "Os", "Ir", "Pt", "Au", "Hg", "Tl", "Pb", "Bi", "Po", "At", "Rn",
            "Fr", "Ra",
            "Ac", "Th", "Pa", "U", "Np", "Pu", "Am", "Cm", "Bk", "Cf", "Es", "Fm", "Md", "No", "Lr",
            "Rf", "Db", "Sg", "Bh", "Hs", "Mt", "Ds", "Rg", "Cn", "Nh", "Fl", "Mc", "Lv", "Ts", "Og"
        };

        private static string? GetElementSymbol(int z) =>
            z >= 1 && z <= Geant4ElementSymbols.Length ? Geant4ElementSymbols[z - 1] : null;

        private static bool MatchesExcitedIonKey(string key, string baseName, double isomerEnergyKeV, int isomerLevel, string flb)
        {
            if (string.IsNullOrEmpty(key) || !key.StartsWith(baseName + "[", StringComparison.OrdinalIgnoreCase) || !key.EndsWith(']'))
                return false;

            string inner = key.Substring(baseName.Length + 1, key.Length - baseName.Length - 2);
            if (string.IsNullOrEmpty(inner))
                return false;

            string keyFlb = string.Empty;
            string numPart = inner;
            if (char.IsLetter(inner[^1]))
            {
                keyFlb = inner[^1].ToString();
                numPart = inner[..^1];
            }

            if (!string.Equals(keyFlb, flb, StringComparison.OrdinalIgnoreCase))
                return false;

            if (isomerEnergyKeV > 0.0 && numPart.Contains('.'))
            {
                return double.TryParse(numPart, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedKeV)
                    && Math.Abs(parsedKeV - isomerEnergyKeV) < 1e-3;
            }

            if (isomerLevel > 0 && string.IsNullOrEmpty(keyFlb) && !numPart.Contains('.'))
            {
                return int.TryParse(numPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLvl)
                    && parsedLvl == isomerLevel;
            }

            return false;
        }

        public static bool TryResolvePrimaryNuclideHistories(
            IReadOnlyDictionary<string, long>? primaryHistories,
            NuclideDefinition? nuclide,
            out long histories,
            string? fallbackId = null,
            string? fallbackName = null)
        {
            histories = 0;
            if (primaryHistories == null || primaryHistories.Count == 0)
                return false;

            if (nuclide != null)
            {
                if (!string.IsNullOrEmpty(nuclide.Name) && primaryHistories.TryGetValue(nuclide.Name, out histories))
                    return true;
                if (!string.IsNullOrEmpty(nuclide.Id) && primaryHistories.TryGetValue(nuclide.Id, out histories))
                    return true;

                bool isExcited = nuclide.IsomerEnergyKeV > 0.0 || !string.IsNullOrEmpty(nuclide.FloatLevelBase);
                string? symbol = GetElementSymbol(nuclide.Z);
                if (symbol != null && nuclide.A > 0)
                {
                    string baseName = string.Create(CultureInfo.InvariantCulture, $"{symbol}{nuclide.A}");
                    if (isExcited)
                    {
                        string flb = nuclide.FloatLevelBase ?? string.Empty;
                        string exactIonKey = string.Create(CultureInfo.InvariantCulture, $"{baseName}[{nuclide.IsomerEnergyKeV:F5}{flb}]");
                        if (primaryHistories.TryGetValue(exactIonKey, out histories))
                            return true;

                        foreach (var kvp in primaryHistories)
                        {
                            if (MatchesExcitedIonKey(kvp.Key, baseName, nuclide.IsomerEnergyKeV, nuclide.IsomerLevel, flb))
                            {
                                histories = kvp.Value;
                                return true;
                            }
                        }
                    }
                    else if (nuclide.IsomerLevel > 0)
                    {
                        string levelKey = string.Create(CultureInfo.InvariantCulture, $"{baseName}[{nuclide.IsomerLevel}]");
                        if (primaryHistories.TryGetValue(levelKey, out histories))
                            return true;
                    }
                    else if (primaryHistories.TryGetValue(baseName, out histories))
                    {
                        return true;
                    }
                }

                if (!string.IsNullOrEmpty(nuclide.Name))
                {
                    string cleanName = nuclide.Name.Replace("-", string.Empty);
                    if (primaryHistories.TryGetValue(cleanName, out histories))
                        return true;
                }
                if (!string.IsNullOrEmpty(nuclide.Id))
                {
                    string cleanId = nuclide.Id.Replace("-", string.Empty);
                    if (primaryHistories.TryGetValue(cleanId, out histories))
                        return true;
                }

                return false;
            }

            if (!string.IsNullOrEmpty(fallbackName) && primaryHistories.TryGetValue(fallbackName, out histories))
                return true;
            if (!string.IsNullOrEmpty(fallbackId) && primaryHistories.TryGetValue(fallbackId, out histories))
                return true;
            return false;
        }

        public bool TryGetPrimaryNuclideHistories(NuclideDefinition? nuclide, out long histories) =>
            TryResolvePrimaryNuclideHistories(Metadata?.PrimaryNuclideHistories, nuclide, out histories);

        /// <summary>
        /// Classifies the ROI's gamma normalization as FEPE, apparent, or unavailable.
        /// Known overlapping responses are advisory; they are not a measured interference correction.
        /// Legacy FEPE-only fields remain populated only for an isolated gamma line.
        /// </summary>
        public void EvaluateRoiFepe(RoiRecord roi)
        {
            if (roi == null) return;

            roi.HasIsolatedGammaLine = false;
            roi.Efficiency = EfficiencyAssessment.AwaitingAcquisition;
            roi.FepeUnavailableReason = "Acquire a spectrum before reporting FEPE.";
            roi.IsolatedGammaEnergyKeV = 0.0;
            roi.IsolatedGammaYield = 0.0;
            roi.ExpectedPhotonsEmitted = 0.0;
            roi.Fepe = 0.0;
            roi.FepeUncertainty = 0.0;

            if (roi.IsLibrarySeeded && !roi.HasDetectedPeak)
            {
                roi.FepeUnavailableReason = "Library region only: no qualifying peak evidence. Net area and counting uncertainty remain available.";
                roi.Efficiency = EfficiencyAssessment.Unavailable("Peak not detected", roi.FepeUnavailableReason);
                return;
            }
            if (roi.IsGroupedLibraryRegion)
            {
                roi.FepeUnavailableReason = "This grouped library region contains multiple lines; individual peak areas and efficiencies require separation of their contributions.";
                roi.Efficiency = EfficiencyAssessment.Unavailable("Grouped library region", roi.FepeUnavailableReason);
                return;
            }

            if (ExpectedDecays <= 0.0)
                return;

            if (EmissionMode != SourceEmissionMode.RadioactiveDecay && EmissionMode != SourceEmissionMode.DiscreteLines)
            {
                roi.FepeUnavailableReason = "FEPE requires a source with known discrete gamma emission lines.";
                roi.Efficiency = EfficiencyAssessment.Unavailable("No gamma normalization", roi.FepeUnavailableReason);
                return;
            }
            roi.FepeUnavailableReason = "No known isolated gamma line can be quantified in this ROI.";
            roi.Efficiency = EfficiencyAssessment.Unavailable("No gamma normalization", roi.FepeUnavailableReason);

            var gammaLines = new List<(double EnergyKeV, double Yield, double ExpectedDecays, string Label, bool PotentialSumming)>();
            var xRayEnergies = new List<double>();
            var escapePeakEnergies = new List<(double EnergyKeV, string Description)>();
            var annihilationEnergies = new List<double>();
            var otherInterferenceEnergies = new List<double>();

            if (EmissionMode == SourceEmissionMode.DiscreteLines)
            {
                if (DiscreteLines == null || DiscreteLines.Count == 0) return;
                double totalWeight = DiscreteLines.Sum(l => l.SamplingWeight);
                foreach (var dl in DiscreteLines)
                {
                    if (dl.SamplingWeight <= 0) continue;
                    double yield = dl.SamplingWeight / totalWeight;
                    string desc = dl.Description ?? string.Empty;
                    bool isAnn = TargetLine.DetectAnnihilationLine(dl.EnergyKeV, desc);
                    bool isXRay = TargetLine.DetectXRayLabel(desc);
                    if (isAnn)
                    {
                        annihilationEnergies.Add(dl.EnergyKeV);
                        if (Math.Abs(dl.EnergyKeV - 511.0) > 1e-4) annihilationEnergies.Add(511.0);
                    }
                    else if (isXRay)
                    {
                        xRayEnergies.Add(dl.EnergyKeV);
                    }
                    else if (yield > 0.0)
                    {
                        gammaLines.Add((dl.EnergyKeV, yield, ExpectedDecays, desc, false));
                        if (dl.EnergyKeV > 1022.0)
                        {
                            escapePeakEnergies.Add((dl.EnergyKeV - 511.0, $"single-escape peak from the {dl.EnergyKeV:F3} keV gamma"));
                            escapePeakEnergies.Add((dl.EnergyKeV - 1022.0, $"double-escape peak from the {dl.EnergyKeV:F3} keV gamma"));
                            annihilationEnergies.Add(511.0);
                        }
                    }
                }
            }
            else
            {
                var activeNuclides = new List<(NuclideDefinition Nuclide, double ExpectedDecays)>();
                var enabledMixture = NuclideMixture?
                    .Where(m => m != null && m.IsEnabled && m.CurrentActivityKBq > 0.0 && m.Nuclide != null)
                    .ToList();

                if (enabledMixture != null && enabledMixture.Count > 0)
                {
                    if (enabledMixture.Count == 1)
                    {
                        var n = enabledMixture[0].Nuclide!;
                        double nuclideDecays = TryGetPrimaryNuclideHistories(n, out long h) ? Math.Max(0, h) : ExpectedDecays;
                        activeNuclides.Add((n, nuclideDecays));
                    }
                    else
                    {
                        double t0 = Clock.TimeAtHistories(AcquisitionHistoryOffset);
                        double tLive = Math.Max(LiveTimeSeconds, 1e-9);
                        var weights = new double[enabledMixture.Count];
                        double weightSum = 0.0;
                        for (int idx = 0; idx < enabledMixture.Count; idx++)
                        {
                            var item = enabledMixture[idx];
                            double actBq = item.CurrentActivityKBq * 1000.0;
                            double hl = item.ActivityHalfLifeSeconds;
                            double w = NuclideDefinition.CalculateExpectedDecays(actBq, hl, t0, tLive);
                            weights[idx] = w;
                            weightSum += w;
                        }

                        for (int idx = 0; idx < enabledMixture.Count; idx++)
                        {
                            var n = enabledMixture[idx].Nuclide!;
                            double nuclideDecays;
                            if (TryGetPrimaryNuclideHistories(n, out long h))
                            {
                                nuclideDecays = Math.Max(0, h);
                            }
                            else
                            {
                                double frac = weightSum > 0.0 ? weights[idx] / weightSum : (1.0 / enabledMixture.Count);
                                nuclideDecays = ExpectedDecays * frac;
                            }
                            activeNuclides.Add((n, nuclideDecays));
                        }
                    }
                }
                else if (Nuclide != null)
                {
                    double nuclideDecays = TryGetPrimaryNuclideHistories(Nuclide, out long h) ? Math.Max(0, h) : ExpectedDecays;
                    activeNuclides.Add((Nuclide, nuclideDecays));
                }

                if (activeNuclides.Count == 0)
                    return;

                foreach (var (nuclide, nuclideDecays) in activeNuclides)
                {
                    if (nuclide.TargetLines.Count == 0 && (nuclide.DiscreteLines.Count > 0 || nuclide.CharacteristicPeaks.Count > 0))
                    {
                        nuclide.SynchronizeCollections();
                    }

                    if (nuclide.TargetLines.Count == 0 && nuclide.DiscreteLines.Count == 0)
                    {
                        // Radionuclide does not have known discrete photon emission data
                        continue;
                    }

                    var combinedLines = new List<TargetLine>(nuclide.TargetLines);
                    foreach (var dl in nuclide.DiscreteLines)
                    {
                        if (!combinedLines.Any(tl => Math.Abs(tl.EnergyKeV - dl.EnergyKeV) < 0.05))
                        {
                            combinedLines.Add(new TargetLine(
                                dl.EnergyKeV,
                                dl.Yield * 100.0,
                                isSumPeak: !string.IsNullOrEmpty(dl.Description) && dl.Description.Contains("Sum", StringComparison.OrdinalIgnoreCase),
                                label: dl.Description,
                                isXRay: dl.IsXRay,
                                isAnnihilation: dl.IsAnnihilation));
                        }
                    }

                    foreach (var line in combinedLines)
                    {
                        double e = line.EnergyKeV;
                        if (e <= 0.0) continue;

                        string lbl = line.Label ?? string.Empty;
                        bool isSum = line.IsSumPeak || lbl.Contains("Sum", StringComparison.OrdinalIgnoreCase);
                        bool isXRay = line.IsXRay || TargetLine.DetectXRayLabel(lbl);
                        bool isAnn = line.IsAnnihilation || TargetLine.DetectAnnihilationLine(e, lbl);
                        double yield = line.Intensity > 0.0 ? line.Intensity / 100.0 : 0.0;

                        if (isSum)
                        {
                            otherInterferenceEnergies.Add(e);
                        }
                        else if (isXRay)
                        {
                            xRayEnergies.Add(e);
                        }
                        else if (isAnn)
                        {
                            annihilationEnergies.Add(e);
                            if (Math.Abs(e - 511.0) > 1e-4)
                                annihilationEnergies.Add(511.0);
                        }
                        else if (yield > 0.0)
                        {
                            gammaLines.Add((e, yield, nuclideDecays, lbl, combinedLines.Any(l => l.IsSumPeak)));

                            // Check if label indicates unresolved annihilation overlap (e.g. Tl-208 "510.8 keV (Ann. / γ)")
                            if (lbl.Contains("Ann.", StringComparison.OrdinalIgnoreCase) ||
                                lbl.Contains("Annihilation", StringComparison.OrdinalIgnoreCase))
                            {
                                annihilationEnergies.Add(511.0);
                                annihilationEnergies.Add(e);
                            }

                            // Pair-production threshold (E_gamma > 2 * m_e * c^2 = 1022.0 keV) produces SE, DE, and 511 keV peaks
                            if (e > 1022.0)
                            {
                                escapePeakEnergies.Add((e - 511.0, $"{nuclide.Name} single-escape peak from the {e:F3} keV gamma"));
                                escapePeakEnergies.Add((e - 1022.0, $"{nuclide.Name} double-escape peak from the {e:F3} keV gamma"));
                                annihilationEnergies.Add(511.0);
                            }
                        }
                        else
                        {
                            otherInterferenceEnergies.Add(e);
                        }
                    }
                }
            }

            double eLow = Math.Min(roi.LowerEnergyKeV, roi.UpperEnergyKeV);
            double eHigh = Math.Max(roi.LowerEnergyKeV, roi.UpperEnergyKeV);
            if (eHigh <= eLow)
                return;

            var gammasInRoi = gammaLines.Where(g => g.EnergyKeV >= eLow && g.EnergyKeV <= eHigh).ToList();
            bool hasXRayInRoi = xRayEnergies.Any(e => e >= eLow && e <= eHigh);
            bool hasEscapeInRoi = escapePeakEnergies.Any(e => e.EnergyKeV >= eLow && e.EnergyKeV <= eHigh);
            bool hasAnnihilationInRoi = annihilationEnergies.Any(e => e >= eLow && e <= eHigh);
            bool hasOtherInRoi = otherInterferenceEnergies.Any(e => e >= eLow && e <= eHigh);

            var overlaps = new List<string>();
            foreach (var escape in escapePeakEnergies.Where(e => e.EnergyKeV >= eLow && e.EnergyKeV <= eHigh).Distinct())
                overlaps.Add($"Possible {escape.Description} at {escape.EnergyKeV:F3} keV.");
            foreach (double energy in xRayEnergies.Where(e => e >= eLow && e <= eHigh).Distinct())
                overlaps.Add($"Possible characteristic X-ray contribution at {energy:F3} keV.");
            foreach (double energy in annihilationEnergies.Where(e => e >= eLow && e <= eHigh).Distinct())
                overlaps.Add($"Possible annihilation contribution at {energy:F3} keV.");
            foreach (double energy in otherInterferenceEnergies.Where(e => e >= eLow && e <= eHigh).Distinct())
                overlaps.Add($"Possible sum peak or other emission at {energy:F3} keV.");

            if (gammasInRoi.Count != 1)
            {
                string status = gammasInRoi.Count > 1 ? "Multiple gamma lines" : "No gamma normalization";
                string detail = gammasInRoi.Count > 1
                    ? "Individual efficiency is unavailable: the ROI includes multiple gamma lines (" +
                        string.Join(", ", gammasInRoi.Select(g => $"{g.EnergyKeV:F3} keV")) +
                        "). Their contributions must be separated before assigning a photon denominator."
                    : "No identified full-energy gamma line lies inside this ROI. Net area and CPS remain available.";
                roi.FepeUnavailableReason = detail;
                roi.Efficiency = EfficiencyAssessment.Unavailable(status, detail +
                    (overlaps.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, overlaps) : string.Empty));
                return;
            }

            var gamma = gammasInRoi[0];
            double expectedPhotons = gamma.ExpectedDecays * gamma.Yield;
            if (EmissionMode == SourceEmissionMode.DiscreteLines)
                expectedPhotons = RecordedPhotonsAtEnergy(gamma.EnergyKeV) ?? expectedPhotons;
            if (!double.IsFinite(expectedPhotons) || expectedPhotons <= 0)
            {
                roi.FepeUnavailableReason = "No emitted photons are available to normalize this gamma line.";
                roi.Efficiency = EfficiencyAssessment.Unavailable("No emitted photons", roi.FepeUnavailableReason);
                return;
            }

            bool isolated = overlaps.Count == 0;
            string overlapStatus = hasEscapeInRoi ? "Potential escape overlap" : hasXRayInRoi ? "Potential X-ray overlap"
                : hasAnnihilationInRoi ? "Potential annihilation overlap" : "Potential emission overlap";
            string details = isolated ? "One identified gamma line lies inside the ROI; no known peak overlap was found."
                : string.Join(Environment.NewLine, overlaps) + Environment.NewLine +
                  "This is an apparent efficiency: ROI net counts divided by photons emitted for the identified gamma line. " +
                  "Energy overlap predicts a possible contribution, not a confirmed or quantified interference. No interference correction is applied.";
            roi.Efficiency = new EfficiencyAssessment
            {
                Kind = isolated ? EfficiencyKind.Fepe : EfficiencyKind.Apparent,
                EnergyKeV = gamma.EnergyKeV,
                EmittedPhotons = expectedPhotons,
                Status = isolated ? "No known peak overlap" : overlapStatus,
                Details = details,
                PotentialSumming = gamma.PotentialSumming
            };
            roi.ExpectedPhotonsEmitted = expectedPhotons;
            if (isolated)
            {
                roi.HasIsolatedGammaLine = true;
                roi.FepeUnavailableReason = string.Empty;
                roi.IsolatedGammaEnergyKeV = gamma.EnergyKeV;
                roi.IsolatedGammaYield = gamma.Yield;
                roi.Fepe = Math.Max(0.0, roi.NetCounts / expectedPhotons);
                roi.FepeUncertainty = Math.Max(0.0, roi.NetCountsUncertainty / expectedPhotons);
            }
            else
                roi.FepeUnavailableReason = details;
        }

        public List<RoiRecord> AutoFindPeaks(double sensitivitySigma = 2.0, bool useSmeared = true, int bgWidth = 3)
        {
            var results = new List<RoiRecord>();
            int n = Channels;
            if (n < 20) return results;

            long[] counts = useSmeared ? SmearedCounts : RawCounts;
            long[] searchCounts = (useSmeared && ConvolvedCounts != null && ConvolvedCounts.Length == n)
                ? ConvolvedCounts
                : counts;
            double keVCh = KeVPerChannel;

            // Palette colors for distinct ROI spans
            string[] palette = { "#38BDF8", "#F59E0B", "#10B981", "#A855F7", "#EC4899", "#06B6D4", "#F97316" };

            // 1. Scan spectrum and compute discrete curvature significance
            var candidates = new List<(int Channel, double Significance, double Count, double FwhmCh)>();

            for (int i = 5; i < n - 5; i++)
            {
                double eKeV = i * keVCh;
                if (eKeV < 25.0) continue; // Skip low energy electronic cutoff noise

                double expFwhmKeV = CalculateFwhmKeV(eKeV, CoeffA, CoeffB, CoeffC);
                if (expFwhmKeV <= 0.0) expFwhmKeV = 0.075 * eKeV;
                double fwhmCh = Math.Max(3.0, expFwhmKeV / keVCh);
                int k = Math.Max(2, (int)Math.Round(fwhmCh / 3.0));

                if (i - k < 0 || i + k >= n) continue;

                double c0 = searchCounts[i];
                double cm = searchCounts[i - k];
                double cp = searchCounts[i + k];

                if (c0 < 10) continue; // Skip low statistical fluctuations

                double secondDiff = cm - 2.0 * c0 + cp;
                if (secondDiff >= 0) continue; // Downward curvature only

                double varD = cm + 4.0 * c0 + cp;
                double z = -secondDiff / Math.Sqrt(Math.Max(1.0, varD));

                if (z >= sensitivitySigma)
                {
                    candidates.Add((i, z, c0, fwhmCh));
                }
            }

            if (candidates.Count == 0) return results;

            // 2. Identify local maxima peaks and suppress adjacent duplicates
            var peakCentroids = new List<(int Channel, double FwhmCh, double Significance)>();
            for (int c = 0; c < candidates.Count; c++)
            {
                var curr = candidates[c];
                bool isLocalMax = true;
                if (c > 0 && candidates[c - 1].Channel == curr.Channel - 1 && candidates[c - 1].Significance > curr.Significance)
                    isLocalMax = false;
                if (c < candidates.Count - 1 && candidates[c + 1].Channel == curr.Channel + 1 && candidates[c + 1].Significance > curr.Significance)
                    isLocalMax = false;

                if (isLocalMax)
                {
                    int existingIdx = -1;
                    for (int p = 0; p < peakCentroids.Count; p++)
                    {
                        if (Math.Abs(peakCentroids[p].Channel - curr.Channel) < curr.FwhmCh * 0.75)
                        {
                            existingIdx = p;
                            break;
                        }
                    }

                    if (existingIdx == -1)
                    {
                        peakCentroids.Add((curr.Channel, curr.FwhmCh, curr.Significance));
                    }
                    else if (curr.Significance > peakCentroids[existingIdx].Significance)
                    {
                        peakCentroids[existingIdx] = (curr.Channel, curr.FwhmCh, curr.Significance);
                    }
                }
            }

            // Ensure peaks are processed in ascending energy order
            peakCentroids.Sort((a, b) => a.Channel.CompareTo(b.Channel));

            // 3. For each detected peak, define ROI bounds and compute full metrics
            int roiId = 1;
            foreach (var pc in peakCentroids)
            {
                int ch = pc.Channel;
                double peakEnergy = GetChannelCenterEnergy(ch);
                double actualFwhm = CalculateFwhmKeV(peakEnergy, CoeffA, CoeffB, CoeffC);
                RoiRecord roi;
                if (actualFwhm > 0 && UseFixedPeakWindow(peakEnergy, actualFwhm))
                    roi = CalculateAutomaticRoi(peakEnergy, bgWidth, useSmeared);
                else
                {
                    int halfSpan = Math.Max(3, (int)Math.Round(1.35 * pc.FwhmCh));
                    roi = CalculateRoi(Math.Max(1, ch - halfSpan), Math.Min(n - 2, ch + halfSpan),
                        bgWidth, useSmeared, snapToValleys: true);
                }
                UpdatePeakDetection(roi, useSmeared);
                if (roi.HasDetectedPeak)
                {
                    roi.Id = roiId++;
                    roi.ColorHex = palette[(roi.Id - 1) % palette.Length];

                    roi.Label = DetermineRoiLabel(roi);
                    results.Add(roi);
                }
            }

            return results;
        }

        public List<NuclideDefinition> GetActiveNuclidesForRoiLabeling()
        {
            var list = new List<NuclideDefinition>();
            if (NuclideMixture != null && NuclideMixture.Count > 0)
            {
                foreach (var item in NuclideMixture)
                {
                    if (item.IsEnabled && item.Nuclide != null && !list.Any(x => x.Name == item.Nuclide.Name || x.Id == item.Nuclide.Id))
                    {
                        item.Nuclide.SynchronizeCollections();
                        list.Add(item.Nuclide);
                    }
                }
            }
            else if (Nuclide != null)
            {
                Nuclide.SynchronizeCollections();
                list.Add(Nuclide);
            }

            if (list.Count == 0)
            {
                foreach (var n in RadionuclideLibrary.All)
                {
                    n.SynchronizeCollections();
                    list.Add(n);
                }
            }

            return list;
        }

        public string DetermineRoiLabel(RoiRecord roi)
        {
            var active = GetActiveNuclidesForRoiLabeling();
            return DetermineRoiLabel(roi, EmissionMode, active, DiscreteLines);
        }

        public static string DetermineRoiLabel(
            RoiRecord roi,
            SourceEmissionMode emissionMode,
            IReadOnlyList<NuclideDefinition> activeNuclides,
            IReadOnlyList<DiscreteLineItem>? discreteLines = null)
        {
            if (roi == null) return string.Empty;

            double eLow = Math.Min(roi.LowerEnergyKeV, roi.UpperEnergyKeV);
            double eHigh = Math.Max(roi.LowerEnergyKeV, roi.UpperEnergyKeV);
            double centroid = roi.CentroidEnergyKeV > 0.0 ? roi.CentroidEnergyKeV : (eLow + eHigh) * 0.5;
            string defaultLabel = roi.Id > 0
                ? $"ROI {roi.Id} ({centroid:F1} keV)"
                : $"ROI ({centroid:F1} keV)";

            if (eHigh <= eLow)
                return defaultLabel;

            if (emissionMode == SourceEmissionMode.DiscreteLines)
            {
                var linesInRoi = discreteLines?
                    .Where(dl => dl.SamplingWeight > 0 && dl.EnergyKeV >= (eLow - 0.05) && dl.EnergyKeV <= (eHigh + 0.05))
                    .OrderBy(dl => dl.EnergyKeV)
                    .ToList() ?? new List<DiscreteLineItem>();

                if (linesInRoi.Count > 1)
                {
                    return $"Multi-Peak: {string.Join(", ", linesInRoi.Select(l => $"{l.EnergyKeV:F1}"))} keV";
                }
                else if (linesInRoi.Count == 1)
                {
                    var line = linesInRoi[0];
                    return !string.IsNullOrWhiteSpace(line.Description)
                        ? line.Description
                        : $"{line.EnergyKeV:F1} keV";
                }
                else
                {
                    return defaultLabel;
                }
            }

            // RadioactiveDecay or other modes
            if (activeNuclides == null || activeNuclides.Count == 0)
                return defaultLabel;

            var matchedNuclides = new List<(NuclideDefinition Nuclide, List<double> Lines)>();

            foreach (var nuclide in activeNuclides)
            {
                if (nuclide == null) continue;
                nuclide.SynchronizeCollections();

                var rawLines = new List<double>();
                if (nuclide.TargetLines != null)
                {
                    foreach (var tl in nuclide.TargetLines)
                    {
                        if (tl.EnergyKeV > 0.0)
                            rawLines.Add(tl.EnergyKeV);
                    }
                }
                if (nuclide.DiscreteLines != null)
                {
                    foreach (var dl in nuclide.DiscreteLines)
                    {
                        if (dl.EnergyKeV > 0.0)
                            rawLines.Add(dl.EnergyKeV);
                    }
                }
                if (nuclide.CharacteristicPeaks != null)
                {
                    foreach (var cp in nuclide.CharacteristicPeaks)
                    {
                        if (cp.EnergyKeV > 0.0)
                            rawLines.Add(cp.EnergyKeV);
                    }
                }

                // Deduplicate/cluster lines within 1.0 keV
                var sorted = rawLines.OrderBy(e => e).ToList();
                var unique = new List<double>();
                foreach (var e in sorted)
                {
                    if (unique.Count == 0 || Math.Abs(e - unique.Last()) > 1.0)
                    {
                        unique.Add(e);
                    }
                }

                var inRoi = unique.Where(e => e >= (eLow - 0.05) && e <= (eHigh + 0.05)).OrderBy(e => e).ToList();
                if (inRoi.Count > 0)
                {
                    matchedNuclides.Add((nuclide, inRoi));
                }
            }

            if (matchedNuclides.Count == 0)
            {
                // Case d: Continuum / No Known Lines
                return defaultLabel;
            }
            else if (matchedNuclides.Count == 1)
            {
                var (nuclide, lines) = matchedNuclides[0];
                if (lines.Count == 1)
                {
                    // Case c: Single Photopeak
                    return $"{nuclide.Name} ({lines[0]:F1} keV)";
                }
                else
                {
                    // Case a: Same Nuclide Multi-Peak
                    return $"{nuclide.Name} (Multi-Peak: {string.Join(", ", lines.Select(l => $"{l:F1}"))} keV)";
                }
            }
            else
            {
                // Case b: Multi-Nuclide Interference
                var nuclideNames = matchedNuclides.Select(m => m.Nuclide.Name).Distinct();
                return $"Multi-Nuclide ({string.Join(", ", nuclideNames)})";
            }
        }

        public double GetChannelEnergy(int channel) => channel * KeVPerChannel;

        private double GetChannelCenterEnergy(double channel) => (channel + 0.5) * KeVPerChannel;
    }

    public record SimulationProgress(double Percent, double ElapsedSeconds);

    public readonly struct ChannelHit
    {
        public readonly int RawChannel;
        public readonly int SmearedChannel;

        public ChannelHit(int rawChannel, int smearedChannel)
        {
            RawChannel = rawChannel;
            SmearedChannel = smearedChannel;
        }
    }
}
