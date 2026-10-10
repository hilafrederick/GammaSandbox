#pragma once

#include "G4Run.hh"
#include "TrajectoryData.hh"
#include <vector>

class Run : public G4Run {
public:
    Run(int channels, double maxEnergy_keV);
    ~Run() override = default;

    void RecordEvent(double edepRaw_keV);
    void AddTrajectory(const EventTrajectory& traj);
    void Merge(const G4Run* aRun) override;

    const std::vector<long long>& GetRawCounts() const { return fRawCounts; }
    int GetChannels() const { return fChannels; }
    double GetMaxEnergy() const { return fMaxEnergy; }
    long long GetScoredEvents() const { return fScoredEvents; }
    const std::vector<EventTrajectory>& GetTrajectories() const { return fTrajectories; }

private:
    int fChannels;
    double fMaxEnergy;
    long long fScoredEvents;
    std::vector<long long> fRawCounts;
    std::vector<EventTrajectory> fTrajectories;
};
