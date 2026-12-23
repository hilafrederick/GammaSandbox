#pragma once

#include "DetectorConstruction.hh"
#include "G4SystemOfUnits.hh"

struct DiskSourcePlacement {
    double baseZ;
    double bodyThickness = 0;
    double radius = 0;
    double depth = 0;
    double activeZ = 0;
    bool planarFoil = false;
};

// Generator-side dimensions before vertex sampling. The source may have no solid.
inline DiskSourcePlacement ResolveDiskSourcePlacement(const DetectorConstruction* detector,
                                                      const SourceConfig& source, double fallbackRadius) {
    const double standoff = source.standoff_distance_mm >= 0 ? source.standoff_distance_mm * mm : 1.0 * mm;
    DiskSourcePlacement result{};
    result.baseZ = detector ? detector->GetSourceZPosition(standoff, source.in_well)
                            : 38.9 * mm + standoff + source.z_mm * mm;
    if (!source.encapsulation.enabled) {
        result.radius = detector ? detector->GetSourceMaxRadius(source.in_well) : fallbackRadius;
        return result;
    }
    const auto& enc = source.encapsulation;
    const double rBody = std::max(1.0 * mm, (enc.body_diameter_mm / 2.0) * mm);
    const double rWell = std::max(0.5 * mm, std::min(rBody - 0.2 * mm, (enc.well_diameter_mm / 2.0) * mm));
    result.radius = std::max(0.2 * mm, std::min(rWell - 0.1 * mm, (enc.active_diameter_mm / 2.0) * mm));
    const double window = std::max(0.0, enc.window_thickness_mm * mm);
    result.depth = std::max(0.01 * mm, enc.active_thickness_mm * mm);
    const double backing = std::max(0.0, enc.backing_thickness_mm * mm);
    result.bodyThickness = std::max(0.5 * mm, enc.body_thickness_mm * mm);
    if (window + result.depth + backing > result.bodyThickness)
        result.bodyThickness = window + result.depth + backing + 0.1 * mm;
    result.planarFoil = !enc.foil_layers.empty();
    if (result.planarFoil) {
        result.bodyThickness = enc.FoilThicknessMm() * mm;
        result.radius = enc.active_diameter_mm * mm / 2;
        result.depth = 0;
        result.activeZ = -result.bodyThickness / 2 + enc.active_plane_from_front_mm * mm;
    } else result.activeZ = -result.bodyThickness / 2.0 + window + result.depth / 2.0;
    return result;
}

inline G4RotationMatrix SourceRotation(const SourceConfig& source, bool inverted) {
    G4RotationMatrix rotation;
    if (inverted) rotation.rotateY(180.0 * deg);
    if (std::abs(source.theta_deg) > 1e-4 || std::abs(source.phi_deg) > 1e-4) {
        rotation.rotateY(source.theta_deg * deg);
        rotation.rotateZ(source.phi_deg * deg);
    }
    return rotation;
}
