#include "DetectorConstruction.hh"

#include "G4Material.hh"
#include "G4NistManager.hh"
#include "G4Box.hh"
#include "G4Tubs.hh"
#include "G4SubtractionSolid.hh"
#include "G4LogicalVolume.hh"
#include "G4PVPlacement.hh"
#include "G4SystemOfUnits.hh"
#include "G4PhysicalConstants.hh"
#include <algorithm>
#include <iostream>

DetectorConstruction::DetectorConstruction(const DetectorConfig& config, 
                                           const SourceConfig& sourceConfig,
                                           const EnvironmentConfig& envConfig)
: G4VUserDetectorConstruction(),
  fConfig(config),
  fSourceConfig(sourceConfig),
  fEnvConfig(envConfig),
  fCrystalRadius(config.radius_mm * mm),
  fCrystalHeight(config.length_mm * mm),
  fReflectorThickness(std::max(0.0, config.reflector_thickness_mm) * mm),
  fAlThickness(std::max(0.0, config.casing_thickness_mm) * mm),
  fSourceRadius((sourceConfig.disk_radius_mm > 0.0 ? sourceConfig.disk_radius_mm : 2.5) * mm)
{
}

void DetectorConstruction::DefineMaterials()
{
    auto nist = G4NistManager::Instance();

    nist->FindOrBuildMaterial("G4_AIR");
    nist->FindOrBuildMaterial("G4_Galactic");
    fAlMaterial       = nist->FindOrBuildMaterial("G4_Al");
    fPbMaterial       = nist->FindOrBuildMaterial("G4_Pb");
    fCuMaterial       = nist->FindOrBuildMaterial("G4_Cu");
    fSnMaterial       = nist->FindOrBuildMaterial("G4_Sn");
    fConcreteMaterial = nist->FindOrBuildMaterial("G4_CONCRETE");
    nist->FindOrBuildMaterial("G4_PLEXIGLASS");
    nist->FindOrBuildMaterial("G4_Co");

    // Magnesium Oxide (MgO) Reflector
    auto elMg = nist->FindOrBuildElement("Mg");
    auto elO  = nist->FindOrBuildElement("O");
    auto matMgO = new G4Material("MgO_Reflector", 2.00 * g/cm3, 2);
    matMgO->AddElement(elMg, 1);
    matMgO->AddElement(elO,  1);

    // Active detector material resolution
    std::string matName = fConfig.material;
    double density = fConfig.density_g_cm3 * (g/cm3);

    if (matName == "G4_SODIUM_IODIDE" || matName == "NaI_Tl" || matName == "NaI") {
        auto elNa = nist->FindOrBuildElement("Na");
        auto elI  = nist->FindOrBuildElement("I");
        auto elTl = nist->FindOrBuildElement("Tl");

        if (density <= 0.0) density = 3.67 * (g/cm3);
        auto matNaITl = new G4Material("NaI_Tl", density, 3);
        matNaITl->AddElement(elNa, 0.1526);
        matNaITl->AddElement(elI,  0.8424);
        matNaITl->AddElement(elTl, 0.0050);
        fDetectorMaterial = matNaITl;
    }
    else if (matName == "G4_Ge" || matName == "HPGe" || matName == "Ge") {
        fDetectorMaterial = nist->FindOrBuildMaterial("G4_Ge");
        if (!fDetectorMaterial) {
            auto elGe = nist->FindOrBuildElement("Ge");
            if (density <= 0.0) density = 5.323 * (g/cm3);
            fDetectorMaterial = new G4Material("HPGe_Mat", density, 1);
            fDetectorMaterial->AddElement(elGe, 1.0);
        }
    }
    else if (matName == "G4_LANTHANUM_BROMIDE" || matName == "LaBr3" || matName == "LaBr3_Ce") {
        fDetectorMaterial = nist->FindOrBuildMaterial("G4_LANTHANUM_BROMIDE");
        if (!fDetectorMaterial) {
            auto elLa = nist->FindOrBuildElement("La");
            auto elBr = nist->FindOrBuildElement("Br");
            auto elCe = nist->FindOrBuildElement("Ce");
            if (density <= 0.0) density = 5.08 * (g/cm3);
            auto matLaBr3 = new G4Material("LaBr3_Ce", density, 3);
            matLaBr3->AddElement(elLa, 0.360);
            matLaBr3->AddElement(elBr, 0.635);
            matLaBr3->AddElement(elCe, 0.005);
            fDetectorMaterial = matLaBr3;
        }
    }
    else if (matName == "G4_BGO" || matName == "BGO" || matName == "Bi4Ge3O12") {
        fDetectorMaterial = nist->FindOrBuildMaterial("G4_BGO");
        if (!fDetectorMaterial) {
            auto elBi = nist->FindOrBuildElement("Bi");
            auto elGe = nist->FindOrBuildElement("Ge");
            auto elO  = nist->FindOrBuildElement("O");
            if (density <= 0.0) density = 7.13 * (g/cm3);
            auto matBGO = new G4Material("BGO_Mat", density, 3);
            matBGO->AddElement(elBi, 4);
            matBGO->AddElement(elGe, 3);
            matBGO->AddElement(elO,  12);
            fDetectorMaterial = matBGO;
        }
    }
    else {
        fDetectorMaterial = nist->FindOrBuildMaterial(matName);
        if (!fDetectorMaterial) {
            G4cout << "[DetectorConstruction] Unknown material '" << matName 
                   << "', defaulting to NaI(Tl)" << G4endl;
            fDetectorMaterial = G4Material::GetMaterial("NaI_Tl");
        }
    }

    // Container material: Polyethylene
    fContainerMaterial = nist->FindOrBuildMaterial("G4_POLYETHYLENE");
    if (!fContainerMaterial) {
        auto elH = nist->FindOrBuildElement("H");
        auto elC = nist->FindOrBuildElement("C");
        auto matPE = new G4Material("Container_PE", 0.94 * g/cm3, 2);
        matPE->AddElement(elC, 1);
        matPE->AddElement(elH, 2);
        fContainerMaterial = matPE;
    }

    // Sample matrix material resolution
    std::string matrixMatName = fSourceConfig.matrix.material;
    double matrixDensity = fSourceConfig.matrix.density_g_cm3 * (g/cm3);
    if (matrixDensity <= 0.0) matrixDensity = 1.0 * (g/cm3);

    if (matrixMatName == "G4_WATER" || matrixMatName == "water" || matrixMatName == "Water") {
        auto baseWater = nist->FindOrBuildMaterial("G4_WATER");
        if (std::abs(fSourceConfig.matrix.density_g_cm3 - 1.0) > 0.01) {
            auto elH = nist->FindOrBuildElement("H");
            auto elO = nist->FindOrBuildElement("O");
            auto customWater = new G4Material("Custom_Water", matrixDensity, 2);
            customWater->AddElement(elH, 2);
            customWater->AddElement(elO, 1);
            fMatrixMaterial = customWater;
        } else {
            fMatrixMaterial = baseWater;
        }
    } else if (matrixMatName == "G4_SILICON_DIOXIDE" || matrixMatName == "soil" || matrixMatName == "Soil" || matrixMatName == "sand") {
        auto elSi = nist->FindOrBuildElement("Si");
        auto elO  = nist->FindOrBuildElement("O");
        auto matSoil = new G4Material("Sample_Soil", matrixDensity, 2);
        matSoil->AddElement(elSi, 1);
        matSoil->AddElement(elO,  2);
        fMatrixMaterial = matSoil;
    } else if (matrixMatName == "G4_AIR" || matrixMatName == "air" || matrixMatName == "Air") {
        fMatrixMaterial = nist->FindOrBuildMaterial("G4_AIR");
    } else {
        fMatrixMaterial = nist->FindOrBuildMaterial(matrixMatName);
        if (!fMatrixMaterial) {
            fMatrixMaterial = nist->FindOrBuildMaterial("G4_WATER");
        }
    }
}

