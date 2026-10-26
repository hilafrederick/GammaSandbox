#include "TimeWindowMessenger.hh"
#include "SimConfig.hh"
#include "G4SystemOfUnits.hh"

TimeWindowMessenger::TimeWindowMessenger()
{
    fRdmDir = new G4UIdirectory("/process/had/rdm/");
    fRdmDir->SetGuidance("Radioactive decay process controls");

    fTimeWindowCmd = new G4UIcmdWithADoubleAndUnit("/process/had/rdm/timeWindow", this);
    fTimeWindowCmd->SetGuidance("Set observation time window for radioactive decay events (e.g. 10.0 microsecond).");
    fTimeWindowCmd->SetParameterName("TimeWindow", false);
    fTimeWindowCmd->SetUnitCategory("Time");
    fTimeWindowCmd->SetDefaultValue(10.0);
    fTimeWindowCmd->SetDefaultUnit("microsecond");
    fTimeWindowCmd->AvailableForStates(G4State_PreInit, G4State_Idle);
}

TimeWindowMessenger::~TimeWindowMessenger()
{
    delete fTimeWindowCmd;
    delete fRdmDir;
}

void TimeWindowMessenger::SetNewValue(G4UIcommand* command, G4String newValues)
{
    if (command == fTimeWindowCmd) {
        G4double val = fTimeWindowCmd->GetNewDoubleValue(newValues);
        g_TimeWindowSeconds.store(val / CLHEP::s, std::memory_order_release);
    }
}
