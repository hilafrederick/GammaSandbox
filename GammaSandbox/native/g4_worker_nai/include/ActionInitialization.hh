#pragma once

#include "G4VUserActionInitialization.hh"
#include "SimConfig.hh"

class DetectorConstruction;

class ActionInitialization : public G4VUserActionInitialization {
public:
    ActionInitialization(const DetectorConstruction* detector, const SimConfig& config);
    ~ActionInitialization() override = default;

    void BuildForMaster() const override;
    void Build() const override;

private:
    const DetectorConstruction* fDetector{nullptr};
    SimConfig fConfig;
};
