#include "DetectorConstruction.hh"
#include "G4Box.hh"
#include "G4Cons.hh"
#include "G4GeometryManager.hh"
#include "G4LogicalVolume.hh"
#include "G4LogicalVolumeStore.hh"
#include "G4Material.hh"
#include "G4PhysicalVolumeStore.hh"
#include "G4SolidStore.hh"
#include "G4Sphere.hh"
#include "G4SubtractionSolid.hh"
#include "G4SystemOfUnits.hh"
#include "G4Tubs.hh"
#include "geomdefs.hh"
#include <cmath>
#include <iostream>
#include <stdexcept>
#include <string>

SimConfig g_ActiveSimConfig;
std::atomic<uint64_t> g_ConfigEpoch{0};

static void Require(bool condition, const std::string& message) {
    if (!condition) {
        throw std::runtime_error(message);
    }
}

static void CleanStores() {
    G4GeometryManager::GetInstance()->OpenGeometry();
    G4PhysicalVolumeStore::GetInstance()->Clean();
    G4LogicalVolumeStore::GetInstance()->Clean();
    G4SolidStore::GetInstance()->Clean();
}

int main() {
    try {
        const std::string json = R"({
          "detector": { "topology": "solid_cylinder", "radius_mm": 25.4, "length_mm": 50.8 },
          "custom_materials": [
            {
              "id": "custom_w_cu_alloy",
              "name": "W-Cu Shield Alloy",
              "density_g_cm3": 14.5,
              "category": "Shielding",
              "elements": [
                { "symbol": "W", "mass_fraction": 0.75 },
                { "symbol": "Cu", "mass_fraction": 0.25 }
              ]
            }
          ],
          "environment": {
            "preset": "none",
            "custom_objects": [
              {
                "id": "obj_cyl", "name": "Pb Cylinder", "enabled": true,
                "shape": "cylinder", "material": "G4_Pb",
                "radius_mm": 25.0, "height_mm": 60.0, "start_phi_deg": 0.0, "delta_phi_deg": 360.0,
                "x_mm": 200.0, "y_mm": 0.0, "z_mm": 30.0,
                "rot_x_deg": 0.0, "rot_y_deg": 0.0, "rot_z_deg": 0.0
              },
              {
                "id": "obj_tube", "name": "Alloy Tube", "enabled": true,
                "shape": "tube", "material": "custom_w_cu_alloy",
                "inner_radius_mm": 20.0, "outer_radius_mm": 35.0, "height_mm": 70.0,
                "start_phi_deg": 10.0, "delta_phi_deg": 280.0,
                "x_mm": -220.0, "y_mm": 40.0, "z_mm": 60.0,
                "rot_x_deg": 25.0, "rot_y_deg": -15.0, "rot_z_deg": 40.0
              },
              {
                "id": "obj_cone", "name": "Cu Cone", "enabled": true,
                "shape": "cone", "material": "G4_Cu",
                "inner_radius_bottom_mm": 10.0, "outer_radius_bottom_mm": 35.0,
                "inner_radius_top_mm": 5.0, "outer_radius_top_mm": 20.0, "height_mm": 50.0,
                "start_phi_deg": 0.0, "delta_phi_deg": 360.0,
                "x_mm": 0.0, "y_mm": 250.0, "z_mm": 45.0,
                "rot_x_deg": 0.0, "rot_y_deg": 0.0, "rot_z_deg": 0.0
              },
              {
                "id": "obj_sphere", "name": "Al Shell", "enabled": true,
                "shape": "sphere", "material": "G4_Al",
                "inner_radius_mm": 15.0, "outer_radius_mm": 30.0,
                "start_phi_deg": 0.0, "delta_phi_deg": 360.0,
                "x_mm": 0.0, "y_mm": -250.0, "z_mm": 20.0,
                "rot_x_deg": 0.0, "rot_y_deg": 0.0, "rot_z_deg": 0.0
              },
              {
                "id": "obj_box", "name": "Steel Block", "enabled": true,
                "shape": "box", "material": "StainlessSteel",
                "size_x_mm": 40.0, "size_y_mm": 55.0, "size_z_mm": 65.0,
                "x_mm": 350.0, "y_mm": 180.0, "z_mm": -40.0,
                "rot_x_deg": 10.0, "rot_y_deg": 20.0, "rot_z_deg": 30.0
              },
              {
                "id": "obj_hbox_open", "name": "Open Collar", "enabled": true,
                "shape": "hollow_box", "material": "G4_Sn",
                "outer_size_x_mm": 80.0, "outer_size_y_mm": 90.0, "outer_size_z_mm": 100.0,
                "wall_thickness_mm": 8.0, "open_ends": "z_ends",
                "x_mm": -380.0, "y_mm": -180.0, "z_mm": 75.0,
                "rot_x_deg": 0.0, "rot_y_deg": 0.0, "rot_z_deg": 0.0
              },
              {
                "id": "obj_hbox_closed", "name": "Closed Vault", "enabled": true,
                "shape": "hollow_box", "material": "G4_W",
                "outer_size_x_mm": 90.0, "outer_size_y_mm": 90.0, "outer_size_z_mm": 90.0,
                "wall_thickness_mm": 10.0, "open_ends": "none",
                "x_mm": 0.0, "y_mm": 0.0, "z_mm": 7500.0,
                "rot_x_deg": 0.0, "rot_y_deg": 0.0, "rot_z_deg": 0.0
              },
              {
                "id": "obj_disabled", "name": "Disabled Overlap", "enabled": false,
                "shape": "box", "material": "G4_Pb",
                "size_x_mm": 500.0, "size_y_mm": 500.0, "size_z_mm": 500.0,
                "x_mm": 0.0, "y_mm": 0.0, "z_mm": 0.0
              }
            ]
          }
        })";

        SimConfig cfg;
        std::string parseErr;
        Require(cfg.LoadFromJsonString(json, &parseErr), "LoadFromJsonString failed: " + parseErr);

        CleanStores();
        DetectorConstruction detector(cfg.detector, cfg.source, cfg.environment, cfg.custom_materials);
        detector.Construct();

        auto store = G4PhysicalVolumeStore::GetInstance();
        auto worldPv = store->GetVolume("World_Phys", false);
        Require(worldPv != nullptr, "World_Phys missing");
        auto worldBox = dynamic_cast<G4Box*>(worldPv->GetLogicalVolume()->GetSolid());
        Require(worldBox != nullptr && worldBox->GetZHalfLength() >= 8000.0 * mm,
                "World half-extent must dynamically expand to enclose z=7500mm custom object");

        // Disabled overlapping box must NOT be constructed.
        Require(store->GetVolume("CustomEnv_7_obj_disabled_Phys", false) == nullptr,
                "Disabled custom object should not be placed in Geant4 world");

        const char* expectedNames[] = {
            "CustomEnv_0_obj_cyl_Phys",
            "CustomEnv_1_obj_tube_Phys",
            "CustomEnv_2_obj_cone_Phys",
            "CustomEnv_3_obj_sphere_Phys",
            "CustomEnv_4_obj_box_Phys",
            "CustomEnv_5_obj_hbox_open_Phys",
            "CustomEnv_6_obj_hbox_closed_Phys"
        };
        for (const char* name : expectedNames) {
            Require(store->GetVolume(name, false) != nullptr, std::string("Missing physical volume: ") + name);
        }

        for (auto pv : *store) {
            Require(!pv->CheckOverlaps(2000, 0.0, false, 10),
                    "Geometry overlap detected in volume: " + pv->GetName());
        }

        // Verify custom alloy binding and Z-Y-X Euler matrix on rotated tube.
        auto tubePv = store->GetVolume("CustomEnv_1_obj_tube_Phys", false);
        Require(tubePv->GetLogicalVolume()->GetMaterial()->GetName() == "custom_w_cu_alloy" ||
                tubePv->GetLogicalVolume()->GetMaterial()->GetName() == "W-Cu Shield Alloy",
                "Tube custom material mismatch");
        G4RotationMatrix expectedRot;
        expectedRot.rotateX(25.0 * deg);
        expectedRot.rotateY(-15.0 * deg);
        expectedRot.rotateZ(40.0 * deg);
        const G4ThreeVector probe(1.0, 2.0, 3.0);
        const G4ThreeVector diff = (tubePv->GetObjectRotationValue() * probe) - (expectedRot * probe);
        Require(diff.mag() < 1e-9, "Active intrinsic Z-Y-X rotation parity mismatch on tube volume");

        // Verify open vs closed hollow_box Z-end cap behavior.
        auto openSol = tubePv ? store->GetVolume("CustomEnv_5_obj_hbox_open_Phys", false)->GetLogicalVolume()->GetSolid() : nullptr;
        auto closedSol = store->GetVolume("CustomEnv_6_obj_hbox_closed_Phys", false)->GetLogicalVolume()->GetSolid();
        Require(openSol && openSol->Inside(G4ThreeVector(0.0, 0.0, 48.0 * mm)) == kOutside,
                "Open z_ends hollow_box must be hollow on Z ends");
        Require(closedSol && closedSol->Inside(G4ThreeVector(0.0, 0.0, 42.0 * mm)) == kInside,
                "Closed hollow_box must have solid walls on Z ends");

        // Verify unknown material throws instead of silently substituting fallback.
        SimConfig badMatCfg = cfg;
        badMatCfg.environment.custom_objects[0].material = "G4_DOES_NOT_EXIST";
        CleanStores();
        bool threw = false;
        try {
            DetectorConstruction badDet(badMatCfg.detector, badMatCfg.source, badMatCfg.environment, badMatCfg.custom_materials);
            badDet.Construct();
        } catch (const std::invalid_argument&) {
            threw = true;
        }
        Require(threw, "Unresolved custom object material must throw std::invalid_argument");

        CleanStores();

        // Bug Cluster #4: Coaxial cryostat shell material vs entrance window, bore-tip pin overlap check,
        // coaxial Marinelli copper_cup_thickness_mm bounds, optical window 0 thickness + material in solid & well topologies.
        auto checkAllNoOverlaps = [&](const std::string& label) {
            auto* st = G4PhysicalVolumeStore::GetInstance();
            for (auto pv : *st) {
                Require(!pv->CheckOverlaps(2000, 0.0, false, 10),
                        "Geometry overlap in [" + label + "] volume: " + pv->GetName());
            }
        };

        // 1. Coaxial cryostat mantle/rear must be G4_Al while front window uses winMat (G4_GRAPHITE / G4_Be), with 0 overlaps on bulletized HPGe.
        for (const char* winMatId : {"G4_GRAPHITE", "G4_Be"}) {
            SimConfig coaxCfg;
            std::string coaxErr;
            const std::string coaxJson = std::string(R"json({
              "detector": {
                "topology": "coaxial",
                "material": "G4_Ge",
                "density_g_cm3": 5.323,
                "radius_mm": 29.5,
                "length_mm": 46.6,
                "casing_thickness_mm": 1.6,
                "window_thickness_mm": 0.9,
                "window_material": ")json") + winMatId + R"json(",
                "coaxial": {
                  "core_radius_mm": 4.35, "core_depth_mm": 32.6,
                  "outer_dead_layer_mm": 1.3, "inner_dead_layer_mm": 0.3,
                  "bullet_radius_mm": 8.0, "bore_tip_radius_mm": 5.0,
                  "contact_pin_radius_mm": 1.2, "contact_pin_length_mm": 32.0,
                  "copper_cup_thickness_mm": 2.5, "copper_cup_length_mm": 105.0, "copper_cup_bottom_mm": 3.0
                }
              },
              "source": { "geometry": "marinelli", "standoff_distance_mm": 2.0, "marinelli": { "outer_radius_mm": 65.0, "well_depth_mm": 60.0, "total_height_mm": 110.0, "annular_gap_mm": 2.0 } },
              "environment": { "shield_enclosure": "lead_castle", "preset": "lead_shield", "atmosphere": "air", "lead_thickness_mm": 50.0, "cavity_radius_mm": 45.0, "cavity_height_mm": 150.0 }
            })json";
            Require(coaxCfg.LoadFromJsonString(coaxJson, &coaxErr), "Coax Marinelli JSON load failed: " + coaxErr);
            CleanStores();
            DetectorConstruction coaxDet(coaxCfg.detector, coaxCfg.source, coaxCfg.environment, coaxCfg.custom_materials);
            coaxDet.Construct();
            auto* pvStore = G4PhysicalVolumeStore::GetInstance();
            auto* cryoMantle = pvStore->GetVolume("CryoMantle_Phys", false);
            auto* cryoRear = pvStore->GetVolume("CryoRear_Phys", false);
            auto* cryoFront = pvStore->GetVolume("CryoFront_Phys", false);
            auto* marInner = pvStore->GetVolume("MarInnerWall_Phys", false);
            Require(cryoMantle && cryoRear && cryoFront && marInner, "Missing coaxial/Marinelli physical volumes");
            Require(cryoMantle->GetLogicalVolume()->GetMaterial()->GetName() == "G4_Al", "CryoMantle must use G4_Al");
            Require(cryoRear->GetLogicalVolume()->GetMaterial()->GetName() == "G4_Al", "CryoRear must use G4_Al");
            Require(cryoFront->GetLogicalVolume()->GetMaterial()->GetName() == std::string(winMatId), "CryoFront must use window_material");
            auto* envTubs = dynamic_cast<G4Tubs*>(coaxDet.GetEnvelopeVolume()->GetSolid());
            auto* marTubs = dynamic_cast<G4Tubs*>(marInner->GetLogicalVolume()->GetSolid());
            const double expectedOuterR = (29.5 + 1.3 + 2.5 + 6.2 + 1.6) * mm; // rCrystal + ODL + custom cup 2.5 + vac gap 6.2 + casing 1.6 = 41.1 mm
            Require(envTubs && std::abs(envTubs->GetOuterRadius() - expectedOuterR) < 1e-4 * mm, "Coaxial outer cryostat radius mismatch");
            Require(marTubs && std::abs(marTubs->GetInnerRadius() - (expectedOuterR + 2.0 * mm)) < 1e-4 * mm, "Marinelli inner radius ignored custom copper_cup_thickness_mm");
            checkAllNoOverlaps(std::string("coaxial_") + winMatId);
        }

        // 1b. ComputeEnvironmentBounds must also honor custom copper_cup_thickness_mm in shield cavity sizing.
        {
            SimConfig boundsCfg;
            std::string bErr;
            const std::string boundsJson = R"json({
              "detector": {
                "topology": "coaxial", "material": "G4_Ge", "density_g_cm3": 5.323,
                "radius_mm": 29.5, "length_mm": 46.6, "casing_thickness_mm": 1.6, "window_thickness_mm": 0.9, "window_material": "G4_GRAPHITE",
                "coaxial": { "core_radius_mm": 4.35, "core_depth_mm": 32.6, "outer_dead_layer_mm": 1.3, "inner_dead_layer_mm": 0.3, "bullet_radius_mm": 8.0, "bore_tip_radius_mm": 5.0, "contact_pin_radius_mm": 1.2, "contact_pin_length_mm": 32.0, "copper_cup_thickness_mm": 2.5 }
              },
              "source": { "geometry": "point_disk", "standoff_distance_mm": 5.0 },
              "environment": { "shield_enclosure": "lead_castle", "preset": "lead_shield", "atmosphere": "air", "lead_thickness_mm": 50.0, "copper_thickness_mm": 0.0, "tin_thickness_mm": 0.0, "cavity_radius_mm": 30.0, "cavity_height_mm": 100.0 }
            })json";
            Require(boundsCfg.LoadFromJsonString(boundsJson, &bErr), "Coax shield bounds JSON failed: " + bErr);
            CleanStores();
            DetectorConstruction bDet(boundsCfg.detector, boundsCfg.source, boundsCfg.environment, boundsCfg.custom_materials);
            bDet.Construct();
            auto* pbBarrel = G4PhysicalVolumeStore::GetInstance()->GetVolume("LeadShield_Barrel_Phys", false);
            auto* pbTubs = pbBarrel ? dynamic_cast<G4Tubs*>(pbBarrel->GetLogicalVolume()->GetSolid()) : nullptr;
            const double expectedOuterR = (29.5 + 1.3 + 2.5 + 6.2 + 1.6) * mm;
            Require(pbTubs && std::abs(pbTubs->GetInnerRadius() - (expectedOuterR + 1.0 * mm)) < 1e-4 * mm, "Shield cavity radius ignored custom copper_cup_thickness_mm");
            checkAllNoOverlaps("coaxial_shield_bounds");
        }

        // 2. Scintillator optical_window_thickness_mm = 0 in BOTH solid_cylinder and well_type: LightGuide omitted cleanly, PMT flush, zero overlaps.
        for (const char* topo : {"solid_cylinder", "well_type"}) {
            SimConfig zeroWinCfg;
            std::string zErr;
            const std::string zeroJson = std::string(R"json({
              "detector": {
                "topology": ")json") + topo + R"json(",
                "material": "G4_SODIUM_IODIDE",
                "radius_mm": 38.1, "length_mm": 76.2,
                "reflector_thickness_mm": 0.5, "casing_thickness_mm": 0.8, "window_thickness_mm": 0.8,
                "well": { "radius_mm": 8.5, "depth_mm": 39.0, "liner_thickness_mm": 0.5, "liner_material": "G4_Al" },
                "scintillator": { "optical_window_thickness_mm": 0.0, "optical_window_material": "G4_Pyrex_Glass", "enable_pmt_backscatter": true, "pmt_length_mm": 20.0, "pmt_density_g_cm3": 0.6 }
              }
            })json";
            Require(zeroWinCfg.LoadFromJsonString(zeroJson, &zErr), "Zero optical window JSON load failed: " + zErr);
            CleanStores();
            DetectorConstruction detZero(zeroWinCfg.detector, zeroWinCfg.source, zeroWinCfg.environment, zeroWinCfg.custom_materials);
            detZero.Construct();
            auto* st = G4PhysicalVolumeStore::GetInstance();
            Require(st->GetVolume("LightGuide_Phys", false) == nullptr, std::string(topo) + " optical_window_thickness_mm=0 must omit LightGuide_Phys");
            auto* crys = st->GetVolume("Crystal_Phys", false);
            auto* pmt = st->GetVolume("PMTDynode_Phys", false);
            Require(crys && pmt, "Crystal_Phys and PMTDynode_Phys must exist when PMT backscatter is enabled");
            const double crysBot = crys->GetTranslation().z() - (76.2 * mm) / 2.0;
            const double pmtTop = pmt->GetTranslation().z() + (20.0 * mm) / 2.0;
            Require(std::abs(crysBot - pmtTop) < 1e-4 * mm, std::string(topo) + " PMTDynode_Phys must sit flush against Crystal_Phys when optical_window_thickness_mm=0");
            checkAllNoOverlaps(std::string(topo) + "_optwin0");
        }

        // 3. Explicit optical_window_material resolution (G4_SILICON_DIOXIDE, G4_PLEXIGLASS, and custom optical material) in solid_cylinder and well_type.
        for (const char* topo : {"solid_cylinder", "well_type"}) {
            for (const char* optMat : {"G4_SILICON_DIOXIDE", "G4_PLEXIGLASS", "custom_opt_quartz"}) {
                SimConfig matCfg;
                std::string mErr;
                const std::string matJson = std::string(R"json({
                  "custom_materials": [
                    { "id": "custom_opt_quartz", "name": "Synthetic Quartz", "density_g_cm3": 2.21, "category": "Optical", "elements": [ { "symbol": "Si", "mass_fraction": 0.4674 }, { "symbol": "O", "mass_fraction": 0.5326 } ] }
                  ],
                  "detector": {
                    "topology": ")json") + topo + R"json(",
                    "material": "G4_SODIUM_IODIDE",
                    "radius_mm": 38.1, "length_mm": 76.2,
                    "reflector_thickness_mm": 0.5, "casing_thickness_mm": 0.8, "window_thickness_mm": 0.8,
                    "well": { "radius_mm": 8.5, "depth_mm": 39.0, "liner_thickness_mm": 0.5, "liner_material": "G4_Al" },
                    "scintillator": { "optical_window_thickness_mm": 4.0, "optical_window_material": ")json" + std::string(optMat) + R"json(", "enable_pmt_backscatter": true, "pmt_length_mm": 20.0, "pmt_density_g_cm3": 0.6 }
                  }
                })json";
                Require(matCfg.LoadFromJsonString(matJson, &mErr), "Optical material JSON failed: " + mErr);
                CleanStores();
                DetectorConstruction detMat(matCfg.detector, matCfg.source, matCfg.environment, matCfg.custom_materials);
                detMat.Construct();
                auto* lg = G4PhysicalVolumeStore::GetInstance()->GetVolume("LightGuide_Phys", false);
                Require(lg != nullptr, "LightGuide_Phys must exist for thickness=4.0");
                const auto resolvedName = lg->GetLogicalVolume()->GetMaterial()->GetName();
                Require(resolvedName == std::string(optMat) || (std::string(optMat) == "custom_opt_quartz" && resolvedName == "Synthetic Quartz"),
                        std::string("LightGuide_Log material mismatch: expected ") + optMat + " got " + resolvedName);
                checkAllNoOverlaps(std::string(topo) + "_" + optMat);
            }
        }

        // 4. Expanded coaxial (hpge-large-coaxial) & independent geometries overlap sweep.
        {
            const std::string extraPayloads[] = {
                R"({"detector":{"topology":"coaxial","expanded_coaxial":true,"material":"G4_Ge","radius_mm":36.8,"length_mm":74.3,"casing_thickness_mm":0.8,"window_thickness_mm":0.9,"window_material":"G4_GRAPHITE","coaxial":{"core_radius_mm":5.0,"core_depth_mm":55.0,"outer_dead_layer_mm":0.7,"inner_dead_layer_mm":0.3,"bullet_radius_mm":8.0,"bore_tip_radius_mm":6.0,"contact_pin_radius_mm":1.2,"contact_pin_length_mm":54.0}}})",
                R"({"detector":{"topology":"well_type","independent_geometry":true,"material":"G4_Ge","radius_mm":32.5,"length_mm":70.0,"casing_thickness_mm":0.8,"window_thickness_mm":0.5,"window_material":"G4_Be","reflector_thickness_mm":0.0,"light_guide_thickness_mm":0.0,"front_dead_layer_mm":0.0003,"side_dead_layer_mm":0.7,"rear_dead_layer_mm":0.7,"well":{"radius_mm":8.0,"depth_mm":40.0,"liner_thickness_mm":0.5,"liner_material":"G4_Al"},"scintillator":{"optical_window_thickness_mm":0.0,"enable_pmt_backscatter":false,"pmt_length_mm":0.0}}})",
                R"({"detector":{"topology":"solid_cylinder","shape":"rectangular","width_mm":15.0,"height_mm":15.0,"thickness_mm":10.0,"radius_mm":10.6,"length_mm":10.0,"casing_thickness_mm":0.5,"window_thickness_mm":0.1,"window_material":"G4_Be","reflector_thickness_mm":0.0,"light_guide_thickness_mm":0.0,"front_dead_layer_mm":0.001,"side_dead_layer_mm":0.0,"rear_dead_layer_mm":0.001,"scintillator":{"optical_window_thickness_mm":0.0,"enable_pmt_backscatter":false,"pmt_length_mm":0.0}}})"
            };
            for (const auto& payload : extraPayloads) {
                SimConfig c;
                std::string e;
                Require(c.LoadFromJsonString(payload, &e), "Extra payload load failed: " + e);
                CleanStores();
                DetectorConstruction d(c.detector, c.source, c.environment, c.custom_materials);
                d.Construct();
                checkAllNoOverlaps("extra_preset_geometry");
            }
        }

        CleanStores();
        std::cout << "CustomEnvGeometryTest passed (6 primitives, alloy material, rotation, hollow ends, Bug Cluster #4 coaxial/optical/Marinelli zero overlaps)\n";
        return 0;
    } catch (const std::exception& ex) {
        std::cerr << "[FAIL] " << ex.what() << std::endl;
        return 1;
    }
}
