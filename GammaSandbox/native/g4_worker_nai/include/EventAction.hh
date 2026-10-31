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
    void AddTimedEdep(G4double edep, G4double globalTime);
    bool UsesLocalTiming() const { return fConfig.source.timing_policy == "local_decay_block_v1"; }

    void SetEventT0(G4double t) { if (fEventT0 < 0.0) fEventT0 = t; }
    G4double GetEventT0() const { return fEventT0; }
    bool HasEventT0() const { return fEventT0 >= 0.0; }

    bool IsRecordingTrajectories() const { return fRecordThisEvent; }
    void AddTrack(const TrackTrajectory& track);
    void AddStepToCurrentTrack(int trackId, const TrajectoryStep& step);

private:
    SimConfig fConfig;
    G4double fEdep;
    G4double fEventT0{-1.0};
    bool fRecordThisEvent{false};
    EventTrajectory fCurrentTrajectory;
    uint64_t fSyncedEpoch{0};
};
