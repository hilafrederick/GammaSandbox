#include "WindowedRadioactiveDecay.hh"
#include "DecayWindow.hh"
#include "EventAction.hh"
#include "Run.hh"
#include "SimConfig.hh"
#include "G4DynamicParticle.hh"
#include "G4DecayTable.hh"
#include "G4NuclearDecay.hh"
#include "G4EmParameters.hh"
#include "G4GenericIon.hh"
#include "G4Gamma.hh"
#include "G4Ions.hh"
#include "G4LossTableManager.hh"
#include "G4PhysicsListHelper.hh"
#include "G4RunManager.hh"
#include "G4SystemOfUnits.hh"
#include "G4Track.hh"
#include "G4Triton.hh"
#include "G4UAtomicDeexcitation.hh"
#include "Randomize.hh"
#include <cfloat>
#include <cmath>

namespace {
bool Local() { return g_ActiveSimConfig.source.timing_policy == "local_decay_block_v1"; }
enum class Owner { Root, Descendant, SeparateRoot, Boundary };
Owner Ownership(const G4Track& track, G4VRadioactiveDecay& decay) {
    if (track.GetParentID() == 0) return Owner::Root;
    auto ion = dynamic_cast<const G4Ions*>(track.GetDefinition());
    if (!ion) return Owner::Boundary;
    // Match inventory ownership by state, not just (Z,A); de-excitation to a ground-state root still belongs here.
    for (const auto& root : g_ActiveSimConfig.source.nuclides) {
        bool sameState = root.isomer_energy_kev > 0 ? std::abs(ion->GetExcitationEnergy()/CLHEP::keV - root.isomer_energy_kev) < 1e-3 :
            root.isomer_level > 0 ? ion->GetIsomerLevel() == root.isomer_level : ion->GetExcitationEnergy() <= 1e-6 * CLHEP::keV;
        const auto rootFloat = root.float_level_base.empty() ? G4Ions::G4FloatLevelBase::no_Float
            : G4Ions::FloatLevelBase(root.float_level_base[0]);
        if (root.z == ion->GetAtomicNumber() && root.a == ion->GetAtomicMass() && sameState &&
            ion->GetFloatLevelBase() == rootFloat) return Owner::SeparateRoot;
    }
    if (ion->GetAtomicNumber() == 84 && (ion->GetAtomicMass() == 212 || ion->GetAtomicMass() == 214))
        return Owner::Descendant;
    if (ion->GetExcitationEnergy() > 1e-6 * CLHEP::keV) {
        auto table = decay.GetDecayTable(ion);
        if (!table || table->entries() == 0) return Owner::Boundary;
        for (int i = 0; i < table->entries(); ++i) {
            auto channel = dynamic_cast<G4NuclearDecay*>(table->GetDecayChannel(i));
            if (!channel || (channel->GetBR() > 0 && channel->GetDecayMode() != IT)) return Owner::Boundary;
        }
        return Owner::Descendant;
    }
    return Owner::Boundary;
}
Run* CurrentRun() { return static_cast<Run*>(G4RunManager::GetRunManager()->GetNonConstCurrentRun()); }
}

G4double WindowedRadioactiveDecay::AtRestGetPhysicalInteractionLength(const G4Track& track, G4ForceCondition* condition) {
    if (!Local() || !IsApplicable(*track.GetDefinition()))
        return G4RadioactiveDecay::AtRestGetPhysicalInteractionLength(track, condition);
    // Scheduling is immediate. DecayIt performs the one physical at-rest waiting-time draw.
    *condition = NotForced;
    return 0;
}

G4double WindowedRadioactiveDecay::GetMeanFreePath(const G4Track& track, G4double previous, G4ForceCondition* condition) {
    const auto owner = Local() ? Ownership(track, *this) : Owner::Root;
    if (Local() && owner != Owner::Root && owner != Owner::Descendant) {
        *condition = NotForced;
        return DBL_MAX; // Disable its nuclear decay in flight; retain all recoil transport and stopping.
    }
    return G4RadioactiveDecay::GetMeanFreePath(track, previous, condition);
}

