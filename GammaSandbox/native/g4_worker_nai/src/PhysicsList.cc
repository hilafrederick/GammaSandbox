#include "PhysicsList.hh"
#include "WindowedRadioactiveDecay.hh"

#include "G4EmStandardPhysics_option4.hh"
#include "G4EmStandardPhysics_option1.hh"
#include "G4EmStandardPhysics_option2.hh"
#include "G4EmStandardPhysics_option3.hh"
#include "G4EmLivermorePhysics.hh"
#include "G4EmPenelopePhysics.hh"
#include "G4EmParameters.hh"
#include "G4ParticleTable.hh"
#include "G4ProcessManager.hh"
#include "G4Threading.hh"
#include "PhysicsReport.hh"
#include "G4DecayPhysics.hh"
#include "G4RadioactiveDecayPhysics.hh"
#include "G4NuclearLevelData.hh"
#include "G4DeexPrecoParameters.hh"
#include "G4SystemOfUnits.hh"
#include <stdexcept>

PhysicsList::PhysicsList(const PhysicsConfig& config) : G4VModularPhysicsList(), fConfig(config)
{
    fConfig.Validate();
    SetVerboseLevel(0);

    // Each constructor resets G4EmParameters and supplies its own models/defaults.
    switch (fConfig.constructor) {
    case EmConstructor::Option1: RegisterPhysics(new G4EmStandardPhysics_option1()); break;
    case EmConstructor::Option2: RegisterPhysics(new G4EmStandardPhysics_option2()); break;
    case EmConstructor::Option3: RegisterPhysics(new G4EmStandardPhysics_option3()); break;
    case EmConstructor::Option4: RegisterPhysics(new G4EmStandardPhysics_option4()); break;
    case EmConstructor::Livermore: RegisterPhysics(new G4EmLivermorePhysics()); break;
    case EmConstructor::Penelope: RegisterPhysics(new G4EmPenelopePhysics()); break;
    }
    if (fConfig.rayleigh == ProcessOverride::Disabled && fConfig.HasRayleigh())
        G4EmParameters::Instance()->SetGeneralProcessActive(false);

    // Particle decay physics
    RegisterPhysics(new G4DecayPhysics());

    // Radioactive decay physics
    RegisterPhysics(new WindowedRadioactiveDecayPhysics());

    // G4DeexPrecoParameters::SetCorrelatedGamma silently no-ops outside master PreInit.
    // Apply it here before /run/initialize constructs G4PhotonEvaporation on master or workers.
    auto deex = G4NuclearLevelData::GetInstance()->GetParameters();
    static const bool kGeant4DefaultCorrelatedGamma = deex->CorrelatedGamma();
    fDefaultCorrelatedGamma = kGeant4DefaultCorrelatedGamma;
    deex->SetCorrelatedGamma(fConfig.correlatedGamma);
    if (deex->CorrelatedGamma() != fConfig.correlatedGamma) {
        throw std::runtime_error("Cannot configure correlatedGamma outside Geant4 PreInit on master thread");
    }
}

void PhysicsList::SetCuts()
{
    // Preserve the measured legacy 0.1 mm cuts (including the unexposed proton cut).
    G4VModularPhysicsList::SetCuts();
    SetDefaultCutValue(0.1 * mm);
    SetCutValue(fConfig.gammaCutMm * mm, "gamma");
    SetCutValue(fConfig.electronCutMm * mm, "e-");
    SetCutValue(fConfig.positronCutMm * mm, "e+");
}

void PhysicsList::ConstructProcess()
{
    G4VModularPhysicsList::ConstructProcess();
    if (G4Threading::IsMasterThread() && fDefaultsJson == "{}") {
        auto p = G4EmParameters::Instance();
        std::ostringstream s;
        s << std::boolalpha << "{\"fluorescence\":" << p->Fluo()
          << ",\"auger\":" << (p->Fluo() && p->Auger())
          << ",\"deexcitationIgnoreCut\":" << p->DeexcitationIgnoreCut()
          << ",\"rayleigh\":" << PhysicsProcessActive("gamma", "Rayl")
          << ",\"electronBremsstrahlung\":" << PhysicsProcessActive("e-", "eBrem")
          << ",\"positronBremsstrahlung\":" << PhysicsProcessActive("e+", "eBrem")
          << ",\"correlatedGamma\":" << fDefaultCorrelatedGamma << "}";
        fDefaultsJson = s.str();
    }
    // RDM sets Auger=true and ignore-cut=true in ConstructProcess. Apply explicit
    // relaxation overrides afterwards, before atomic de-excitation/table initialization.
    // Never couple fluorescence to the ignore-cut policy.
    auto p = G4EmParameters::Instance();
    if (fConfig.fluorescence != ProcessOverride::Default)
        p->SetFluo(fConfig.fluorescence == ProcessOverride::Enabled);
    if (fConfig.auger != ProcessOverride::Default)
        p->SetAuger(fConfig.auger == ProcessOverride::Enabled);

    auto setProcess = [](const char* particle, const char* name, ProcessOverride setting) {
        if (setting == ProcessOverride::Default) return;
        auto pm = G4ParticleTable::GetParticleTable()->FindParticle(particle)->GetProcessManager();
        auto list = pm->GetProcessList();
        bool found = false;
        for (int i = 0; i < pm->GetProcessListLength(); ++i) {
            auto item = (*list)[i];
            if (item->GetProcessName() == name) {
                // Activation toggles are rejected by Geant4 in PreInit/Init.
                // Remove disabled processes before tables and worker shadow lists
                // are built. The Geant4 process store retains ownership.
                if (setting == ProcessOverride::Disabled && !pm->RemoveProcess(item))
                    throw std::runtime_error(std::string("Cannot remove process: ") + name);
                found = true;
                break;
            }
        }
        if (!found && setting == ProcessOverride::Enabled)
            throw std::runtime_error(std::string("Cannot enable unregistered process: ") + name);
    };
    // Enabled retains the constructor's registered Rayleigh (possibly inside GammaGeneralProc).
    if (fConfig.rayleigh == ProcessOverride::Disabled)
        setProcess("gamma", "Rayl", fConfig.rayleigh);
    setProcess("e-", "eBrem", fConfig.bremsstrahlung);
    setProcess("e+", "eBrem", fConfig.bremsstrahlung);
}