G4double DetectorConstruction::GetFrontWindowZ() const
{
    if (fConfig.topology == "coaxial") {
        return (fCrystalHeight / 2.0) + 3.0 * mm + fAlThickness;
    }
    return (fCrystalHeight / 2.0) + fReflectorThickness + fAlThickness;
}

G4double DetectorConstruction::GetSourceZPosition(G4double standoffMm, bool inWell) const
{
    if (fConfig.topology == "well_type" && inWell) {
        G4double dWell = std::min(fCrystalHeight - 5.0 * mm, std::max(2.0 * mm, fConfig.well.depth_mm * mm));
        G4double wellBottomZ = (fCrystalHeight / 2.0) - dWell;
        return wellBottomZ + standoffMm;
    }
    return GetFrontWindowZ() + standoffMm;
}

G4double DetectorConstruction::GetSourceMaxRadius(bool inWell) const
{
    if (fConfig.topology == "well_type" && inWell) {
        G4double rWell = std::max(1.0 * mm, fConfig.well.radius_mm * mm);
        return std::max(0.5 * mm, std::min(fSourceRadius, rWell - 0.5 * mm));
    }
    return fSourceRadius;
}

G4VPhysicalVolume* DetectorConstruction::Construct()
{
    DefineMaterials();
    return ConstructGeometry();
}

G4VPhysicalVolume* DetectorConstruction::ConstructGeometry()
{
    delete fDetRot;
    fDetRot = nullptr;
    if (std::abs(fConfig.theta_deg) > 1e-4 || std::abs(fConfig.phi_deg) > 1e-4) {
        fDetRot = new G4RotationMatrix();
        fDetRot->rotateY(fConfig.theta_deg * deg);
        fDetRot->rotateZ(fConfig.phi_deg * deg);
    }

    auto nist = G4NistManager::Instance();
    G4Material* mediumMat = nullptr;
    if (fEnvConfig.atmosphere == "vacuum" || fEnvConfig.atmosphere == "void") {
        mediumMat = nist->FindOrBuildMaterial("G4_Galactic");
    } else {
        mediumMat = nist->FindOrBuildMaterial("G4_AIR");
    }
    if (!mediumMat) mediumMat = nist->FindOrBuildMaterial("G4_AIR");

    G4double worldHalfXYZ = 25.0 * cm;
    if (fEnvConfig.preset == "counting_room" || fEnvConfig.preset == "lab_bench") {
        G4double dRoom = std::max(1.0 * m, fEnvConfig.room_distance_m * m);
        G4double tWall = std::max(50.0 * mm, fEnvConfig.wall_thickness_mm * mm);
        worldHalfXYZ = dRoom + tWall + 50.0 * cm;
    } else if (fEnvConfig.preset != "bare") {
        worldHalfXYZ = 60.0 * cm;
    }

    auto solidWorld = new G4Box("World_Solid", worldHalfXYZ, worldHalfXYZ, worldHalfXYZ);
    auto logicWorld = new G4LogicalVolume(solidWorld, mediumMat, "World_Log");
    auto physWorld  = new G4PVPlacement(nullptr, G4ThreeVector(), logicWorld, "World_Phys",
                                        nullptr, false, 0, false);

    if (fConfig.topology == "well_type") {
        ConstructWellTypeGeometry(logicWorld);
    } else if (fConfig.topology == "coaxial") {
        ConstructCoaxialGeometry(logicWorld);
    } else {
        ConstructSolidCylinderGeometry(logicWorld);
    }

    if (fSourceConfig.geometry == "cylinder_vial") {
        ConstructVialGeometry(logicWorld);
    } else if (fSourceConfig.geometry == "marinelli") {
        ConstructMarinelliGeometry(logicWorld);
    } else {
        fMatrixBounds.geometry = "point_disk";
    }

    ConstructEnvironmentGeometry(logicWorld);

    return physWorld;
}