G4VParticleChange* WindowedRadioactiveDecay::DecayIt(const G4Track& track, const G4Step& step) {
    if (!Local()) return G4RadioactiveDecay::DecayIt(track, step);
    auto owner = Ownership(track, *this);
    auto run = CurrentRun();
    auto stop = [&]() -> G4VParticleChange* {
        fParticleChangeForRadDecay.Initialize(track);
        fParticleChangeForRadDecay.SetNumberOfSecondaries(0);
        fParticleChangeForRadDecay.ProposeLocalEnergyDeposit(0);
        fParticleChangeForRadDecay.ProposeTrackStatus(fStopAndKill);
        ClearNumberOfInteractionLengthLeft();
        return &fParticleChangeForRadDecay;
    };
    if (owner == Owner::SeparateRoot || owner == Owner::Boundary) {
        if (run) (owner == Owner::SeparateRoot ? run->Timing().independentlyOwnedDecays : run->Timing().boundaryDecays)
            [track.GetDefinition()->GetParticleName()]++;
        return stop(); // Only invoked after stopping or as a decay process; never delete moving recoil energy.
    }
    const bool atRest = track.GetTrackStatus() == fStopButAlive;
    double delay = 0;
    if (owner != Owner::Root && atRest) {
        double tau = track.GetDefinition()->GetPDGLifeTime();
        if (tau > 0) delay = -std::log(G4UniformRand()) * tau;
    }
    const double decayTime = track.GetGlobalTime() + delay;
    const double window = g_TimeWindowSeconds.load(std::memory_order_acquire) * CLHEP::s;
    if (!InDecayWindow(decayTime, window)) {
        if (run) run->Timing().lateDecays[track.GetDefinition()->GetParticleName()]++;
        return stop();
    }
    if (owner == Owner::Root) {
        auto action = const_cast<EventAction*>(static_cast<const EventAction*>(G4RunManager::GetRunManager()->GetUserEventAction()));
        if (action) action->SetEventT0(0);
        if (run) run->Timing().rootDecays++;
    } else if (run) run->Timing().descendantDecays[track.GetDefinition()->GetParticleName()]++;
    if (run) run->Timing().maximumAcceptedDecayTimeSeconds = std::max(run->Timing().maximumAcceptedDecayTimeSeconds, decayTime / CLHEP::s);

    // Use the installed RDM's decay channels and electromagnetic de-excitation, but suppress its second waiting-time draw.
    // Change only this track's transient status, never a shared ion definition or lifetime.
    auto mutableTrack = const_cast<G4Track*>(&track);
    const auto originalStatus = track.GetTrackStatus();
    mutableTrack->SetTrackStatus(fAlive);
    G4VParticleChange* result = nullptr;
    try { result = G4RadioactiveDecay::DecayIt(track, step); }
    catch (...) { mutableTrack->SetTrackStatus(originalStatus); throw; }
    mutableTrack->SetTrackStatus(originalStatus);
    for (int i = 0; i < result->GetNumberOfSecondaries(); ++i) {
        auto secondary = result->GetSecondary(i);
        secondary->SetGlobalTime(secondary->GetGlobalTime() + delay);
        if (run && g_ActiveSimConfig.source.record_decay_photons && secondary->GetDefinition() == G4Gamma::Gamma())
            run->RecordDecayPhoton(secondary->GetKineticEnergy() / CLHEP::keV);
    }
    fParticleChangeForRadDecay.ProposeLocalTime(track.GetLocalTime() + delay);
    return result;
}

void WindowedRadioactiveDecayPhysics::ConstructProcess() {
    // Match the installed Geant4 11.4.3 RDM constructor's EM/atomic-relaxation setup.
    G4EmParameters::Instance()->SetAuger(true);
    G4EmParameters::Instance()->SetDeexcitationIgnoreCut(true);
    auto manager = G4LossTableManager::Instance();
    if (!manager->AtomDeexcitation()) {
        manager->SetAtomDeexcitation(new G4UAtomicDeexcitation());
        manager->ResetParameters();
    }
    auto helper = G4PhysicsListHelper::GetPhysicsListHelper();
    helper->RegisterProcess(new WindowedRadioactiveDecay(), G4GenericIon::GenericIon());
    helper->RegisterProcess(new WindowedRadioactiveDecay(), G4Triton::Triton());
}
