#include "PrimaryGeneratorAction.hh"
#include "DetectorConstruction.hh"
#include "Run.hh"
#include "G4RunManager.hh"

#include "G4Event.hh"
#include "G4ParticleGun.hh"
#include "G4ParticleTable.hh"
#include "G4IonTable.hh"
#include "G4NuclideTable.hh"
#include "G4Ions.hh"
#include "G4IsotopeProperty.hh"
#include "G4SystemOfUnits.hh"
#include "G4PhysicalConstants.hh"
#include "Randomize.hh"
#include <algorithm>
#include <cmath>
#include <sstream>
#include <stdexcept>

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
    fDiscreteLines.clear();
    fDiscreteLineCdf.clear();
    fBinEMinKeV.clear();
    fBinEMaxKeV.clear();
    fBinCdf.clear();

    // 1. Setup Mode 1 (Radioactive Decay Mixture)
    if (fConfig.source.source_mode == "radioactive_decay") {
        double totalWeight = 0.0;
        for (const auto& n : ResolveEffectiveRadioactiveNuclides(fConfig.source)) {
            ValidateNuclideIon(n);
            double w = (n.weight > 0.0) ? n.weight : ((n.activity_kBq > 0.0) ? n.activity_kBq : 1.0);
            totalWeight += w;
            fNuclideList.push_back(n);
            fNuclideCdf.push_back(totalWeight);
        }

        for (const auto& n : fNuclideList) {
            double halfLife = n.activity_model == "supported_equilibrium" ? n.activity_half_life_s : n.half_life_s;
            double lambda = halfLife > 0 && std::isfinite(halfLife) ? std::log(2.0) / halfLife : 0;
            fAcquisitionClock.components.push_back({n.activity_kBq * 1000.0, lambda});
        }

        // Normalize CDF to 1.0
        if (totalWeight > 0.0) {
            for (auto& val : fNuclideCdf) {
                val /= totalWeight;
            }
        }
    }

    // 2. Setup Mode 2: one independent photon sampled by relative line intensity.
    // Legacy cascade/group flags never change photon multiplicity in this mode.
    if (fConfig.source.source_mode == "discrete_lines" || fConfig.source.source_mode == "discrete") {
        double totalWeight = 0.0;
        for (const auto& line : fConfig.source.discrete_lines) {
            if (!std::isfinite(line.energy_keV) || line.energy_keV <= 0.0 ||
                !std::isfinite(line.intensity) || line.intensity <= 0.0) continue;
            fDiscreteLines.push_back(line);
            totalWeight += line.intensity;
            fDiscreteLineCdf.push_back(totalWeight);
        }
        if (fDiscreteLines.empty()) {
            DiscreteLine line;
            line.energy_keV = fConfig.source.mono_energy_kev > 0 ? fConfig.source.mono_energy_kev : 661.657;
            fDiscreteLines.push_back(line);
            fDiscreteLineCdf.push_back(1.0);
            totalWeight = 1.0;
        }
        for (auto& value : fDiscreteLineCdf) value /= totalWeight;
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

void PrimaryGeneratorAction::ValidateNuclideIon(const NuclideSourceConfig& n)
{
    ValidateNuclideIsomerFields(n);
    if (n.z <= 0 || n.a <= 0 || n.a > 999) {
        throw std::invalid_argument("Invalid atomic/mass number for nuclide '" + n.name + "'");
    }
    if (n.isomer_level > 0 && n.isomer_energy_kev <= 0.0) {
        throw std::invalid_argument(
            "Isomer level " + std::to_string(n.isomer_level) + " for '" + n.name +
            "' requires a positive isomer_energy_kev matching Geant4 nuclear level data");
    }

    const bool expectExcited = (n.isomer_level > 0 || n.isomer_energy_kev > 0.0 || !n.float_level_base.empty());
    if (!expectExcited) {
        return;
    }

    auto* nuclideTable = G4NuclideTable::GetNuclideTable();
    if (!nuclideTable) {
        throw std::runtime_error("G4NuclideTable is unavailable during ion validation");
    }

    const auto flb = n.float_level_base.empty()
        ? G4Ions::G4FloatLevelBase::no_Float
        : G4Ions::FloatLevelBase(n.float_level_base[0]);
    const G4IsotopeProperty* prop = nuclideTable->GetIsotope(n.z, n.a, n.isomer_energy_kev * keV, flb);
    if (!prop) {
        std::ostringstream oss;
        oss << "No Geant4 nuclear isomer level matches Z=" << n.z << ", A=" << n.a
            << ", E=" << n.isomer_energy_kev << " keV"
            << (n.float_level_base.empty() ? "" : (" +" + n.float_level_base))
            << " within Geant4 lookup tolerance";
        throw std::invalid_argument(oss.str());
    }
    const double levelKeV = prop->GetEnergy() / keV;
    if (levelKeV <= 0.0 || std::abs(levelKeV - n.isomer_energy_kev) >= 1e-3 ||
        prop->GetFloatLevelBase() != flb) {
        std::ostringstream oss;
        oss << "Geant4 nuclear level mismatch for Z=" << n.z << ", A=" << n.a
            << ": requested " << n.isomer_energy_kev << " keV, matched " << levelKeV << " keV";
        throw std::invalid_argument(oss.str());
    }
}

void PrimaryGeneratorAction::ValidateSourceIons(const SourceConfig& src)
{
    if (src.source_mode != "radioactive_decay") return;
    for (const auto& n : ResolveEffectiveRadioactiveNuclides(src)) {
        ValidateNuclideIon(n);
    }
}

G4ParticleDefinition* PrimaryGeneratorAction::GetOrInstantiateIon(const NuclideSourceConfig& n)
{
    ValidateNuclideIon(n);
    auto* ionTable = G4IonTable::GetIonTable();
    const auto flb = n.float_level_base.empty()
        ? G4Ions::G4FloatLevelBase::no_Float
        : G4Ions::FloatLevelBase(n.float_level_base[0]);
    const bool expectExcited = (n.isomer_level > 0 || n.isomer_energy_kev > 0.0 || !n.float_level_base.empty());

    G4ParticleDefinition* ion = nullptr;
    if (expectExcited) {
        ion = !n.float_level_base.empty()
            ? ionTable->GetIon(n.z, n.a, n.isomer_energy_kev * keV, n.float_level_base[0], 0)
            : ionTable->GetIon(n.z, n.a, n.isomer_energy_kev * keV);
    } else {
        ion = ionTable->GetIon(n.z, n.a, 0.0);
    }

    const auto* g4Ion = dynamic_cast<const G4Ions*>(ion);
    if (!g4Ion) {
        throw std::runtime_error("Failed to instantiate G4Ions for nuclide '" + n.name + "'");
    }
    const double actualKeV = g4Ion->GetExcitationEnergy() / keV;
    if (expectExcited) {
        if (actualKeV <= 0.0 || std::abs(actualKeV - n.isomer_energy_kev) >= 1e-3 ||
            g4Ion->GetFloatLevelBase() != flb) {
            std::ostringstream oss;
            oss << "Instantiated ion '" << ion->GetParticleName() << "' excitation (" << actualKeV
                << " keV) does not match requested isomer (" << n.isomer_energy_kev << " keV)";
            throw std::runtime_error(oss.str());
        }
    } else if (actualKeV > 1e-6) {
        std::ostringstream oss;
        oss << "Instantiated ion '" << ion->GetParticleName() << "' is excited (" << actualKeV
            << " keV) when ground state was requested";
        throw std::runtime_error(oss.str());
    }
    return ion;
}

void PrimaryGeneratorAction::GeneratePrimaries(G4Event* anEvent)
{
    uint64_t curEpoch = g_ConfigEpoch.load(std::memory_order_acquire);
    if (fSyncedEpoch != curEpoch) {
        SyncConfiguration(g_ActiveSimConfig);
        fSyncedEpoch = curEpoch;
    }

    auto profile = fConfig.profile_transport
        ? &static_cast<Run*>(G4RunManager::GetRunManager()->GetNonConstCurrentRun())->Profile() : nullptr;
    ProfileTimer generationTimer(profile ? &profile->generationSeconds : nullptr);

    const auto& bounds = fDetector ? fDetector->GetMatrixSamplingBounds() : MatrixSamplingBounds();
    G4ThreeVector pos;
    const G4RotationMatrix* detRot = fDetector ? fDetector->GetDetectorRotation() : nullptr;
    G4ThreeVector detOffset = fDetector 
        ? G4ThreeVector(fDetector->GetConfig().x_mm * mm, fDetector->GetConfig().y_mm * mm, fDetector->GetConfig().z_mm * mm) 
        : G4ThreeVector(0, 0, 0);

    G4RotationMatrix rotSrc;
    bool hasSrcRot = (std::abs(fConfig.source.theta_deg) > 1e-4 || std::abs(fConfig.source.phi_deg) > 1e-4);
    if (hasSrcRot) {
        rotSrc.rotateY(fConfig.source.theta_deg * deg);
        rotSrc.rotateZ(fConfig.source.phi_deg * deg);
    }

    G4double srcX = fConfig.source.x_mm * mm;
    G4double srcY = fConfig.source.y_mm * mm;
    G4ThreeVector localPos;

    if (bounds.geometry == "cylinder_vial") {
        G4double r   = bounds.r_matrix * std::sqrt(G4UniformRand());
        G4double phi = twopi * G4UniformRand();
        G4double z   = bounds.z_bot + G4UniformRand() * (bounds.z_top - bounds.z_bot);
        G4ThreeVector localVial(r * std::cos(phi), r * std::sin(phi), z - bounds.z_center);
        if (hasSrcRot) localVial = rotSrc * localVial;
        localPos.set(srcX + localVial.x(), srcY + localVial.y(), bounds.z_center + localVial.z());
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
            localPos.set(srcX + localMar.x(), srcY + localMar.y(), bounds.z_mar_center + localMar.z());
        } else {
            localPos.set(srcX, srcY, fDetector ? fDetector->GetFrontWindowZ() + 1.0 * mm : 40.0 * mm);
        }
    }
    else {
        // Uniform disc sampling (point_disk) or physical encapsulation mount
        G4double standoff = (fConfig.source.standoff_distance_mm >= 0.0) 
                            ? (fConfig.source.standoff_distance_mm * mm) 
                            : (1.0 * mm);

        G4double sourceZ = fDetector 
                           ? fDetector->GetSourceZPosition(standoff, fConfig.source.in_well) 
                           : (38.9 * mm + standoff + fConfig.source.z_mm * mm);

        if (fConfig.source.encapsulation.enabled) {
            const auto& enc = fConfig.source.encapsulation;
            G4double tBody = std::max(0.5 * mm, enc.body_thickness_mm * mm);
            G4double rBody = std::max(1.0 * mm, (enc.body_diameter_mm / 2.0) * mm);
            G4double rWell = std::max(0.5 * mm, std::min(rBody - 0.2 * mm, (enc.well_diameter_mm / 2.0) * mm));
            G4double rActive = std::max(0.2 * mm, std::min(rWell - 0.1 * mm, (enc.active_diameter_mm / 2.0) * mm));
            G4double tWin = std::max(0.0, enc.window_thickness_mm * mm);
            G4double tActive = std::max(0.01 * mm, enc.active_thickness_mm * mm);
            G4double tBack = std::max(0.0, enc.backing_thickness_mm * mm);

            if (tWin + tActive + tBack > tBody) {
                tBody = tWin + tActive + tBack + 0.1 * mm;
            }

            const bool planarFoil = !enc.foil_layers.empty();
            if (planarFoil) {
                tBody = enc.FoilThicknessMm() * mm;
                rActive = enc.active_diameter_mm * mm / 2;
            }
            G4double zCenter = sourceZ + tBody / 2.0;

            // Uniformly sample decay vertices within the cylinder of the active layer
            G4double r = rActive * std::sqrt(G4UniformRand());
            G4double phi = twopi * G4UniformRand();
            G4double zActiveRel = -tBody / 2.0 + tWin + tActive / 2.0;
            G4double zActiveSampled = planarFoil
                ? -tBody / 2 + enc.active_plane_from_front_mm * mm
                : zActiveRel + (G4UniformRand() - 0.5) * tActive;

            G4ThreeVector vertexInEnvelope(r * std::cos(phi), r * std::sin(phi), zActiveSampled);

            G4RotationMatrix rotCombined;
            if (enc.inverted) {
                rotCombined.rotateY(180.0 * deg);
            }
            if (hasSrcRot) {
                rotCombined.rotateY(fConfig.source.theta_deg * deg);
                rotCombined.rotateZ(fConfig.source.phi_deg * deg);
            }

            G4ThreeVector rotatedVertex = (enc.inverted || hasSrcRot) ? (rotCombined * vertexInEnvelope) : vertexInEnvelope;
            localPos.set(srcX + rotatedVertex.x(), srcY + rotatedVertex.y(), zCenter + rotatedVertex.z());
        } else {
            G4double maxRadius = fDetector 
                                 ? fDetector->GetSourceMaxRadius(fConfig.source.in_well) 
                                 : fSourceRadius;

            G4double r     = maxRadius * std::sqrt(G4UniformRand());
            G4double phi   = twopi * G4UniformRand();
            G4ThreeVector diskLocal(r * std::cos(phi), r * std::sin(phi), 0.0);
            if (hasSrcRot) diskLocal = rotSrc * diskLocal;
            localPos.set(srcX + diskLocal.x(), srcY + diskLocal.y(), sourceZ + diskLocal.z());
        }
    }

    if (detRot) {
        pos = detOffset + (*detRot) * localPos;
    } else {
        pos = detOffset + localPos;
    }

    if (fConfig.source.source_mode == "radioactive_decay") {
        // Mode 1: Radioactive Decay Multi-Nuclide Mixture & Cascade Emissions
        if (!fNuclideList.empty()) {
            if (fConfig.source.evolve_activity) {
                ProfileTimer weightTimer(profile ? &profile->weightSeconds : nullptr);
                auto weights = fAcquisitionClock.Weights(static_cast<double>(fConfig.source.acquisition_history_offset) + anEvent->GetEventID());
                double total = 0;
                for (size_t i = 0; i < weights.size(); ++i) { total += weights[i]; fNuclideCdf[i] = total; }
                for (auto& p : fNuclideCdf) p /= total;
            }
            double roll = G4UniformRand();
            auto it = std::upper_bound(fNuclideCdf.begin(), fNuclideCdf.end(), roll);
            size_t idx = std::distance(fNuclideCdf.begin(), it);
            if (idx >= fNuclideList.size()) idx = fNuclideList.size() - 1;

            G4ParticleDefinition* ion;
            {
                ProfileTimer ionTimer(profile ? &profile->ionLookupSeconds : nullptr);
                ion = GetOrInstantiateIon(fNuclideList[idx]);
            }
            if (ion) {
                fParticleGun->SetParticleDefinition(ion);
                fParticleGun->SetParticleCharge(0.0);
                fParticleGun->SetParticlePosition(pos);
                fParticleGun->SetParticleEnergy(0.0 * keV);
                G4ThreeVector ionDir(0, 0, 1);
                if (fConfig.source.encapsulation.enabled && fConfig.source.encapsulation.inverted) {
                    ionDir.set(0, 0, -1);
                }
                if (hasSrcRot) ionDir = rotSrc * ionDir;
                if (detRot) ionDir = (*detRot) * ionDir;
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
            if (detRot) dir = (*detRot) * dir;

            fParticleGun->SetParticleDefinition(fGammaDef);
            fParticleGun->SetParticlePosition(pos);
            fParticleGun->SetParticleEnergy(energyKeV * keV);
            fParticleGun->SetParticleMomentumDirection(dir);
            fParticleGun->GeneratePrimaryVertex(anEvent);
        }
    }
    else {
        // Mode 2: emit exactly one photon, independent of the selected radionuclide.
        if (!fDiscreteLines.empty()) {
            double roll = G4UniformRand();
            auto it = std::upper_bound(fDiscreteLineCdf.begin(), fDiscreteLineCdf.end(), roll);
            size_t index = std::distance(fDiscreteLineCdf.begin(), it);
            if (index >= fDiscreteLines.size()) index = fDiscreteLines.size() - 1;

            G4double cosTheta = 2.0 * G4UniformRand() - 1.0;
            G4double sinTheta = std::sqrt(std::max(0.0, 1.0 - cosTheta * cosTheta));
            G4double phiLine = twopi * G4UniformRand();
            G4ThreeVector dir(sinTheta * std::cos(phiLine), sinTheta * std::sin(phiLine), cosTheta);
            if (hasSrcRot) dir = rotSrc * dir;
            if (detRot) dir = (*detRot) * dir;

            fParticleGun->SetParticleDefinition(fGammaDef);
            fParticleGun->SetParticlePosition(pos);
            fParticleGun->SetParticleEnergy(fDiscreteLines[index].energy_keV * keV);
            fParticleGun->SetParticleMomentumDirection(dir);
            fParticleGun->GeneratePrimaryVertex(anEvent);
        }
    }
}
