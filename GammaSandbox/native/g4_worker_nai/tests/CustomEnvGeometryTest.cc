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
        std::cout << "CustomEnvGeometryTest passed (6 primitives, alloy material, rotation, hollow ends, zero overlaps)\n";
        return 0;
    } catch (const std::exception& ex) {
        std::cerr << "[FAIL] " << ex.what() << std::endl;
        return 1;
    }
}
