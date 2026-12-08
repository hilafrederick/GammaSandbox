#include "SimConfig.hh"
#include <cmath>
#include <cstdlib>
#include <iomanip>
#include <iostream>
#include <sstream>

int main() {
    SimConfig original;
    if (!original.LoadFromJsonString("{\"detector\":{}}")) return 1;
    struct CupField { const char* name; double CoaxialConfig::* member; double value; };
    const CupField fields[] = {
        {"copper_cup_thickness_mm", &CoaxialConfig::copper_cup_thickness_mm, 1.7},
        {"copper_cup_length_mm", &CoaxialConfig::copper_cup_length_mm, 123.0},
        {"copper_cup_bottom_mm", &CoaxialConfig::copper_cup_bottom_mm, 4.5}
    };
    for (const auto& field : fields) {
        SimConfig changed = original;
        const auto json = std::string("{\"detector\":{\"coaxial\":{\"") + field.name + "\":" + std::to_string(field.value) + "}}}";
        if (!changed.LoadFromJsonString(json) || changed.detector.coaxial.*(field.member) != field.value ||
            original.HasSameGeometry(changed) || changed.HasSameGeometry(original)) {
            std::cerr << "Copper-cup JSON/geometry comparison failed: " << field.name << '\n';
            return 1;
        }
        changed.detector.coaxial.*(field.member) = original.detector.coaxial.*(field.member);
        if (!original.HasSameGeometry(changed) || !changed.HasSameGeometry(original)) {
            std::cerr << "Restoring copper-cup dimensions did not restore geometry identity\n";
            return 1;
        }
    }
    std::cout << "Copper-cup JSON parsing and geometry change detection passed\n";

    // Custom environment objects JSON parsing, validation, and cache invalidation checks.
    const std::string allShapesJson = R"({
      "detector": {},
      "environment": {
        "preset": "none",
        "custom_objects": [
          { "id": "obj1", "name": "Cyl", "enabled": true, "shape": "cylinder", "material": "G4_Pb", "radius_mm": 25, "height_mm": 60, "start_phi_deg": 0, "delta_phi_deg": 360, "x_mm": 150, "y_mm": 0, "z_mm": 40, "rot_x_deg": 10, "rot_y_deg": 20, "rot_z_deg": 30 },
          { "id": "obj2", "name": "Tube", "enabled": true, "shape": "tube", "material": "G4_Cu", "inner_radius_mm": 30, "outer_radius_mm": 45, "height_mm": 80, "start_phi_deg": 15, "delta_phi_deg": 270, "x_mm": -160, "y_mm": 20, "z_mm": 50, "rot_x_deg": 25, "rot_y_deg": -15, "rot_z_deg": 40 },
          { "id": "obj3", "name": "Cone", "enabled": true, "shape": "cone", "material": "G4_Sn", "inner_radius_bottom_mm": 10, "outer_radius_bottom_mm": 30, "inner_radius_top_mm": 5, "outer_radius_top_mm": 20, "height_mm": 55, "start_phi_deg": 0, "delta_phi_deg": 360, "x_mm": 0, "y_mm": 180, "z_mm": 30 },
          { "id": "obj4", "name": "Sphere", "enabled": true, "shape": "sphere", "material": "G4_Al", "inner_radius_mm": 12, "outer_radius_mm": 28, "start_phi_deg": 0, "delta_phi_deg": 360, "x_mm": 0, "y_mm": -180, "z_mm": 25 },
          { "id": "obj5", "name": "Box", "enabled": true, "shape": "box", "material": "G4_Fe", "size_x_mm": 40, "size_y_mm": 50, "size_z_mm": 60, "x_mm": 260, "y_mm": 120, "z_mm": -40 },
          { "id": "obj6", "name": "HBox", "enabled": true, "shape": "hollow_box", "material": "G4_W", "outer_size_x_mm": 70, "outer_size_y_mm": 70, "outer_size_z_mm": 90, "wall_thickness_mm": 8, "open_ends": "z_ends", "x_mm": -260, "y_mm": -120, "z_mm": 60 },
          { "id": "obj7", "name": "DisabledBox", "enabled": false, "shape": "box", "material": "G4_Pb", "size_x_mm": 20, "size_y_mm": 20, "size_z_mm": 20, "x_mm": 400, "y_mm": 400, "z_mm": 0 }
        ]
      }
    })";

    SimConfig envCfg;
    std::string parseErr;
    if (!envCfg.LoadFromJsonString(allShapesJson, &parseErr)) {
        std::cerr << "Failed to parse 6 custom objects JSON: " << parseErr << '\n';
        return 1;
    }
    if (envCfg.environment.custom_objects.size() != 7 || envCfg.environment.EnabledCustomObjects().size() != 6) {
        std::cerr << "Unexpected custom_objects counts\n";
        return 1;
    }
    if (!original.LoadFromJsonString("{\"detector\":{},\"environment\":{\"preset\":\"none\"}}") ||
        original.HasSameGeometry(envCfg)) {
        std::cerr << "Adding enabled custom objects must invalidate HasSameGeometry\n";
        return 1;
    }

    // Cosmetic rename/id change & editing a disabled object must NOT invalidate geometry/material cache.
    SimConfig cosmetic = envCfg;
    cosmetic.environment.custom_objects[0].id = "renamed_id";
    cosmetic.environment.custom_objects[0].name = "Renamed";
    cosmetic.environment.custom_objects[6].size_x_mm = 99.0;
    if (!envCfg.HasSameGeometry(cosmetic) || !envCfg.HasSameMaterials(cosmetic)) {
        std::cerr << "Cosmetic or disabled custom object changes must not invalidate geometry/materials\n";
        return 1;
    }

    // Mutating transform, dimension, enabled state, or material must invalidate geometry (+ material where applicable).
    SimConfig moved = envCfg;
    moved.environment.custom_objects[1].rot_z_deg += 5.0;
    if (envCfg.HasSameGeometry(moved) || !envCfg.HasSameMaterials(moved)) {
        std::cerr << "Rotating custom object must invalidate HasSameGeometry without invalidating HasSameMaterials\n";
        return 1;
    }

    SimConfig recoloredMat = envCfg;
    recoloredMat.environment.custom_objects[1].material = "G4_Pb";
    if (envCfg.HasSameGeometry(recoloredMat) || envCfg.HasSameMaterials(recoloredMat)) {
        std::cerr << "Changing enabled custom object material must invalidate HasSameGeometry and HasSameMaterials\n";
        return 1;
    }

    SimConfig toggled = envCfg;
    toggled.environment.custom_objects[6].enabled = true;
    if (envCfg.HasSameGeometry(toggled) || envCfg.HasSameMaterials(toggled)) {
        std::cerr << "Enabling disabled custom object must invalidate HasSameGeometry and HasSameMaterials\n";
        return 1;
    }

    const char* invalidPayloads[] = {
        R"({"detector":{},"environment":{"custom_objects":"not_array"}})",
        R"({"detector":{},"environment":{"custom_objects":[{"shape":"tube","material":"G4_Pb","inner_radius_mm":20,"outer_radius_mm":10,"height_mm":50}]}})",
        R"({"detector":{},"environment":{"custom_objects":[{"shape":"hollow_box","material":"G4_Pb","outer_size_x_mm":20,"outer_size_y_mm":20,"outer_size_z_mm":20,"wall_thickness_mm":12,"open_ends":"none"}]}})",
        R"({"detector":{},"environment":{"custom_objects":[{"shape":"hollow_box","material":"G4_Pb","outer_size_x_mm":40,"outer_size_y_mm":40,"outer_size_z_mm":40,"wall_thickness_mm":5,"open_ends":"x_ends"}]}})",
        R"({"detector":{},"environment":{"custom_objects":[{"shape":"cylinder","material":"","radius_mm":10,"height_mm":10}]}})"
    };
    for (const char* bad : invalidPayloads) {
        SimConfig badCfg;
        std::string err;
        if (badCfg.LoadFromJsonString(bad, &err) || err.empty()) {
            std::cerr << "Invalid custom_objects payload should have been rejected: " << bad << '\n';
            return 1;
        }
    }
    std::cout << "Custom environment objects JSON parsing and cache invalidation passed\n";

    // Bug Cluster #4 config, validation, optical window zero/material, and coaxial bore-tip clearance checks.
    auto expectInvalid = [](const std::string& jsonStr, const char* label) {
        SimConfig c;
        std::string err;
        if (c.LoadFromJsonString(jsonStr, &err)) {
            std::cerr << "Expected validation failure for " << label << '\n';
            std::exit(1);
        }
    };

    // Valid bulletized coaxial (pin length 32.0 < 32.4539 mm maxPinLength) must load cleanly.
    SimConfig validCoax;
    if (!validCoax.LoadFromJsonString(R"({"detector":{"topology":"coaxial","radius_mm":29.5,"length_mm":46.6,"coaxial":{"core_radius_mm":4.35,"core_depth_mm":32.6,"outer_dead_layer_mm":1.3,"inner_dead_layer_mm":0.3,"bullet_radius_mm":8.0,"bore_tip_radius_mm":5.0,"contact_pin_radius_mm":1.2,"contact_pin_length_mm":32.0}}})")) {
        std::cerr << "Valid bulletized coaxial config rejected\n";
        return 1;
    }

    // Old overlapping pin length (32.6) and exact boundary must be rejected.
    expectInvalid(R"({"detector":{"topology":"coaxial","radius_mm":29.5,"length_mm":46.6,"coaxial":{"core_radius_mm":4.35,"core_depth_mm":32.6,"outer_dead_layer_mm":1.3,"inner_dead_layer_mm":0.3,"bullet_radius_mm":8.0,"bore_tip_radius_mm":5.0,"contact_pin_radius_mm":1.2,"contact_pin_length_mm":32.6}}})", "rounded bore-tip pin overlap (32.6 mm)");
    const double exactBoundary = validCoax.detector.MaxContactPinLengthMm(1.2);
    {
        DetectorConfig boundaryCfg = validCoax.detector;
        boundaryCfg.coaxial.contact_pin_length_mm = exactBoundary;
        bool threw = false;
        try { boundaryCfg.Validate(); } catch (const std::invalid_argument&) { threw = true; }
        if (!threw) {
            std::cerr << "Expected direct Validate() failure for exact boundary pin length\n";
            return 1;
        }
    }
    {
        std::ostringstream oss;
        oss << std::setprecision(17) << exactBoundary;
        expectInvalid(std::string(R"({"detector":{"topology":"coaxial","radius_mm":29.5,"length_mm":46.6,"coaxial":{"core_radius_mm":4.35,"core_depth_mm":32.6,"outer_dead_layer_mm":1.3,"inner_dead_layer_mm":0.3,"bullet_radius_mm":8.0,"bore_tip_radius_mm":5.0,"contact_pin_radius_mm":1.2,"contact_pin_length_mm":)") + oss.str() + "}}}", "zero axial bore-tip clearance");
    }
    // core_depth + inner_dead_layer >= length_mm must be rejected.
    expectInvalid(R"({"detector":{"topology":"coaxial","radius_mm":29.5,"length_mm":46.6,"coaxial":{"core_radius_mm":4.35,"core_depth_mm":46.4,"inner_dead_layer_mm":0.3,"bore_tip_radius_mm":5.0,"contact_pin_radius_mm":1.2,"contact_pin_length_mm":20.0}}})", "core depth + inner dead layer >= crystal length");
    // Bore shallower than spherical cap height must be rejected.
    expectInvalid(R"({"detector":{"topology":"coaxial","radius_mm":29.5,"length_mm":46.6,"coaxial":{"core_radius_mm":4.35,"core_depth_mm":2.0,"inner_dead_layer_mm":0.3,"bore_tip_radius_mm":5.0,"contact_pin_radius_mm":1.2,"contact_pin_length_mm":1.0}}})", "bore depth <= spherical cap height");

    // Optical window: omitted -> 3.0 default; legacy light_guide -> synced; explicit 0 -> stays 0.0; material affects HasSameMaterials.
    SimConfig legacyDefault;
    if (!legacyDefault.LoadFromJsonString(R"({"detector":{"topology":"solid_cylinder"}})") ||
        std::abs(legacyDefault.detector.scintillator.optical_window_thickness_mm - 3.0) > 1e-9 ||
        legacyDefault.detector.scintillator.optical_window_material != "G4_SILICON_DIOXIDE") {
        std::cerr << "Unspecified optical window defaults broken\n";
        return 1;
    }
    SimConfig legacyLg;
    if (!legacyLg.LoadFromJsonString(R"({"detector":{"topology":"solid_cylinder","light_guide_thickness_mm":5.5}})") ||
        std::abs(legacyLg.detector.scintillator.optical_window_thickness_mm - 5.5) > 1e-9) {
        std::cerr << "Legacy light_guide_thickness_mm fallback failed\n";
        return 1;
    }
    SimConfig optZero;
    if (!optZero.LoadFromJsonString(R"({"detector":{"topology":"solid_cylinder","scintillator":{"optical_window_thickness_mm":0.0,"optical_window_material":"G4_Pyrex_Glass"}}})") ||
        std::abs(optZero.detector.scintillator.optical_window_thickness_mm - 0.0) > 1e-9 ||
        optZero.detector.scintillator.optical_window_material != "G4_Pyrex_Glass") {
        std::cerr << "Explicit zero optical window failed to preserve 0\n";
        return 1;
    }
    if (legacyDefault.HasSameMaterials(optZero) || legacyDefault.HasSameGeometry(optZero)) {
        std::cerr << "Changing optical_window_material must invalidate HasSameMaterials and HasSameGeometry\n";
        return 1;
    }
    DetectorConfig cupCfg;
    cupCfg.coaxial.copper_cup_thickness_mm = 0.0;
    if (std::abs(cupCfg.EffectiveCopperCupThicknessMm() - 0.8) > 1e-9) {
        std::cerr << "Default fallback cup thickness mismatch\n";
        return 1;
    }
    cupCfg.coaxial.copper_cup_thickness_mm = 2.4;
    if (std::abs(cupCfg.EffectiveCopperCupThicknessMm() - 2.4) > 1e-9) {
        std::cerr << "Explicit cup thickness helper mismatch\n";
        return 1;
    }
    std::cout << "Bug Cluster #4 config, validation, optical window, and coaxial bore-tip tests passed\n";
}
