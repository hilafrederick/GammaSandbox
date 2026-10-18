#pragma once

#include "G4VUserPrimaryGeneratorAction.hh"
#include "SimConfig.hh"
#include "AcquisitionClock.hh"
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

    // Mode 1: Radioactive Decay multi-nuclide definitions & CDF
    std::vector<NuclideSourceConfig> fNuclideList;
    std::vector<double> fNuclideCdf;
    AcquisitionClock fAcquisitionClock;

    G4ParticleDefinition* GetOrInstantiateIon(const NuclideSourceConfig& n);

    // Mode 2: Discrete Lines & Coincidence Cascade Groups
    struct DiscreteEmissionBranch {
        int cascade_group = 0;
        double branch_weight = 1.0;
        std::vector<DiscreteLine> lines;
    };
    std::vector<DiscreteEmissionBranch> fDiscreteBranches;
    std::vector<double> fDiscreteBranchCdf;

    // Mode 3: Continuous Binned Spectrum bins & CDF
    std::vector<double> fBinEMinKeV;
    std::vector<double> fBinEMaxKeV;
    std::vector<double> fBinCdf;

    void SyncConfiguration(const SimConfig& config);
    uint64_t fSyncedEpoch{0};
};