G4VPhysicalVolume* DetectorConstruction::ConstructSolidCylinderGeometry(G4LogicalVolume* logicWorld)
{
    auto nist = G4NistManager::Instance();
    auto alMat  = nist->FindOrBuildMaterial("G4_Al");
    auto mgoMat = G4Material::GetMaterial("MgO_Reflector");

    G4LogicalVolume* parentVolume = logicWorld;

    if (fAlThickness > 0.001 * mm) {
        G4double alRadius = fCrystalRadius + fReflectorThickness + fAlThickness;
        G4double alHalfZ  = (fCrystalHeight + 2.0 * fReflectorThickness + 2.0 * fAlThickness) / 2.0;
        auto solidAl = new G4Tubs("AlCasing_Solid", 0.0, alRadius, alHalfZ, 0.0, 360.0 * deg);
        auto logicAl = new G4LogicalVolume(solidAl, alMat, "AlCasing_Log");
        new G4PVPlacement(fDetRot, G4ThreeVector(0, 0, 0), logicAl, "AlCasing_Phys",
                          logicWorld, false, 0, false);
        parentVolume = logicAl;
    }

    if (fReflectorThickness > 0.001 * mm) {
        G4double refRadius = fCrystalRadius + fReflectorThickness;
        G4double refHalfZ  = (fCrystalHeight + 2.0 * fReflectorThickness) / 2.0;
        auto solidRef = new G4Tubs("Reflector_Solid", 0.0, refRadius, refHalfZ, 0.0, 360.0 * deg);
        auto logicRef = new G4LogicalVolume(solidRef, mgoMat, "Reflector_Log");
        G4RotationMatrix* rotToUse = (parentVolume == logicWorld) ? fDetRot : nullptr;
        new G4PVPlacement(rotToUse, G4ThreeVector(0, 0, 0), logicRef, "Reflector_Phys",
                          parentVolume, false, 0, false);
        parentVolume = logicRef;
    }

    auto solidCrystal = new G4Tubs("Crystal_Solid", 0.0, fCrystalRadius, fCrystalHeight / 2.0, 0.0, 360.0 * deg);
    fCrystalVolume    = new G4LogicalVolume(solidCrystal, fDetectorMaterial, "Crystal_Log");
    G4RotationMatrix* rotToUse = (parentVolume == logicWorld) ? fDetRot : nullptr;
    new G4PVPlacement(rotToUse, G4ThreeVector(0, 0, 0), fCrystalVolume, "Crystal_Phys",
                      parentVolume, false, 0, false);

    return nullptr;
}

G4VPhysicalVolume* DetectorConstruction::ConstructWellTypeGeometry(G4LogicalVolume* logicWorld)
{
    auto nist = G4NistManager::Instance();
    auto alMat  = nist->FindOrBuildMaterial("G4_Al");
    auto mgoMat = G4Material::GetMaterial("MgO_Reflector");

    G4double rCrystal = fCrystalRadius;
    G4double hCrystal = fCrystalHeight;
    G4double rWell    = std::max(1.0 * mm, fConfig.well.radius_mm * mm);
    G4double dWell    = std::min(hCrystal - 5.0 * mm, std::max(2.0 * mm, fConfig.well.depth_mm * mm));
    G4double tLiner   = std::max(0.0, fConfig.well.liner_thickness_mm) * mm;
    G4double tRef     = fReflectorThickness;
    G4double tAl      = fAlThickness;

    // Cut hole in crystal accommodates well cavity + liner + reflector
    G4double rCut     = std::min(rCrystal - 1.0 * mm, rWell + tLiner + tRef);
    G4double dCut     = std::min(hCrystal - 2.0 * mm, dWell + tLiner + tRef);
    G4double delta    = 1.0 * mm;
    G4double cutHalfZ = (dCut + delta) / 2.0;
    G4double cutCenterZ = (hCrystal / 2.0) - (dCut / 2.0) + (delta / 2.0);

    // Active crystal subtraction solid
    auto solidBase = new G4Tubs("Crystal_Base", 0.0, rCrystal, hCrystal / 2.0, 0.0, 360.0 * deg);
    auto solidCut  = new G4Tubs("Crystal_Cut", 0.0, rCut, cutHalfZ, 0.0, 360.0 * deg);
    auto solidCrystal = new G4SubtractionSolid("Crystal_Well_Solid", solidBase, solidCut, nullptr, G4ThreeVector(0, 0, cutCenterZ));
    fCrystalVolume = new G4LogicalVolume(solidCrystal, fDetectorMaterial, "Crystal_Log");

    auto placeInWorld = [&](G4LogicalVolume* lVol, const G4String& name, const G4ThreeVector& localPos) {
        G4ThreeVector pos = fDetRot ? ((*fDetRot) * localPos) : localPos;
        return new G4PVPlacement(fDetRot, pos, lVol, name, logicWorld, false, 0, false);
    };

    placeInWorld(fCrystalVolume, "Crystal_Phys", G4ThreeVector(0, 0, 0));

    // 1. Reflector layers
    if (tRef > 0.001 * mm) {
        // Outer mantle tube
        auto sRefMantle = new G4Tubs("RefMantle_Solid", rCrystal, rCrystal + tRef, hCrystal / 2.0, 0.0, 360.0 * deg);
        auto lRefMantle = new G4LogicalVolume(sRefMantle, mgoMat, "RefMantle_Log");
        placeInWorld(lRefMantle, "RefMantle_Phys", G4ThreeVector(0, 0, 0));

        // Bottom reflector disk
        auto sRefBot = new G4Tubs("RefBot_Solid", 0.0, rCrystal + tRef, tRef / 2.0, 0.0, 360.0 * deg);
        auto lRefBot = new G4LogicalVolume(sRefBot, mgoMat, "RefBot_Log");
        placeInWorld(lRefBot, "RefBot_Phys", G4ThreeVector(0, 0, -hCrystal / 2.0 - tRef / 2.0));

        // Front shoulder reflector ring
        auto sRefTop = new G4Tubs("RefTop_Solid", rCut, rCrystal + tRef, tRef / 2.0, 0.0, 360.0 * deg);
        auto lRefTop = new G4LogicalVolume(sRefTop, mgoMat, "RefTop_Log");
        placeInWorld(lRefTop, "RefTop_Phys", G4ThreeVector(0, 0, +hCrystal / 2.0 + tRef / 2.0));

        // Well bottom reflector disk
        G4double wellCutBotZ = (hCrystal / 2.0) - dCut;
        auto sRefWellBot = new G4Tubs("RefWellBot_Solid", 0.0, rCut, tRef / 2.0, 0.0, 360.0 * deg);
        auto lRefWellBot = new G4LogicalVolume(sRefWellBot, mgoMat, "RefWellBot_Log");
        placeInWorld(lRefWellBot, "RefWellBot_Phys", G4ThreeVector(0, 0, wellCutBotZ + tRef / 2.0));

        // Well mantle reflector tube
        G4double refTubeLen = dWell + tLiner;
        G4double refTubeCenterZ = (hCrystal / 2.0) - (refTubeLen / 2.0);
        auto sRefWellMantle = new G4Tubs("RefWellMantle_Solid", rWell + tLiner, rCut, refTubeLen / 2.0, 0.0, 360.0 * deg);
        auto lRefWellMantle = new G4LogicalVolume(sRefWellMantle, mgoMat, "RefWellMantle_Log");
        placeInWorld(lRefWellMantle, "RefWellMantle_Phys", G4ThreeVector(0, 0, refTubeCenterZ));
    }

    // 2. Aluminum casing & well liner
    if (tAl > 0.001 * mm) {
        G4double rAlMantle = rCrystal + tRef;
        // Outer casing mantle tube
        auto sAlMantle = new G4Tubs("AlMantle_Solid", rAlMantle, rAlMantle + tAl, (hCrystal + 2.0 * tRef) / 2.0, 0.0, 360.0 * deg);
        auto lAlMantle = new G4LogicalVolume(sAlMantle, alMat, "AlMantle_Log");
        placeInWorld(lAlMantle, "AlMantle_Phys", G4ThreeVector(0, 0, 0));

        // Bottom casing disk
        auto sAlBot = new G4Tubs("AlBot_Solid", 0.0, rAlMantle + tAl, tAl / 2.0, 0.0, 360.0 * deg);
        auto lAlBot = new G4LogicalVolume(sAlBot, alMat, "AlBot_Log");
        placeInWorld(lAlBot, "AlBot_Phys", G4ThreeVector(0, 0, -hCrystal / 2.0 - tRef - tAl / 2.0));

        // Front casing shoulder ring
        auto sAlTop = new G4Tubs("AlTop_Solid", rWell + tLiner, rAlMantle + tAl, tAl / 2.0, 0.0, 360.0 * deg);
        auto lAlTop = new G4LogicalVolume(sAlTop, alMat, "AlTop_Log");
        placeInWorld(lAlTop, "AlTop_Phys", G4ThreeVector(0, 0, +hCrystal / 2.0 + tRef + tAl / 2.0));
    }

    // 3. Well liner
    if (tLiner > 0.001 * mm) {
        G4double wellBotZ = (hCrystal / 2.0) - dWell;
        // Liner bottom disk
        auto sLinerBot = new G4Tubs("LinerBot_Solid", 0.0, rWell + tLiner, tLiner / 2.0, 0.0, 360.0 * deg);
        auto lLinerBot = new G4LogicalVolume(sLinerBot, alMat, "LinerBot_Log");
        placeInWorld(lLinerBot, "LinerBot_Phys", G4ThreeVector(0, 0, wellBotZ - tLiner / 2.0));

        // Liner cylindrical tube extending to front casing face
        G4double linerLen = dWell + tRef + tAl;
        G4double linerCenterZ = wellBotZ + linerLen / 2.0;
        auto sLinerTube = new G4Tubs("LinerTube_Solid", rWell, rWell + tLiner, linerLen / 2.0, 0.0, 360.0 * deg);
        auto lLinerTube = new G4LogicalVolume(sLinerTube, alMat, "LinerTube_Log");
        placeInWorld(lLinerTube, "LinerTube_Phys", G4ThreeVector(0, 0, linerCenterZ));
    }

    return nullptr;
}

