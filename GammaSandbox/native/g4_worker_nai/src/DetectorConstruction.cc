#include "DetectorConstruction.hh"

#include "G4Material.hh"
#include "G4NistManager.hh"
#include "G4Box.hh"
#include "G4Tubs.hh"
#include "G4Cons.hh"
#include "G4Polycone.hh"
#include "G4Sphere.hh"
#include "G4UnionSolid.hh"
#include "G4SubtractionSolid.hh"
#include "G4LogicalVolume.hh"
#include "G4PVPlacement.hh"
#include "G4Transform3D.hh"
#include "G4SystemOfUnits.hh"
#include "G4PhysicalConstants.hh"
#include <algorithm>
#include <cctype>
#include <cmath>
#include <iostream>
#include <stdexcept>
#include <sstream>
#include <iomanip>
#include <cstdlib>
#include <map>
#include "G4PhysicalVolumeStore.hh"
#include "G4VSolid.hh"

DetectorConstruction::DetectorConstruction(const DetectorConfig& config, 
                                           const SourceConfig& sourceConfig,
                                           const EnvironmentConfig& envConfig,
                                           const std::vector<CustomMaterialConfig>& customMaterials)
: G4VUserDetectorConstruction()
{
    UpdateGeometryConfig(config, sourceConfig, envConfig, customMaterials);
}

void DetectorConstruction::UpdateGeometryConfig(const DetectorConfig& config,
                                                const SourceConfig& sourceConfig,
                                                const EnvironmentConfig& envConfig,
                                                const std::vector<CustomMaterialConfig>& customMaterials)
{
    config.Validate();
    fConfig = config;
    sourceConfig.encapsulation.ValidateFoils();
    fSourceConfig = sourceConfig;
    fEnvConfig = envConfig;
    fEnvConfig.ValidateCustomObjects();
    fCustomMaterials = customMaterials;
    fCrystalRadius = (config.shape == "rectangular" ? std::hypot(config.width_mm,config.height_mm)/2 : config.radius_mm) * mm;
    fCrystalHeight = (config.shape == "rectangular" ? config.thickness_mm : config.length_mm) * mm;
    fReflectorThickness = std::max(0.0, config.reflector_thickness_mm) * mm;
    fAlThickness = std::max(0.0, config.casing_thickness_mm) * mm;
    fWindowThickness = (config.window_thickness_mm >= 0.0 ? config.window_thickness_mm : std::max(0.0, config.casing_thickness_mm)) * mm;
    fLightGuideThickness = std::max(0.0, config.light_guide_thickness_mm) * mm;
    fSourceRadius = (sourceConfig.disk_radius_mm > 0.0 ? sourceConfig.disk_radius_mm : 2.5) * mm;
    fCrystalVolume = nullptr;
    fEnvelopeVolume = nullptr;
    fPmtMaterial = nullptr;
}

void DetectorConstruction::DefineMaterials()
{
    auto nist = G4NistManager::Instance();

    // Construct and register custom user-defined materials
    for (const auto& cm : fCustomMaterials) {
        if (cm.elements.empty()) continue;
        std::string primaryKey = !cm.id.empty() ? cm.id : cm.name;
        if (primaryKey.empty()) continue;

        // Collect and validate all elements with valid G4Element pointers
        std::vector<std::pair<G4Element*, double>> validElements;
        double validTotalFrac = 0.0;
        for (const auto& el : cm.elements) {
            if (el.symbol.empty() || el.mass_fraction <= 0.0) continue;
            auto g4El = nist->FindOrBuildElement(el.symbol);
            if (g4El) {
                validElements.push_back({g4El, el.mass_fraction});
                validTotalFrac += el.mass_fraction;
            } else {
                std::cerr << "[G4Worker] Warning: Element '" << el.symbol << "' not found for custom material '" << primaryKey << "'!" << std::endl;
            }
        }
        if (validElements.empty() || validTotalFrac <= 0.0) continue;

        double density = (cm.density_g_cm3 > 0.0 ? cm.density_g_cm3 : 1.0) * (g / cm3);

        auto registerMaterial = [&](const std::string& key) {
            auto existing = G4Material::GetMaterial(key, false);
            if (existing) {
                // Also defend direct geometry construction and alias collisions;
                // never silently bind a new definition to an old material.
                std::map<int, double> requested, actual;
                for (const auto& pair : validElements)
                    requested[static_cast<int>(pair.first->GetZ())] += pair.second / validTotalFrac;
                for (size_t i = 0; i < existing->GetNumberOfElements(); ++i)
                    actual[static_cast<int>(existing->GetElement(i)->GetZ())] += existing->GetFractionVector()[i];
                bool same = std::abs(existing->GetDensity() - density) <= 1e-12 * density && requested.size() == actual.size();
                for (const auto& pair : requested) {
                    auto found = actual.find(pair.first);
                    if (found == actual.end() || std::abs(found->second - pair.second) > 1e-12) same = false;
                }
                if (!same) throw std::invalid_argument("Custom material '" + key + "' is already registered with a different definition; use a fresh worker process");
                return;
            }
            auto mat = new G4Material(key, density, static_cast<G4int>(validElements.size()));
            for (const auto& pair : validElements) mat->AddElement(pair.first, pair.second / validTotalFrac);
        };
        registerMaterial(primaryKey);
        if (!cm.name.empty() && cm.name != primaryKey) registerMaterial(cm.name);
    }

    nist->FindOrBuildMaterial("G4_AIR");
    fVacuumMaterial   = nist->FindOrBuildMaterial("G4_Galactic");
    fAlMaterial       = nist->FindOrBuildMaterial("G4_Al");
    fBeMaterial       = nist->FindOrBuildMaterial("G4_Be");
    fCarbonMaterial   = nist->FindOrBuildMaterial("G4_GRAPHITE");
    fGlassMaterial    = nist->FindOrBuildMaterial("G4_Pyrex_Glass");
    fPbMaterial       = nist->FindOrBuildMaterial("G4_Pb");
    fCuMaterial       = nist->FindOrBuildMaterial("G4_Cu");
    fSnMaterial       = nist->FindOrBuildMaterial("G4_Sn");
    fConcreteMaterial = nist->FindOrBuildMaterial("G4_CONCRETE");
    nist->FindOrBuildMaterial("G4_PLEXIGLASS");
    nist->FindOrBuildMaterial("G4_TEFLON");
    nist->FindOrBuildMaterial("G4_POLYETHYLENE");
    nist->FindOrBuildMaterial("G4_MYLAR");
    nist->FindOrBuildMaterial("G4_KAPTON");
    nist->FindOrBuildMaterial("G4_STAINLESS-STEEL");
    nist->FindOrBuildMaterial("G4_Pt");
    nist->FindOrBuildMaterial("G4_Co");

    // Epoxy resin: standard bisphenol-A epoxy formulation, density ~1.18 g/cm3
    if (!G4Material::GetMaterial("Epoxy", false)) {
        auto elC = nist->FindOrBuildElement("C");
        auto elH = nist->FindOrBuildElement("H");
        auto elO = nist->FindOrBuildElement("O");
        auto elN = nist->FindOrBuildElement("N");
        auto matEpoxy = new G4Material("Epoxy", 1.18 * g/cm3, 4);
        matEpoxy->AddElement(elC, 0.728);
        matEpoxy->AddElement(elH, 0.070);
        matEpoxy->AddElement(elO, 0.145);
        matEpoxy->AddElement(elN, 0.057);
    }

    // Filter Paper / Cellulose: (C6H10O5)_n, density ~0.85 g/cm3
    if (!G4Material::GetMaterial("FilterPaper", false)) {
        auto elC = nist->FindOrBuildElement("C");
        auto elH = nist->FindOrBuildElement("H");
        auto elO = nist->FindOrBuildElement("O");
        auto matPaper = new G4Material("FilterPaper", 0.85 * g/cm3, 3);
        matPaper->AddElement(elC, 6);
        matPaper->AddElement(elH, 10);
        matPaper->AddElement(elO, 5);
    }

    if (!fBeMaterial) {
        fBeMaterial = G4Material::GetMaterial("Window_Be", false);
        if (!fBeMaterial) {
            auto elBe = nist->FindOrBuildElement("Be");
            fBeMaterial = new G4Material("Window_Be", 1.848 * g/cm3, 1);
            fBeMaterial->AddElement(elBe, 1.0);
        }
    }
    if (!fCarbonMaterial) {
        fCarbonMaterial = G4Material::GetMaterial("Carbon_Composite", false);
        if (!fCarbonMaterial) {
            auto elC = nist->FindOrBuildElement("C");
            fCarbonMaterial = new G4Material("Carbon_Composite", 1.70 * g/cm3, 1);
            fCarbonMaterial->AddElement(elC, 1.0);
        }
    }
    if (!fGlassMaterial) {
        fGlassMaterial = G4Material::GetMaterial("Quartz_SiO2", false);
        if (!fGlassMaterial) {
            auto elSi = nist->FindOrBuildElement("Si");
            auto elO  = nist->FindOrBuildElement("O");
            fGlassMaterial = new G4Material("Quartz_SiO2", 2.20 * g/cm3, 2);
            fGlassMaterial->AddElement(elSi, 1);
            fGlassMaterial->AddElement(elO,  2);
        }
    }

    if (!fPmtMaterial) {
        const double densityGcm3 = fConfig.scintillator.pmt_density_g_cm3 > 0.05 ? fConfig.scintillator.pmt_density_g_cm3 : 0.6;
        // Keep the protected default material identity; other densities get
        // immutable variants and can safely coexist in the same native worker.
        std::ostringstream key;
        key << "PMT_Dynode_Mat";
        if (densityGcm3 != 0.6) key << "_" << std::hexfloat << densityGcm3;
        fPmtMaterial = G4Material::GetMaterial(key.str(), false);
        if (!fPmtMaterial) {
            double pmtDensity = densityGcm3 * (g/cm3);
            auto elAl = nist->FindOrBuildElement("Al");
            auto elFe = nist->FindOrBuildElement("Fe");
            auto elNi = nist->FindOrBuildElement("Ni");
            fPmtMaterial = new G4Material(key.str(), pmtDensity, 3);
            fPmtMaterial->AddElement(elAl, 0.60);
            fPmtMaterial->AddElement(elFe, 0.30);
            fPmtMaterial->AddElement(elNi, 0.10);
        }
    }

    // Magnesium Oxide (MgO) Diffuse Reflector
    if (!G4Material::GetMaterial("MgO_Reflector", false)) {
        auto elMg = nist->FindOrBuildElement("Mg");
        auto elO  = nist->FindOrBuildElement("O");
        auto matMgO = new G4Material("MgO_Reflector", 2.00 * g/cm3, 2);
        matMgO->AddElement(elMg, 1);
        matMgO->AddElement(elO,  1);
    }

    // Active detector material resolution
    std::string matName = fConfig.material;
    double density = fConfig.density_g_cm3 * (g/cm3);

    auto customDetectorMat = G4Material::GetMaterial(matName, false);
    if (!customDetectorMat) {
        customDetectorMat = nist->FindOrBuildMaterial(matName);
    }
    if (customDetectorMat && matName.rfind("GS_", 0) != 0 && matName != "G4_SODIUM_IODIDE" && matName != "NaI_Tl" && matName != "NaI" && matName != "G4_Ge" && matName != "HPGe" && matName != "Ge" && matName != "G4_LANTHANUM_BROMIDE" && matName != "LaBr3" && matName != "LaBr3_Ce" && matName != "G4_CERIUM_BROMIDE" && matName != "CeBr3" && matName != "G4_BGO" && matName != "BGO" && matName != "Bi4Ge3O12") {
        fDetectorMaterial = customDetectorMat;
    } else if (matName.rfind("GS_",0)==0) {
        std::ostringstream keyBuilder; keyBuilder << matName << "_" << std::hexfloat << fConfig.density_g_cm3;
        auto key=keyBuilder.str();
        fDetectorMaterial=G4Material::GetMaterial(key,false);
        if(!fDetectorMaterial) {
            std::vector<std::pair<std::string,int>> atoms;
            if(matName=="GS_CZT") atoms={{"Cd",9},{"Zn",1},{"Te",10}};
            else if(matName=="GS_CdTe") atoms={{"Cd",1},{"Te",1}};
            else if(matName=="GS_LaBr3_Host") atoms={{"La",1},{"Br",3}};
            else if(matName=="GS_GAGG_Host") atoms={{"Gd",3},{"Al",2},{"Ga",3},{"O",12}};
            else if(matName=="GS_SrI2_Host") atoms={{"Sr",1},{"I",2}};
            else if(matName=="GS_CsI_Host") atoms={{"Cs",1},{"I",1}};
            else if(matName=="GS_PVT") atoms={{"C",9},{"H",10}};
            else throw std::invalid_argument("Unsupported detector host: " + matName);
            fDetectorMaterial=new G4Material(key,density,static_cast<G4int>(atoms.size()));
            for(const auto& atom: atoms) fDetectorMaterial->AddElement(nist->FindOrBuildElement(atom.first),atom.second);
        }
    } else
    if (matName == "G4_SODIUM_IODIDE" || matName == "NaI_Tl" || matName == "NaI") {
        if (density <= 0.0) density = 3.67 * (g/cm3);
        std::string key = (std::abs(density / (g/cm3) - 3.67) < 1e-4)
            ? "NaI_Tl"
            : ("NaI_Tl_" + std::to_string(density / (g/cm3)));
        auto existing = G4Material::GetMaterial(key, false);
        if (existing) {
            fDetectorMaterial = existing;
        } else {
            auto elNa = nist->FindOrBuildElement("Na");
            auto elI  = nist->FindOrBuildElement("I");
            auto elTl = nist->FindOrBuildElement("Tl");
            auto matNaITl = new G4Material(key, density, 3);
            matNaITl->AddElement(elNa, 0.1526);
            matNaITl->AddElement(elI,  0.8424);
            matNaITl->AddElement(elTl, 0.0050);
            fDetectorMaterial = matNaITl;
        }
    }
    else if (matName == "G4_Ge" || matName == "HPGe" || matName == "Ge") {
        fDetectorMaterial = nist->FindOrBuildMaterial("G4_Ge");
        if (!fDetectorMaterial) {
            auto elGe = nist->FindOrBuildElement("Ge");
            if (density <= 0.0) density = 5.323 * (g/cm3);
            fDetectorMaterial = G4Material::GetMaterial("HPGe_Mat", false);
            if (!fDetectorMaterial) {
                fDetectorMaterial = new G4Material("HPGe_Mat", density, 1);
                fDetectorMaterial->AddElement(elGe, 1.0);
            }
        }
    }
    else if (matName == "G4_LANTHANUM_BROMIDE" || matName == "LaBr3" || matName == "LaBr3_Ce") {
        fDetectorMaterial = nist->FindOrBuildMaterial("G4_LANTHANUM_BROMIDE");
        if (!fDetectorMaterial) {
            if (density <= 0.0) density = 5.08 * (g/cm3);
            fDetectorMaterial = G4Material::GetMaterial("LaBr3_Ce", false);
            if (!fDetectorMaterial) {
                auto elLa = nist->FindOrBuildElement("La");
                auto elBr = nist->FindOrBuildElement("Br");
                auto elCe = nist->FindOrBuildElement("Ce");
                auto matLaBr3 = new G4Material("LaBr3_Ce", density, 3);
                matLaBr3->AddElement(elLa, 0.360);
                matLaBr3->AddElement(elBr, 0.635);
                matLaBr3->AddElement(elCe, 0.005);
                fDetectorMaterial = matLaBr3;
            }
        }
    }
    else if (matName == "G4_CERIUM_BROMIDE" || matName == "CeBr3") {
        if (density <= 0.0) density = 5.10 * (g/cm3);
        std::ostringstream densityKey;
        densityKey << "CeBr3_Mat_" << std::hexfloat << fConfig.density_g_cm3;
        std::string key = fConfig.density_g_cm3 == 5.10 ? "CeBr3_Mat" : densityKey.str();
        auto existing = G4Material::GetMaterial(key, false);
        if (existing) {
            fDetectorMaterial = existing;
        } else {
            auto elCe = nist->FindOrBuildElement("Ce");
            auto elBr = nist->FindOrBuildElement("Br");
            auto matCeBr3 = new G4Material(key, density, 2);
            matCeBr3->AddElement(elCe, 1);
            matCeBr3->AddElement(elBr, 3);
            fDetectorMaterial = matCeBr3;
        }
    }
    else if (matName == "G4_BGO" || matName == "BGO" || matName == "Bi4Ge3O12") {
        fDetectorMaterial = nist->FindOrBuildMaterial("G4_BGO");
        if (!fDetectorMaterial) {
            if (density <= 0.0) density = 7.13 * (g/cm3);
            fDetectorMaterial = G4Material::GetMaterial("BGO_Mat", false);
            if (!fDetectorMaterial) {
                auto elBi = nist->FindOrBuildElement("Bi");
                auto elGe = nist->FindOrBuildElement("Ge");
                auto elO  = nist->FindOrBuildElement("O");
                auto matBGO = new G4Material("BGO_Mat", density, 3);
                matBGO->AddElement(elBi, 4);
                matBGO->AddElement(elGe, 3);
                matBGO->AddElement(elO,  12);
                fDetectorMaterial = matBGO;
            }
        }
    }
    else { throw std::invalid_argument("Unsupported detector material: " + matName); }
    // Honor overrides for unprotected NIST compounds without changing protected material caches.
    if ((matName=="G4_BGO" || matName=="G4_LANTHANUM_BROMIDE" || (fConfig.allow_density_override && matName=="G4_Ge")) && std::abs(fDetectorMaterial->GetDensity()-density)>1e-10*g/cm3) {
        std::ostringstream key; key << matName << "_" << std::hexfloat << fConfig.density_g_cm3;
        auto existing=G4Material::GetMaterial(key.str(),false);
        fDetectorMaterial=existing ? existing : nist->BuildMaterialWithNewDensity(key.str(),fDetectorMaterial->GetName(),density);
    }

    // Container material: Polyethylene
    fContainerMaterial = nist->FindOrBuildMaterial("G4_POLYETHYLENE");
    if (!fContainerMaterial) {
        fContainerMaterial = G4Material::GetMaterial("Container_PE", false);
        if (!fContainerMaterial) {
            auto elH = nist->FindOrBuildElement("H");
            auto elC = nist->FindOrBuildElement("C");
            auto matPE = new G4Material("Container_PE", 0.94 * g/cm3, 2);
            matPE->AddElement(elC, 1);
            matPE->AddElement(elH, 2);
            fContainerMaterial = matPE;
        }
    }

    // Sample matrix material resolution
    std::string matrixMatName = fSourceConfig.matrix.material;
    double matrixDensity = fSourceConfig.matrix.density_g_cm3 * (g/cm3);
    if (matrixDensity <= 0.0) matrixDensity = 1.0 * (g/cm3);

    auto customMatrix = G4Material::GetMaterial(matrixMatName, false);
    if (customMatrix && matrixMatName != "G4_WATER" && matrixMatName != "water" && matrixMatName != "Water" && matrixMatName != "G4_SILICON_DIOXIDE" && matrixMatName != "soil" && matrixMatName != "Soil" && matrixMatName != "sand" && matrixMatName != "G4_AIR" && matrixMatName != "air" && matrixMatName != "Air") {
        fMatrixMaterial = customMatrix;
    } else if (matrixMatName == "G4_WATER" || matrixMatName == "water" || matrixMatName == "Water") {
        auto baseWater = nist->FindOrBuildMaterial("G4_WATER");
        if (std::abs(fSourceConfig.matrix.density_g_cm3 - 1.0) > 0.01) {
            std::string key = "Custom_Water_" + std::to_string(fSourceConfig.matrix.density_g_cm3);
            auto existing = G4Material::GetMaterial(key, false);
            if (existing) {
                fMatrixMaterial = existing;
            } else {
                auto elH = nist->FindOrBuildElement("H");
                auto elO = nist->FindOrBuildElement("O");
                auto customWater = new G4Material(key, matrixDensity, 2);
                customWater->AddElement(elH, 2);
                customWater->AddElement(elO, 1);
                fMatrixMaterial = customWater;
            }
        } else {
            fMatrixMaterial = baseWater;
        }
    } else if (matrixMatName == "G4_SILICON_DIOXIDE" || matrixMatName == "soil" || matrixMatName == "Soil" || matrixMatName == "sand") {
        std::string key = "Sample_Soil_" + std::to_string(fSourceConfig.matrix.density_g_cm3);
        auto existing = G4Material::GetMaterial(key, false);
        if (existing) {
            fMatrixMaterial = existing;
        } else {
            auto elSi = nist->FindOrBuildElement("Si");
            auto elO  = nist->FindOrBuildElement("O");
            auto matSoil = new G4Material(key, matrixDensity, 2);
            matSoil->AddElement(elSi, 1);
            matSoil->AddElement(elO,  2);
            fMatrixMaterial = matSoil;
        }
    } else if (matrixMatName == "G4_AIR" || matrixMatName == "air" || matrixMatName == "Air") {
        fMatrixMaterial = nist->FindOrBuildMaterial("G4_AIR");
    } else {
        auto existing = G4Material::GetMaterial(matrixMatName, false);
        if (existing) {
            fMatrixMaterial = existing;
        } else {
            fMatrixMaterial = nist->FindOrBuildMaterial(matrixMatName);
            if (!fMatrixMaterial) {
                fMatrixMaterial = ResolveStructuralMaterial(matrixMatName);
            }
            if (!fMatrixMaterial) {
                fMatrixMaterial = nist->FindOrBuildMaterial("G4_WATER");
            }
        }
    }
}

