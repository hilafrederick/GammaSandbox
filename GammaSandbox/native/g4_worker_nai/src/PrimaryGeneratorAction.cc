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
#include <map>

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

    SyncConfiguration(config);
    fSyncedEpoch = g_ConfigEpoch.load(std::memory_order_acquire);
}

void PrimaryGeneratorAction::SyncConfiguration(const SimConfig& config)
{
    fConfig = config;
    if (fDetector) {
        fSourceRadius = fDetector->GetSourceRadius();
    } else {
        fSourceRadius = (fConfig.source.disk_radius_mm > 0.0 ? fConfig.source.disk_radius_mm : 2.5) * mm;
    }

    fNuclideList.clear();
    fNuclideCdf.clear();
    fAcquisitionClock.components.clear();
    fDiscreteBranches.clear();
    fDiscreteBranchCdf.clear();
    fBinEMinKeV.clear();
    fBinEMaxKeV.clear();
    fBinCdf.clear();

    // 1. Setup Mode 1 (Radioactive Decay Mixture)
    if (fConfig.source.source_mode == "radioactive_decay") {
        double totalWeight = 0.0;
        for (auto n : fConfig.source.nuclides) {
            if (n.z <= 0 || n.a <= 0) {
                int rZ = 0, rA = 0, rIsoL = 0; double rIsoE = 0.0;
                if (ResolveNuclideByName(n.name, rZ, rA, rIsoL, rIsoE)) {
                    n.z = rZ;
                    n.a = rA;
                    if (n.isomer_level == 0) n.isomer_level = rIsoL;
                    if (n.isomer_energy_kev <= 0.0) n.isomer_energy_kev = rIsoE;
                }
            }
            if (n.z > 0 && n.a > 0) {
                double w = (n.weight > 0.0) ? n.weight : ((n.activity_kBq > 0.0) ? n.activity_kBq : 1.0);
                totalWeight += w;
                fNuclideList.push_back(n);
                fNuclideCdf.push_back(totalWeight);
            }
        }

        // If no nuclides from list, fallback to source.z / source.a
        if (fNuclideList.empty()) {
            NuclideSourceConfig n;
            n.name = fConfig.source.isotope;
            n.z = fConfig.source.z;
            n.a = fConfig.source.a;
            n.isomer_level = fConfig.source.isomer_level;
            n.isomer_energy_kev = fConfig.source.isomer_energy_kev;
            n.activity_kBq = 37.0;
            n.weight = 1.0;
            if (n.z <= 0 || n.a <= 0) {
                int rZ = 0, rA = 0, rIsoL = 0; double rIsoE = 0.0;
                if (ResolveNuclideByName(n.name, rZ, rA, rIsoL, rIsoE)) {
                    n.z = rZ;
                    n.a = rA;
                    if (n.isomer_level == 0) n.isomer_level = rIsoL;
                    if (n.isomer_energy_kev <= 0.0) n.isomer_energy_kev = rIsoE;
                }
            }
            if (n.z > 0 && n.a > 0) {
                fNuclideList.push_back(n);
                fNuclideCdf.push_back(1.0);
                totalWeight = 1.0;
            }
        }

        for (const auto& n : fNuclideList) {
            double lambda = n.half_life_s > 0 && std::isfinite(n.half_life_s) ? std::log(2.0) / n.half_life_s : 0;
            fAcquisitionClock.components.push_back({n.activity_kBq * 1000.0, lambda});
        }

        // Normalize CDF to 1.0
        if (totalWeight > 0.0) {
            for (auto& val : fNuclideCdf) {
                val /= totalWeight;
            }
        }
    }

    // 2. Setup Mode 2 (Discrete Lines & Coincidence Cascade Groups)
    if (fConfig.source.source_mode == "discrete_lines" || fConfig.source.source_mode == "discrete") {
        fDiscreteBranches.clear();
        fDiscreteBranchCdf.clear();

        if (!fConfig.source.discrete_lines.empty()) {
            bool hasCascadeGroups = false;
            for (const auto& line : fConfig.source.discrete_lines) {
                if (line.cascade_group > 0) {
                    hasCascadeGroups = true;
                    break;
                }
            }

            if (!hasCascadeGroups && fConfig.source.is_cascade && fConfig.source.discrete_lines.size() > 1) {
                // Legacy cascade mode: all lines in one monolithic cascade group
                DiscreteEmissionBranch branch;
                branch.cascade_group = 1;
                branch.branch_weight = 1.0;
                for (const auto& line : fConfig.source.discrete_lines) {
                    branch.lines.push_back(line);
                }
                fDiscreteBranches.push_back(branch);
            } else {
                std::map<int, std::vector<DiscreteLine>> groupMap;
                std::map<int, double> groupWeightMap;
                std::vector<int> groupOrder;

                for (const auto& line : fConfig.source.discrete_lines) {
                    if (line.cascade_group > 0) {
                        int g = line.cascade_group;
                        if (groupMap.find(g) == groupMap.end()) {
                            groupOrder.push_back(g);
                            double bw = (line.branch_weight > 0.0) ? line.branch_weight : 1.0;
                            groupWeightMap[g] = bw;
                        }
                        groupMap[g].push_back(line);
                    } else {
                        // Independent line (cascade_group <= 0)
                        DiscreteEmissionBranch branch;
                        branch.cascade_group = 0;
                        double w = (line.branch_weight > 0.0) ? line.branch_weight : ((line.intensity > 0.0) ? line.intensity : line.yield);
                        branch.branch_weight = (w > 0.0) ? w : 1.0;
                        branch.lines.push_back(line);
                        fDiscreteBranches.push_back(branch);
                    }
                }

                for (int g : groupOrder) {
                    DiscreteEmissionBranch branch;
                    branch.cascade_group = g;
                    branch.branch_weight = groupWeightMap[g];
                    branch.lines = groupMap[g];
                    fDiscreteBranches.push_back(branch);
                }
            }
        }

        if (fDiscreteBranches.empty()) {
            DiscreteLine fallbackLine;
            fallbackLine.energy_keV = fConfig.source.mono_energy_kev > 0 ? fConfig.source.mono_energy_kev : 661.657;
            fallbackLine.intensity = 1.0;
            fallbackLine.yield = 1.0;
            fallbackLine.cascade_group = 0;
            fallbackLine.branch_weight = 1.0;

            DiscreteEmissionBranch branch;
            branch.cascade_group = 0;
            branch.branch_weight = 1.0;
            branch.lines.push_back(fallbackLine);
            fDiscreteBranches.push_back(branch);
        }

        double totalBranchWeight = 0.0;
        for (const auto& branch : fDiscreteBranches) {
            totalBranchWeight += branch.branch_weight;
            fDiscreteBranchCdf.push_back(totalBranchWeight);
        }
        if (totalBranchWeight > 0.0) {
            for (auto& val : fDiscreteBranchCdf) {
                val /= totalBranchWeight;
            }
        }
    }

    // 3. Setup Mode 3 (Histogram Spectrum)
    if (fConfig.source.source_mode == "histogram_spectrum" || fConfig.source.source_mode == "spectrum" || fConfig.source.source_mode == "continuous") {
        double totalWeight = 0.0;
        for (const auto& bin : fConfig.source.spectrum_bins) {
            if (bin.e_max_keV > bin.e_min_keV && bin.weight > 0.0) {
                totalWeight += bin.weight;
                fBinEMinKeV.push_back(bin.e_min_keV);
                fBinEMaxKeV.push_back(bin.e_max_keV);
                fBinCdf.push_back(totalWeight);
            }
        }
        if (fBinEMinKeV.empty()) {
            // Default 10 - 3000 keV white spectrum fallback
            fBinEMinKeV.push_back(10.0);
            fBinEMaxKeV.push_back(3000.0);
            fBinCdf.push_back(1.0);
            totalWeight = 1.0;
        }
        if (totalWeight > 0.0) {
            for (auto& val : fBinCdf) {
                val /= totalWeight;
            }
        }
    }
}

