#pragma once
#include "G4UImessenger.hh"
#include "G4UIcmdWithADoubleAndUnit.hh"
#include "G4UIdirectory.hh"

class TimeWindowMessenger : public G4UImessenger
{
public:
    TimeWindowMessenger();
    ~TimeWindowMessenger() override;

    void SetNewValue(G4UIcommand* command, G4String newValues) override;

private:
    G4UIdirectory* fRdmDir;
    G4UIcmdWithADoubleAndUnit* fTimeWindowCmd;
};