G4VPhysicalVolume* DetectorConstruction::ConstructCoaxialGeometry(G4LogicalVolume* logicWorld)
{
    auto nist = G4NistManager::Instance();
    auto alMat = nist->FindOrBuildMaterial("G4_Al");

    G4double rCrystal = fCrystalRadius;
    G4double lCrystal = fCrystalHeight;
    G4double rCore    = std::max(1.0 * mm, fConfig.coaxial.core_radius_mm * mm);
    G4double dCore    = std::min(lCrystal - 5.0 * mm, std::max(2.0 * mm, fConfig.coaxial.core_depth_mm * mm));
    G4double tOdl     = std::max(0.0, fConfig.coaxial.outer_dead_layer_mm) * mm;
    G4double tIdl     = std::max(0.0, fConfig.coaxial.inner_dead_layer_mm) * mm;
    G4double tAl      = fAlThickness;

    // Active volume boundaries
    G4double rAct      = std::max(1.0 * mm, rCrystal - tOdl);
    G4double zRearAct  = -lCrystal / 2.0 + tOdl;
    G4double zFrontAct = +lCrystal / 2.0 - tOdl;
    G4double lAct      = zFrontAct - zRearAct;

    // Core cut inside active volume
    G4double rCutAct   = std::min(rAct - 1.0 * mm, rCore + tIdl);
    G4double dCutAct   = std::min(lAct - 2.0 * mm, dCore + tIdl - tOdl);
    G4double delta     = 1.0 * mm;
    G4double cutHalfZ  = (dCutAct + delta) / 2.0;
    G4double cutCenterZ = -lAct / 2.0 + (dCutAct / 2.0) - (delta / 2.0);

    // Active HPGe Subtraction Solid
    auto solidBaseAct = new G4Tubs("HPGe_Active_Base", 0.0, rAct, lAct / 2.0, 0.0, 360.0 * deg);
    auto solidCutAct  = new G4Tubs("HPGe_Active_Cut", 0.0, rCutAct, cutHalfZ, 0.0, 360.0 * deg);
    auto solidActive  = new G4SubtractionSolid("HPGe_Active_Solid", solidBaseAct, solidCutAct, nullptr, G4ThreeVector(0, 0, cutCenterZ));
    fCrystalVolume    = new G4LogicalVolume(solidActive, fDetectorMaterial, "Crystal_Log");

    auto placeInWorld = [&](G4LogicalVolume* lVol, const G4String& name, const G4ThreeVector& localPos) {
        G4ThreeVector pos = fDetRot ? ((*fDetRot) * localPos) : localPos;
        return new G4PVPlacement(fDetRot, pos, lVol, name, logicWorld, false, 0, false);
    };

    placeInWorld(fCrystalVolume, "Crystal_Phys", G4ThreeVector(0, 0, 0));

    // Passive Dead Layers (made of same Germanium material, ignored by SteppingAction)
    if (tOdl > 0.001 * mm) {
        // Outer mantle dead layer
        auto sOdlMantle = new G4Tubs("OdlMantle_Solid", rAct, rCrystal, lAct / 2.0, 0.0, 360.0 * deg);
        auto lOdlMantle = new G4LogicalVolume(sOdlMantle, fDetectorMaterial, "DeadLayer_Log");
        placeInWorld(lOdlMantle, "OdlMantle_Phys", G4ThreeVector(0, 0, 0));

        // Front dead layer cap
        auto sFdl = new G4Tubs("FrontDeadLayer_Solid", 0.0, rCrystal, tOdl / 2.0, 0.0, 360.0 * deg);
        auto lFdl = new G4LogicalVolume(sFdl, fDetectorMaterial, "DeadLayer_Log");
        placeInWorld(lFdl, "FrontDeadLayer_Phys", G4ThreeVector(0, 0, +lCrystal / 2.0 - tOdl / 2.0));

        // Rear dead layer plate
        auto sRdl = new G4Tubs("RearDeadLayer_Solid", rCore, rCrystal, tOdl / 2.0, 0.0, 360.0 * deg);
        auto lRdl = new G4LogicalVolume(sRdl, fDetectorMaterial, "DeadLayer_Log");
        placeInWorld(lRdl, "RearDeadLayer_Phys", G4ThreeVector(0, 0, -lCrystal / 2.0 + tOdl / 2.0));
    }

    if (tIdl > 0.001 * mm) {
        // Inner core dead layer mantle
        G4double idlMantleLen = dCore - tOdl;
        G4double idlMantleCenterZ = -lCrystal / 2.0 + tOdl + idlMantleLen / 2.0;
        auto sIdlMantle = new G4Tubs("IdlMantle_Solid", rCore, rCutAct, idlMantleLen / 2.0, 0.0, 360.0 * deg);
        auto lIdlMantle = new G4LogicalVolume(sIdlMantle, fDetectorMaterial, "DeadLayer_Log");
        placeInWorld(lIdlMantle, "IdlMantle_Phys", G4ThreeVector(0, 0, idlMantleCenterZ));

        // Inner core dead layer top cap
        auto sIdlCap = new G4Tubs("IdlCap_Solid", 0.0, rCutAct, tIdl / 2.0, 0.0, 360.0 * deg);
        auto lIdlCap = new G4LogicalVolume(sIdlCap, fDetectorMaterial, "DeadLayer_Log");
        placeInWorld(lIdlCap, "IdlCap_Phys", G4ThreeVector(0, 0, -lCrystal / 2.0 + dCore + tIdl / 2.0));
    }

    // Cryostat / Endcap (Aluminum housing with vacuum stand-off)
    if (tAl > 0.001 * mm) {
        G4double cryoInnerR = rCrystal + 2.0 * mm;
        G4double cryoHalfZ  = (lCrystal + 10.0 * mm) / 2.0;
        auto sCryoMantle = new G4Tubs("CryoMantle_Solid", cryoInnerR, cryoInnerR + tAl, cryoHalfZ, 0.0, 360.0 * deg);
        auto lCryoMantle = new G4LogicalVolume(sCryoMantle, alMat, "CryoMantle_Log");
        placeInWorld(lCryoMantle, "CryoMantle_Phys", G4ThreeVector(0, 0, 0));

        // Entrance window
        auto sCryoFront = new G4Tubs("CryoFront_Solid", 0.0, cryoInnerR + tAl, tAl / 2.0, 0.0, 360.0 * deg);
        auto lCryoFront = new G4LogicalVolume(sCryoFront, alMat, "CryoFront_Log");
        placeInWorld(lCryoFront, "CryoFront_Phys", G4ThreeVector(0, 0, +lCrystal / 2.0 + 3.0 * mm + tAl / 2.0));
    }

    return nullptr;
}

