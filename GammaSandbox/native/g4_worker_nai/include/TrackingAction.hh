#pragma once
#include "G4UserTrackingAction.hh"
#include "G4Track.hh"
#include "SimConfig.hh"
#include "TransportProfile.hh"

class EventAction;

class TrackingAction : public G4UserTrackingAction
{
public:
    TrackingAction(EventAction* eventAction, const SimConfig& config);
    ~TrackingAction() override = default;

    void PreUserTrackingAction(const G4Track* track) override;
    void PostUserTrackingAction(const G4Track* track) override;

private:
    TransportProfile::Category* fProfileCategory{nullptr};
    std::chrono::steady_clock::time_point fTrackStart;
    EventAction* fEventAction;
    SimConfig fConfig;
};