G4Material* DetectorConstruction::ResolveStructuralMaterial(const std::string& matName) const
{
    if (matName.empty()) return fAlMaterial;
    auto existing = G4Material::GetMaterial(matName, false);
    if (existing) return existing;
    auto nistMat = G4NistManager::Instance()->FindOrBuildMaterial(matName);
    if (nistMat) return nistMat;

    // Check custom materials by ID or Name
    for (const auto& cm : fCustomMaterials) {
        if (cm.id == matName || cm.name == matName) {
            auto mat = G4Material::GetMaterial(cm.id, false);
            if (mat) return mat;
            mat = G4Material::GetMaterial(cm.name, false);
            if (mat) return mat;
        }
    }

    if (matName == "G4_Be" || matName == "Be" || matName == "Beryllium" || matName == "beryllium") {
        return fBeMaterial ? fBeMaterial : fAlMaterial;
    }
    if (matName == "G4_GRAPHITE" || matName == "Carbon" || matName == "carbon" || matName == "CarbonComposite") {
        return fCarbonMaterial ? fCarbonMaterial : fAlMaterial;
    }
    if (matName == "G4_POLYETHYLENE" || matName == "Plastic" || matName == "plastic" || matName == "PE" || matName == "Polyethylene") {
        auto pe = G4NistManager::Instance()->FindOrBuildMaterial("G4_POLYETHYLENE");
        return pe ? pe : (fContainerMaterial ? fContainerMaterial : fAlMaterial);
    }
    if (matName == "G4_PLEXIGLASS" || matName == "PMMA" || matName == "Acrylic" || matName == "acrylic" || matName == "Plexiglas") {
        auto pmma = G4NistManager::Instance()->FindOrBuildMaterial("G4_PLEXIGLASS");
        return pmma ? pmma : (fContainerMaterial ? fContainerMaterial : fAlMaterial);
    }
    if (matName == "G4_Pyrex_Glass" || matName == "Pyrex" || matName == "pyrex" || matName == "Borosilicate" || matName == "borosilicate" || matName == "Glass" || matName == "glass") {
        return fGlassMaterial ? fGlassMaterial : fAlMaterial;
    }
    if (matName == "Quartz" || matName == "quartz" || matName == "Quartz_SiO2" || matName == "SiO2" || matName == "FusedSilica") {
        auto sio2 = G4NistManager::Instance()->FindOrBuildMaterial("G4_SILICON_DIOXIDE");
        return sio2 ? sio2 : (fGlassMaterial ? fGlassMaterial : fAlMaterial);
    }
    if (matName == "G4_TEFLON" || matName == "Teflon" || matName == "teflon" || matName == "PTFE" || matName == "ptfe") {
        auto tef = G4NistManager::Instance()->FindOrBuildMaterial("G4_TEFLON");
        return tef ? tef : fAlMaterial;
    }
    if (matName == "G4_MYLAR" || matName == "Mylar" || matName == "mylar" || matName == "Aluminized Mylar" || matName == "AluminizedMylar") {
        auto mylar = G4NistManager::Instance()->FindOrBuildMaterial("G4_MYLAR");
        return mylar ? mylar : fAlMaterial;
    }
    if (matName == "G4_KAPTON" || matName == "Kapton" || matName == "kapton") {
        auto kapton = G4NistManager::Instance()->FindOrBuildMaterial("G4_KAPTON");
        return kapton ? kapton : fAlMaterial;
    }
    if (matName == "G4_STAINLESS-STEEL" || matName == "Stainless Steel" || matName == "StainlessSteel" || matName == "SS" || matName == "SS304" || matName == "Steel" || matName == "steel") {
        auto ss = G4NistManager::Instance()->FindOrBuildMaterial("G4_STAINLESS-STEEL");
        return ss ? ss : fAlMaterial;
    }
    if (matName == "G4_Pt" || matName == "Pt" || matName == "Platinum" || matName == "platinum") {
        auto pt = G4NistManager::Instance()->FindOrBuildMaterial("G4_Pt");
        return pt ? pt : fAlMaterial;
    }
    if (matName == "Epoxy" || matName == "epoxy") {
        auto epoxy = G4Material::GetMaterial("Epoxy", false);
        return epoxy ? epoxy : (fContainerMaterial ? fContainerMaterial : fAlMaterial);
    }
    if (matName == "FilterPaper" || matName == "Filter Paper" || matName == "filter_paper" || matName == "Filter_Paper" || matName == "Cellulose" || matName == "cellulose" || matName == "Paper" || matName == "paper") {
        auto paper = G4Material::GetMaterial("FilterPaper", false);
        return paper ? paper : fAlMaterial;
    }
    if (matName == "G4_AIR" || matName == "Air" || matName == "air") {
        return G4NistManager::Instance()->FindOrBuildMaterial("G4_AIR");
    }
    if (matName == "G4_Galactic" || matName == "Vacuum" || matName == "vacuum" || matName == "Void" || matName == "void") {
        return fVacuumMaterial;
    }
    if (matName == "G4_Al" || matName == "Al" || matName == "Aluminum" || matName == "aluminum") {
        return fAlMaterial;
    }
    return fAlMaterial;
}

G4Material* DetectorConstruction::ResolveOpticalWindowMaterial() const
{
    if (fConfig.scintillator.optical_window_material.empty()) {
        return fGlassMaterial ? fGlassMaterial : fAlMaterial;
    }
    auto mat = ResolveStructuralMaterial(fConfig.scintillator.optical_window_material);
    return mat ? mat : (fGlassMaterial ? fGlassMaterial : fAlMaterial);
}

G4double DetectorConstruction::GetEffectiveCopperCupThickness() const
{
    return fConfig.EffectiveCopperCupThicknessMm() * mm;
}

G4double DetectorConstruction::GetEffectiveOpticalWindowThickness() const
{
    return std::max(0.0, fConfig.scintillator.optical_window_thickness_mm) * mm;
}

G4double DetectorConstruction::GetEffectiveOuterRadius() const
{
    if (fConfig.topology == "coaxial") {
        G4double tOdl = std::max(0.0, fConfig.coaxial.outer_dead_layer_mm) * mm;
        G4double tCu = GetEffectiveCopperCupThickness();
        G4double tSideCf = std::max(0.1 * mm, fAlThickness);
        return fCrystalRadius + tOdl + tCu + 6.2 * mm + tSideCf;
    }
    return fCrystalRadius + fReflectorThickness + fAlThickness;
}

G4Material* DetectorConstruction::ResolveShieldMaterial(const std::string& matName, G4Material* defaultMat) const
{
    if (matName.empty()) return defaultMat;
    auto existing = G4Material::GetMaterial(matName, false);
    if (existing) return existing;
    auto nistMat = G4NistManager::Instance()->FindOrBuildMaterial(matName);
    if (nistMat) return nistMat;
    return defaultMat;
}