void DetectorConstruction::ConstructVialGeometry(G4LogicalVolume* logicWorld)
{
    fMatrixBounds.geometry = "cylinder_vial";

    G4double standoff = std::max(0.0, fSourceConfig.standoff_distance_mm) * mm;
    G4double tWall = std::max(0.5 * mm, fSourceConfig.matrix.container_wall_mm * mm);
    G4double rVialOut = std::max(tWall + 1.0 * mm, fSourceConfig.vial.outer_radius_mm * mm);
    G4double hVial = std::max(2.0 * tWall + 2.0 * mm, fSourceConfig.vial.height_mm * mm);

    G4double zVialBot = 0.0;
    if (fConfig.topology == "well_type" && fSourceConfig.in_well) {
        G4double dWell = std::min(fCrystalHeight - 5.0 * mm, std::max(2.0 * mm, fConfig.well.depth_mm * mm));
        G4double wellBotZ = (fCrystalHeight / 2.0) - dWell;
        zVialBot = wellBotZ + standoff;

        G4double rWell = std::max(1.0 * mm, fConfig.well.radius_mm * mm);
        // Ensure vial fits inside well cavity
        if (rVialOut >= rWell) {
            rVialOut = std::max(tWall + 0.5 * mm, rWell - 0.2 * mm);
        }
    } else {
        zVialBot = GetFrontWindowZ() + standoff;
    }

    // Outer vial container
    G4double zVialCenter = zVialBot + hVial / 2.0;
    auto sVialOuter = new G4Tubs("VialOuter_Solid", 0.0, rVialOut, hVial / 2.0, 0.0, 360.0 * deg);
    auto lVialOuter = new G4LogicalVolume(sVialOuter, fContainerMaterial, "VialOuter_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zVialCenter), lVialOuter, "VialOuter_Phys",
                      logicWorld, false, 0, false);

    // Inner sample matrix
    G4double rMatrix = rVialOut - tWall;
    G4double hAvail = hVial - 2.0 * tWall;
    G4double hMatrix = std::min(hAvail, std::max(0.5 * mm, fSourceConfig.matrix.fill_height_mm * mm));

    // Matrix placement inside vial outer container
    G4double zMatrixRel = -hVial / 2.0 + tWall + hMatrix / 2.0;
    auto sMatrix = new G4Tubs("VialMatrix_Solid", 0.0, rMatrix, hMatrix / 2.0, 0.0, 360.0 * deg);
    auto lMatrix = new G4LogicalVolume(sMatrix, fMatrixMaterial, "VialMatrix_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zMatrixRel), lMatrix, "VialMatrix_Phys",
                      lVialOuter, false, 0, false);

    // Record matrix bounds for uniform vertex sampling
    fMatrixBounds.r_matrix = rMatrix;
    fMatrixBounds.z_bot = zVialBot + tWall;
    fMatrixBounds.z_top = fMatrixBounds.z_bot + hMatrix;
    fMatrixBounds.h_fill = hMatrix;
    fMatrixBounds.v_total = pi * (rMatrix * rMatrix) * hMatrix;
}

