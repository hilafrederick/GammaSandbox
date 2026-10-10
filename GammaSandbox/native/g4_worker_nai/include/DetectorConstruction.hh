#pragma once

#include "G4VUserDetectorConstruction.hh"
#include "SimConfig.hh"
#include "globals.hh"

class G4VPhysicalVolume;
class G4LogicalVolume;
class G4Material;

struct MatrixSamplingBounds {
    std::string geometry = "point_disk"; // "point_disk", "cylinder_vial", "marinelli"

    // cylinder_vial:
    double r_matrix = 0.0;
    double z_bot = 0.0;
    double z_top = 0.0;
    double h_fill = 0.0;

    // marinelli:
    double r_ann_in = 0.0;
    double r_ann_out = 0.0;
    double z_ann_bot = 0.0;
    double z_ann_top = 0.0;
    double v_ann = 0.0;

    double r_top = 0.0;
    double z_top_bot = 0.0;
    double z_top_top = 0.0;
    double v_top = 0.0;

    double v_total = 0.0;
};

class DetectorConstruction : public G4VUserDetectorConstruction {
public:
    explicit DetectorConstruction(const DetectorConfig& config, const SourceConfig& sourceConfig = SourceConfig());
    ~DetectorConstruction() override = default;

    G4VPhysicalVolume* Construct() override;

    const G4LogicalVolume* GetCrystalVolume() const { return fCrystalVolume; }
    G4double GetSourceRadius() const { return fSourceRadius; }
    G4double GetFrontWindowZ() const;
    G4double GetSourceZPosition(G4double standoffMm, bool inWell) const;
    G4double GetSourceMaxRadius(bool inWell) const;
    const DetectorConfig& GetConfig() const { return fConfig; }
    const SourceConfig& GetSourceConfig() const { return fSourceConfig; }
    const MatrixSamplingBounds& GetMatrixSamplingBounds() const { return fMatrixBounds; }
    bool IsWellType() const { return fConfig.topology == "well_type"; }
    bool IsCoaxial() const { return fConfig.topology == "coaxial"; }

private:
    void DefineMaterials();
    G4VPhysicalVolume* ConstructGeometry();

    G4VPhysicalVolume* ConstructSolidCylinderGeometry(G4LogicalVolume* logicWorld);
    G4VPhysicalVolume* ConstructWellTypeGeometry(G4LogicalVolume* logicWorld);
    G4VPhysicalVolume* ConstructCoaxialGeometry(G4LogicalVolume* logicWorld);

    void ConstructVialGeometry(G4LogicalVolume* logicWorld);
    void ConstructMarinelliGeometry(G4LogicalVolume* logicWorld);

    DetectorConfig fConfig;
    SourceConfig fSourceConfig;
    G4LogicalVolume* fCrystalVolume{nullptr};
    G4Material* fDetectorMaterial{nullptr};
    G4Material* fMatrixMaterial{nullptr};
    G4Material* fContainerMaterial{nullptr};
    MatrixSamplingBounds fMatrixBounds;

    G4double fCrystalRadius;
    G4double fCrystalHeight;
    G4double fReflectorThickness;
    G4double fAlThickness;
    G4double fSourceRadius;
};
