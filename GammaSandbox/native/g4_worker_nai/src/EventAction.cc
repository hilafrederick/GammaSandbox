#include "EventAction.hh"
#include "Run.hh"
#include "DecayWindow.hh"

#include "G4Event.hh"
#include "G4PrimaryVertex.hh"
#include "G4PrimaryParticle.hh"
#include "G4ParticleDefinition.hh"
#include "G4RunManager.hh"
#if defined(G4MULTITHREADED)
#include "G4MTRunManager.hh"
#endif
#include "G4SystemOfUnits.hh"

#include <iostream>
#include <iomanip>
#include <atomic>
#include <chrono>
#include <algorithm>

extern std::atomic<long long> g_EventCounter;
extern std::chrono::steady_clock::time_point g_SimulationStartTime;
std::atomic<int> g_RecordedTrajectoryCount{0};

EventAction::EventAction(const SimConfig& config)
: G4UserEventAction(),
  fConfig(config),
  fEdep(0.0),
  fEventT0(-1.0),
  fRecordThisEvent(false),
  fSyncedEpoch(g_ConfigEpoch.load(std::memory_order_acquire))
{
}

void EventAction::BeginOfEventAction(const G4Event* anEvent)
{
    if (g_AbortRequested.load(std::memory_order_relaxed)) {
#if defined(G4MULTITHREADED)
        if (auto* mrm = G4MTRunManager::GetMasterRunManager()) {
            mrm->AbortRun(false);
        }
#endif
        G4RunManager::GetRunManager()->AbortRun(false);
        return;
    }

    uint64_t curEpoch = g_ConfigEpoch.load(std::memory_order_acquire);
    if (fSyncedEpoch != curEpoch) {
        fConfig = g_ActiveSimConfig;
        fSyncedEpoch = curEpoch;
    }

    fEdep = 0.0;
    fEventT0 = -1.0;
    if (UsesLocalTiming() && fConfig.source.source_mode != "radioactive_decay") fEventT0 = 0;
    fRecordThisEvent = false;

    if (fConfig.record_trajectories.enabled) {
        int maxEvts = fConfig.record_trajectories.max_events;
        if (g_RecordedTrajectoryCount.load(std::memory_order_relaxed) < maxEvts ||
            anEvent->GetEventID() < maxEvts) {
            fRecordThisEvent = true;
            fCurrentTrajectory.event_id = anEvent->GetEventID();
            fCurrentTrajectory.total_edep_keV = 0.0;
            fCurrentTrajectory.tracks.clear();
        }
    }
}

void EventAction::AddTimedEdep(G4double edep, G4double globalTime)
{
    if (!UsesLocalTiming()) { AddEdep(edep); return; }
    auto run = static_cast<Run*>(G4RunManager::GetRunManager()->GetNonConstCurrentRun());
    double localTime = (globalTime - fEventT0) / CLHEP::s;
    if (HasEventT0() && InDecayWindow(localTime, fConfig.time_window_seconds)) {
        AddEdep(edep);
        if (run) run->Timing().maximumScoredTimeSeconds = std::max(run->Timing().maximumScoredTimeSeconds, localTime);
    } else if (run) {
        run->Timing().rejectedDepositSteps++;
        run->Timing().rejectedEnergyKeV += edep / CLHEP::keV;
    }
}

void EventAction::AddTrack(const TrackTrajectory& track)
{
    if (!fRecordThisEvent) return;
    fCurrentTrajectory.tracks.push_back(track);
}

void EventAction::AddStepToCurrentTrack(int trackId, const TrajectoryStep& step)
{
    if (!fRecordThisEvent) return;
    for (auto it = fCurrentTrajectory.tracks.rbegin(); it != fCurrentTrajectory.tracks.rend(); ++it) {
        if (it->track_id == trackId) {
            if (it->steps.size() < 250) {
                it->steps.push_back(step);
            }
            return;
        }
    }
}

void EventAction::EndOfEventAction(const G4Event* anEvent)
{
    if (g_AbortRequested.load(std::memory_order_relaxed)) {
        return;
    }

    // Progress reporting
    if (fConfig.emitProgress) {
        long long c = ++g_EventCounter;
        long long step = std::max(1LL, fConfig.nEvents / 50); // Report ~every 2%
        if (c % step == 0 || c == fConfig.nEvents) {
            double pct = (static_cast<double>(c) / static_cast<double>(fConfig.nEvents)) * 100.0;
            if (pct > 100.0) pct = 100.0;
            auto now = std::chrono::steady_clock::now();
            double elapsed = std::chrono::duration<double>(now - g_SimulationStartTime).count();
            std::cout << "PROGRESS:" << std::fixed << std::setprecision(1) << pct
                      << ":" << std::setprecision(2) << elapsed << std::endl;
        }
    }

    G4double edep_keV = fEdep / CLHEP::keV;

    auto run = static_cast<Run*>(G4RunManager::GetRunManager()->GetNonConstCurrentRun());

    if (run && fConfig.source.source_mode == "radioactive_decay" && anEvent->GetPrimaryVertex() && anEvent->GetPrimaryVertex()->GetPrimary()) {
        auto particle = anEvent->GetPrimaryVertex()->GetPrimary()->GetG4code();
        if (particle) run->RecordPrimary(particle->GetParticleName());
    }

    if (run && (fConfig.source.source_mode == "discrete_lines" || fConfig.source.source_mode == "discrete") &&
        anEvent->GetPrimaryVertex() && anEvent->GetPrimaryVertex()->GetPrimary()) {
        for (auto vertex = anEvent->GetPrimaryVertex(); vertex; vertex = vertex->GetNext())
            for (auto primary = vertex->GetPrimary(); primary; primary = primary->GetNext())
                if (primary->GetG4code() && primary->GetG4code()->GetParticleName() == "gamma")
                    run->RecordPrimaryPhoton(primary->GetKineticEnergy() / CLHEP::keV);
    }

    // Record spectrum edep
    if (edep_keV > 0.0 && run) {
        run->RecordEvent(edep_keV, fConfig.source.record_pulses ? anEvent->GetEventID() : -1);
    }

    // Record trajectory if enabled
    if (fRecordThisEvent && run && !fCurrentTrajectory.tracks.empty()) {
        fCurrentTrajectory.total_edep_keV = edep_keV;
        int maxEvts = fConfig.record_trajectories.max_events;
        if (g_RecordedTrajectoryCount.fetch_add(1) < maxEvts) {
            run->AddTrajectory(fCurrentTrajectory);
        }
    }
}
