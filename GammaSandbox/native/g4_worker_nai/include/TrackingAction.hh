#pragma once
#include "G4UserTrackingAction.hh"
#include "G4Track.hh"
#include "SimConfig.hh"

class EventAction;

class TrackingAction : public G4UserTrackingAction
{
public:
    TrackingAction(EventAction* eventAction, const SimConfig& config);
    ~TrackingAction() override = default;

    void PreUserTrackingAction(const G4Track* track) override;

private:
    EventAction* fEventAction;
    SimConfig fConfig;
};
