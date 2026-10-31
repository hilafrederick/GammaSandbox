#pragma once

#include "G4Run.hh"
#include "TrajectoryData.hh"
#include "TimingDiagnostics.hh"
#include "TransportProfile.hh"
#include <vector>
#include <map>
#include <string>
#include <cmath>

class Run : public G4Run {
public:
    Run(int channels, double maxEnergy_keV);
    ~Run() override = default;

    void RecordEvent(double edepRaw_keV, int history = -1);
    void RecordPrimary(const std::string& name) { fPrimaryHistories[name]++; }
    TimingDiagnostics& Timing() { return fTiming; }
    TransportProfile& Profile() { return fProfile; }
    const TransportProfile& Profile() const { return fProfile; }
    const TimingDiagnostics& Timing() const { return fTiming; }
    void RecordPrimaryPhoton(double energyKeV) { fPrimaryPhotonHistories[energyKeV]++; }
    void RecordDecayPhoton(double energyKeV) { if (std::isfinite(energyKeV) && energyKeV > 0) fDecayPhotons[std::round(energyKeV * 1e6) / 1e6]++; }
    const std::map<double, long long>& GetDecayPhotons() const { return fDecayPhotons; }
    const std::map<double, long long>& GetPrimaryPhotonHistories() const { return fPrimaryPhotonHistories; }
    const std::map<std::string, long long>& GetPrimaryHistories() const { return fPrimaryHistories; }
    void AddTrajectory(const EventTrajectory& traj);
    void Merge(const G4Run* aRun) override;

    struct Pulse { int history; int channel; };
    const std::vector<Pulse>& GetPulses() const { return fPulses; }
    const std::vector<long long>& GetRawCounts() const { return fRawCounts; }
    int GetChannels() const { return fChannels; }
    double GetMaxEnergy() const { return fMaxEnergy; }
    long long GetScoredEvents() const { return fScoredEvents; }
    const std::vector<EventTrajectory>& GetTrajectories() const { return fTrajectories; }

private:
    TransportProfile fProfile;
    TimingDiagnostics fTiming;
    std::map<std::string, long long> fPrimaryHistories;
    std::map<double, long long> fDecayPhotons;
    std::map<double, long long> fPrimaryPhotonHistories;
    std::vector<Pulse> fPulses;
    int fChannels;
    double fMaxEnergy;
    long long fScoredEvents;
    std::vector<long long> fRawCounts;
    std::vector<EventTrajectory> fTrajectories;
};