void DetectorConstruction::ConstructMarinelliGeometry(G4LogicalVolume* logicWorld)
{
    fMatrixBounds.geometry = "marinelli";

    G4double standoff = std::max(0.0, fSourceConfig.standoff_distance_mm) * mm;
    G4double tWall = std::max(0.5 * mm, fSourceConfig.matrix.container_wall_mm * mm);
    G4double gap = std::max(0.5 * mm, fSourceConfig.marinelli.annular_gap_mm * mm);

    G4double rDetOuter = fCrystalRadius + fReflectorThickness + fAlThickness;
    if (fConfig.topology == "coaxial") {
        rDetOuter = fCrystalRadius + 2.0 * mm + fAlThickness;
    }

    G4double rCav = rDetOuter + gap;
    G4double rMarOuter = std::max(rCav + 2.0 * tWall + 5.0 * mm, fSourceConfig.marinelli.outer_radius_mm * mm);
    G4double dWell = std::max(10.0 * mm, fSourceConfig.marinelli.well_depth_mm * mm);
    G4double hTotal = std::max(dWell + 15.0 * mm, fSourceConfig.marinelli.total_height_mm * mm);

    G4double zFront = GetFrontWindowZ();
    G4double zCavCeil = zFront + standoff;
    G4double zMarBot = zCavCeil - dWell;
    G4double zMarTop = zMarBot + hTotal;

    // 1. Annular inner wall (facing detector): [rCav, rCav + tWall] from zMarBot + tWall to zCavCeil
    G4double lenInnerWall = zCavCeil - (zMarBot + tWall);
    if (lenInnerWall > 0.0) {
        G4double zInnerCenter = (zMarBot + tWall + zCavCeil) / 2.0;
        auto sInnerWall = new G4Tubs("MarInnerWall_Solid", rCav, rCav + tWall, lenInnerWall / 2.0, 0.0, 360.0 * deg);
        auto lInnerWall = new G4LogicalVolume(sInnerWall, fContainerMaterial, "MarInnerWall_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zInnerCenter), lInnerWall, "MarInnerWall_Phys",
                          logicWorld, false, 0, false);
    }

    // 2. Cavity ceiling plate: [0, rCav + tWall] from zCavCeil to zCavCeil + tWall
    auto sCeilPlate = new G4Tubs("MarCeilPlate_Solid", 0.0, rCav + tWall, tWall / 2.0, 0.0, 360.0 * deg);
    auto lCeilPlate = new G4LogicalVolume(sCeilPlate, fContainerMaterial, "MarCeilPlate_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zCavCeil + tWall / 2.0), lCeilPlate, "MarCeilPlate_Phys",
                      logicWorld, false, 0, false);

    // 3. Beaker bottom plate: [rCav, rMarOuter] from zMarBot to zMarBot + tWall
    auto sBotPlate = new G4Tubs("MarBotPlate_Solid", rCav, rMarOuter, tWall / 2.0, 0.0, 360.0 * deg);
    auto lBotPlate = new G4LogicalVolume(sBotPlate, fContainerMaterial, "MarBotPlate_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zMarBot + tWall / 2.0), lBotPlate, "MarBotPlate_Phys",
                      logicWorld, false, 0, false);

    // 4. Beaker outer wall: [rMarOuter - tWall, rMarOuter] from zMarBot + tWall to zMarTop - tWall
    G4double lenOuterWall = (zMarTop - tWall) - (zMarBot + tWall);
    if (lenOuterWall > 0.0) {
        G4double zOuterCenter = (zMarBot + tWall + zMarTop - tWall) / 2.0;
        auto sOuterWall = new G4Tubs("MarOuterWall_Solid", rMarOuter - tWall, rMarOuter, lenOuterWall / 2.0, 0.0, 360.0 * deg);
        auto lOuterWall = new G4LogicalVolume(sOuterWall, fContainerMaterial, "MarOuterWall_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zOuterCenter), lOuterWall, "MarOuterWall_Phys",
                          logicWorld, false, 0, false);
    }

    // 5. Beaker top lid: [0, rMarOuter] from zMarTop - tWall to zMarTop
    auto sTopLid = new G4Tubs("MarTopLid_Solid", 0.0, rMarOuter, tWall / 2.0, 0.0, 360.0 * deg);
    auto lTopLid = new G4LogicalVolume(sTopLid, fContainerMaterial, "MarTopLid_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zMarTop - tWall / 2.0), lTopLid, "MarTopLid_Phys",
                      logicWorld, false, 0, false);

    // Sample Matrix Fill:
    G4double rAnnIn = rCav + tWall;
    G4double rAnnOut = rMarOuter - tWall;
    G4double zAnnBot = zMarBot + tWall;
    G4double zAnnTopMax = zCavCeil + tWall;
    G4double hAnnMax = zAnnTopMax - zAnnBot; // dWell + tWall

    G4double zTopBot = zCavCeil + tWall;
    G4double zTopMax = zMarTop - tWall;
    G4double hTopMax = std::max(0.0, zTopMax - zTopBot);

    G4double hFillReq = std::max(1.0 * mm, fSourceConfig.matrix.fill_height_mm * mm);
    G4double hAnnMat = 0.0;
    G4double hTopMat = 0.0;

    if (hFillReq <= hAnnMax) {
        hAnnMat = hFillReq;
        hTopMat = 0.0;
    } else {
        hAnnMat = hAnnMax;
        hTopMat = std::min(hTopMax, hFillReq - hAnnMax);
    }

    // Annular matrix placement
    if (hAnnMat > 0.0) {
        auto sAnnMat = new G4Tubs("MarAnnMat_Solid", rAnnIn, rAnnOut, hAnnMat / 2.0, 0.0, 360.0 * deg);
        auto lAnnMat = new G4LogicalVolume(sAnnMat, fMatrixMaterial, "MarAnnMat_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zAnnBot + hAnnMat / 2.0), lAnnMat, "MarAnnMat_Phys",
                          logicWorld, false, 0, false);
    }

    // Top matrix placement
    if (hTopMat > 0.0) {
        auto sTopMat = new G4Tubs("MarTopMat_Solid", 0.0, rAnnOut, hTopMat / 2.0, 0.0, 360.0 * deg);
        auto lTopMat = new G4LogicalVolume(sTopMat, fMatrixMaterial, "MarTopMat_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zTopBot + hTopMat / 2.0), lTopMat, "MarTopMat_Phys",
                          logicWorld, false, 0, false);
    }

    // Sampling bounds
    fMatrixBounds.r_ann_in = rAnnIn;
    fMatrixBounds.r_ann_out = rAnnOut;
    fMatrixBounds.z_ann_bot = zAnnBot;
    fMatrixBounds.z_ann_top = zAnnBot + hAnnMat;
    fMatrixBounds.v_ann = pi * (rAnnOut * rAnnOut - rAnnIn * rAnnIn) * hAnnMat;

    fMatrixBounds.r_top = rAnnOut;
    fMatrixBounds.z_top_bot = zTopBot;
    fMatrixBounds.z_top_top = zTopBot + hTopMat;
    fMatrixBounds.v_top = pi * (rAnnOut * rAnnOut) * hTopMat;

    fMatrixBounds.v_total = fMatrixBounds.v_ann + fMatrixBounds.v_top;
}

