using System;
using System.Linq;
using System.Text.Json;
using GammaSandbox.Models;
using GammaSandbox.Services;

namespace GammaSandbox.Scene;

/// <summary>Encodes a Stage 01 snapshot and matching worker geometry inputs for the standalone helper.</summary>
public static class GeometryExportRequest
{
    public static byte[] Serialize(
        SimulationConfig config, SceneRevisionId revision, Guid requestId, MeshDetailPolicy tessellation)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(tessellation);
        if (requestId == Guid.Empty)
            throw new ArgumentException("An export request needs a unique ID.", nameof(requestId));
        tessellation.Validate();
        if (tessellation.RotationSteps > 192)
            throw new ArgumentOutOfRangeException(nameof(tessellation), "Exporter schema 1 supports at most 192 rotation steps.");

        var request = SceneSnapshotAdapter.CreateGeometryRequest(config, revision.Scope, revision);
        return Serialize(config, request, requestId, tessellation);
    }

    internal static byte[] Serialize(
        SimulationConfig config, GeometryRequest request, Guid requestId, MeshDetailPolicy tessellation)
    {
        tessellation.Validate();
        if (tessellation.RotationSteps > 192)
            throw new ArgumentOutOfRangeException(nameof(tessellation), "Exporter schema 1 supports at most 192 rotation steps.");
        if (!request.IsValid)
            throw new ArgumentException(string.Join(", ", request.ValidationIssues), nameof(config));

        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = request.SchemaVersion,
            canonicalSchemaVersion = request.Digest.CanonicalSchemaVersion,
            requestId = requestId.ToString("N"),
            requestDigest = request.Digest.Value,
            tessellation = new
            {
                profileName = tessellation.ProfileName,
                rotationSteps = tessellation.RotationSteps,
                chordToleranceMm = tessellation.ChordToleranceMm,
                includeBoundaryEdges = tessellation.IncludeBoundaryEdges
            },
            geometry = new
            {
                detector = Geant4SimulationService.DetectorPayload(config),
                source = SourcePayload(config),
                environment = Geant4SimulationService.BuildEnvironmentPayload(config),
                custom_materials = config.CustomMaterials?.Select(material => new
                {
                    id = material.Id,
                    name = material.Name,
                    density_g_cm3 = material.DensityGcm3,
                    category = material.Category,
                    elements = material.Elements.Select(element => new
                    {
                        symbol = element.ElementSymbol,
                        mass_fraction = element.MassFractionPercent / 100.0
                    })
                }).ToArray() ?? []
            }
        });
    }

    private static object SourcePayload(SimulationConfig config) => new
    {
        geometry = config.SourceGeometry,
        in_well = config.SourceInWell,
        disk_radius_mm = config.SourceDiskRadiusMm,
        standoff_distance_mm = config.StandoffDistanceMm,
        x_mm = config.SourceXMm,
        y_mm = config.SourceYMm,
        z_mm = config.SourceZMm,
        theta_deg = config.SourceTiltThetaDeg,
        phi_deg = config.SourceAzimuthPhiDeg,
        matrix = new
        {
            material = config.Matrix.Material,
            density_g_cm3 = config.Matrix.DensityGcm3,
            fill_height_mm = config.Matrix.FillHeightMm,
            container_wall_mm = config.Matrix.ContainerWallMm,
            container_wall_material = config.Matrix.ContainerWallMaterial
        },
        encapsulation = config.Encapsulation is { } enc ? new
        {
            enabled = enc.Enabled,
            preset = enc.Preset,
            inverted = enc.Inverted,
            body_material = enc.BodyMaterial,
            body_diameter_mm = enc.BodyDiameterMm,
            body_thickness_mm = enc.BodyThicknessMm,
            well_diameter_mm = enc.WellDiameterMm,
            window_thickness_mm = enc.WindowThicknessMm,
            window_material = enc.WindowMaterial,
            plug_material = enc.PlugMaterial,
            active_diameter_mm = enc.ActiveDiameterMm,
            active_thickness_mm = enc.ActiveThicknessMm,
            backing_material = enc.BackingMaterial,
            backing_thickness_mm = enc.BackingThicknessMm,
            foil_layers = enc.FoilLayers,
            active_plane_from_front_mm = enc.ActivePlaneFromFrontMm
        } : null,
        vial = new
        {
            outer_radius_mm = config.Vial.OuterRadiusMm,
            height_mm = config.Vial.HeightMm
        },
        marinelli = new
        {
            outer_radius_mm = config.Marinelli.OuterRadiusMm,
            total_height_mm = config.Marinelli.TotalHeightMm,
            well_depth_mm = config.Marinelli.WellDepthMm,
            annular_gap_mm = config.Marinelli.AnnularGapMm
        }
    };
}