G4Material* DetectorConstruction::ResolveCustomObjectMaterial(const std::string& matName) const
{
    if (matName.empty()) {
        throw std::invalid_argument("Custom environment object material must not be empty.");
    }
    if (auto existing = G4Material::GetMaterial(matName, false)) {
        return existing;
    }
    for (const auto& cm : fCustomMaterials) {
        if (cm.id == matName || cm.name == matName) {
            if (!cm.id.empty()) {
                if (auto mat = G4Material::GetMaterial(cm.id, false)) return mat;
            }
            if (!cm.name.empty()) {
                if (auto mat = G4Material::GetMaterial(cm.name, false)) return mat;
            }
            throw std::invalid_argument("Custom material '" + matName + "' was declared but could not be constructed in Geant4.");
        }
    }

    auto nist = G4NistManager::Instance();
    if (auto nistMat = nist->FindOrBuildMaterial(matName)) {
        return nistMat;
    }

    auto tryAlias = [&](const std::string& targetName, G4Material* cached = nullptr) -> G4Material* {
        if (cached) return cached;
        if (auto mat = G4Material::GetMaterial(targetName, false)) return mat;
        return nist->FindOrBuildMaterial(targetName);
    };

    if (matName == "Be" || matName == "Beryllium" || matName == "beryllium") {
        if (auto m = tryAlias("G4_Be", fBeMaterial)) return m;
    } else if (matName == "Carbon" || matName == "carbon" || matName == "CarbonComposite") {
        if (auto m = tryAlias("G4_GRAPHITE", fCarbonMaterial)) return m;
    } else if (matName == "Plastic" || matName == "plastic" || matName == "PE" || matName == "Polyethylene") {
        if (auto m = tryAlias("G4_POLYETHYLENE")) return m;
    } else if (matName == "PMMA" || matName == "Acrylic" || matName == "acrylic" || matName == "Plexiglas") {
        if (auto m = tryAlias("G4_PLEXIGLASS")) return m;
    } else if (matName == "Pyrex" || matName == "pyrex" || matName == "Borosilicate" || matName == "borosilicate" || matName == "Glass" || matName == "glass") {
        if (auto m = tryAlias("G4_Pyrex_Glass", fGlassMaterial)) return m;
    } else if (matName == "Teflon" || matName == "teflon" || matName == "PTFE" || matName == "ptfe") {
        if (auto m = tryAlias("G4_TEFLON")) return m;
    } else if (matName == "Mylar" || matName == "mylar" || matName == "Aluminized Mylar" || matName == "AluminizedMylar") {
        if (auto m = tryAlias("G4_MYLAR")) return m;
    } else if (matName == "Kapton" || matName == "kapton") {
        if (auto m = tryAlias("G4_KAPTON")) return m;
    } else if (matName == "Stainless Steel" || matName == "StainlessSteel" || matName == "SS" || matName == "SS304" || matName == "Steel" || matName == "steel") {
        if (auto m = tryAlias("G4_STAINLESS-STEEL")) return m;
    } else if (matName == "Pt" || matName == "Platinum" || matName == "platinum") {
        if (auto m = tryAlias("G4_Pt")) return m;
    } else if (matName == "Epoxy" || matName == "epoxy") {
        if (auto m = G4Material::GetMaterial("Epoxy", false)) return m;
    } else if (matName == "FilterPaper" || matName == "Filter Paper" || matName == "filter_paper" || matName == "Filter_Paper" || matName == "Cellulose" || matName == "cellulose" || matName == "Paper" || matName == "paper") {
        if (auto m = G4Material::GetMaterial("FilterPaper", false)) return m;
    } else if (matName == "Air" || matName == "air") {
        if (auto m = tryAlias("G4_AIR")) return m;
    } else if (matName == "Vacuum" || matName == "vacuum" || matName == "Void" || matName == "void") {
        if (fVacuumMaterial) return fVacuumMaterial;
        if (auto m = tryAlias("G4_Galactic")) return m;
    } else if (matName == "Al" || matName == "Aluminum" || matName == "aluminum" || matName == "Aluminium" || matName == "aluminium") {
        if (auto m = tryAlias("G4_Al", fAlMaterial)) return m;
    } else if (matName == "Pb" || matName == "Lead" || matName == "lead") {
        if (auto m = tryAlias("G4_Pb", fPbMaterial)) return m;
    } else if (matName == "Cu" || matName == "Copper" || matName == "copper") {
        if (auto m = tryAlias("G4_Cu", fCuMaterial)) return m;
    } else if (matName == "Sn" || matName == "Tin" || matName == "tin") {
        if (auto m = tryAlias("G4_Sn", fSnMaterial)) return m;
    } else if (matName == "W" || matName == "Tungsten" || matName == "tungsten") {
        if (auto m = tryAlias("G4_W")) return m;
    } else if (matName == "Concrete" || matName == "concrete") {
        if (auto m = tryAlias("G4_CONCRETE", fConcreteMaterial)) return m;
    }

    throw std::invalid_argument("Unknown custom environment object material: '" + matName + "'");
}

G4double DetectorConstruction::GetFrontWindowZ() const
{
    if (fConfig.topology == "coaxial") {
        G4double tOdl = std::max(0.0, fConfig.coaxial.outer_dead_layer_mm) * mm;
        // Match ConstructCoaxialGeometry's physical window face for both presets.
        // No extra Mylar sheet exists between that face and a zero-standoff source.
        G4double tWin = std::max(0.1 * mm, fWindowThickness);
        return fCrystalHeight / 2.0 + tOdl + 6.5 * mm + tWin;
    }
    return (fCrystalHeight / 2.0) + fReflectorThickness + fWindowThickness;
}

G4double DetectorConstruction::GetSourceZPosition(G4double standoffMm, bool inWell) const
{
    if (fConfig.topology == "well_type" && inWell) {
        G4double dWell = std::min(fCrystalHeight - 5.0 * mm, std::max(2.0 * mm, fConfig.well.depth_mm * mm));
        G4double wellBottomZ = (fCrystalHeight / 2.0) - dWell;
        return wellBottomZ + standoffMm + (fSourceConfig.z_mm * mm);
    }
    return GetFrontWindowZ() + standoffMm + (fSourceConfig.z_mm * mm);
}

G4double DetectorConstruction::GetSourceMaxRadius(bool inWell) const
{
    if (fConfig.topology == "well_type" && inWell) {
        G4double rWell = std::max(1.0 * mm, fConfig.well.radius_mm * mm);
        return std::max(0.5 * mm, std::min(fSourceRadius, rWell - 0.5 * mm));
    }
    return fSourceRadius;
}

G4VPhysicalVolume* DetectorConstruction::PlaceMasterEnvelope(G4LogicalVolume* envelopeLog, G4LogicalVolume* logicWorld, G4double zEnvMid)
{
    fEnvelopeVolume = envelopeLog;
    G4ThreeVector detOffset(fConfig.x_mm * mm, fConfig.y_mm * mm, fConfig.z_mm * mm);
    G4ThreeVector envLocalCenter(0.0, 0.0, zEnvMid);
    if (fDetRot) {
        G4ThreeVector envWorldPos = detOffset + ((*fDetRot) * envLocalCenter);
        return new G4PVPlacement(G4Transform3D(*fDetRot, envWorldPos), envelopeLog, "DetectorEnvelope_Phys",
                                 logicWorld, false, 0, false);
    }
    return new G4PVPlacement(nullptr, detOffset + envLocalCenter, envelopeLog, "DetectorEnvelope_Phys",
                             logicWorld, false, 0, false);
}

G4VPhysicalVolume* DetectorConstruction::Construct()
{
    DefineMaterials();
    return ConstructGeometry();
}

G4VPhysicalVolume* DetectorConstruction::ConstructGeometry()
{
    delete fDetRot;
    fDetRot = nullptr;
    if (std::abs(fConfig.theta_deg) > 1e-4 || std::abs(fConfig.phi_deg) > 1e-4) {
        fDetRot = new G4RotationMatrix();
        fDetRot->rotateY(fConfig.theta_deg * deg);
        fDetRot->rotateZ(fConfig.phi_deg * deg);
    }

    auto nist = G4NistManager::Instance();
    if (fEnvConfig.atmosphere == "vacuum" || fEnvConfig.atmosphere == "void") {
        fMediumMaterial = nist->FindOrBuildMaterial("G4_Galactic");
    } else {
        fMediumMaterial = nist->FindOrBuildMaterial("G4_AIR");
    }
    if (!fMediumMaterial) fMediumMaterial = nist->FindOrBuildMaterial("G4_AIR");

    G4double maxOffset = std::max({
        std::abs(fConfig.x_mm) * mm,
        std::abs(fConfig.y_mm) * mm,
        std::abs(fConfig.z_mm) * mm,
        std::abs(fSourceConfig.x_mm) * mm,
        std::abs(fSourceConfig.y_mm) * mm,
        std::abs(fSourceConfig.z_mm + fSourceConfig.standoff_distance_mm) * mm
    });
    EnvironmentBounds envBounds = ComputeEnvironmentBounds();
    G4double worldHalfXYZ = std::max(25.0 * cm, maxOffset + 25.0 * cm);
    if (fEnvConfig.IsCountingRoom()) {
        G4double envMaxAbsZ = std::max(std::abs(envBounds.zMin), std::abs(envBounds.zMax));
        worldHalfXYZ = std::max(worldHalfXYZ, std::max(envBounds.xyMax, envMaxAbsZ) + 50.0 * cm);
    } else if (fEnvConfig.IsShieldEnclosure()) {
        G4double envMaxAbsZ = std::max(std::abs(envBounds.zMin), std::abs(envBounds.zMax));
        worldHalfXYZ = std::max({worldHalfXYZ, 60.0 * cm, std::max(envBounds.xyMax, envMaxAbsZ) + 50.0 * cm});
    }
    for (const auto* obj : fEnvConfig.EnabledCustomObjects()) {
        const G4double maxCoordMm =
            std::max({std::abs(obj->x_mm), std::abs(obj->y_mm), std::abs(obj->z_mm)}) +
            obj->MaxBoundingRadiusMm();
        worldHalfXYZ = std::max(worldHalfXYZ, maxCoordMm * mm + 50.0 * cm);
    }

    auto solidWorld = new G4Box("World_Solid", worldHalfXYZ, worldHalfXYZ, worldHalfXYZ);
    auto logicWorld = new G4LogicalVolume(solidWorld, fMediumMaterial, "World_Log");
    auto physWorld  = new G4PVPlacement(nullptr, G4ThreeVector(), logicWorld, "World_Phys",
                                        nullptr, false, 0, false);

    if (fConfig.independent_geometry || fConfig.shape == "rectangular") {
        ConstructIndependentGeometry(logicWorld);
    } else if (fConfig.topology == "well_type") {
        ConstructWellTypeGeometry(logicWorld);
    } else if (fConfig.topology == "coaxial") {
        ConstructCoaxialGeometry(logicWorld);
    } else {
        ConstructSolidCylinderGeometry(logicWorld);
    }

    if (fSourceConfig.geometry == "cylinder_vial") {
        ConstructVialGeometry(logicWorld);
    } else if (fSourceConfig.geometry == "marinelli") {
        ConstructMarinelliGeometry(logicWorld);
    } else {
        fMatrixBounds.geometry = "point_disk";
        if (fSourceConfig.encapsulation.enabled) {
            ConstructEncapsulatedSourceGeometry(logicWorld);
        }
    }

    ConstructEnvironmentGeometry(logicWorld);

    if (std::getenv("GS_GEOMETRY_AUDIT")) {
        bool overlap=false;
        for(auto volume : *G4PhysicalVolumeStore::GetInstance()) overlap=volume->CheckOverlaps(2000,0,false,10) || overlap;
        std::cerr << std::setprecision(17) << "GEOMETRY_AUDIT {\"material\":\"" << fDetectorMaterial->GetName()
            << "\",\"density\":" << fDetectorMaterial->GetDensity()/(g/cm3)
            << ",\"active_volume_mm3\":" << fCrystalVolume->GetSolid()->GetCubicVolume()/mm3
            << ",\"sensitive_logical\":\"" << fCrystalVolume->GetName() << "\",\"overlap\":" << (overlap?"true":"false");
        std::cerr << ",\"elements\":[";
        for(size_t i=0;i<fDetectorMaterial->GetNumberOfElements();++i) {
            const auto element=(*fDetectorMaterial->GetElementVector())[i];
            if(i) std::cerr << ",";
            std::cerr << "{\"symbol\":\"" << element->GetSymbol() << "\",\"atomic_mass\":" << element->GetA()/(g/mole) << ",\"mass_fraction\":" << fDetectorMaterial->GetFractionVector()[i] << "}";
        }
        std::cerr << "] ,\"volumes\":[";
        bool first=true;
        for(auto pv : *G4PhysicalVolumeStore::GetInstance()) {
            if(!first) std::cerr << ","; first=false;
            G4ThreeVector low,high; pv->GetLogicalVolume()->GetSolid()->BoundingLimits(low,high);
            const auto pos=pv->GetTranslation();
            std::cerr << "{\"name\":\"" << pv->GetName() << "\",\"solid\":\"" << pv->GetLogicalVolume()->GetSolid()->GetEntityType()
                << "\",\"material\":\"" << pv->GetLogicalVolume()->GetMaterial()->GetName()
                << "\",\"bounds_mm\":[" << low.x()/mm << "," << high.x()/mm << "," << low.y()/mm << "," << high.y()/mm << "," << low.z()/mm << "," << high.z()/mm
                << "],\"position_mm\":[" << pos.x()/mm << "," << pos.y()/mm << "," << pos.z()/mm << "]}";
        }
        std::cerr << "]}" << std::endl;
    }
    return physWorld;
}