void DetectorConstruction::ConstructEnvironmentGeometry(G4LogicalVolume* logicWorld)
{
    if (fEnvConfig.preset == "bare" || fEnvConfig.preset == "bare_air" || fEnvConfig.preset == "floating_in_air") {
        return; // Open air, no surrounding enclosure
    }

    if (fEnvConfig.preset == "counting_room" || fEnvConfig.preset == "lab_bench") {
        ConstructCountingRoomGeometry(logicWorld);
    } else if (fEnvConfig.IsShieldEnclosure()) {
        ConstructLeadShieldGeometry(logicWorld);
    }
}

void DetectorConstruction::ConstructLeadShieldGeometry(G4LogicalVolume* logicWorld)
{
    G4double rDetMax = fCrystalRadius + fReflectorThickness + fAlThickness;
    if (fConfig.topology == "coaxial") {
        rDetMax = fCrystalRadius + 2.0 * mm + fAlThickness;
    }
    if (fSourceConfig.geometry == "marinelli") {
        G4double rMar = std::max(rDetMax + 10.0 * mm, fSourceConfig.marinelli.outer_radius_mm * mm);
        rDetMax = std::max(rDetMax, rMar);
    } else if (fSourceConfig.geometry == "cylinder_vial") {
        rDetMax = std::max(rDetMax, fSourceConfig.vial.outer_radius_mm * mm);
    }
    G4double rCav = std::max(rDetMax + 15.0 * mm, fEnvConfig.cavity_radius_mm * mm);

    G4double zDetBot = -fCrystalHeight / 2.0 - fReflectorThickness - fAlThickness;
    if (fConfig.topology == "coaxial") {
        zDetBot = -fCrystalHeight / 2.0 - 5.0 * mm;
    }
    G4double zSourceTop = GetFrontWindowZ() + (fSourceConfig.standoff_distance_mm * mm) + 20.0 * mm;
    if (fSourceConfig.geometry == "cylinder_vial") {
        zSourceTop = GetFrontWindowZ() + (fSourceConfig.standoff_distance_mm * mm) + (fSourceConfig.vial.height_mm * mm);
    } else if (fSourceConfig.geometry == "marinelli") {
        zSourceTop = GetFrontWindowZ() + (fSourceConfig.standoff_distance_mm * mm) + (fSourceConfig.marinelli.total_height_mm * mm);
        G4double zMarBot = (GetFrontWindowZ() + fSourceConfig.standoff_distance_mm * mm) - (fSourceConfig.marinelli.well_depth_mm * mm);
        zDetBot = std::min(zDetBot, zMarBot - 10.0 * mm);
    }

    G4double zCavBot = std::min(-150.0 * mm, zDetBot - 25.0 * mm);
    G4double zCavTop = std::max(180.0 * mm, zSourceTop + 40.0 * mm);
    G4double hCav = zCavTop - zCavBot;
    G4double zCavMid = (zCavBot + zCavTop) / 2.0;

    G4double tCu = std::max(0.0, fEnvConfig.copper_thickness_mm) * mm;
    G4double tSn = std::max(0.0, fEnvConfig.tin_thickness_mm) * mm;
    G4double tPb = std::max(0.0, fEnvConfig.lead_thickness_mm) * mm;

    G4double curR = rCav;
    G4double curZBot = zCavBot;
    G4double curZTop = zCavTop;
    G4double curH = hCav;
    G4double curZMid = zCavMid;

    // 1. Innermost Liner: Copper (Cu) to absorb intermediate X-rays
    if (tCu > 0.001 * mm && fCuMaterial) {
        auto sCuBarrel = new G4Tubs("CuLiner_Barrel_Solid", curR, curR + tCu, curH / 2.0, 0.0, 360.0 * deg);
        auto lCuBarrel = new G4LogicalVolume(sCuBarrel, fCuMaterial, "CuLiner_Barrel_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZMid), lCuBarrel, "CuLiner_Barrel_Phys",
                          logicWorld, false, 0, false);

        auto sCuBot = new G4Tubs("CuLiner_Bot_Solid", 0.0, curR + tCu, tCu / 2.0, 0.0, 360.0 * deg);
        auto lCuBot = new G4LogicalVolume(sCuBot, fCuMaterial, "CuLiner_Bot_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZBot - tCu / 2.0), lCuBot, "CuLiner_Bot_Phys",
                          logicWorld, false, 0, false);

        auto sCuTop = new G4Tubs("CuLiner_Top_Solid", 0.0, curR + tCu, tCu / 2.0, 0.0, 360.0 * deg);
        auto lCuTop = new G4LogicalVolume(sCuTop, fCuMaterial, "CuLiner_Top_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZTop + tCu / 2.0), lCuTop, "CuLiner_Top_Phys",
                          logicWorld, false, 0, false);

        curR += tCu;
        curZBot -= tCu;
        curZTop += tCu;
        curH = curZTop - curZBot;
        curZMid = (curZBot + curZTop) / 2.0;
    }

    // 2. Intermediate Liner: Tin (Sn) to absorb lead K X-rays
    if (tSn > 0.001 * mm && fSnMaterial) {
        auto sSnBarrel = new G4Tubs("SnLiner_Barrel_Solid", curR, curR + tSn, curH / 2.0, 0.0, 360.0 * deg);
        auto lSnBarrel = new G4LogicalVolume(sSnBarrel, fSnMaterial, "SnLiner_Barrel_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZMid), lSnBarrel, "SnLiner_Barrel_Phys",
                          logicWorld, false, 0, false);

        auto sSnBot = new G4Tubs("SnLiner_Bot_Solid", 0.0, curR + tSn, tSn / 2.0, 0.0, 360.0 * deg);
        auto lSnBot = new G4LogicalVolume(sSnBot, fSnMaterial, "SnLiner_Bot_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZBot - tSn / 2.0), lSnBot, "SnLiner_Bot_Phys",
                          logicWorld, false, 0, false);

        auto sSnTop = new G4Tubs("SnLiner_Top_Solid", 0.0, curR + tSn, tSn / 2.0, 0.0, 360.0 * deg);
        auto lSnTop = new G4LogicalVolume(sSnTop, fSnMaterial, "SnLiner_Top_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZTop + tSn / 2.0), lSnTop, "SnLiner_Top_Phys",
                          logicWorld, false, 0, false);

        curR += tSn;
        curZBot -= tSn;
        curZTop += tSn;
        curH = curZTop - curZBot;
        curZMid = (curZBot + curZTop) / 2.0;
    }

    // 3. Outermost Shell: Virgin Lead (Pb)
    if (tPb > 0.001 * mm && fPbMaterial) {
        auto sPbBarrel = new G4Tubs("LeadShield_Barrel_Solid", curR, curR + tPb, curH / 2.0, 0.0, 360.0 * deg);
        auto lPbBarrel = new G4LogicalVolume(sPbBarrel, fPbMaterial, "LeadShield_Barrel_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZMid), lPbBarrel, "LeadShield_Barrel_Phys",
                          logicWorld, false, 0, false);

        auto sPbBot = new G4Tubs("LeadShield_Bot_Solid", 0.0, curR + tPb, tPb / 2.0, 0.0, 360.0 * deg);
        auto lPbBot = new G4LogicalVolume(sPbBot, fPbMaterial, "LeadShield_Bot_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZBot - tPb / 2.0), lPbBot, "LeadShield_Bot_Phys",
                          logicWorld, false, 0, false);

        auto sPbTop = new G4Tubs("LeadShield_Top_Solid", 0.0, curR + tPb, tPb / 2.0, 0.0, 360.0 * deg);
        auto lPbTop = new G4LogicalVolume(sPbTop, fPbMaterial, "LeadShield_Top_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZTop + tPb / 2.0), lPbTop, "LeadShield_Top_Phys",
                          logicWorld, false, 0, false);
    }
}

