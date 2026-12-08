#pragma once

#include "G4VModularPhysicsList.hh"
#include "PhysicsConfig.hh"

class PhysicsList : public G4VModularPhysicsList {
public:
    explicit PhysicsList(const PhysicsConfig& config = {});
    ~PhysicsList() override = default;

    void SetCuts() override;
    void ConstructProcess() override;
    const std::string& ConstructorDefaultsJson() const { return fDefaultsJson; }
private:
    PhysicsConfig fConfig;
    std::string fDefaultsJson = "{}";
    bool fDefaultCorrelatedGamma = false;
};