G4VPhysicalVolume* DetectorConstruction::ConstructSolidCylinderGeometry(G4LogicalVolume* logicWorld)
{
    auto mgoMat    = G4Material::GetMaterial("MgO_Reflector");
    auto winMat    = ResolveStructuralMaterial(fConfig.window_material);
    auto optWinMat = ResolveOpticalWindowMaterial();

    G4double rCrystal = fCrystalRadius;
    G4double hCrystal = fCrystalHeight;
    G4double tRef     = fReflectorThickness;
    G4double tAl      = fAlThickness;
    G4double tWin     = fWindowThickness;

    // Optical interface window attached directly to bottom of crystal (omitted when thickness <= 0.001 mm)
    G4double tOptWin  = GetEffectiveOpticalWindowThickness();

    // PMT Dynode / Base structure for electron multiplier backscatter return
    bool enablePmt    = fConfig.scintillator.enable_pmt_backscatter;
    G4double lPmt     = (enablePmt ? std::max(0.0, fConfig.scintillator.pmt_length_mm) : 0.0) * mm;
    if (enablePmt && lPmt <= 0.001 * mm) lPmt = 20.0 * mm;

    G4double zRearInner = -hCrystal / 2.0 - tOptWin - lPmt;
    G4double zBotLocal  = zRearInner - tAl;
    G4double zTopLocal  = +hCrystal / 2.0 + tRef + tWin;
    G4double hEnv       = zTopLocal - zBotLocal;
    G4double zEnvMid    = 0.5 * (zBotLocal + zTopLocal);
    G4double rEnv       = rCrystal + tRef + tAl;

    // Master Assembly Envelope Volume
    auto solidEnv = new G4Tubs("DetectorEnvelope_Solid", 0.0, rEnv, hEnv / 2.0, 0.0, 360.0 * deg);
    auto logicEnv = new G4LogicalVolume(solidEnv, fMediumMaterial, "DetectorEnvelope_Log");
    PlaceMasterEnvelope(logicEnv, logicWorld, zEnvMid);

    auto placeInEnv = [&](G4LogicalVolume* lVol, const G4String& name, G4double zLocal) {
        return new G4PVPlacement(nullptr, G4ThreeVector(0.0, 0.0, zLocal - zEnvMid), lVol, name,
                                 logicEnv, false, 0, false);
    };

    // 1. Active cylindrical scintillator crystal
    auto solidCrystal = new G4Tubs("Crystal_Solid", 0.0, rCrystal, hCrystal / 2.0, 0.0, 360.0 * deg);
    fCrystalVolume    = new G4LogicalVolume(solidCrystal, fDetectorMaterial, "Crystal_Log");
    placeInEnv(fCrystalVolume, "Crystal_Phys", 0.0);

    // 2. Diffuse reflector layer (PTFE/MgO) strictly around mantle (sides) and entrance window (front) - NO bottom reflector
    if (tRef > 0.001 * mm) {
        auto sRefMantle = new G4Tubs("RefMantle_Solid", rCrystal, rCrystal + tRef, hCrystal / 2.0, 0.0, 360.0 * deg);
        auto lRefMantle = new G4LogicalVolume(sRefMantle, mgoMat, "RefMantle_Log");
        placeInEnv(lRefMantle, "RefMantle_Phys", 0.0);

        auto sRefFront = new G4Tubs("RefFront_Solid", 0.0, rCrystal + tRef, tRef / 2.0, 0.0, 360.0 * deg);
        auto lRefFront = new G4LogicalVolume(sRefFront, mgoMat, "RefFront_Log");
        placeInEnv(lRefFront, "RefFront_Phys", +hCrystal / 2.0 + tRef / 2.0);
    }

    // 3. Rear optical exit window attached directly to crystal bottom face
    if (tOptWin > 0.001 * mm && optWinMat) {
        auto sLightGuide = new G4Tubs("LightGuide_Solid", 0.0, rCrystal + tRef, tOptWin / 2.0, 0.0, 360.0 * deg);
        auto lLightGuide = new G4LogicalVolume(sLightGuide, optWinMat, "LightGuide_Log");
        placeInEnv(lLightGuide, "LightGuide_Phys", -hCrystal / 2.0 - tOptWin / 2.0);
    }

    // 4. PMT Dynode / Base Structure (Low-density electron multiplier dynode array mass for backscatter)
    if (enablePmt && lPmt > 0.001 * mm && fPmtMaterial) {
        auto sPmt = new G4Tubs("PMTDynode_Solid", 0.0, rCrystal + tRef, lPmt / 2.0, 0.0, 360.0 * deg);
        auto lPmtVol = new G4LogicalVolume(sPmt, fPmtMaterial, "PMTDynode_Log");
        placeInEnv(lPmtVol, "PMTDynode_Phys", -hCrystal / 2.0 - tOptWin - lPmt / 2.0);
    }

    // 5. Hermetic outer aluminum casing mantle & rear backplate
    if (tAl > 0.001 * mm) {
        G4double rAlInner = rCrystal + tRef;
        G4double hAlMantle = (+hCrystal / 2.0 + tRef) - zRearInner;
        G4double zAlMantleMid = 0.5 * (zRearInner + (+hCrystal / 2.0 + tRef));
        auto sAlMantle = new G4Tubs("AlMantle_Solid", rAlInner, rAlInner + tAl, hAlMantle / 2.0, 0.0, 360.0 * deg);
        auto lAlMantle = new G4LogicalVolume(sAlMantle, fAlMaterial, "AlMantle_Log");
        placeInEnv(lAlMantle, "AlMantle_Phys", zAlMantleMid);

        auto sAlBack = new G4Tubs("AlBackplate_Solid", 0.0, rAlInner + tAl, tAl / 2.0, 0.0, 360.0 * deg);
        auto lAlBack = new G4LogicalVolume(sAlBack, fAlMaterial, "AlBackplate_Log");
        placeInEnv(lAlBack, "AlBackplate_Phys", zRearInner - tAl / 2.0);
    }

    // 6. Entrance window at front face
    if (tWin > 0.001 * mm) {
        auto sWin = new G4Tubs("EntranceWindow_Solid", 0.0, rEnv, tWin / 2.0, 0.0, 360.0 * deg);
        auto lWin = new G4LogicalVolume(sWin, winMat, "EntranceWindow_Log");
        placeInEnv(lWin, "EntranceWindow_Phys", +hCrystal / 2.0 + tRef + tWin / 2.0);
    }

    return fEnvelopeVolume ? nullptr : nullptr;
}

G4VPhysicalVolume* DetectorConstruction::ConstructWellTypeGeometry(G4LogicalVolume* logicWorld)
{
    auto mgoMat    = G4Material::GetMaterial("MgO_Reflector");
    auto winMat    = ResolveStructuralMaterial(fConfig.window_material);
    auto optWinMat = ResolveOpticalWindowMaterial();
    auto linerMat  = ResolveStructuralMaterial(fConfig.well.liner_material);

    G4double rCrystal = fCrystalRadius;
    G4double hCrystal = fCrystalHeight;
    G4double rWell    = std::max(1.0 * mm, fConfig.well.radius_mm * mm);
    G4double dWell    = std::min(hCrystal - 5.0 * mm, std::max(2.0 * mm, fConfig.well.depth_mm * mm));
    G4double tLiner   = std::max(0.0, fConfig.well.liner_thickness_mm) * mm;
    G4double tRef     = fReflectorThickness;
    G4double tAl      = fAlThickness;
    G4double tWin     = fWindowThickness;
    G4double tOptWin  = GetEffectiveOpticalWindowThickness();

    bool enablePmt      = fConfig.scintillator.enable_pmt_backscatter;
    G4double lPmt       = (enablePmt ? std::max(0.0, fConfig.scintillator.pmt_length_mm) : 0.0) * mm;
    if (enablePmt && lPmt <= 0.001 * mm) lPmt = 20.0 * mm;

    G4double zRearInner = -hCrystal / 2.0 - tOptWin - lPmt;
    G4double zBotLocal  = zRearInner - tAl;
    G4double zTopLocal  = +hCrystal / 2.0 + tRef + tWin;
    G4double hEnv       = zTopLocal - zBotLocal;
    G4double zEnvMid    = 0.5 * (zBotLocal + zTopLocal);
    G4double rEnv       = rCrystal + tRef + tAl;
    G4double wellBotZ   = (hCrystal / 2.0) - dWell;

    // Master Assembly Envelope Volume (with open well bore subtracted so external/inserted sample containers never overlap)
    auto solidEnvBase = new G4Tubs("DetectorEnvelope_Base", 0.0, rEnv, hEnv / 2.0, 0.0, 360.0 * deg);
    G4double boreLen = (zTopLocal - wellBotZ) + 1.0 * mm;
    G4double boreCenterInEnv = (wellBotZ + boreLen / 2.0) - zEnvMid;
    auto solidBoreCut = new G4Tubs("DetectorEnvelope_WellBoreCut", 0.0, rWell, boreLen / 2.0, 0.0, 360.0 * deg);
    auto solidEnv = new G4SubtractionSolid("DetectorEnvelope_Solid", solidEnvBase, solidBoreCut,
                                           nullptr, G4ThreeVector(0.0, 0.0, boreCenterInEnv));
    auto logicEnv = new G4LogicalVolume(solidEnv, fMediumMaterial, "DetectorEnvelope_Log");
    PlaceMasterEnvelope(logicEnv, logicWorld, zEnvMid);

    auto placeInEnv = [&](G4LogicalVolume* lVol, const G4String& name, G4double zLocal) {
        return new G4PVPlacement(nullptr, G4ThreeVector(0.0, 0.0, zLocal - zEnvMid), lVol, name,
                                 logicEnv, false, 0, false);
    };

    // Cut hole in crystal accommodates well cavity + liner + reflector
    G4double rCut     = std::min(rCrystal - 1.0 * mm, rWell + tLiner + tRef);
    G4double dCut     = std::min(hCrystal - 2.0 * mm, dWell + tLiner + tRef);
    G4double delta    = 1.0 * mm;
    G4double cutHalfZ = (dCut + delta) / 2.0;
    G4double cutCenterZ = (hCrystal / 2.0) - (dCut / 2.0) + (delta / 2.0);

    // Active crystal subtraction solid
    auto solidBase = new G4Tubs("Crystal_Base", 0.0, rCrystal, hCrystal / 2.0, 0.0, 360.0 * deg);
    auto solidCut  = new G4Tubs("Crystal_Cut", 0.0, rCut, cutHalfZ, 0.0, 360.0 * deg);
    auto solidCrystal = new G4SubtractionSolid("Crystal_Well_Solid", solidBase, solidCut, nullptr, G4ThreeVector(0, 0, cutCenterZ));
    fCrystalVolume = new G4LogicalVolume(solidCrystal, fDetectorMaterial, "Crystal_Log");
    placeInEnv(fCrystalVolume, "Crystal_Phys", 0.0);

    // 1. Reflector layers
    if (tRef > 0.001 * mm) {
        // Outer mantle tube
        auto sRefMantle = new G4Tubs("RefMantle_Solid", rCrystal, rCrystal + tRef, hCrystal / 2.0, 0.0, 360.0 * deg);
        auto lRefMantle = new G4LogicalVolume(sRefMantle, mgoMat, "RefMantle_Log");
        placeInEnv(lRefMantle, "RefMantle_Phys", 0.0);

        // Front shoulder reflector ring
        auto sRefTop = new G4Tubs("RefTop_Solid", rCut, rCrystal + tRef, tRef / 2.0, 0.0, 360.0 * deg);
        auto lRefTop = new G4LogicalVolume(sRefTop, mgoMat, "RefTop_Log");
        placeInEnv(lRefTop, "RefTop_Phys", +hCrystal / 2.0 + tRef / 2.0);

        // Well bottom reflector disk
        G4double wellCutBotZ = (hCrystal / 2.0) - dCut;
        auto sRefWellBot = new G4Tubs("RefWellBot_Solid", 0.0, rCut, tRef / 2.0, 0.0, 360.0 * deg);
        auto lRefWellBot = new G4LogicalVolume(sRefWellBot, mgoMat, "RefWellBot_Log");
        placeInEnv(lRefWellBot, "RefWellBot_Phys", wellCutBotZ + tRef / 2.0);

        // Well mantle reflector tube
        G4double refTubeLen = dWell + tLiner;
        G4double refTubeCenterZ = (hCrystal / 2.0) - (refTubeLen / 2.0);
        auto sRefWellMantle = new G4Tubs("RefWellMantle_Solid", rWell + tLiner, rCut, refTubeLen / 2.0, 0.0, 360.0 * deg);
        auto lRefWellMantle = new G4LogicalVolume(sRefWellMantle, mgoMat, "RefWellMantle_Log");
        placeInEnv(lRefWellMantle, "RefWellMantle_Phys", refTubeCenterZ);
    }

    // 2. Rear optical exit window & PMT dynode structure (NO bottom reflector disk)
    if (tOptWin > 0.001 * mm && optWinMat) {
        auto sLightGuide = new G4Tubs("LightGuide_Solid", 0.0, rCrystal + tRef, tOptWin / 2.0, 0.0, 360.0 * deg);
        auto lLightGuide = new G4LogicalVolume(sLightGuide, optWinMat, "LightGuide_Log");
        placeInEnv(lLightGuide, "LightGuide_Phys", -hCrystal / 2.0 - tOptWin / 2.0);
    }
    if (enablePmt && lPmt > 0.001 * mm && fPmtMaterial) {
        auto sPmt = new G4Tubs("PMTDynode_Solid", 0.0, rCrystal + tRef, lPmt / 2.0, 0.0, 360.0 * deg);
        auto lPmtVol = new G4LogicalVolume(sPmt, fPmtMaterial, "PMTDynode_Log");
        placeInEnv(lPmtVol, "PMTDynode_Phys", -hCrystal / 2.0 - tOptWin - lPmt / 2.0);
    }

    // 3. Aluminum casing & front shoulder entrance window
    if (tAl > 0.001 * mm) {
        G4double rAlMantle = rCrystal + tRef;
        G4double hAlMantle = (+hCrystal / 2.0 + tRef) - zRearInner;
        G4double zAlMantleMid = 0.5 * (zRearInner + (+hCrystal / 2.0 + tRef));
        auto sAlMantle = new G4Tubs("AlMantle_Solid", rAlMantle, rAlMantle + tAl, hAlMantle / 2.0, 0.0, 360.0 * deg);
        auto lAlMantle = new G4LogicalVolume(sAlMantle, fAlMaterial, "AlMantle_Log");
        placeInEnv(lAlMantle, "AlMantle_Phys", zAlMantleMid);

        auto sAlBot = new G4Tubs("AlBot_Solid", 0.0, rAlMantle + tAl, tAl / 2.0, 0.0, 360.0 * deg);
        auto lAlBot = new G4LogicalVolume(sAlBot, fAlMaterial, "AlBot_Log");
        placeInEnv(lAlBot, "AlBot_Phys", zRearInner - tAl / 2.0);
    }

    if (tWin > 0.001 * mm) {
        G4double rAlMantle = rCrystal + tRef;
        auto sAlTop = new G4Tubs("AlTop_Solid", rWell + tLiner, rAlMantle + tAl, tWin / 2.0, 0.0, 360.0 * deg);
        auto lAlTop = new G4LogicalVolume(sAlTop, winMat, "AlTop_Log");
        placeInEnv(lAlTop, "AlTop_Phys", +hCrystal / 2.0 + tRef + tWin / 2.0);
    }

    // 4. Protective inner well liner (Aluminum, Plastic/PE, or Beryllium sleeve)
    if (tLiner > 0.001 * mm) {
        auto sLinerBot = new G4Tubs("LinerBot_Solid", 0.0, rWell + tLiner, tLiner / 2.0, 0.0, 360.0 * deg);
        auto lLinerBot = new G4LogicalVolume(sLinerBot, linerMat, "LinerBot_Log");
        placeInEnv(lLinerBot, "LinerBot_Phys", wellBotZ - tLiner / 2.0);

        G4double linerLen = dWell + tRef + tWin;
        G4double linerCenterZ = wellBotZ + linerLen / 2.0;
        auto sLinerTube = new G4Tubs("LinerTube_Solid", rWell, rWell + tLiner, linerLen / 2.0, 0.0, 360.0 * deg);
        auto lLinerTube = new G4LogicalVolume(sLinerTube, linerMat, "LinerTube_Log");
        placeInEnv(lLinerTube, "LinerTube_Phys", linerCenterZ);
    }

    return nullptr;
}

