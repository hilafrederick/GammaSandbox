#include "PhysicsList.hh"

#include "G4EmStandardPhysics_option4.hh"
#include "G4DecayPhysics.hh"
#include "G4RadioactiveDecayPhysics.hh"
#include "G4SystemOfUnits.hh"

PhysicsList::PhysicsList() : G4VModularPhysicsList()
{
    SetVerboseLevel(0);

    // Advanced low-energy electromagnetic physics: Penelope/Livermore, Doppler broadening, etc.
    RegisterPhysics(new G4EmStandardPhysics_option4());

    // Particle decay physics
    RegisterPhysics(new G4DecayPhysics());

    // Radioactive decay physics
    RegisterPhysics(new G4RadioactiveDecayPhysics());
}

void PhysicsList::SetCuts()
{
    G4VModularPhysicsList::SetCuts();
    SetDefaultCutValue(0.1 * mm);
}
