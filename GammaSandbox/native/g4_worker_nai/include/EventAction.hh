#pragma once

#include "G4UserEventAction.hh"
#include "SimConfig.hh"
#include "TrajectoryData.hh"
#include "globals.hh"

class EventAction : public G4UserEventAction {
public:
    explicit EventAction(const SimConfig& config);
    ~EventAction() override = default;

    void BeginOfEventAction(const G4Event* event) override;
    void EndOfEventAction(const G4Event* event) override;

    void AddEdep(G4double edep) { fEdep += edep; }

    bool IsRecordingTrajectories() const { return fRecordThisEvent; }
    void AddTrack(const TrackTrajectory& track);
    void AddStepToCurrentTrack(int trackId, const TrajectoryStep& step);

private:
    SimConfig fConfig;
    G4double fEdep;
    bool fRecordThisEvent{false};
    EventTrajectory fCurrentTrajectory;
    uint64_t fSyncedEpoch{0};
};
