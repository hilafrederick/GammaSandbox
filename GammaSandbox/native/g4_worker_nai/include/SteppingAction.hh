#pragma once

#include "G4UserSteppingAction.hh"

class EventAction;
class DetectorConstruction;

class SteppingAction : public G4UserSteppingAction {
public:
    SteppingAction(EventAction* eventAction, const DetectorConstruction* detConstruction);
    ~SteppingAction() override = default;

    void UserSteppingAction(const G4Step* step) override;

private:
    EventAction* fEventAction{nullptr};
    const DetectorConstruction* fDetConstruction{nullptr};
};
