#include "Run.hh"

Run::Run(int channels, double maxEnergy_keV)
: G4Run(),
  fChannels(channels),
  fMaxEnergy(maxEnergy_keV),
  fScoredEvents(0),
  fRawCounts(channels, 0)
{
}

void Run::RecordEvent(double edepRaw_keV, int history)
{
    if (edepRaw_keV <= 0.0) return;

    fScoredEvents++;

    double binWidth = fMaxEnergy / static_cast<double>(fChannels);
    if (binWidth <= 0.0) return;

    int binRaw = static_cast<int>(edepRaw_keV / binWidth);
    if (binRaw >= 0 && binRaw < fChannels) {
        fRawCounts[binRaw]++;
        if (history >= 0) fPulses.push_back({history, binRaw});
    }
}

void Run::AddTrajectory(const EventTrajectory& traj)
{
    fTrajectories.push_back(traj);
}

void Run::Merge(const G4Run* aRun)
{
    const auto localRun = static_cast<const Run*>(aRun);
    if (localRun) {
        fProfile.Merge(localRun->fProfile);
        for (const auto& item : localRun->fDecayPhotons) fDecayPhotons[item.first] += item.second;
        fTiming.Merge(localRun->fTiming);
        fScoredEvents += localRun->fScoredEvents;
        for (const auto& item : localRun->fPrimaryHistories) fPrimaryHistories[item.first] += item.second;
        for (const auto& item : localRun->fPrimaryPhotonHistories) fPrimaryPhotonHistories[item.first] += item.second;
        fPulses.insert(fPulses.end(), localRun->fPulses.begin(), localRun->fPulses.end());
        for (int i = 0; i < fChannels && i < static_cast<int>(localRun->fRawCounts.size()); ++i) {
            fRawCounts[i] += localRun->fRawCounts[i];
        }
        fTrajectories.insert(fTrajectories.end(),
                             localRun->fTrajectories.begin(),
                             localRun->fTrajectories.end());
    }

    G4Run::Merge(aRun);
}
