#include "SteppingAction.hh"
#include "EventAction.hh"
#include "DetectorConstruction.hh"

#include "G4Step.hh"
#include "G4LogicalVolume.hh"
#include "G4VProcess.hh"
#include "G4SystemOfUnits.hh"

SteppingAction::SteppingAction(EventAction* eventAction, const DetectorConstruction* detConstruction)
: G4UserSteppingAction(),
  fEventAction(eventAction),
  fDetConstruction(detConstruction)
{
}

void SteppingAction::UserSteppingAction(const G4Step* step)
{
    fCrystalVolume = fDetConstruction ? fDetConstruction->GetCrystalVolume() : nullptr;

    auto touchable = step->GetPreStepPoint()->GetTouchableHandle();
    if (touchable && touchable->GetVolume()) {
        if (touchable->GetVolume()->GetLogicalVolume() == fCrystalVolume) {
            G4double edep = step->GetTotalEnergyDeposit();
            if (edep > 0.0) {
                fEventAction->AddTimedEdep(edep, step->GetPostStepPoint()->GetGlobalTime());
            }
        }
    }

    // Trajectory tracking
    if (fEventAction && fEventAction->IsRecordingTrajectories()) {
        auto track = step->GetTrack();
        const G4String& pName = track->GetDefinition()->GetParticleName();

        // Discard non-interacting neutrinos from trajectory recording (cannot interact or be detected)
        if (pName == "anti_nu_e" || pName == "nu_e" ||
            pName == "anti_nu_mu" || pName == "nu_mu" ||
            pName == "anti_nu_tau" || pName == "nu_tau" ||
            pName.find("nu_") != std::string::npos ||
            pName.find("neutrino") != std::string::npos) {
            return;
        }

        int trackId = track->GetTrackID();
        int parentId = track->GetParentID();

        // If step 1, record starting point
        if (track->GetCurrentStepNumber() == 1) {
            auto prePoint = step->GetPreStepPoint();
            auto prePos = prePoint->GetPosition();
            TrackTrajectory trk;
            trk.track_id = trackId;
            trk.parent_id = parentId;
            trk.particle = track->GetDefinition()->GetParticleName();
            trk.charge = track->GetDefinition()->GetPDGCharge();
            trk.initial_energy_keV = prePoint->GetKineticEnergy() / CLHEP::keV;

            TrajectoryStep s0;
            s0.x_mm = prePos.x() / CLHEP::mm;
            s0.y_mm = prePos.y() / CLHEP::mm;
            s0.z_mm = prePos.z() / CLHEP::mm;
            s0.edep_keV = 0.0;
            s0.process = "init";
            std::string preVol = "World";
            if (prePoint->GetTouchableHandle() && prePoint->GetTouchableHandle()->GetVolume()) {
                preVol = prePoint->GetTouchableHandle()->GetVolume()->GetName();
            }
            s0.volume = preVol;
            trk.steps.push_back(s0);
            fEventAction->AddTrack(trk);
        }

        // Record post-step point
        auto postPoint = step->GetPostStepPoint();
        auto postPos = postPoint->GetPosition();
        TrajectoryStep s;
        s.x_mm = postPos.x() / CLHEP::mm;
        s.y_mm = postPos.y() / CLHEP::mm;
        s.z_mm = postPos.z() / CLHEP::mm;
        s.edep_keV = step->GetTotalEnergyDeposit() / CLHEP::keV;
        
        std::string procName = "Transportation";
        if (const auto proc = postPoint->GetProcessDefinedStep()) {
            procName = proc->GetProcessName();
        }
        s.process = procName;

        std::string postVol = "World";
        if (postPoint->GetTouchableHandle() && postPoint->GetTouchableHandle()->GetVolume()) {
            postVol = postPoint->GetTouchableHandle()->GetVolume()->GetName();
        }
        s.volume = postVol;

        fEventAction->AddStepToCurrentTrack(trackId, s);
    }
}
