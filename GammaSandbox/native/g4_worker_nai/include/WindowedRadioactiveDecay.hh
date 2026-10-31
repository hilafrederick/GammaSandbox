#pragma once
#include "G4RadioactiveDecay.hh"
#include "G4RadioactiveDecayPhysics.hh"

class WindowedRadioactiveDecay : public G4RadioactiveDecay {
public:
    G4double AtRestGetPhysicalInteractionLength(const G4Track&, G4ForceCondition*) override;
    G4VParticleChange* DecayIt(const G4Track&, const G4Step&) override;
protected:
    G4double GetMeanFreePath(const G4Track&, G4double, G4ForceCondition*) override;
};

class WindowedRadioactiveDecayPhysics : public G4RadioactiveDecayPhysics {
public:
    void ConstructProcess() override;
};
