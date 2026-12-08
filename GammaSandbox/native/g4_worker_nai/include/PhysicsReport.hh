#pragma once
#include "G4Version.hh"
#include "G4EmParameters.hh"
#include "G4RunManager.hh"
#include "G4VUserPhysicsList.hh"
#include "G4VModularPhysicsList.hh"
#include "G4VPhysicsConstructor.hh"
#include "G4ParticleTable.hh"
#include "G4ProcessManager.hh"
#include "G4GammaGeneralProcess.hh"
#include "G4SystemOfUnits.hh"
#include "G4LossTableManager.hh"
#include "G4VAtomDeexcitation.hh"
#include "G4NuclearLevelData.hh"
#include "G4DeexPrecoParameters.hh"
#include <sstream>

inline bool PhysicsProcessActive(const char* particle, const char* process) {
    auto p = G4ParticleTable::GetParticleTable()->FindParticle(particle);
    if (!p || !p->GetProcessManager()) return false;
    auto pm = p->GetProcessManager();
    auto list = pm->GetProcessList();
    for (int i = 0; i < pm->GetProcessListLength(); ++i) {
        auto item = (*list)[i];
        if (!pm->GetProcessActivation(item)) continue;
        if (item->GetProcessName() == process) return true;
        auto general = dynamic_cast<G4GammaGeneralProcess*>(item);
        if (general && general->GetEmProcess(process)) return true;
    }
    return false;
}

inline std::string EffectivePhysicsJson() {
    auto p = G4EmParameters::Instance();
    auto relaxation = G4LossTableManager::Instance()->AtomDeexcitation();
    auto deex = G4NuclearLevelData::GetInstance()->GetParameters();
    auto list = G4RunManager::GetRunManager()->GetUserPhysicsList();
    std::ostringstream s;
    s.precision(17);
    s << std::boolalpha << "{\"geant4Version\":\"" << G4Version << "\","
      << "\"constructorName\":\"" << dynamic_cast<const G4VModularPhysicsList*>(list)->GetPhysics(0)->GetPhysicsName() << "\","
      << "\"gammaCutMm\":" << list->GetCutValue("gamma") / mm << ","
      << "\"electronCutMm\":" << list->GetCutValue("e-") / mm << ","
      << "\"positronCutMm\":" << list->GetCutValue("e+") / mm << ","
      << "\"fluorescence\":" << (relaxation && relaxation->IsFluoActive()) << ","
      << "\"augerParameter\":" << p->Auger() << ","
      << "\"auger\":" << (relaxation && relaxation->IsFluoActive() && relaxation->IsAugerActive()) << ","
      << "\"deexcitationIgnoreCut\":" << p->DeexcitationIgnoreCut() << ","
      << "\"rayleigh\":" << PhysicsProcessActive("gamma", "Rayl") << ","
      << "\"electronBremsstrahlung\":" << PhysicsProcessActive("e-", "eBrem") << ","
      << "\"positronBremsstrahlung\":" << PhysicsProcessActive("e+", "eBrem") << ","
      << "\"gammaGeneralProcess\":" << p->GeneralProcessActive() << ","
      << "\"correlatedGamma\":" << (deex && deex->CorrelatedGamma()) << ","
      << "\"maxTwoJ\":" << (deex ? deex->GetTwoJMAX() : 0) << "}";
    return s.str();
}