PrimaryGeneratorAction::~PrimaryGeneratorAction()
{
    delete fParticleGun;
}

G4ParticleDefinition* PrimaryGeneratorAction::GetOrInstantiateIon(const NuclideSourceConfig& n)
{
    auto ionTable = G4IonTable::GetIonTable();
    if (n.z == 49 && n.a == 116 && n.isomer_level > 0) {
        return ionTable->GetIon(49, 116, 127.3 * keV);
    }
    if (n.isomer_energy_kev > 0.0) {
        return ionTable->GetIon(n.z, n.a, n.isomer_energy_kev * keV);
    }
    if (n.isomer_level > 0) {
        return ionTable->GetIon(n.z, n.a, n.isomer_level);
    }
    if (n.z > 0 && n.a > 0) {
        return ionTable->GetIon(n.z, n.a, 0.0);
    }
    return nullptr;
}

void PrimaryGeneratorAction::GeneratePrimaries(G4Event* anEvent)
{
    uint64_t curEpoch = g_ConfigEpoch.load(std::memory_order_acquire);
    if (fSyncedEpoch != curEpoch) {
        SyncConfiguration(g_ActiveSimConfig);
        fSyncedEpoch = curEpoch;
    }

    const auto& bounds = fDetector ? fDetector->GetMatrixSamplingBounds() : MatrixSamplingBounds();
    G4ThreeVector pos;

    G4RotationMatrix rotSrc;
    bool hasSrcRot = (std::abs(fConfig.source.theta_deg) > 1e-4 || std::abs(fConfig.source.phi_deg) > 1e-4);
    if (hasSrcRot) {
        rotSrc.rotateY(fConfig.source.theta_deg * deg);
        rotSrc.rotateZ(fConfig.source.phi_deg * deg);
    }

    G4double srcX = fConfig.source.x_mm * mm;
    G4double srcY = fConfig.source.y_mm * mm;
    if (fDetector && fDetector->IsWellType() && fConfig.source.in_well) {
        srcX += fDetector->GetConfig().x_mm * mm;
        srcY += fDetector->GetConfig().y_mm * mm;
    }

    if (bounds.geometry == "cylinder_vial") {
        G4double r   = bounds.r_matrix * std::sqrt(G4UniformRand());
        G4double phi = twopi * G4UniformRand();
        G4double z   = bounds.z_bot + G4UniformRand() * (bounds.z_top - bounds.z_bot);
        G4ThreeVector localVial(r * std::cos(phi), r * std::sin(phi), z - bounds.z_center);
        if (hasSrcRot) localVial = rotSrc * localVial;
        pos.set(srcX + localVial.x(), srcY + localVial.y(), bounds.z_center + localVial.z());
    }
    else if (bounds.geometry == "marinelli") {
        if (bounds.v_total > 0.0) {
            double roll = G4UniformRand() * bounds.v_total;
            G4double r = 0.0, phi = 0.0, z = 0.0;
            if (roll < bounds.v_ann && bounds.v_ann > 0.0) {
                // Annular mantle
                G4double r2  = bounds.r_ann_in * bounds.r_ann_in +
                               G4UniformRand() * (bounds.r_ann_out * bounds.r_ann_out - bounds.r_ann_in * bounds.r_ann_in);
                r   = std::sqrt(r2);
                phi = twopi * G4UniformRand();
                z   = bounds.z_ann_bot + G4UniformRand() * (bounds.z_ann_top - bounds.z_ann_bot);
            } else {
                // Top volume
                r   = bounds.r_top * std::sqrt(G4UniformRand());
                phi = twopi * G4UniformRand();
                z   = bounds.z_top_bot + G4UniformRand() * (bounds.z_top_top - bounds.z_top_bot);
            }
            G4ThreeVector localMar(r * std::cos(phi), r * std::sin(phi), z - bounds.z_mar_center);
            if (hasSrcRot) localMar = rotSrc * localMar;
            pos.set(srcX + localMar.x(), srcY + localMar.y(), bounds.z_mar_center + localMar.z());
        } else {
            pos.set(srcX, srcY, fDetector ? fDetector->GetFrontWindowZ() + 1.0 * mm : 40.0 * mm);
        }
    }
    else {
        // Uniform disc sampling (point_disk)
        G4double standoff = (fConfig.source.standoff_distance_mm >= 0.0) 
                            ? (fConfig.source.standoff_distance_mm * mm) 
                            : (1.0 * mm);

        G4double sourceZ = fDetector 
                           ? fDetector->GetSourceZPosition(standoff, fConfig.source.in_well) 
                           : (38.9 * mm + standoff + fConfig.source.z_mm * mm);

        G4double maxRadius = fDetector 
                             ? fDetector->GetSourceMaxRadius(fConfig.source.in_well) 
                             : fSourceRadius;

        G4double r     = maxRadius * std::sqrt(G4UniformRand());
        G4double phi   = twopi * G4UniformRand();
        G4ThreeVector diskLocal(r * std::cos(phi), r * std::sin(phi), 0.0);
        if (hasSrcRot) diskLocal = rotSrc * diskLocal;
        pos.set(srcX + diskLocal.x(), srcY + diskLocal.y(), sourceZ + diskLocal.z());
    }

    if (fConfig.source.source_mode == "radioactive_decay") {
        // Mode 1: Radioactive Decay Multi-Nuclide Mixture & Cascade Emissions
        if (!fNuclideList.empty()) {
            if (fConfig.source.evolve_activity) {
                auto weights = fAcquisitionClock.Weights(static_cast<double>(fConfig.source.acquisition_history_offset) + anEvent->GetEventID());
                double total = 0;
                for (size_t i = 0; i < weights.size(); ++i) { total += weights[i]; fNuclideCdf[i] = total; }
                for (auto& p : fNuclideCdf) p /= total;
            }
            double roll = G4UniformRand();
            auto it = std::upper_bound(fNuclideCdf.begin(), fNuclideCdf.end(), roll);
            size_t idx = std::distance(fNuclideCdf.begin(), it);
            if (idx >= fNuclideList.size()) idx = fNuclideList.size() - 1;

            G4ParticleDefinition* ion = GetOrInstantiateIon(fNuclideList[idx]);
            if (ion) {
                fParticleGun->SetParticleDefinition(ion);
                fParticleGun->SetParticleCharge(0.0);
                fParticleGun->SetParticlePosition(pos);
                fParticleGun->SetParticleEnergy(0.0 * keV);
                G4ThreeVector ionDir(0, 0, 1);
                if (hasSrcRot) ionDir = rotSrc * ionDir;
                fParticleGun->SetParticleMomentumDirection(ionDir);
                fParticleGun->GeneratePrimaryVertex(anEvent);
            }
        }
    }
    else if (fConfig.source.source_mode == "histogram_spectrum" || fConfig.source.source_mode == "spectrum" || fConfig.source.source_mode == "continuous") {
        // Mode 3: Continuous / Histogram Spectrum (Inverse-CDF sampling)
        if (!fBinCdf.empty()) {
            double roll = G4UniformRand();
            auto it = std::upper_bound(fBinCdf.begin(), fBinCdf.end(), roll);
            size_t idx = std::distance(fBinCdf.begin(), it);
            if (idx >= fBinCdf.size()) idx = fBinCdf.size() - 1;

            double cPrev = (idx == 0) ? 0.0 : fBinCdf[idx - 1];
            double cCurr = fBinCdf[idx];
            double fraction = (cCurr > cPrev) ? ((roll - cPrev) / (cCurr - cPrev)) : G4UniformRand();
            fraction = std::clamp(fraction, 0.0, 1.0);

            double energyKeV = fBinEMinKeV[idx] + fraction * (fBinEMaxKeV[idx] - fBinEMinKeV[idx]);

            G4double cosTheta = 2.0 * G4UniformRand() - 1.0;
            G4double sinTheta = std::sqrt(std::max(0.0, 1.0 - cosTheta * cosTheta));
            G4double phi      = twopi * G4UniformRand();
            G4ThreeVector dir(sinTheta * std::cos(phi), sinTheta * std::sin(phi), cosTheta);
            if (hasSrcRot) dir = rotSrc * dir;

            fParticleGun->SetParticleDefinition(fGammaDef);
            fParticleGun->SetParticlePosition(pos);
            fParticleGun->SetParticleEnergy(energyKeV * keV);
            fParticleGun->SetParticleMomentumDirection(dir);
            fParticleGun->GeneratePrimaryVertex(anEvent);
        }
    }
    else {
        // Mode 2: Discrete Photon Line Emission with Coincidence / Cascade Groups
        if (!fDiscreteBranches.empty()) {
            size_t branchIdx = 0;
            if (fDiscreteBranches.size() > 1 && !fDiscreteBranchCdf.empty()) {
                double roll = G4UniformRand();
                auto it = std::upper_bound(fDiscreteBranchCdf.begin(), fDiscreteBranchCdf.end(), roll);
                branchIdx = std::distance(fDiscreteBranchCdf.begin(), it);
                if (branchIdx >= fDiscreteBranches.size()) branchIdx = fDiscreteBranches.size() - 1;
            }

            const auto& branch = fDiscreteBranches[branchIdx];

            fParticleGun->SetParticleDefinition(fGammaDef);
            fParticleGun->SetParticlePosition(pos);

            if (branch.cascade_group > 0) {
                // Coincidence Cascade Group: emit all lines in this group coincidentally in the same event
                for (const auto& line : branch.lines) {
                    double y = (line.yield > 0.0) ? line.yield : ((line.intensity > 0.0) ? line.intensity : 1.0);
                    if (G4UniformRand() <= y) {
                        G4double cosTheta = 2.0 * G4UniformRand() - 1.0;
                        G4double sinTheta = std::sqrt(std::max(0.0, 1.0 - cosTheta * cosTheta));
                        G4double phiLine  = twopi * G4UniformRand();
                        G4ThreeVector dir(sinTheta * std::cos(phiLine), sinTheta * std::sin(phiLine), cosTheta);
                        if (hasSrcRot) dir = rotSrc * dir;

                        fParticleGun->SetParticleEnergy(line.energy_keV * keV);
                        fParticleGun->SetParticleMomentumDirection(dir);
                        fParticleGun->GeneratePrimaryVertex(anEvent);
                    }
                }
            } else if (!branch.lines.empty()) {
                // Independent line: emit only that single photon
                const auto& line = branch.lines[0];
                double y = (line.yield > 0.0) ? line.yield : ((line.intensity > 0.0) ? line.intensity : 1.0);
                if (G4UniformRand() <= y) {
                    G4double cosTheta = 2.0 * G4UniformRand() - 1.0;
                    G4double sinTheta = std::sqrt(std::max(0.0, 1.0 - cosTheta * cosTheta));
                    G4double phiLine  = twopi * G4UniformRand();
                    G4ThreeVector dir(sinTheta * std::cos(phiLine), sinTheta * std::sin(phiLine), cosTheta);
                    if (hasSrcRot) dir = rotSrc * dir;

                    fParticleGun->SetParticleEnergy(line.energy_keV * keV);
                    fParticleGun->SetParticleMomentumDirection(dir);
                    fParticleGun->GeneratePrimaryVertex(anEvent);
                }
            }
        }
    }
}
