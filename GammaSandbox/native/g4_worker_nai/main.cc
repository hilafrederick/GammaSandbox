#include "G4RunManagerFactory.hh"
#include "G4UImanager.hh"
#include "Randomize.hh"
#include "DetectorConstruction.hh"
#include "PhysicsList.hh"
#include "ActionInitialization.hh"
#include "SimConfig.hh"
#if defined(G4MULTITHREADED)
#include "G4MTRunManager.hh"
#endif

#include <iostream>
#include <string>
#include <thread>

void PrintUsage(const char* progName)
{
    std::cout << "Usage: " << progName << " [options]\n"
              << "Options:\n"
              << "  --config <path>     Load simulation parameters from JSON configuration file\n"
              << "  --events <N>        Number of primary events (default: 100000)\n"
              << "  --threads <T>       Number of worker threads (default: hardware concurrency or 4)\n"
              << "  --channels <C>      Number of spectrum channels (default: 2048)\n"
              << "  --max-energy <keV>  Maximum spectrum energy in keV (default: 3000.0)\n"
              << "  --output <path>     Output JSON spectrum filepath (default: spectrum.json)\n"
              << "  --progress          Emit PROGRESS:<pct>:<elapsed> to stdout during run\n"
              << "  --source <mode>     Source mode: 'cascade' (Co-60), 'cs137', 'mono' (default: cascade)\n"
              << "  --energy <keV>      Monoenergetic gamma energy (default: 1332.5)\n"
              << "  --seed <S>          Random number generator seed\n"
              << "  --help              Display this help message\n";
}