G4VPhysicalVolume* DetectorConstruction::ConstructCoaxialGeometry(G4LogicalVolume* logicWorld)
{
    auto winMat = ResolveStructuralMaterial(fConfig.window_material);

    G4double rCrystal = fCrystalRadius;
    G4double lCrystal = fCrystalHeight;
    G4double rCore    = std::max(1.0 * mm, fConfig.coaxial.core_radius_mm * mm);
    G4double dCore    = std::min(lCrystal - 4.0 * mm, std::max(2.0 * mm, fConfig.coaxial.core_depth_mm * mm));
    G4double tOdl     = std::max(0.0, fConfig.coaxial.outer_dead_layer_mm) * mm;
    G4double tIdl     = std::max(0.0, fConfig.coaxial.inner_dead_layer_mm) * mm;
    G4double rBullet  = std::clamp(fConfig.coaxial.bullet_radius_mm * mm, 0.0,
                                   std::min(rCrystal - rCore - 2.0 * mm, lCrystal / 3.0));
    // Bore tip rounding radius r_round >= rCore
    G4double rRound   = std::max(rCore, fConfig.coaxial.bore_tip_radius_mm * mm);
    // Contact pin
    G4double rPin     = std::clamp(fConfig.coaxial.contact_pin_radius_mm * mm, 0.1 * mm, std::max(0.2 * mm, rCore - 0.1 * mm));
    G4double lPinMax  = fConfig.MaxContactPinLengthMm(rPin / mm) * mm;
    G4double lPin     = std::clamp(fConfig.coaxial.contact_pin_length_mm * mm, 0.5 * mm, std::max(0.5 * mm, lPinMax - 0.01 * mm));

    // Copper mounting cup parameters (Table 1: 0.8 mm wall default, 3.0 mm bottom hook, 105.0 mm cup length)
    G4double tCu      = GetEffectiveCopperCupThickness();
    G4double tHook    = (fConfig.coaxial.copper_cup_bottom_mm > 0.001) ? (fConfig.coaxial.copper_cup_bottom_mm * mm) : (3.0 * mm);
    G4double lCup     = (fConfig.coaxial.copper_cup_length_mm > 0.001) ? (fConfig.coaxial.copper_cup_length_mm * mm) : std::max(lCrystal + 35.0 * mm, 105.0 * mm);

    // Carbon fiber / outer cryostat can (Table 1: 1.6 mm side wall, 0.9 mm front window)
    G4double tSideCf  = std::max(0.1 * mm, fAlThickness);
    G4double tWin     = std::max(0.1 * mm, fWindowThickness);

    // Coordinate system: crystal active cylinder from zRearAct to zFrontAct
    G4double zRearAct   = -lCrystal / 2.0;
    G4double zFrontAct  = +lCrystal / 2.0;

    // Corner arc center for concentric active crystal and outer dead layer:
    G4double rArcCenter = rCrystal - rBullet;
    G4double zArcCenter = zFrontAct - rBullet;

    // Outer dead layer envelope:
    G4double rOuter       = rCrystal + tOdl;
    G4double zFrontOuter  = zFrontAct + tOdl;
    G4double rBulletOuter = rBullet + tOdl;

    // Copper cup boundaries:
    G4double rCupOuter  = rOuter + tCu;
    G4double zCupTop    = zFrontOuter;
    G4double zCupBot    = zCupTop - lCup;
    G4double zHookBot   = zCupBot - tHook;

    // Cryostat vacuum gap & outer dimensions (Table 1 / main_HPGE_Schematic_rev1.py):
    G4double cryoSideGap    = 6.2 * mm; // 6.2 mm side vacuum gap
    G4double cryoFrontGap   = 6.5 * mm; // 6.5 mm crystal-to-window gap
    G4double cryoRearGap    = 25.0 * mm; // Vacuum gap below copper hook
    G4double rCryoVac       = rCupOuter + cryoSideGap;
    G4double rEnv           = rCryoVac + tSideCf;
    G4double zVacBotLocal   = zHookBot - cryoRearGap;
    G4double zVacTopLocal   = zFrontOuter + cryoFrontGap;
    G4double zBotLocal      = zVacBotLocal - tSideCf;
    G4double zTopLocal      = zVacTopLocal + tWin;
    G4double hEnv           = zTopLocal - zBotLocal;
    G4double zEnvMid        = 0.5 * (zBotLocal + zTopLocal);

    // Master Assembly Envelope Volume
    auto solidEnv = new G4Tubs("DetectorEnvelope_Solid", 0.0, rEnv, hEnv / 2.0, 0.0, 360.0 * deg);
    auto logicEnv = new G4LogicalVolume(solidEnv, fMediumMaterial, "DetectorEnvelope_Log");
    PlaceMasterEnvelope(logicEnv, logicWorld, zEnvMid);

    auto placeInEnv = [&](G4LogicalVolume* lVol, const G4String& name, G4double zLocal) {
        return new G4PVPlacement(nullptr, G4ThreeVector(0.0, 0.0, zLocal - zEnvMid), lVol, name,
                                 logicEnv, false, 0, false);
    };

    // 1. Cryostat Outer Housing Mantle & Rear Plate (Aluminum)
    G4double hVac = zVacTopLocal - zVacBotLocal;
    G4double zVacMidLocal = 0.5 * (zVacBotLocal + zVacTopLocal);
    auto sCryoMantle = new G4Tubs("CryoMantle_Solid", rCryoVac, rEnv, hVac / 2.0, 0.0, 360.0 * deg);
    auto lCryoMantle = new G4LogicalVolume(sCryoMantle, fAlMaterial, "CryoMantle_Log");
    placeInEnv(lCryoMantle, "CryoMantle_Phys", zVacMidLocal);

    auto sCryoRear = new G4Tubs("CryoRear_Solid", 0.0, rEnv, tSideCf / 2.0, 0.0, 360.0 * deg);
    auto lCryoRear = new G4LogicalVolume(sCryoRear, fAlMaterial, "CryoRear_Log");
    placeInEnv(lCryoRear, "CryoRear_Phys", zVacBotLocal - tSideCf / 2.0);

    // 2. Entrance Window (Carbon Composite / Beryllium / Al)
    auto sCryoFront = new G4Tubs("CryoFront_Solid", 0.0, rEnv, tWin / 2.0, 0.0, 360.0 * deg);
    auto lCryoFront = new G4LogicalVolume(sCryoFront, winMat, "CryoFront_Log");
    placeInEnv(lCryoFront, "CryoFront_Phys", zVacTopLocal + tWin / 2.0);

    // 3. Cryostat Vacuum Volume (G4_Galactic)
    auto sCryoVac = new G4Tubs("CryoVacuum_Solid", 0.0, rCryoVac, hVac / 2.0, 0.0, 360.0 * deg);
    auto lCryoVac = new G4LogicalVolume(sCryoVac, fVacuumMaterial, "CryoVacuum_Log");
    placeInEnv(lCryoVac, "CryoVacuum_Phys", zVacMidLocal);

    // Helper to build concentric bulletized solid cylinder via G4Polycone with arc sampling points
    auto makeBulletSolid = [](const G4String& name, G4double rMax, G4double zBot, G4double zTop,
                              G4double rBul, G4double rCenter, G4double zCenter) -> G4VSolid* {
        if (rBul <= 0.05 * mm) {
            return new G4Tubs(name, 0.0, rMax, 0.5 * (zTop - zBot), 0.0, 360.0 * deg);
        }
        const int nArc = 16;
        const int nPlanes = 2 + nArc;
        std::vector<G4double> zPlanes(nPlanes);
        std::vector<G4double> rInner(nPlanes, 0.0);
        std::vector<G4double> rOuterArr(nPlanes);

        zPlanes[0] = zBot;
        rOuterArr[0] = rMax;

        zPlanes[1] = zCenter;
        rOuterArr[1] = rMax;

        for (int i = 1; i <= nArc; ++i) {
            double alpha = (0.5 * pi) * (static_cast<double>(i) / nArc);
            zPlanes[1 + i] = zCenter + rBul * std::sin(alpha);
            rOuterArr[1 + i] = rCenter + rBul * std::cos(alpha);
        }
        return new G4Polycone(name, 0.0, 360.0 * deg, nPlanes, zPlanes.data(), rInner.data(), rOuterArr.data());
    };

    // Helper to construct composite borehole (cylinder + rounded cap) via G4UnionSolid
    auto makeCompositeBoreSolid = [](const G4String& name, G4double rHole, G4double dHole,
                                     G4double rTipRound, G4double zRear, G4double& outCylCenterZ) -> G4VSolid* {
        G4double delta = 1.0 * mm;
        G4double rR = std::max(rHole, rTipRound);
        G4double d = std::sqrt(std::max(0.0, rR * rR - rHole * rHole));
        G4double h = rR - d;
        G4double zBoreTop = zRear + dHole;
        G4double zChord = zBoreTop - h;
        G4double zSphereCenter = zChord - d;

        G4double zCylBot = zRear - delta;
        G4double cylLen = zChord - zCylBot;
        outCylCenterZ = 0.5 * (zCylBot + zChord);

        auto sCyl = new G4Tubs(name + "_Cyl", 0.0, rHole, cylLen / 2.0, 0.0, 360.0 * deg);

        G4double thetaCut = (rR > rHole + 1e-4 * mm) ? std::acos(std::clamp(d / rR, 0.0, 1.0)) : (0.5 * pi);
        auto sCap = new G4Sphere(name + "_Cap", 0.0, rR, 0.0, 360.0 * deg, 0.0, thetaCut);

        G4double zRelOffset = zSphereCenter - outCylCenterZ;
        return new G4UnionSolid(name, sCyl, sCap, nullptr, G4ThreeVector(0.0, 0.0, zRelOffset));
    };

    // 4. Electrolytic Copper Mounting Cup inside cryostat vacuum
    if (tCu > 0.001 * mm && fCuMaterial) {
        // Copper cup side mantle
        auto sCuMantle = new G4Tubs("HPGe_CuCup_Mantle_Solid", rOuter, rCupOuter, lCup / 2.0, 0.0, 360.0 * deg);
        auto lCuMantle = new G4LogicalVolume(sCuMantle, fCuMaterial, "HPGe_CuCup_Mantle_Log");
        G4double zCuMantleMid = 0.5 * (zCupTop + zCupBot) - zVacMidLocal;
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zCuMantleMid), lCuMantle, "HPGe_CuCup_Mantle_Phys",
                          lCryoVac, false, 0, false);

        // Copper cup bottom hook/flange
        if (tHook > 0.001 * mm) {
            auto sCuHook = new G4Tubs("HPGe_CuCup_Hook_Solid", rCore, rCupOuter, tHook / 2.0, 0.0, 360.0 * deg);
            auto lCuHook = new G4LogicalVolume(sCuHook, fCuMaterial, "HPGe_CuCup_Hook_Log");
            G4double zCuHookMid = (zCupBot - tHook / 2.0) - zVacMidLocal;
            new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zCuHookMid), lCuHook, "HPGe_CuCup_Hook_Phys",
                              lCryoVac, false, 0, false);
        }
    }

    // 5. Outer Germanium Crystal Shell with borehole subtracted
    G4VSolid* sOuterBase = makeBulletSolid("HPGe_Outer_Base", rOuter, zRearAct, zFrontOuter,
                                           rBulletOuter, rArcCenter, zArcCenter);
    G4double zCylCenterOuter = 0.0;
    G4VSolid* sBoreOuter = makeCompositeBoreSolid("HPGe_Bore_Outer", rCore, dCore, rRound, zRearAct, zCylCenterOuter);
    auto sCrystalShell = new G4SubtractionSolid("HPGe_CrystalShell_Solid", sOuterBase, sBoreOuter,
                                                nullptr, G4ThreeVector(0.0, 0.0, zCylCenterOuter));

    // 6. Active Germanium Core with enlarged borehole subtracted (inset by inner dead layer tIdl)
    G4VSolid* sActiveBase = makeBulletSolid("HPGe_Active_Base", rCrystal, zRearAct, zFrontAct,
                                            rBullet, rArcCenter, zArcCenter);
    G4double zCylCenterAct = 0.0;
    G4double rCoreAct = rCore + tIdl;
    G4double dCoreAct = dCore + tIdl;
    G4double rRoundAct = rRound + tIdl;
    G4VSolid* sBoreAct = makeCompositeBoreSolid("HPGe_Bore_Active", rCoreAct, dCoreAct, rRoundAct, zRearAct, zCylCenterAct);
    auto solidActive = new G4SubtractionSolid("HPGe_Active_Solid", sActiveBase, sBoreAct,
                                              nullptr, G4ThreeVector(0.0, 0.0, zCylCenterAct));
    fCrystalVolume = new G4LogicalVolume(solidActive, fDetectorMaterial, "Crystal_Log");

    // 7. Central Copper Contact Pin along bore center axis
    if (rPin > 0.1 * mm && lPin > 0.5 * mm && fCuMaterial) {
        auto sPin = new G4Tubs("HPGe_ContactPin_Solid", 0.0, rPin, lPin / 2.0, 0.0, 360.0 * deg);
        auto lPinVol = new G4LogicalVolume(sPin, fCuMaterial, "ContactPin_Log");
        G4double zPinCenterInVac = (zRearAct + lPin / 2.0) - zVacMidLocal;
        new G4PVPlacement(nullptr, G4ThreeVector(0.0, 0.0, zPinCenterInVac), lPinVol, "ContactPin_Phys",
                          lCryoVac, false, 0, false);
    }

    // 8. Place Dead Layer Shell and Active Crystal in Cryostat Vacuum
    if (tOdl > 0.001 * mm || tIdl > 0.001 * mm) {
        auto lDeadLayerShell = new G4LogicalVolume(sCrystalShell, fDetectorMaterial, "DeadLayer_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0.0, 0.0, -zVacMidLocal), lDeadLayerShell, "DeadLayer_Phys",
                          lCryoVac, false, 0, false);
        new G4PVPlacement(nullptr, G4ThreeVector(0.0, 0.0, 0.0), fCrystalVolume, "Crystal_Phys",
                          lDeadLayerShell, false, 0, false);
    } else {
        new G4PVPlacement(nullptr, G4ThreeVector(0.0, 0.0, -zVacMidLocal), fCrystalVolume, "Crystal_Phys",
                          lCryoVac, false, 0, false);
    }

    return nullptr;
}

