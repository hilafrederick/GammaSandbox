#include "PrimaryGeneratorAction.hh"
#include "DetectorConstruction.hh"

#include "G4Event.hh"
#include "G4ParticleGun.hh"
#include "G4ParticleTable.hh"
#include "G4IonTable.hh"
#include "G4SystemOfUnits.hh"
#include "G4PhysicalConstants.hh"
#include "Randomize.hh"
#include <algorithm>
#include <cmath>

PrimaryGeneratorAction::PrimaryGeneratorAction(const DetectorConstruction* detector, const SimConfig& config)
: G4VUserPrimaryGeneratorAction(),
  fDetector(detector),
  fConfig(config),
  fSourceRadius(2.5 * mm),
  fSourceZ(40.5 * mm)
{
    fParticleGun = new G4ParticleGun(1);

    auto particleTable = G4ParticleTable::GetParticleTable();
    fGammaDef = particleTable->FindParticle("gamma");
    fParticleGun->SetParticleDefinition(fGammaDef);

    if (fDetector) {
        fSourceRadius = fDetector->GetSourceRadius();
    }
}

PrimaryGeneratorAction::~PrimaryGeneratorAction()
{
    delete fParticleGun;
}

void PrimaryGeneratorAction::GeneratePrimaries(G4Event* anEvent)
{
    const auto& bounds = fDetector ? fDetector->GetMatrixSamplingBounds() : MatrixSamplingBounds();
    G4ThreeVector pos;

    if (bounds.geometry == "cylinder_vial") {
        G4double r   = bounds.r_matrix * std::sqrt(G4UniformRand());
        G4double phi = twopi * G4UniformRand();
        G4double z   = bounds.z_bot + G4UniformRand() * (bounds.z_top - bounds.z_bot);
        pos.set(r * std::cos(phi), r * std::sin(phi), z);
    }
    else if (bounds.geometry == "marinelli") {
        if (bounds.v_total > 0.0) {
            double roll = G4UniformRand() * bounds.v_total;
            if (roll < bounds.v_ann && bounds.v_ann > 0.0) {
                // Annular mantle
                G4double r2  = bounds.r_ann_in * bounds.r_ann_in +
                               G4UniformRand() * (bounds.r_ann_out * bounds.r_ann_out - bounds.r_ann_in * bounds.r_ann_in);
                G4double r   = std::sqrt(r2);
                G4double phi = twopi * G4UniformRand();
                G4double z   = bounds.z_ann_bot + G4UniformRand() * (bounds.z_ann_top - bounds.z_ann_bot);
                pos.set(r * std::cos(phi), r * std::sin(phi), z);
            } else {
                // Top volume
                G4double r   = bounds.r_top * std::sqrt(G4UniformRand());
                G4double phi = twopi * G4UniformRand();
                G4double z   = bounds.z_top_bot + G4UniformRand() * (bounds.z_top_top - bounds.z_top_bot);
                pos.set(r * std::cos(phi), r * std::sin(phi), z);
            }
        } else {
            pos.set(0, 0, fDetector ? fDetector->GetFrontWindowZ() + 1.0 * mm : 40.0 * mm);
        }
    }
    else {
        // Uniform disc sampling (point_disk)
        G4double standoff = (fConfig.source.standoff_distance_mm > 0.0) 
                            ? (fConfig.source.standoff_distance_mm * mm) 
                            : (1.0 * mm);

        G4double sourceZ = fDetector 
                           ? fDetector->GetSourceZPosition(standoff, fConfig.source.in_well) 
                           : (38.9 * mm + standoff);

        G4double maxRadius = fDetector 
                             ? fDetector->GetSourceMaxRadius(fConfig.source.in_well) 
                             : fSourceRadius;

        G4double r     = maxRadius * std::sqrt(G4UniformRand());
        G4double phi   = twopi * G4UniformRand();
        pos.set(r * std::cos(phi), r * std::sin(phi), sourceZ);
    }

    if (fConfig.source.type == "ion") {
        // Mode B: Geant4 Radioactive Ion Decay
        auto ionTable = G4IonTable::GetIonTable();
        G4ParticleDefinition* ion = nullptr;

        if (fConfig.source.z == 49 && fConfig.source.a == 116) {
            // Instantiate excited metastable nuclear state of In-116m (127.3 keV)
            // (Avoid ground-state In-116 which decays almost purely via beta-minus with negligible gamma emissions)
            ion = ionTable->GetIon(49, 116, 127.3 * keV);
        } else if (fConfig.source.isomer_energy_kev > 0.0) {
            ion = ionTable->GetIon(fConfig.source.z, fConfig.source.a, fConfig.source.isomer_energy_kev * keV);
        } else if (fConfig.source.isomer_level > 0) {
            ion = ionTable->GetIon(fConfig.source.z, fConfig.source.a, fConfig.source.isomer_level);
        } else {
            ion = ionTable->GetIon(fConfig.source.z, fConfig.source.a, 0.0);
        }

        if (ion) {
            fParticleGun->SetParticleDefinition(ion);
            fParticleGun->SetParticleCharge(0.0);
            fParticleGun->SetParticlePosition(pos);
            fParticleGun->SetParticleEnergy(0.0 * keV);
            fParticleGun->SetParticleMomentumDirection(G4ThreeVector(0, 0, 1));
            fParticleGun->GeneratePrimaryVertex(anEvent);
        }
    }
    else if (!fConfig.source.discrete_lines.empty()) {
        // Mode A: Discrete Line Emitters (cascade or independent branch emission)
        fParticleGun->SetParticleDefinition(fGammaDef);
        fParticleGun->SetParticlePosition(pos);

        if (fConfig.source.is_cascade) {
            // Cascade: Coincident emission of all transitions in a single history
            for (const auto& line : fConfig.source.discrete_lines) {
                if (G4UniformRand() <= line.yield) {
                    G4double cosTheta = 2.0 * G4UniformRand() - 1.0;
                    G4double sinTheta = std::sqrt(std::max(0.0, 1.0 - cosTheta * cosTheta));
                    G4double phiLine  = twopi * G4UniformRand();
                    G4ThreeVector dir(sinTheta * std::cos(phiLine), sinTheta * std::sin(phiLine), cosTheta);

                    fParticleGun->SetParticleEnergy(line.energy_keV * keV);
                    fParticleGun->SetParticleMomentumDirection(dir);
                    fParticleGun->GeneratePrimaryVertex(anEvent);
                }
            }
        } else {
            // Branch emission: select single branch proportional to emission yields
            double totalYield = 0.0;
            for (const auto& line : fConfig.source.discrete_lines) {
                totalYield += line.yield;
            }
            double roll = G4UniformRand();
            if (roll < totalYield) {
                double target = (totalYield <= 1.0) ? roll : (G4UniformRand() * totalYield);
                double cum = 0.0;
                for (const auto& line : fConfig.source.discrete_lines) {
                    cum += line.yield;
                    if (cum >= target) {
                        G4double cosTheta = 2.0 * G4UniformRand() - 1.0;
                        G4double sinTheta = std::sqrt(std::max(0.0, 1.0 - cosTheta * cosTheta));
                        G4double phiLine  = twopi * G4UniformRand();
                        G4ThreeVector dir(sinTheta * std::cos(phiLine), sinTheta * std::sin(phiLine), cosTheta);

                        fParticleGun->SetParticleEnergy(line.energy_keV * keV);
                        fParticleGun->SetParticleMomentumDirection(dir);
                        fParticleGun->GeneratePrimaryVertex(anEvent);
                        break;
                    }
                }
            }
        }
    }
    else {
        // Fallback: Monoenergetic beam mode
        G4double cosTheta = 2.0 * G4UniformRand() - 1.0;
        G4double sinTheta = std::sqrt(std::max(0.0, 1.0 - cosTheta * cosTheta));
        G4double phiM     = twopi * G4UniformRand();
        G4ThreeVector dir(sinTheta * std::cos(phiM), sinTheta * std::sin(phiM), cosTheta);

        fParticleGun->SetParticleDefinition(fGammaDef);
        fParticleGun->SetParticlePosition(pos);
        fParticleGun->SetParticleEnergy(fConfig.source.mono_energy_kev * keV);
        fParticleGun->SetParticleMomentumDirection(dir);
        fParticleGun->GeneratePrimaryVertex(anEvent);
    }
}
