#include "ActionInitialization.hh"
#include "PrimaryGeneratorAction.hh"
#include "RunAction.hh"
#include "EventAction.hh"
#include "TrackingAction.hh"
#include "SteppingAction.hh"
#include "DetectorConstruction.hh"

ActionInitialization::ActionInitialization(const DetectorConstruction* detector, const SimConfig& config)
: G4VUserActionInitialization(),
  fDetector(detector),
  fConfig(config)
{
}

void ActionInitialization::BuildForMaster() const
{
    SetUserAction(new RunAction(fConfig));
}

void ActionInitialization::Build() const
{
    SetUserAction(new PrimaryGeneratorAction(fDetector, fConfig));
    SetUserAction(new RunAction(fConfig));

    auto eventAction = new EventAction(fConfig);
    SetUserAction(eventAction);

    SetUserAction(new TrackingAction(eventAction, fConfig));
    SetUserAction(new SteppingAction(eventAction, fDetector));
}