int main(int argc, char** argv)
{
    SimConfig config;
    unsigned int hw = std::thread::hardware_concurrency();
    config.nThreads = (hw > 0) ? static_cast<int>(hw) : 4;

    // Check for --config first
    for (int i = 1; i < argc; ++i) {
        std::string arg = argv[i];
        if (arg == "--config" && i + 1 < argc) {
            std::string configPath = argv[++i];
            if (!config.LoadFromJson(configPath)) {
                std::cerr << "[WARNING] Failed loading config file '" << configPath << "', using defaults." << std::endl;
            }
        }
    }

    // CLI flags override / augment
    for (int i = 1; i < argc; ++i) {
        std::string arg = argv[i];
        if (arg == "--events" && i + 1 < argc) {
            config.nEvents = std::stoll(argv[++i]);
        } else if (arg == "--threads" && i + 1 < argc) {
            config.nThreads = std::stoi(argv[++i]);
        } else if (arg == "--channels" && i + 1 < argc) {
            config.nChannels = std::stoi(argv[++i]);
        } else if (arg == "--max-energy" && i + 1 < argc) {
            config.maxEnergy_keV = std::stod(argv[++i]);
        } else if (arg == "--output" && i + 1 < argc) {
            config.outputPath = argv[++i];
        } else if (arg == "--progress") {
            config.emitProgress = true;
        } else if (arg == "--source" && i + 1 < argc) {
            std::string src = argv[++i];
            config.source.isotope = src;
            if (src == "cascade" || src == "co60" || src == "Co60") {
                config.source.type = "discrete";
                config.source.is_cascade = true;
                config.source.discrete_lines = { { 1173.228, 0.9985 }, { 1332.492, 0.9998 } };
            } else if (src == "cs137" || src == "Cs137") {
                config.source.type = "discrete";
                config.source.is_cascade = false;
                config.source.discrete_lines = { { 661.657, 0.851 } };
            } else if (src == "mono") {
                config.source.type = "discrete";
                config.source.is_cascade = false;
                config.source.discrete_lines.clear();
            } else {
                config.source.type = "discrete";
            }
        } else if (arg == "--energy" && i + 1 < argc) {
            config.source.mono_energy_kev = std::stod(argv[++i]);
        } else if (arg == "--topology" && i + 1 < argc) {
            config.detector.topology = argv[++i];
        } else if (arg == "--in-well") {
            config.source.in_well = true;
        } else if (arg == "--container" && i + 1 < argc) {
            config.source.geometry = argv[++i];
        } else if (arg == "--matrix-material" && i + 1 < argc) {
            config.source.matrix.material = argv[++i];
        } else if (arg == "--matrix-density" && i + 1 < argc) {
            config.source.matrix.density_g_cm3 = std::stod(argv[++i]);
        } else if (arg == "--fill-height" && i + 1 < argc) {
            config.source.matrix.fill_height_mm = std::stod(argv[++i]);
        } else if (arg == "--seed" && i + 1 < argc) {
            config.seed = std::stoll(argv[++i]);
        } else if (arg == "--trajectories") {
            config.record_trajectories.enabled = true;
        } else if (arg == "--max-trajectories" && i + 1 < argc) {
            config.record_trajectories.max_events = std::stoi(argv[++i]);
        } else if (arg == "--environment" && i + 1 < argc) {
            config.environment.preset = argv[++i];
            config.environment.ApplyPresetDefaults();
        } else if (arg == "--lead-thickness" && i + 1 < argc) {
            config.environment.lead_thickness_mm = std::stod(argv[++i]);
        } else if (arg == "--tin-thickness" && i + 1 < argc) {
            config.environment.tin_thickness_mm = std::stod(argv[++i]);
        } else if (arg == "--copper-thickness" && i + 1 < argc) {
            config.environment.copper_thickness_mm = std::stod(argv[++i]);
        } else if (arg == "--save-engine-status" && i + 1 < argc) {
            config.saveEngineStatusPath = argv[++i];
        } else if (arg == "--restore-engine-status" && i + 1 < argc) {
            config.restoreEngineStatusPath = argv[++i];
        } else if (arg == "--help" || arg == "-h") {
            PrintUsage(argv[0]);
            return 0;
        }
    }

    if (!config.restoreEngineStatusPath.empty()) {
        std::ifstream testFile(config.restoreEngineStatusPath);
        if (testFile.good()) {
            testFile.close();
            std::cout << "[G4Worker] Restoring random engine status from: " << config.restoreEngineStatusPath << std::endl;
            G4Random::restoreEngineStatus(config.restoreEngineStatusPath.c_str());
        } else {
            std::cout << "[G4Worker] Restore engine status file not found ('" << config.restoreEngineStatusPath << "'), falling back to seed: " << config.seed << std::endl;
            if (config.seed > 0) {
                G4Random::setTheSeed(config.seed);
            }
        }
    } else if (config.seed > 0) {
        G4Random::setTheSeed(config.seed);
    }

    // Create multi-threaded RunManager
    auto runManager = G4RunManagerFactory::CreateRunManager(G4RunManagerType::Default);
    runManager->SetNumberOfThreads(config.nThreads);

    std::cout << "[G4Worker] Geant4 MT RunManager initialized with " << config.nThreads << " worker threads (" << config.nEvents << " events requested)." << std::endl;

    // Register parameterized detector geometry and physics
    auto detector = new DetectorConstruction(config.detector, config.source, config.environment);
    runManager->SetUserInitialization(detector);
    runManager->SetUserInitialization(new PhysicsList());
    runManager->SetUserInitialization(new ActionInitialization(detector, config));
#if defined(G4MULTITHREADED)
    G4MTRunManager::SetSeedOncePerCommunication(0);
#endif

    runManager->Initialize();

    // Enable decays of long-lived radionuclides and atomic relaxation (ARM: X-rays, Auger)
    auto ui = G4UImanager::GetUIpointer();
    if (ui) {
        ui->ApplyCommand("/process/had/rdm/thresholdForVeryLongDecayTime 1.0e+60 year");
        ui->ApplyCommand("/process/had/rdm/arm true");
    }

    runManager->BeamOn(config.nEvents);

    if (!config.saveEngineStatusPath.empty()) {
        std::cout << "[G4Worker] Saving random engine status to: " << config.saveEngineStatusPath << std::endl;
        G4Random::saveEngineStatus(config.saveEngineStatusPath.c_str());
    }

    delete runManager;
    return 0;
}