void DetectorConstruction::ConstructVialGeometry(G4LogicalVolume* logicWorld)
{
    fMatrixBounds.geometry = "cylinder_vial";

    G4double standoff = std::max(0.0, fSourceConfig.standoff_distance_mm) * mm;
    G4double tWall = std::max(0.5 * mm, fSourceConfig.matrix.container_wall_mm * mm);
    G4double rVialOut = std::max(tWall + 1.0 * mm, fSourceConfig.vial.outer_radius_mm * mm);
    G4double hVial = std::max(2.0 * tWall + 2.0 * mm, fSourceConfig.vial.height_mm * mm);

    G4double zVialBot = 0.0;
    G4double baseX = fSourceConfig.x_mm * mm;
    G4double baseY = fSourceConfig.y_mm * mm;
    if (fConfig.topology == "well_type" && fSourceConfig.in_well) {
        G4double dWell = std::min(fCrystalHeight - 5.0 * mm, std::max(2.0 * mm, fConfig.well.depth_mm * mm));
        G4double wellBotZ = (fCrystalHeight / 2.0) - dWell;
        zVialBot = wellBotZ + standoff + (fSourceConfig.z_mm * mm);

        G4double rWell = std::max(1.0 * mm, fConfig.well.radius_mm * mm);
        // Ensure vial fits inside well cavity
        if (rVialOut >= rWell) {
            rVialOut = std::max(tWall + 0.5 * mm, rWell - 0.2 * mm);
        }
    } else {
        zVialBot = GetFrontWindowZ() + standoff + (fSourceConfig.z_mm * mm);
    }

    // Outer vial container
    std::string wallMatName = !fSourceConfig.matrix.container_wall_material.empty()
        ? fSourceConfig.matrix.container_wall_material
        : "G4_POLYETHYLENE";
    G4Material* vialWallMat = ResolveStructuralMaterial(wallMatName);
    if (!vialWallMat) vialWallMat = fContainerMaterial;

    G4double zVialCenter = zVialBot + hVial / 2.0;
    auto sVialOuter = new G4Tubs("VialOuter_Solid", 0.0, rVialOut, hVial / 2.0, 0.0, 360.0 * deg);
    auto lVialOuter = new G4LogicalVolume(sVialOuter, vialWallMat, "VialOuter_Log");

    G4ThreeVector detOffset(fConfig.x_mm * mm, fConfig.y_mm * mm, fConfig.z_mm * mm);
    G4ThreeVector vialLocalCenter(baseX, baseY, zVialCenter);
    G4ThreeVector vialWorldCenter = fDetRot ? (detOffset + (*fDetRot) * vialLocalCenter) : (detOffset + vialLocalCenter);

    G4RotationMatrix rotCombined;
    bool hasSrcRot = (std::abs(fSourceConfig.theta_deg) > 1e-4 || std::abs(fSourceConfig.phi_deg) > 1e-4);
    if (hasSrcRot) {
        rotCombined.rotateY(fSourceConfig.theta_deg * deg);
        rotCombined.rotateZ(fSourceConfig.phi_deg * deg);
    }
    if (fDetRot) {
        rotCombined = (*fDetRot) * rotCombined;
    }

    if (fDetRot != nullptr || hasSrcRot) {
        new G4PVPlacement(G4Transform3D(rotCombined, vialWorldCenter), lVialOuter, "VialOuter_Phys",
                          logicWorld, false, 0, false);
    } else {
        new G4PVPlacement(nullptr, vialWorldCenter, lVialOuter, "VialOuter_Phys",
                          logicWorld, false, 0, false);
    }

    // Inner sample matrix
    G4double rMatrix = rVialOut - tWall;
    G4double hAvail = hVial - 2.0 * tWall;
    G4double hMatrix = std::min(hAvail, std::max(0.5 * mm, fSourceConfig.matrix.fill_height_mm * mm));

    // Matrix placement inside vial outer container
    G4double zMatrixRel = -hVial / 2.0 + tWall + hMatrix / 2.0;
    auto sMatrix = new G4Tubs("VialMatrix_Solid", 0.0, rMatrix, hMatrix / 2.0, 0.0, 360.0 * deg);
    auto lMatrix = new G4LogicalVolume(sMatrix, fMatrixMaterial, "VialMatrix_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zMatrixRel), lMatrix, "VialMatrix_Phys",
                      lVialOuter, false, 0, false);

    // Record matrix bounds for uniform vertex sampling
    fMatrixBounds.r_matrix = rMatrix;
    fMatrixBounds.z_bot = zVialBot + tWall;
    fMatrixBounds.z_top = fMatrixBounds.z_bot + hMatrix;
    fMatrixBounds.z_center = zVialCenter;
    fMatrixBounds.h_fill = hMatrix;
    fMatrixBounds.v_total = pi * (rMatrix * rMatrix) * hMatrix;
}

void DetectorConstruction::ConstructMarinelliGeometry(G4LogicalVolume* logicWorld)
{
    fMatrixBounds.geometry = "marinelli";

    G4double standoff = std::max(0.0, fSourceConfig.standoff_distance_mm) * mm;
    G4double tWall = std::max(0.5 * mm, fSourceConfig.matrix.container_wall_mm * mm);
    G4double gap = std::max(0.5 * mm, fSourceConfig.marinelli.annular_gap_mm * mm);

    std::string wallMatName = !fSourceConfig.matrix.container_wall_material.empty()
        ? fSourceConfig.matrix.container_wall_material
        : "G4_POLYETHYLENE";
    G4Material* marWallMat = ResolveStructuralMaterial(wallMatName);
    if (!marWallMat) marWallMat = fContainerMaterial;

    G4double rDetOuter = GetEffectiveOuterRadius();

    G4double rCav = rDetOuter + gap;
    G4double rMarOuter = std::max(rCav + 2.0 * tWall + 5.0 * mm, fSourceConfig.marinelli.outer_radius_mm * mm);
    G4double dWell = std::max(10.0 * mm, fSourceConfig.marinelli.well_depth_mm * mm);
    G4double hTotal = std::max(dWell + 15.0 * mm, fSourceConfig.marinelli.total_height_mm * mm);

    G4double zFront = GetFrontWindowZ() + (fSourceConfig.z_mm * mm);
    G4double zCavCeil = zFront + standoff;
    G4double zMarBot = zCavCeil - dWell;
    G4double zMarTop = zMarBot + hTotal;
    G4double zMarCenter = 0.5 * (zMarBot + zMarTop);

    G4ThreeVector detOffset(fConfig.x_mm * mm, fConfig.y_mm * mm, fConfig.z_mm * mm);
    G4ThreeVector marLocalCenter(fSourceConfig.x_mm * mm, fSourceConfig.y_mm * mm, zMarCenter);
    bool hasSrcRot = (std::abs(fSourceConfig.theta_deg) > 1e-4 || std::abs(fSourceConfig.phi_deg) > 1e-4);
    G4RotationMatrix rotSrc;
    if (hasSrcRot) {
        rotSrc.rotateY(fSourceConfig.theta_deg * deg);
        rotSrc.rotateZ(fSourceConfig.phi_deg * deg);
    }

    auto placeMarPart = [&](G4LogicalVolume* lVol, const G4String& name, G4double zPartCenter) {
        G4ThreeVector rel(0.0, 0.0, zPartCenter - zMarCenter);
        G4ThreeVector localPartPos = marLocalCenter + (hasSrcRot ? (rotSrc * rel) : rel);
        G4ThreeVector worldPos = fDetRot ? (detOffset + (*fDetRot) * localPartPos) : (detOffset + localPartPos);
        G4RotationMatrix rotTotal = hasSrcRot ? rotSrc : G4RotationMatrix();
        if (fDetRot) rotTotal = (*fDetRot) * rotTotal;
        bool needsRot = (fDetRot != nullptr) || hasSrcRot;
        if (needsRot) {
            return new G4PVPlacement(G4Transform3D(rotTotal, worldPos), lVol, name, logicWorld, false, 0, false);
        }
        return new G4PVPlacement(nullptr, worldPos, lVol, name, logicWorld, false, 0, false);
    };

    // 1. Annular inner wall (facing detector): [rCav, rCav + tWall] from zMarBot + tWall to zCavCeil
    G4double lenInnerWall = zCavCeil - (zMarBot + tWall);
    if (lenInnerWall > 0.0) {
        G4double zInnerCenter = (zMarBot + tWall + zCavCeil) / 2.0;
        auto sInnerWall = new G4Tubs("MarInnerWall_Solid", rCav, rCav + tWall, lenInnerWall / 2.0, 0.0, 360.0 * deg);
        auto lInnerWall = new G4LogicalVolume(sInnerWall, marWallMat, "MarInnerWall_Log");
        placeMarPart(lInnerWall, "MarInnerWall_Phys", zInnerCenter);
    }

    // 2. Cavity ceiling plate: [0, rCav + tWall] from zCavCeil to zCavCeil + tWall
    auto sCeilPlate = new G4Tubs("MarCeilPlate_Solid", 0.0, rCav + tWall, tWall / 2.0, 0.0, 360.0 * deg);
    auto lCeilPlate = new G4LogicalVolume(sCeilPlate, marWallMat, "MarCeilPlate_Log");
    placeMarPart(lCeilPlate, "MarCeilPlate_Phys", zCavCeil + tWall / 2.0);

    // 3. Beaker bottom plate: [rCav, rMarOuter] from zMarBot to zMarBot + tWall
    auto sBotPlate = new G4Tubs("MarBotPlate_Solid", rCav, rMarOuter, tWall / 2.0, 0.0, 360.0 * deg);
    auto lBotPlate = new G4LogicalVolume(sBotPlate, marWallMat, "MarBotPlate_Log");
    placeMarPart(lBotPlate, "MarBotPlate_Phys", zMarBot + tWall / 2.0);

    // 4. Beaker outer wall: [rMarOuter - tWall, rMarOuter] from zMarBot + tWall to zMarTop - tWall
    G4double lenOuterWall = (zMarTop - tWall) - (zMarBot + tWall);
    if (lenOuterWall > 0.0) {
        G4double zOuterCenter = (zMarBot + tWall + zMarTop - tWall) / 2.0;
        auto sOuterWall = new G4Tubs("MarOuterWall_Solid", rMarOuter - tWall, rMarOuter, lenOuterWall / 2.0, 0.0, 360.0 * deg);
        auto lOuterWall = new G4LogicalVolume(sOuterWall, marWallMat, "MarOuterWall_Log");
        placeMarPart(lOuterWall, "MarOuterWall_Phys", zOuterCenter);
    }

    // 5. Beaker top lid: [0, rMarOuter] from zMarTop - tWall to zMarTop
    auto sTopLid = new G4Tubs("MarTopLid_Solid", 0.0, rMarOuter, tWall / 2.0, 0.0, 360.0 * deg);
    auto lTopLid = new G4LogicalVolume(sTopLid, marWallMat, "MarTopLid_Log");
    placeMarPart(lTopLid, "MarTopLid_Phys", zMarTop - tWall / 2.0);

    // Sample Matrix Fill:
    G4double rAnnIn = rCav + tWall;
    G4double rAnnOut = rMarOuter - tWall;
    G4double zAnnBot = zMarBot + tWall;
    G4double zAnnTopMax = zCavCeil + tWall;
    G4double hAnnMax = zAnnTopMax - zAnnBot; // dWell + tWall

    G4double zTopBot = zCavCeil + tWall;
    G4double zTopMax = zMarTop - tWall;
    G4double hTopMax = std::max(0.0, zTopMax - zTopBot);

    G4double hFillReq = std::max(1.0 * mm, fSourceConfig.matrix.fill_height_mm * mm);
    G4double hAnnMat = 0.0;
    G4double hTopMat = 0.0;

    if (hFillReq <= hAnnMax) {
        hAnnMat = hFillReq;
        hTopMat = 0.0;
    } else {
        hAnnMat = hAnnMax;
        hTopMat = std::min(hTopMax, hFillReq - hAnnMax);
    }

    // Annular matrix placement
    if (hAnnMat > 0.0) {
        auto sAnnMat = new G4Tubs("MarAnnMat_Solid", rAnnIn, rAnnOut, hAnnMat / 2.0, 0.0, 360.0 * deg);
        auto lAnnMat = new G4LogicalVolume(sAnnMat, fMatrixMaterial, "MarAnnMat_Log");
        placeMarPart(lAnnMat, "MarAnnMat_Phys", zAnnBot + hAnnMat / 2.0);
    }

    // Top matrix placement
    if (hTopMat > 0.0) {
        auto sTopMat = new G4Tubs("MarTopMat_Solid", 0.0, rAnnOut, hTopMat / 2.0, 0.0, 360.0 * deg);
        auto lTopMat = new G4LogicalVolume(sTopMat, fMatrixMaterial, "MarTopMat_Log");
        placeMarPart(lTopMat, "MarTopMat_Phys", zTopBot + hTopMat / 2.0);
    }

    // Sampling bounds
    fMatrixBounds.r_ann_in = rAnnIn;
    fMatrixBounds.r_ann_out = rAnnOut;
    fMatrixBounds.z_ann_bot = zAnnBot;
    fMatrixBounds.z_ann_top = zAnnBot + hAnnMat;
    fMatrixBounds.v_ann = pi * (rAnnOut * rAnnOut - rAnnIn * rAnnIn) * hAnnMat;

    fMatrixBounds.r_top = rAnnOut;
    fMatrixBounds.z_top_bot = zTopBot;
    fMatrixBounds.z_top_top = zTopBot + hTopMat;
    fMatrixBounds.v_top = pi * (rAnnOut * rAnnOut) * hTopMat;

    fMatrixBounds.z_mar_center = zMarCenter;
    fMatrixBounds.v_total = fMatrixBounds.v_ann + fMatrixBounds.v_top;
}

