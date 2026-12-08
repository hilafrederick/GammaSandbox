#pragma once

#include "G4VUserDetectorConstruction.hh"
#include "G4RotationMatrix.hh"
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
    double z_center = 0.0;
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

    double z_mar_center = 0.0;
    double v_total = 0.0;
};

class DetectorConstruction : public G4VUserDetectorConstruction {
public:
    explicit DetectorConstruction(const DetectorConfig& config, 
                                 const SourceConfig& sourceConfig = SourceConfig(),
                                 const EnvironmentConfig& envConfig = EnvironmentConfig(),
                                 const std::vector<CustomMaterialConfig>& customMaterials = {});
    ~DetectorConstruction() override { delete fDetRot; }

    G4VPhysicalVolume* Construct() override;
    void UpdateGeometryConfig(const DetectorConfig& config,
                              const SourceConfig& sourceConfig,
                              const EnvironmentConfig& envConfig,
                              const std::vector<CustomMaterialConfig>& customMaterials = {});

    const G4LogicalVolume* GetCrystalVolume() const { return fCrystalVolume; }
    const G4LogicalVolume* GetEnvelopeVolume() const { return fEnvelopeVolume; }
    G4double GetSourceRadius() const { return fSourceRadius; }
    G4double GetFrontWindowZ() const;
    G4double GetSourceZPosition(G4double standoffMm, bool inWell) const;
    G4double GetSourceMaxRadius(bool inWell) const;
    const G4RotationMatrix* GetDetectorRotation() const { return fDetRot; }
    const DetectorConfig& GetConfig() const { return fConfig; }
    const SourceConfig& GetSourceConfig() const { return fSourceConfig; }
    const EnvironmentConfig& GetEnvConfig() const { return fEnvConfig; }
    const MatrixSamplingBounds& GetMatrixSamplingBounds() const { return fMatrixBounds; }
    bool IsWellType() const { return fConfig.topology == "well_type"; }
    bool IsCoaxial() const { return fConfig.topology == "coaxial"; }

private:
    void DefineMaterials();
    G4Material* ResolveStructuralMaterial(const std::string& matName) const;
    G4Material* ResolveOpticalWindowMaterial() const;
    G4Material* ResolveShieldMaterial(const std::string& matName, G4Material* defaultMat) const;
    G4Material* ResolveCustomObjectMaterial(const std::string& matName) const;
    G4double GetEffectiveCopperCupThickness() const;
    G4double GetEffectiveOpticalWindowThickness() const;
    G4double GetEffectiveOuterRadius() const;
    G4VPhysicalVolume* ConstructGeometry();
    G4VPhysicalVolume* PlaceMasterEnvelope(G4LogicalVolume* envelopeLog, G4LogicalVolume* logicWorld, G4double zEnvMid);

    G4VPhysicalVolume* ConstructSolidCylinderGeometry(G4LogicalVolume* logicWorld);
    G4VPhysicalVolume* ConstructIndependentGeometry(G4LogicalVolume* logicWorld);
    G4VPhysicalVolume* ConstructWellTypeGeometry(G4LogicalVolume* logicWorld);
    G4VPhysicalVolume* ConstructCoaxialGeometry(G4LogicalVolume* logicWorld);

    void ConstructVialGeometry(G4LogicalVolume* logicWorld);
    void ConstructMarinelliGeometry(G4LogicalVolume* logicWorld);
    void ConstructEncapsulatedSourceGeometry(G4LogicalVolume* logicWorld);

    struct EnvironmentBounds {
        G4double rDetMax = 0.0;
        G4double rCav = 0.0;
        G4double zDetBot = 0.0;
        G4double zSourceTop = 0.0;
        G4double zCavBot = 0.0;
        G4double zCavTop = 0.0;
        G4double rShieldOuter = 0.0;
        G4double zShieldBot = 0.0;
        G4double zShieldTop = 0.0;
        G4double zTableTop = 0.0;
        G4double xTableCenter = 0.0;
        G4double lTableX = 0.0;
        G4double wTableY = 0.0;
        G4double zFloor = 0.0;
        G4double zCeiling = 0.0;
        G4double dRoom = 0.0;
        G4double tWall = 0.0;
        G4double xyMax = 0.0;
        G4double zMin = 0.0;
        G4double zMax = 0.0;
    };

    EnvironmentBounds ComputeEnvironmentBounds() const;
    void ConstructEnvironmentGeometry(G4LogicalVolume* logicWorld);
    void ConstructLeadShieldGeometry(G4LogicalVolume* logicWorld);
    void ConstructCountingRoomGeometry(G4LogicalVolume* logicWorld);
    void ConstructCustomObjectsGeometry(G4LogicalVolume* logicWorld);

    DetectorConfig fConfig;
    SourceConfig fSourceConfig;
    EnvironmentConfig fEnvConfig;
    std::vector<CustomMaterialConfig> fCustomMaterials;
    G4LogicalVolume* fCrystalVolume{nullptr};
    G4LogicalVolume* fEnvelopeVolume{nullptr};
    G4Material* fDetectorMaterial{nullptr};
    G4Material* fMediumMaterial{nullptr};
    G4Material* fMatrixMaterial{nullptr};
    G4Material* fContainerMaterial{nullptr};
    G4Material* fPbMaterial{nullptr};
    G4Material* fSnMaterial{nullptr};
    G4Material* fCuMaterial{nullptr};
    G4Material* fConcreteMaterial{nullptr};
    G4Material* fAlMaterial{nullptr};
    G4Material* fBeMaterial{nullptr};
    G4Material* fCarbonMaterial{nullptr};
    G4Material* fGlassMaterial{nullptr};
    G4Material* fPmtMaterial{nullptr};
    G4Material* fVacuumMaterial{nullptr};
    MatrixSamplingBounds fMatrixBounds;

    G4double fCrystalRadius;
    G4double fCrystalHeight;
    G4double fReflectorThickness;
    G4double fAlThickness;
    G4double fWindowThickness;
    G4double fLightGuideThickness;
    G4double fSourceRadius;
    G4RotationMatrix* fDetRot{nullptr};
};
