#pragma once

#include "G4VUserPrimaryGeneratorAction.hh"
#include "SimConfig.hh"
#include "globals.hh"

class G4ParticleGun;
class G4ParticleDefinition;
class DetectorConstruction;
class G4Event;

class PrimaryGeneratorAction : public G4VUserPrimaryGeneratorAction {
public:
    PrimaryGeneratorAction(const DetectorConstruction* detector, const SimConfig& config);
    ~PrimaryGeneratorAction() override;

    void GeneratePrimaries(G4Event* anEvent) override;

private:
    const DetectorConstruction* fDetector{nullptr};
    SimConfig fConfig;
    G4ParticleGun* fParticleGun{nullptr};
    G4ParticleDefinition* fGammaDef{nullptr};

    G4double fSourceRadius;
    G4double fSourceZ;
};