DetectorConstruction::EnvironmentBounds DetectorConstruction::ComputeEnvironmentBounds() const
{
    EnvironmentBounds b;

    G4double rDetMax = GetEffectiveOuterRadius();
    b.rDetMax = rDetMax;

    G4double rContentMax = rDetMax;
    if (fSourceConfig.geometry == "marinelli") {
        G4double rMar = std::max(rDetMax + 10.0 * mm, fSourceConfig.marinelli.outer_radius_mm * mm);
        rContentMax = std::max(rContentMax, rMar);
    } else if (fSourceConfig.geometry == "cylinder_vial") {
        rContentMax = std::max(rContentMax, fSourceConfig.vial.outer_radius_mm * mm);
    }

    G4double zDetBot = 0.0;
    if (fConfig.topology == "coaxial") {
        G4double tOdl = std::max(0.0, fConfig.coaxial.outer_dead_layer_mm) * mm;
        G4double tHook = (fConfig.coaxial.copper_cup_bottom_mm > 0.001) ? (fConfig.coaxial.copper_cup_bottom_mm * mm) : (3.0 * mm);
        G4double lCup = (fConfig.coaxial.copper_cup_length_mm > 0.001) ? (fConfig.coaxial.copper_cup_length_mm * mm) : std::max(fCrystalHeight + 35.0 * mm, 105.0 * mm);
        G4double tSideCf = std::max(0.1 * mm, fAlThickness);
        zDetBot = (fCrystalHeight / 2.0) + tOdl - lCup - tHook - 25.0 * mm - tSideCf;
    } else {
        G4double tOptWin = GetEffectiveOpticalWindowThickness();
        bool enablePmt = fConfig.scintillator.enable_pmt_backscatter;
        G4double lPmt = (enablePmt ? std::max(0.0, fConfig.scintillator.pmt_length_mm) : 0.0) * mm;
        if (enablePmt && lPmt <= 0.001 * mm) lPmt = 20.0 * mm;
        zDetBot = std::min(-fCrystalHeight / 2.0 - tOptWin - lPmt - fAlThickness,
                           -fCrystalHeight / 2.0 - fReflectorThickness - fAlThickness);
    }

    G4double standoff = std::max(0.0, fSourceConfig.standoff_distance_mm) * mm;
    G4double zFrontWin = GetFrontWindowZ();
    G4double zSrcBase = zFrontWin + standoff + (fSourceConfig.z_mm * mm);
    G4double zSourcePhysTop = zSrcBase;
    if (fSourceConfig.geometry == "cylinder_vial") {
        G4double dWell = std::min(fCrystalHeight - 5.0 * mm, std::max(2.0 * mm, fConfig.well.depth_mm * mm));
        bool inWell = (fConfig.topology == "well_type") && fSourceConfig.in_well;
        G4double zVialBot = inWell ? (zFrontWin - dWell + standoff + fSourceConfig.z_mm * mm) : zSrcBase;
        zSourcePhysTop = zVialBot + (fSourceConfig.vial.height_mm * mm);
        zDetBot = std::min(zDetBot, zVialBot);
    } else if (fSourceConfig.geometry == "marinelli") {
        G4double dWell = std::max(10.0 * mm, fSourceConfig.marinelli.well_depth_mm * mm);
        G4double hTotal = std::max(dWell + 15.0 * mm, fSourceConfig.marinelli.total_height_mm * mm);
        G4double zMarBot = zSrcBase - dWell;
        zSourcePhysTop = zMarBot + hTotal;
        zDetBot = std::min(zDetBot, zMarBot);
    } else if (fSourceConfig.encapsulation.enabled) {
        G4double tEncBody = std::max(0.5 * mm, fSourceConfig.encapsulation.body_thickness_mm * mm);
        G4double zEncTop = GetSourceZPosition(standoff, fSourceConfig.in_well) + tEncBody;
        zSourcePhysTop = std::max(zSourcePhysTop, zEncTop);
    }
    b.zDetBot = zDetBot;
    b.zSourceTop = zSourcePhysTop;

    // Minimal non-overlap clearance floor only; UI validation enforces the same clearance
    // instead of silently inflating small cavities to an unrelated cushion height.
    constexpr G4double kMinClearance = 1.0 * mm;
    b.rCav = std::max(rContentMax + kMinClearance, fEnvConfig.cavity_radius_mm * mm);
    G4double hCavMin = std::max(2.0 * mm, (zSourcePhysTop - zDetBot) + 2.0 * kMinClearance);
    G4double hCavTarget = std::max(2.0 * mm, fEnvConfig.cavity_height_mm * mm);
    G4double hCav = std::max(hCavMin, hCavTarget);
    G4double zMidPhys = 0.5 * (zDetBot + zSourcePhysTop);
    b.zCavBot = zMidPhys - 0.5 * hCav;
    b.zCavTop = zMidPhys + 0.5 * hCav;

    G4double tCu = std::max(0.0, fEnvConfig.copper_thickness_mm) * mm;
    G4double tSn = std::max(0.0, fEnvConfig.tin_thickness_mm) * mm;
    G4double tPb = std::max(0.0, fEnvConfig.lead_thickness_mm) * mm;
    G4double tShellTotal = tCu + tSn + tPb;
    b.rShieldOuter = b.rCav + tShellTotal;
    b.zShieldBot = b.zCavBot - tShellTotal;
    b.zShieldTop = b.zCavTop + tShellTotal;

    if (fEnvConfig.IsShieldEnclosure()) {
        b.xyMax = std::max(b.xyMax, b.rShieldOuter);
        b.zMin = std::min(b.zMin, b.zShieldBot);
        b.zMax = std::max(b.zMax, b.zShieldTop);
    }

    if (fEnvConfig.IsCountingRoom()) {
        G4double tTable = std::max(5.0 * mm, fEnvConfig.table_thickness_mm * mm);
        G4double wTable = std::max(200.0 * mm, fEnvConfig.table_width_mm * mm);
        G4double tableHeight = std::max(tTable + 20.0 * mm, fEnvConfig.table_height_mm * mm);
        bool isLyingDown = std::abs(fConfig.theta_deg - 90.0) < 45.0;

        b.xTableCenter = 0.0;
        b.lTableX = wTable;
        b.wTableY = wTable;
        G4double zContentTop = std::max(b.zSourceTop, isLyingDown ? b.rDetMax : zFrontWin);

        bool hasAccessoryBounds = false;
        G4double accMinX = 0.0, accMaxX = 0.0;
        G4double accMinY = 0.0, accMaxY = 0.0;
        G4double accMinZ = 0.0, accMaxZ = 0.0;
        for (const auto& obj : fEnvConfig.custom_objects) {
            if (!obj.enabled || !obj.accessory_object) continue;
            G4RotationMatrix rot;
            if (!CustomEnvironmentObjectConfig::NearVal(obj.rot_x_deg, 0.0, 1e-9)) rot.rotateX(obj.rot_x_deg * deg);
            if (!CustomEnvironmentObjectConfig::NearVal(obj.rot_y_deg, 0.0, 1e-9)) rot.rotateY(obj.rot_y_deg * deg);
            if (!CustomEnvironmentObjectConfig::NearVal(obj.rot_z_deg, 0.0, 1e-9)) rot.rotateZ(obj.rot_z_deg * deg);
            G4double ex = 0.0, ey = 0.0, ez = 0.0;
            const std::string shape = obj.NormalizedShape();
            if (shape == "box" || shape == "hollow_box") {
                const G4double hx = 0.5 * std::max(0.0, shape == "box" ? obj.size_x_mm : obj.outer_size_x_mm) * mm;
                const G4double hy = 0.5 * std::max(0.0, shape == "box" ? obj.size_y_mm : obj.outer_size_y_mm) * mm;
                const G4double hz = 0.5 * std::max(0.0, shape == "box" ? obj.size_z_mm : obj.outer_size_z_mm) * mm;
                ex = std::abs(rot.xx()) * hx + std::abs(rot.xy()) * hy + std::abs(rot.xz()) * hz;
                ey = std::abs(rot.yx()) * hx + std::abs(rot.yy()) * hy + std::abs(rot.yz()) * hz;
                ez = std::abs(rot.zx()) * hx + std::abs(rot.zy()) * hy + std::abs(rot.zz()) * hz;
            } else if (shape == "sphere") {
                ex = ey = ez = std::max(0.0, obj.EffectiveSphereOuterRadiusMm()) * mm;
            } else {
                const G4double r = (shape == "cylinder" ? std::max(0.0, obj.radius_mm)
                    : shape == "tube" ? std::max(0.0, obj.outer_radius_mm)
                    : std::max({0.0, obj.outer_radius_bottom_mm, obj.outer_radius_top_mm})) * mm;
                const G4double hz = 0.5 * std::max(0.0, obj.height_mm) * mm;
                ex = hz * std::abs(rot.xz()) + r * std::sqrt(std::max(0.0, 1.0 - rot.xz() * rot.xz()));
                ey = hz * std::abs(rot.yz()) + r * std::sqrt(std::max(0.0, 1.0 - rot.yz() * rot.yz()));
                ez = hz * std::abs(rot.zz()) + r * std::sqrt(std::max(0.0, 1.0 - rot.zz() * rot.zz()));
            }
            const G4double cx = obj.x_mm * mm, cy = obj.y_mm * mm, cz = obj.z_mm * mm;
            if (!hasAccessoryBounds) {
                hasAccessoryBounds = true;
                accMinX = cx - ex; accMaxX = cx + ex;
                accMinY = cy - ey; accMaxY = cy + ey;
                accMinZ = cz - ez; accMaxZ = cz + ez;
            } else {
                accMinX = std::min(accMinX, cx - ex); accMaxX = std::max(accMaxX, cx + ex);
                accMinY = std::min(accMinY, cy - ey); accMaxY = std::max(accMaxY, cy + ey);
                accMinZ = std::min(accMinZ, cz - ez); accMaxZ = std::max(accMaxZ, cz + ez);
            }
        }

        if (fEnvConfig.IsShieldEnclosure()) {
            b.zTableTop = b.zShieldBot - 1.0 * mm;
            b.lTableX = std::max(wTable, 2.0 * b.rShieldOuter + 100.0 * mm);
            b.wTableY = std::max(wTable, 2.0 * b.rShieldOuter + 100.0 * mm);
            zContentTop = std::max(zContentTop, b.zShieldTop);
        } else if (isLyingDown) {
            b.zTableTop = -b.rDetMax - 2.0 * mm;
            b.xTableCenter = (fCrystalHeight * 0.25 + standoff * 0.5);
            b.lTableX = std::max(wTable, fCrystalHeight + standoff + 300.0 * mm);
        } else {
            b.zTableTop = b.zDetBot - 2.0 * mm;
        }

        if (!fEnvConfig.IsShieldEnclosure() && hasAccessoryBounds) {
            b.zTableTop = std::min(b.zTableTop, accMinZ - 2.0 * mm);
            zContentTop = std::max(zContentTop, accMaxZ);
            const G4double xLo = std::min(b.xTableCenter - 0.5 * b.lTableX, accMinX - 50.0 * mm);
            const G4double xHi = std::max(b.xTableCenter + 0.5 * b.lTableX, accMaxX + 50.0 * mm);
            b.xTableCenter = 0.5 * (xLo + xHi);
            b.lTableX = xHi - xLo;
            b.wTableY = std::max(b.wTableY, 2.0 * std::max(std::abs(accMinY), std::abs(accMaxY)) + 100.0 * mm);
        }

        b.zFloor = b.zTableTop - tableHeight;
        G4double ceilingHeight = std::max(0.5 * m, fEnvConfig.ceiling_height_m * m);
        b.zCeiling = std::max(b.zFloor + ceilingHeight, zContentTop + 20.0 * mm);

        G4double minHalfX = std::abs(b.xTableCenter) + b.lTableX / 2.0 + 20.0 * mm;
        G4double minHalfY = b.wTableY / 2.0 + 20.0 * mm;
        b.dRoom = std::max(std::max(0.5 * m, fEnvConfig.room_distance_m * m), std::max(minHalfX, minHalfY));
        b.tWall = std::max(50.0 * mm, fEnvConfig.wall_thickness_mm * mm);

        b.xyMax = std::max(b.xyMax, b.dRoom + b.tWall);
        b.zMin = std::min(b.zMin, b.zFloor - b.tWall);
        b.zMax = std::max(b.zMax, b.zCeiling + b.tWall);
    }

    return b;
}

void DetectorConstruction::ConstructEnvironmentGeometry(G4LogicalVolume* logicWorld)
{
    if (fEnvConfig.IsCountingRoom()) {
        ConstructCountingRoomGeometry(logicWorld);
    }
    if (fEnvConfig.IsShieldEnclosure()) {
        ConstructLeadShieldGeometry(logicWorld);
    }
    ConstructCustomObjectsGeometry(logicWorld);
}

void DetectorConstruction::ConstructCustomObjectsGeometry(G4LogicalVolume* logicWorld)
{
    const auto activeObjects = fEnvConfig.EnabledCustomObjects();
    if (activeObjects.empty()) {
        return;
    }

    auto sanitizeName = [](const std::string& raw, size_t index) {
        std::string out;
        out.reserve(raw.size());
        for (unsigned char c : raw) {
            if (std::isalnum(c) || c == '_' || c == '-') {
                out.push_back(static_cast<char>(c));
            } else if (!out.empty() && out.back() != '_') {
                out.push_back('_');
            }
        }
        if (out.empty()) {
            out = "Obj" + std::to_string(index);
        }
        return out;
    };

    for (size_t i = 0; i < activeObjects.size(); ++i) {
        const auto& obj = *activeObjects[i];
        obj.Validate();
        G4Material* mat = ResolveCustomObjectMaterial(obj.material);
        if (!mat) {
            throw std::invalid_argument("Resolved null material for custom object '" + obj.material + "'");
        }

        const std::string key = obj.id.empty() ? obj.name : obj.id;
        const std::string baseName = "CustomEnv_" + std::to_string(i) + "_" + sanitizeName(key, i);
        const std::string solidName = baseName + "_Solid";
        const std::string shape = obj.NormalizedShape();
        const G4double startPhi = obj.start_phi_deg * deg;
        const G4double deltaPhi = obj.delta_phi_deg >= 360.0 - 1e-9 ? twopi : (obj.delta_phi_deg * deg);

        G4VSolid* solid = nullptr;
        if (shape == "cylinder") {
            solid = new G4Tubs(solidName, 0.0, obj.radius_mm * mm, 0.5 * obj.height_mm * mm, startPhi, deltaPhi);
        } else if (shape == "tube") {
            solid = new G4Tubs(solidName, obj.inner_radius_mm * mm, obj.outer_radius_mm * mm, 0.5 * obj.height_mm * mm, startPhi, deltaPhi);
        } else if (shape == "cone") {
            solid = new G4Cons(solidName,
                               obj.inner_radius_bottom_mm * mm, obj.outer_radius_bottom_mm * mm,
                               obj.inner_radius_top_mm * mm, obj.outer_radius_top_mm * mm,
                               0.5 * obj.height_mm * mm, startPhi, deltaPhi);
        } else if (shape == "sphere") {
            solid = new G4Sphere(solidName,
                                 obj.inner_radius_mm * mm, obj.EffectiveSphereOuterRadiusMm() * mm,
                                 startPhi, deltaPhi, 0.0, pi);
        } else if (shape == "box") {
            solid = new G4Box(solidName, 0.5 * obj.size_x_mm * mm, 0.5 * obj.size_y_mm * mm, 0.5 * obj.size_z_mm * mm);
        } else if (shape == "hollow_box") {
            const G4double hx = 0.5 * obj.outer_size_x_mm * mm;
            const G4double hy = 0.5 * obj.outer_size_y_mm * mm;
            const G4double hz = 0.5 * obj.outer_size_z_mm * mm;
            const G4double t = obj.wall_thickness_mm * mm;
            const std::string oe = obj.NormalizedOpenEnds();
            auto outerBox = new G4Box(solidName + "_Outer", hx, hy, hz);
            // Extend subtracted inner solid past Z ends for z_ends to prevent coplanar boolean faces.
            const G4double cutHz = (oe == "z_ends") ? (hz + 1.0 * mm) : (hz - t);
            auto innerBox = new G4Box(solidName + "_Inner", hx - t, hy - t, cutHz);
            solid = new G4SubtractionSolid(solidName, outerBox, innerBox);
        } else {
            throw std::invalid_argument("Unsupported custom object shape: " + obj.shape);
        }

        auto logicVol = new G4LogicalVolume(solid, mat, baseName + "_Log");
        G4RotationMatrix rot;
        // Intrinsic Z-Y-X Euler (Rz * Ry * Rx) matching C# FromIntrinsicZYXDeg.
        if (!CustomEnvironmentObjectConfig::NearVal(obj.rot_x_deg, 0.0, 1e-9)) rot.rotateX(obj.rot_x_deg * deg);
        if (!CustomEnvironmentObjectConfig::NearVal(obj.rot_y_deg, 0.0, 1e-9)) rot.rotateY(obj.rot_y_deg * deg);
        if (!CustomEnvironmentObjectConfig::NearVal(obj.rot_z_deg, 0.0, 1e-9)) rot.rotateZ(obj.rot_z_deg * deg);
        const G4ThreeVector worldPos(obj.x_mm * mm, obj.y_mm * mm, obj.z_mm * mm);
        new G4PVPlacement(G4Transform3D(rot, worldPos), logicVol, baseName + "_Phys",
                          logicWorld, false, static_cast<G4int>(i), false);
    }
}

