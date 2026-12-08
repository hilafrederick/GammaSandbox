#include "PhysicsCheckpoint.hh"
#include "PhysicsConfig.hh"
#include "PhysicsList.hh"
#include "PhysicsReport.hh"
#include "Run.hh"
#include "SimConfig.hh"
#include "G4Box.hh"
#include "G4Event.hh"
#include "G4EventManager.hh"
#include "G4Gamma.hh"
#include "G4IonTable.hh"
#include "G4LogicalVolume.hh"
#include "G4NistManager.hh"
#include "G4PVPlacement.hh"
#include "G4ParticleGun.hh"
#include "G4RunManagerFactory.hh"
#include "G4StateManager.hh"
#include "G4SystemOfUnits.hh"
#include "G4Track.hh"
#include "G4UImanager.hh"
#include "G4UserRunAction.hh"
#include "G4UserTrackingAction.hh"
#include "G4VUserActionInitialization.hh"
#include "G4VUserDetectorConstruction.hh"
#include "G4VUserPrimaryGeneratorAction.hh"
#include "G4NuclearLevelData.hh"
#include "G4DeexPrecoParameters.hh"
#include "Randomize.hh"

#include <atomic>
#include <cmath>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string>

#include <atomic>

namespace {

void Require(bool condition, const std::string& message) {
    if (!condition) {
        throw std::runtime_error(message);
    }
}

std::string MakeTempDir() {
    auto dir = std::filesystem::temp_directory_path() / ("g4_corr_test_" + std::to_string(std::rand()));
    std::filesystem::create_directories(dir);
    return dir.string();
}

void TestPhysicsConfigJsonAndValidation() {
    PhysicsConfig def;
    Require(def.correlatedGamma, "PhysicsConfig must default correlatedGamma=true");
    Require(def.Json().find("\"correlatedGamma\":true") != std::string::npos,
        "PhysicsConfig::Json must serialize correlatedGamma=true");

    PhysicsConfig off;
    off.Load(json::Parser::parse("{\"correlatedGamma\":false}"));
    Require(!off.correlatedGamma, "PhysicsConfig::Load must parse correlatedGamma=false");
    Require(off != def, "PhysicsConfig inequality must distinguish correlatedGamma");
    Require(off.Json().find("\"correlatedGamma\":false") != std::string::npos,
        "PhysicsConfig::Json must serialize correlatedGamma=false");

    for (const std::string& badJson : {
        std::string("{\"unimplemented\":true}"),
        std::string("{\"correlatedGamma\":\"true\"}"),
        std::string("{\"correlatedGamma\":1}"),
        std::string("{\"correlatedGamma\":null}")
    }) {
        bool threw = false;
        try {
            PhysicsConfig bad;
            bad.Load(json::Parser::parse(badJson));
        } catch (const std::invalid_argument&) {
            threw = true;
        }
        Require(threw, "PhysicsConfig::Load must reject invalid input: " + badJson);
    }
}

void TestCheckpointBackwardsCompatibility() {
    const std::string dir = MakeTempDir();
    const std::string base = (std::filesystem::path(dir) / "state.rndm").string();
    try {
        {
            std::ofstream s(base);
            s << "dummy-state";
        }
        PhysicsConfig enabled;
        PhysicsConfig disabled;
        disabled.correlatedGamma = false;

        // 1. Historical checkpoint missing correlatedGamma in requested & effective must be rejected
        //    under BOTH correlatedGamma=true and correlatedGamma=false (never assume true!).
        {
            std::ofstream p(base + ".physics.json");
            p << "{\"requested\":{\"constructor\":\"standard_option4\",\"gammaCutMm\":0.1,\"electronCutMm\":0.1,\"positronCutMm\":0.1,\"fluorescence\":\"default\",\"auger\":\"default\",\"rayleigh\":\"default\",\"bremsstrahlung\":\"default\"},"
              << "\"effective\":{\"geant4Version\":\"" << G4Version << "\"}}";
            std::ofstream src(base + ".source.json");
            src << "\"sig\"";
        }
        for (const auto& req : { enabled, disabled }) {
            bool rejected = false;
            try {
                ValidatePhysicsCheckpoint(base, req, "sig");
            } catch (const std::invalid_argument& ex) {
                rejected = std::string(ex.what()).find("correlatedGamma") != std::string::npos;
            }
            Require(rejected, "Historical .physics.json without correlatedGamma must be rejected cleanly");
        }

        // 2. Checkpoint where requested=true but effective=false must be rejected.
        {
            std::ofstream p(base + ".physics.json");
            p << "{\"requested\":" << enabled.Json()
              << ",\"effective\":{\"geant4Version\":\"" << G4Version << "\",\"correlatedGamma\":false}}";
        }
        {
            bool rejected = false;
            try {
                ValidatePhysicsCheckpoint(base, enabled, "sig");
            } catch (const std::invalid_argument&) {
                rejected = true;
            }
            Require(rejected, "Checkpoint with effective correlatedGamma != requested must be rejected");
        }

        // 3. Matching explicit checkpoint passes for enabled and rejects disabled.
        {
            std::ofstream p(base + ".physics.json");
            p << "{\"requested\":" << enabled.Json()
              << ",\"effective\":{\"geant4Version\":\"" << G4Version << "\",\"correlatedGamma\":true}}";
        }
        ValidatePhysicsCheckpoint(base, enabled, "sig");
        {
            bool rejected = false;
            try {
                ValidatePhysicsCheckpoint(base, disabled, "sig");
            } catch (const std::invalid_argument&) {
                rejected = true;
            }
            Require(rejected, "Checkpoint correlatedGamma=true must be rejected when correlatedGamma=false is requested");
        }
    } catch (...) {
        std::error_code ec;
        std::filesystem::remove_all(dir, ec);
        throw;
    }
    std::error_code ec;
    std::filesystem::remove_all(dir, ec);
}

class VacuumDetector : public G4VUserDetectorConstruction {
public:
    G4VPhysicalVolume* Construct() override {
        auto galactic = G4NistManager::Instance()->FindOrBuildMaterial("G4_Galactic");
        auto solid = new G4Box("World", 10 * cm, 10 * cm, 10 * cm);
        auto logic = new G4LogicalVolume(solid, galactic, "World");
        return new G4PVPlacement(nullptr, G4ThreeVector(), logic, "World", nullptr, false, 0, false);
    }
};

class Co60Generator : public G4VUserPrimaryGeneratorAction {
public:
    Co60Generator() : fGun(new G4ParticleGun(1)) {}
    ~Co60Generator() override { delete fGun; }
    void GeneratePrimaries(G4Event* evt) override {
        auto co60 = G4IonTable::GetIonTable()->GetIon(27, 60, 0.0);
        fGun->SetParticleDefinition(co60);
        fGun->SetParticleCharge(0.0);
        fGun->SetParticleEnergy(0.0);
        fGun->SetParticlePosition(G4ThreeVector());
        fGun->SetParticleMomentumDirection(G4ThreeVector(0, 0, 1));
        fGun->GeneratePrimaryVertex(evt);
    }
private:
    G4ParticleGun* fGun;
};

struct CorrelationCounts {
    std::atomic<long long> pairs{0};
    std::atomic<long long> axial{0}; // |cos theta| > 0.7
    std::atomic<long long> perp{0};  // |cos theta| < 0.3
};

class CorrelationTrackingAction : public G4UserTrackingAction {
public:
    explicit CorrelationTrackingAction(CorrelationCounts* counts) : fCounts(counts) {}
    void PreUserTrackingAction(const G4Track* track) override {
        if (track->GetDefinition() != G4Gamma::Gamma()) return;
        const auto* evt = G4EventManager::GetEventManager()->GetConstCurrentEvent();
        if (!evt) return;

        thread_local int lastEventId = -1;
        thread_local bool has1173 = false;
        thread_local bool has1332 = false;
        thread_local bool recorded = false;
        thread_local G4ThreeVector dir1173;
        thread_local G4ThreeVector dir1332;

        const int evtId = evt->GetEventID();
        if (evtId != lastEventId) {
            lastEventId = evtId;
            has1173 = false;
            has1332 = false;
            recorded = false;
        }

        const double eKeV = track->GetKineticEnergy() / keV;
        if (eKeV > 1170.0 && eKeV < 1176.0 && !has1173) {
            has1173 = true;
            dir1173 = track->GetMomentumDirection().unit();
        } else if (eKeV > 1329.0 && eKeV < 1335.0 && !has1332) {
            has1332 = true;
            dir1332 = track->GetMomentumDirection().unit();
        }

        if (!recorded && has1173 && has1332) {
            recorded = true;
            const double absCos = std::abs(dir1173.dot(dir1332));
            fCounts->pairs.fetch_add(1, std::memory_order_relaxed);
            if (absCos > 0.7) {
                fCounts->axial.fetch_add(1, std::memory_order_relaxed);
            } else if (absCos < 0.3) {
                fCounts->perp.fetch_add(1, std::memory_order_relaxed);
            }
        }
    }
private:
    CorrelationCounts* fCounts;
};

class TestRunAction : public G4UserRunAction {
public:
    G4Run* GenerateRun() override { return new Run(16, 4000.0); }
};

class CorrelationActionInit : public G4VUserActionInitialization {
public:
    explicit CorrelationActionInit(CorrelationCounts* counts) : fCounts(counts) {}
    void BuildForMaster() const override {
        SetUserAction(new TestRunAction());
    }
    void Build() const override {
        SetUserAction(new TestRunAction());
        SetUserAction(new Co60Generator());
        SetUserAction(new CorrelationTrackingAction(fCounts));
    }
private:
    CorrelationCounts* fCounts;
};

void TestPreInitTimingAndMtCo60AngularCorrelation() {
    G4Random::setTheSeed(13579);
    g_ActiveSimConfig = SimConfig{};
    g_ActiveSimConfig.source.source_mode = "radioactive_decay";
    g_ActiveSimConfig.source.type = "ion";
    g_ActiveSimConfig.source.timing_policy = "local_decay_block_v1";
    g_ActiveSimConfig.time_window_seconds = 10.0e-6;

    auto* runManager = G4RunManagerFactory::CreateRunManager(G4RunManagerType::Default);
    runManager->SetNumberOfThreads(2);

    auto* deex = G4NuclearLevelData::GetInstance()->GetParameters();
    Require(G4StateManager::GetStateManager()->GetCurrentState() == G4State_PreInit,
        "Expected G4State_PreInit before /run/initialize");
    Require(!deex->CorrelatedGamma(),
        "Geant4 11.4.3 baseline G4DeexPrecoParameters::CorrelatedGamma() should start false before PhysicsList");

    PhysicsConfig cfg;
    Require(cfg.correlatedGamma, "Default PhysicsConfig must request correlatedGamma=true");
    CorrelationCounts counts;
    runManager->SetUserInitialization(new VacuumDetector());
    runManager->SetUserInitialization(new PhysicsList(cfg));
    runManager->SetUserInitialization(new CorrelationActionInit(&counts));

    Require(deex->CorrelatedGamma(),
        "PhysicsList constructor must enable CorrelatedGamma in PreInit before /run/initialize");
    Require(deex->GetTwoJMAX() >= 8,
        "G4DeexPrecoParameters::GetTwoJMAX() must cover Co-60 4+ state (2J=8)");

    runManager->Initialize();

    // Verify Geant4 locks out post-PreInit SetCorrelatedGamma calls.
    Require(G4StateManager::GetStateManager()->GetCurrentState() == G4State_Idle,
        "Expected G4State_Idle after /run/initialize");
    deex->SetCorrelatedGamma(false);
    Require(deex->CorrelatedGamma(),
        "Confirmed Geant4 ignores SetCorrelatedGamma after PreInit (must not defer to ConstructProcess)");

    auto* ui = G4UImanager::GetUIpointer();
    ui->ApplyCommand("/process/had/rdm/thresholdForVeryLongDecayTime 1.0e+60 year");
    ui->ApplyCommand("/process/had/rdm/arm true");
    ui->ApplyCommand("/process/had/rdm/timeWindow 10 microsecond");
    ui->ApplyCommand("/run/verbose 0");
    ui->ApplyCommand("/event/verbose 0");
    ui->ApplyCommand("/tracking/verbose 0");

    const std::string effective = EffectivePhysicsJson();
    Require(effective.find("\"correlatedGamma\":true") != std::string::npos,
        "EffectivePhysicsJson must report correlatedGamma:true");
    Require(effective.find("\"maxTwoJ\":10") != std::string::npos,
        "EffectivePhysicsJson must report maxTwoJ:10");

    runManager->BeamOn(80000);

    const long long totalPairs = counts.pairs.load();
    const long long axial = counts.axial.load();
    const long long perp = counts.perp.load();
    Require(totalPairs > 70000, "Too few Co-60 1173+1332 keV pairs observed");
    const double ratio = static_cast<double>(axial) / static_cast<double>(perp);
    const double zScore = (axial - perp) / std::sqrt(static_cast<double>(axial + perp));
    std::cout << "Co-60 MT (2 threads) 1173-1332 keV pairs=" << totalPairs
              << ", axial(|cos|>0.7)=" << axial << ", perp(|cos|<0.3)=" << perp
              << ", ratio=" << ratio << ", z=" << zScore << "\n";
    // Theoretical Co-60 4+ -> 2+ -> 0+ ratio for |cos|>0.7 vs |cos|<0.3 is ~1.1103 (vs 1.000 isotropic).
    Require(ratio > 1.05 && zScore > 6.0,
        "Co-60 4+ -> 2+ -> 0+ angular correlation anisotropy W(theta) not active across MT workers");

    delete runManager;
}

} // namespace

int main() {
    try {
        TestPhysicsConfigJsonAndValidation();
        TestCheckpointBackwardsCompatibility();
        TestPreInitTimingAndMtCo60AngularCorrelation();
        std::cout << "All CorrelatedGammaTest checks passed.\n";
        return 0;
    } catch (const std::exception& ex) {
        std::cerr << "CorrelatedGammaTest FAILED: " << ex.what() << "\n";
        return 1;
    }
}