void DetectorConstruction::ConstructCountingRoomGeometry(G4LogicalVolume* logicWorld)
{
    // 1. Table support under detector:
    G4double zDetBot = -fCrystalHeight / 2.0 - fReflectorThickness - fAlThickness;
    if (fConfig.topology == "coaxial") {
        zDetBot = -fCrystalHeight / 2.0 - 5.0 * mm;
    }
    G4double tTable = std::max(5.0 * mm, fEnvConfig.table_thickness_mm * mm);
    G4double wTable = std::max(200.0 * mm, fEnvConfig.table_width_mm * mm);
    G4double zTableTop = zDetBot - 2.0 * mm;
    G4double zTableCenter = zTableTop - tTable / 2.0;

    if (fAlMaterial) {
        auto sTable = new G4Box("Table_Solid", wTable / 2.0, wTable / 2.0, tTable / 2.0);
        auto lTable = new G4LogicalVolume(sTable, fAlMaterial, "Table_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zTableCenter), lTable, "Table_Phys",
                          logicWorld, false, 0, false);
    }

    // 2. Concrete Counting Room (Walls, Floor, Ceiling):
    G4double dRoom = std::max(1.0 * m, fEnvConfig.room_distance_m * m);
    G4double tWall = std::max(50.0 * mm, fEnvConfig.wall_thickness_mm * mm);

    if (fConcreteMaterial) {
        // Floor at -dRoom
        auto sFloor = new G4Box("RoomFloor_Solid", dRoom, dRoom, tWall / 2.0);
        auto lFloor = new G4LogicalVolume(sFloor, fConcreteMaterial, "RoomFloor_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, -dRoom - tWall / 2.0), lFloor, "RoomFloor_Phys",
                          logicWorld, false, 0, false);

        // Ceiling at +dRoom
        auto sCeil = new G4Box("RoomCeiling_Solid", dRoom + tWall, dRoom + tWall, tWall / 2.0);
        auto lCeil = new G4LogicalVolume(sCeil, fConcreteMaterial, "RoomCeiling_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, +dRoom + tWall / 2.0), lCeil, "RoomCeiling_Phys",
                          logicWorld, false, 0, false);

        // Side Wall -X (West)
        auto sWallW = new G4Box("RoomWallW_Solid", tWall / 2.0, dRoom, dRoom);
        auto lWallW = new G4LogicalVolume(sWallW, fConcreteMaterial, "RoomWallW_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(-dRoom - tWall / 2.0, 0, 0), lWallW, "RoomWallW_Phys",
                          logicWorld, false, 0, false);

        // Side Wall +X (East)
        auto sWallE = new G4Box("RoomWallE_Solid", tWall / 2.0, dRoom, dRoom);
        auto lWallE = new G4LogicalVolume(sWallE, fConcreteMaterial, "RoomWallE_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(+dRoom + tWall / 2.0, 0, 0), lWallE, "RoomWallE_Phys",
                          logicWorld, false, 0, false);

        // Side Wall -Y (South)
        auto sWallS = new G4Box("RoomWallS_Solid", dRoom + tWall, tWall / 2.0, dRoom);
        auto lWallS = new G4LogicalVolume(sWallS, fConcreteMaterial, "RoomWallS_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, -dRoom - tWall / 2.0, 0), lWallS, "RoomWallS_Phys",
                          logicWorld, false, 0, false);

        // Side Wall +Y (North)
        auto sWallN = new G4Box("RoomWallN_Solid", dRoom + tWall, tWall / 2.0, dRoom);
        auto lWallN = new G4LogicalVolume(sWallN, fConcreteMaterial, "RoomWallN_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, +dRoom + tWall / 2.0, 0), lWallN, "RoomWallN_Phys",
                          logicWorld, false, 0, false);
    }
}