void DetectorConstruction::ConstructLeadShieldGeometry(G4LogicalVolume* logicWorld)
{
    EnvironmentBounds b = ComputeEnvironmentBounds();

    G4double tCu = std::max(0.0, fEnvConfig.copper_thickness_mm) * mm;
    G4double tSn = std::max(0.0, fEnvConfig.tin_thickness_mm) * mm;
    G4double tPb = std::max(0.0, fEnvConfig.lead_thickness_mm) * mm;

    G4Material* cuMat = ResolveShieldMaterial(fEnvConfig.copper_liner_material, fCuMaterial);
    G4Material* snMat = ResolveShieldMaterial(fEnvConfig.tin_liner_material, fSnMaterial);
    G4Material* shieldMat = ResolveShieldMaterial(fEnvConfig.shield_material, fPbMaterial);

    G4double curR = b.rCav;
    G4double curZBot = b.zCavBot;
    G4double curZTop = b.zCavTop;

    auto placeCylShell = [&](const std::string& prefix, G4Material* mat, G4double thickness) {
        if (thickness <= 0.001 * mm || !mat) return;
        G4double curH = curZTop - curZBot;
        G4double curZMid = 0.5 * (curZBot + curZTop);

        auto sBarrel = new G4Tubs(prefix + "_Barrel_Solid", curR, curR + thickness, curH / 2.0, 0.0, 360.0 * deg);
        auto lBarrel = new G4LogicalVolume(sBarrel, mat, prefix + "_Barrel_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZMid), lBarrel, prefix + "_Barrel_Phys",
                          logicWorld, false, 0, false);

        auto sBot = new G4Tubs(prefix + "_Bot_Solid", 0.0, curR + thickness, thickness / 2.0, 0.0, 360.0 * deg);
        auto lBot = new G4LogicalVolume(sBot, mat, prefix + "_Bot_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZBot - thickness / 2.0), lBot, prefix + "_Bot_Phys",
                          logicWorld, false, 0, false);

        auto sTop = new G4Tubs(prefix + "_Top_Solid", 0.0, curR + thickness, thickness / 2.0, 0.0, 360.0 * deg);
        auto lTop = new G4LogicalVolume(sTop, mat, prefix + "_Top_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, curZTop + thickness / 2.0), lTop, prefix + "_Top_Phys",
                          logicWorld, false, 0, false);

        curR += thickness;
        curZBot -= thickness;
        curZTop += thickness;
    };

    // 1. Innermost Liner: Copper (Cu) to absorb intermediate X-rays
    placeCylShell("CuLiner", cuMat, tCu);
    // 2. Intermediate Liner: Tin (Sn) to absorb lead K X-rays
    placeCylShell("SnLiner", snMat, tSn);
    // 3. Outermost Shell: Virgin Lead (Pb)
    placeCylShell("LeadShield", shieldMat, tPb);
}

void DetectorConstruction::ConstructCountingRoomGeometry(G4LogicalVolume* logicWorld)
{
    EnvironmentBounds b = ComputeEnvironmentBounds();

    // 1. Table support under detector / shield:
    G4double tTable = std::max(5.0 * mm, fEnvConfig.table_thickness_mm * mm);
    G4double zTableCenter = b.zTableTop - tTable / 2.0;

    G4Material* tableMat = ResolveShieldMaterial(fEnvConfig.table_material, fAlMaterial);
    G4Material* wallMat = ResolveShieldMaterial(fEnvConfig.wall_material, fConcreteMaterial);

    if (tableMat) {
        auto sTable = new G4Box("Table_Solid", b.lTableX / 2.0, b.wTableY / 2.0, tTable / 2.0);
        auto lTable = new G4LogicalVolume(sTable, tableMat, "Table_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(b.xTableCenter, 0, zTableCenter), lTable, "Table_Phys",
                          logicWorld, false, 0, false);
    }

    // 2. Concrete Counting Room (Walls, Floor at zFloor, Ceiling at zCeiling):
    G4double dRoom = b.dRoom;
    G4double tWall = b.tWall;
    G4double roomHeight = b.zCeiling - b.zFloor;
    G4double zRoomMid = 0.5 * (b.zFloor + b.zCeiling);

    if (wallMat) {
        // Floor below zFloor
        auto sFloor = new G4Box("RoomFloor_Solid", dRoom + tWall, dRoom + tWall, tWall / 2.0);
        auto lFloor = new G4LogicalVolume(sFloor, wallMat, "RoomFloor_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, b.zFloor - tWall / 2.0), lFloor, "RoomFloor_Phys",
                          logicWorld, false, 0, false);

        // Ceiling above zCeiling
        auto sCeil = new G4Box("RoomCeiling_Solid", dRoom + tWall, dRoom + tWall, tWall / 2.0);
        auto lCeil = new G4LogicalVolume(sCeil, wallMat, "RoomCeiling_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, b.zCeiling + tWall / 2.0), lCeil, "RoomCeiling_Phys",
                          logicWorld, false, 0, false);

        // Side Wall -X (West)
        auto sWallW = new G4Box("RoomWallW_Solid", tWall / 2.0, dRoom, roomHeight / 2.0);
        auto lWallW = new G4LogicalVolume(sWallW, wallMat, "RoomWallW_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(-dRoom - tWall / 2.0, 0, zRoomMid), lWallW, "RoomWallW_Phys",
                          logicWorld, false, 0, false);

        // Side Wall +X (East)
        auto sWallE = new G4Box("RoomWallE_Solid", tWall / 2.0, dRoom, roomHeight / 2.0);
        auto lWallE = new G4LogicalVolume(sWallE, wallMat, "RoomWallE_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(+dRoom + tWall / 2.0, 0, zRoomMid), lWallE, "RoomWallE_Phys",
                          logicWorld, false, 0, false);

        // Side Wall -Y (South)
        auto sWallS = new G4Box("RoomWallS_Solid", dRoom + tWall, tWall / 2.0, roomHeight / 2.0);
        auto lWallS = new G4LogicalVolume(sWallS, wallMat, "RoomWallS_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, -dRoom - tWall / 2.0, zRoomMid), lWallS, "RoomWallS_Phys",
                          logicWorld, false, 0, false);

        // Side Wall +Y (North)
        auto sWallN = new G4Box("RoomWallN_Solid", dRoom + tWall, tWall / 2.0, roomHeight / 2.0);
        auto lWallN = new G4LogicalVolume(sWallN, wallMat, "RoomWallN_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, +dRoom + tWall / 2.0, zRoomMid), lWallN, "RoomWallN_Phys",
                          logicWorld, false, 0, false);
    }
}

void DetectorConstruction::ConstructEncapsulatedSourceGeometry(G4LogicalVolume* logicWorld)
{
    const auto& enc = fSourceConfig.encapsulation;
    if (!enc.enabled) return;

    G4double standoff = std::max(0.0, fSourceConfig.standoff_distance_mm) * mm;
    G4double zFront = GetSourceZPosition(standoff, fSourceConfig.in_well);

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

    G4double zCenter = zFront + tBody / 2.0;
    G4double baseX = fSourceConfig.x_mm * mm;
    G4double baseY = fSourceConfig.y_mm * mm;

    G4ThreeVector detOffset(fConfig.x_mm * mm, fConfig.y_mm * mm, fConfig.z_mm * mm);
    G4ThreeVector encLocalCenter(baseX, baseY, zCenter);
    G4ThreeVector encWorldCenter = fDetRot ? (detOffset + (*fDetRot) * encLocalCenter) : (detOffset + encLocalCenter);

    G4RotationMatrix rotCombined;
    if (enc.inverted) {
        rotCombined.rotateY(180.0 * deg);
    }
    bool hasSrcRot = (std::abs(fSourceConfig.theta_deg) > 1e-4 || std::abs(fSourceConfig.phi_deg) > 1e-4);
    if (hasSrcRot) {
        rotCombined.rotateY(fSourceConfig.theta_deg * deg);
        rotCombined.rotateZ(fSourceConfig.phi_deg * deg);
    }
    if (fDetRot) {
        rotCombined = (*fDetRot) * rotCombined;
    }

    if (!enc.foil_layers.empty()) {
        // No active solid: the source is sampled exactly at the specified interface.
        // All four strata retain their physical thickness, density and full radius.
        tBody = enc.FoilThicknessMm() * mm;
        rBody = enc.body_diameter_mm * mm / 2;
        zCenter = zFront + tBody / 2;
        encLocalCenter.set(baseX, baseY, zCenter);
        encWorldCenter = fDetRot ? detOffset + (*fDetRot) * encLocalCenter : detOffset + encLocalCenter;
        auto envelopeSolid = new G4Tubs("FoilDisk_Envelope_Solid", 0, rBody, tBody / 2, 0, twopi);
        auto envelopeMaterial = (fEnvConfig.atmosphere == "vacuum" || fEnvConfig.atmosphere == "void")
            ? fVacuumMaterial : G4NistManager::Instance()->FindOrBuildMaterial("G4_AIR");
        auto envelope = new G4LogicalVolume(envelopeSolid, envelopeMaterial, "FoilDisk_Envelope_Log");
        double upperZ = tBody / 2;
        for (size_t i = 0; i < enc.foil_layers.size(); ++i) {
            const auto& layer = enc.foil_layers[i];
            const double thickness = layer.thickness_mm * mm;
            std::ostringstream materialName;
            materialName << "FoilDisk_" << layer.material << "_" << std::setprecision(17) << layer.density_g_cm3;
            auto material = G4Material::GetMaterial(materialName.str(), false);
            if (!material) material = G4NistManager::Instance()->BuildMaterialWithNewDensity(
                materialName.str(), layer.material, layer.density_g_cm3 * g / cm3);
            if (!material) throw std::runtime_error("Cannot construct foil material: " + layer.material);
            const auto name = "FoilDisk_Layer_" + std::to_string(i);
            auto solid = new G4Tubs(name + "_Solid", 0, rBody, thickness / 2, 0, twopi);
            auto logical = new G4LogicalVolume(solid, material, name + "_Log");
            new G4PVPlacement(nullptr, G4ThreeVector(0, 0, upperZ - thickness / 2), logical,
                name + "_Phys", envelope, false, static_cast<int>(i), false);
            upperZ -= thickness;
        }
        new G4PVPlacement(G4Transform3D(rotCombined, encWorldCenter), envelope,
            "FoilDisk_Envelope_Phys", logicWorld, false, 0, false);
        return;
    }

    // Resolve materials
    G4Material* bodyMat = ResolveStructuralMaterial(enc.body_material);
    if (!bodyMat) bodyMat = fAlMaterial;
    G4Material* winMat = ResolveStructuralMaterial(enc.window_material);
    if (!winMat) winMat = bodyMat;
    G4Material* plugMat = ResolveStructuralMaterial(enc.plug_material);
    if (!plugMat) plugMat = bodyMat;
    G4Material* backMat = ResolveStructuralMaterial(enc.backing_material);
    if (!backMat) backMat = bodyMat;

    G4Material* envMat = (fEnvConfig.atmosphere == "vacuum" || fEnvConfig.atmosphere == "void")
                         ? fVacuumMaterial
                         : G4NistManager::Instance()->FindOrBuildMaterial("G4_AIR");

    auto sEnvelope = new G4Tubs("Encapsulation_Envelope_Solid", 0.0, rBody, tBody / 2.0, 0.0, 360.0 * deg);
    auto lEnvelope = new G4LogicalVolume(sEnvelope, envMat, "Encapsulation_Envelope_Log");

    // 1. Outer rim of the body: [rWell, rBody] across full length [-tBody/2, +tBody/2]
    auto sRim = new G4Tubs("Enc_BodyRim_Solid", rWell, rBody, tBody / 2.0, 0.0, 360.0 * deg);
    auto lRim = new G4LogicalVolume(sRim, bodyMat, "Enc_BodyRim_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, 0), lRim, "Enc_BodyRim_Phys", lEnvelope, false, 0, false);

    // 2. Central cavity: r in [0, rWell]
    // a. Window disc (if tWin > 0.0005 mm)
    if (tWin > 0.0005 * mm) {
        auto sWin = new G4Tubs("Enc_Window_Solid", 0.0, rWell, tWin / 2.0, 0.0, 360.0 * deg);
        auto lWin = new G4LogicalVolume(sWin, winMat, "Enc_Window_Log");
        G4double zWinLoc = -tBody / 2.0 + tWin / 2.0;
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zWinLoc), lWin, "Enc_Window_Phys", lEnvelope, false, 0, false);
    }

    // b. Active core deposit disk: [0, rActive] at z in [-tBody/2 + tWin, -tBody/2 + tWin + tActive]
    G4double zActiveLoc = -tBody / 2.0 + tWin + tActive / 2.0;
    auto sActive = new G4Tubs("Enc_ActiveCore_Solid", 0.0, rActive, tActive / 2.0, 0.0, 360.0 * deg);
    auto lActive = new G4LogicalVolume(sActive, plugMat, "Enc_ActiveCore_Log");
    new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zActiveLoc), lActive, "Enc_ActiveCore_Phys", lEnvelope, false, 0, false);

    // Annulus surrounding active core inside well: [rActive, rWell]
    if (rWell > rActive + 0.01 * mm) {
        auto sActiveAnnulus = new G4Tubs("Enc_ActiveAnnulus_Solid", rActive, rWell, tActive / 2.0, 0.0, 360.0 * deg);
        auto lActiveAnnulus = new G4LogicalVolume(sActiveAnnulus, plugMat, "Enc_ActiveAnnulus_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zActiveLoc), lActiveAnnulus, "Enc_ActiveAnnulus_Phys", lEnvelope, false, 0, false);
    }

    // c. Well filler / plug between active core and backing:
    G4double tPlug = (tBody - tBack) - (tWin + tActive);
    if (tPlug > 0.001 * mm) {
        G4double zPlugLoc = -tBody / 2.0 + tWin + tActive + tPlug / 2.0;
        auto sPlug = new G4Tubs("Enc_WellPlug_Solid", 0.0, rWell, tPlug / 2.0, 0.0, 360.0 * deg);
        auto lPlug = new G4LogicalVolume(sPlug, plugMat, "Enc_WellPlug_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zPlugLoc), lPlug, "Enc_WellPlug_Phys", lEnvelope, false, 0, false);
    }

    // d. Backing substrate at the back: [0, rWell] (if tBack > 0.0005 mm)
    if (tBack > 0.0005 * mm) {
        G4double zBackLoc = tBody / 2.0 - tBack / 2.0;
        auto sBack = new G4Tubs("Enc_Backing_Solid", 0.0, rWell, tBack / 2.0, 0.0, 360.0 * deg);
        auto lBack = new G4LogicalVolume(sBack, backMat, "Enc_Backing_Log");
        new G4PVPlacement(nullptr, G4ThreeVector(0, 0, zBackLoc), lBack, "Enc_Backing_Phys", lEnvelope, false, 0, false);
    }

    // Place Envelope in World
    if (fDetRot != nullptr || hasSrcRot || enc.inverted) {
        new G4PVPlacement(G4Transform3D(rotCombined, encWorldCenter), lEnvelope, "Encapsulation_Envelope_Phys",
                          logicWorld, false, 0, false);
    } else {
        new G4PVPlacement(nullptr, encWorldCenter, lEnvelope, "Encapsulation_Envelope_Phys",
                          logicWorld, false, 0, false);
    }
}

