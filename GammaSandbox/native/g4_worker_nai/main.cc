#include "G4RunManagerFactory.hh"
#include "G4UImanager.hh"
#include "Randomize.hh"
#include "DetectorConstruction.hh"
#include "PhysicsList.hh"
#include "PhysicsReport.hh"
#include "PhysicsCheckpoint.hh"
#include "ActionInitialization.hh"
#include "PrimaryGeneratorAction.hh"
#include "SimConfig.hh"
#include "TimeWindowMessenger.hh"
#include <cmath>
#if defined(G4MULTITHREADED)
#include "G4MTRunManager.hh"
#include "G4TaskRunManager.hh"
#endif

namespace {
class RunManagerResetter : public G4RunManager {
public:
    static void Reset(G4RunManager* rm) {
        if (rm) {
            static_cast<RunManagerResetter*>(rm)->runAborted = false;
        }
    }
};

#if defined(G4MULTITHREADED)
class TaskRunManagerAccessor : public G4TaskRunManager {
public:
    static void ResetWorkers(G4RunManager* rm) {
        if (auto taskRM = dynamic_cast<G4TaskRunManager*>(rm)) {
            auto accessor = static_cast<TaskRunManagerAccessor*>(taskRM);
            if (accessor->poolInitialized && accessor->threadPool) {
                accessor->threadPool->execute_on_all_threads([]() {
                    RunManagerResetter::Reset(G4RunManager::GetRunManager());
                });
            }
        }
    }
};
#endif

void ResetAllRunManagers(G4RunManager* rm) {
    if (!rm) return;
    RunManagerResetter::Reset(rm);
#if defined(G4MULTITHREADED)
    TaskRunManagerAccessor::ResetWorkers(rm);
#endif
}
} // namespace

#include <iostream>
#include <iomanip>
#include <sstream>
#include <string>
#include <thread>
#include <mutex>
#include <condition_variable>
#include <queue>
#include <algorithm>
#include <cstdlib>
#include <filesystem>
#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

namespace {
std::string Base64Decode(const std::string& in) {
    static constexpr int kDecTable[256] = {
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,62,-1,-1,-1,63,
        52,53,54,55,56,57,58,59,60,61,-1,-1,-1,-1,-1,-1,
        -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9,10,11,12,13,14,
        15,16,17,18,19,20,21,22,23,24,25,-1,-1,-1,-1,-1,
        -1,26,27,28,29,30,31,32,33,34,35,36,37,38,39,40,
        41,42,43,44,45,46,47,48,49,50,51,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
        -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1
    };
    std::string out;
    out.reserve((in.size() * 3) / 4);
    int val = 0, valb = -8;
    for (unsigned char c : in) {
        if (c == '=') break;
        int d = kDecTable[c];
        if (d == -1) continue;
        val = (val << 6) + d;
        valb += 6;
        if (valb >= 0) {
            out.push_back(static_cast<char>((val >> valb) & 0xFF));
            valb -= 8;
        }
    }
    return out;
}

void ResetSourceForCliOverride(SourceConfig& source) {
    source.nuclides.clear();
    source.discrete_lines.clear();
    source.spectrum_bins.clear();
    source.isomer_level = 0;
    source.isomer_energy_kev = 0;
    source.float_level_base.clear();
    source.evolve_activity = false;
    source.acquisition_history_offset = 0;
    source.source_model_version = 0;
    source.source_signature.clear();
}

void ConfigureCo60Source(SourceConfig& source) {
    source.source_mode = "radioactive_decay";
    source.type = "ion";
    source.isotope = "Co60";
    source.z = 27;
    source.a = 60;
    ResetSourceForCliOverride(source);
}

void ConfigureBundledDatasetEnvironment(const char* argv0) {
    namespace fs = std::filesystem;
    fs::path exeDir;
#ifdef _WIN32
    wchar_t moduleBuf[MAX_PATH] = {};
    DWORD len = GetModuleFileNameW(nullptr, moduleBuf, MAX_PATH);
    if (len > 0 && len < MAX_PATH) {
        exeDir = fs::path(moduleBuf).parent_path();
    }
#endif
    if (exeDir.empty() && argv0 && argv0[0] != '\0') {
        std::error_code ec;
        exeDir = fs::absolute(fs::path(argv0), ec).parent_path();
    }
    if (exeDir.empty()) return;

    const fs::path dataDir = exeDir / "data";
    std::error_code ec;
    if (!fs::exists(dataDir, ec)) return;

    struct DatasetVar { const char* envName; const wchar_t* wEnvName; const char* folder; };
    static constexpr DatasetVar kDatasets[] = {
        { "G4LEDATA",          L"G4LEDATA",          "G4EMLOW8.8" },
        { "G4LEVELGAMMADATA",  L"G4LEVELGAMMADATA",  "PhotonEvaporation6.1.2" },
        { "G4RADIOACTIVEDATA", L"G4RADIOACTIVEDATA", "RadioactiveDecay6.1.2" },
        { "G4ENSDFSTATEDATA",  L"G4ENSDFSTATEDATA",  "G4ENSDFSTATE3.0" }
    };

    for (const auto& ds : kDatasets) {
        const char* existing = std::getenv(ds.envName);
        if (existing != nullptr && existing[0] != '\0') continue;
        const fs::path candidate = dataDir / ds.folder;
        if (!fs::exists(candidate, ec)) continue;
#ifdef _WIN32
        _wputenv_s(ds.wEnvName, candidate.wstring().c_str());
#else
        setenv(ds.envName, candidate.string().c_str(), 0);
#endif
    }
}
} // namespace

void PrintUsage(const char* progName)
{
    std::cout << "Usage: " << progName << " [options]\n"
              << "Options:\n"
              << "  --daemon            Run in resident interactive daemon mode (listening on stdin)\n"
              << "  --interactive       Alias for --daemon\n"
              << "  --install-warmup    Warm bundled Geant4 datasets and exit (used by installer)\n"
              << "  --stream            Stream spectrum/pulse/trajectory frames directly to stdout\n"
              << "  --config <path>     Load simulation parameters from JSON configuration file\n"
              << "  --events <N>        Number of primary events (default: 100000)\n"
              << "  --threads <T>       Number of worker threads (default: hardware concurrency or 4)\n"
              << "  --channels <C>      Number of spectrum channels (default: 2048)\n"
              << "  --max-energy <keV>  Maximum spectrum energy in keV (default: 3000.0)\n"
              << "  --output <path>     Output JSON spectrum filepath (default: spectrum.json)\n"
              << "  --progress          Emit PROGRESS:<pct>:<elapsed> to stdout during run\n"
              << "  --source <mode>     'cascade' (Co-60 decay), 'cs137' (Cs-137 decay), 'mono' (one photon)\n"
              << "  --energy <keV>      Monoenergetic gamma energy (default: 1332.5)\n"
              << "  --seed <S>          Random number generator seed\n"
              << "  --help              Display this help message\n";
}

int main(int argc, char** argv)
{
    static TimeWindowMessenger* s_TimeWindowMessenger = new TimeWindowMessenger();
    SimConfig config;
    unsigned int hw = std::thread::hardware_concurrency();
    config.nThreads = (hw > 0) ? static_cast<int>(hw) : 4;
    bool daemonMode = false;
    bool installWarmup = false;
    bool sourceOverridden = false;

    // Check for --config first
    for (int i = 1; i < argc; ++i) {
        std::string arg = argv[i];
        if (arg == "--config" && i + 1 < argc) {
            std::string configPath = argv[++i];
            if (!config.LoadFromJson(configPath)) {
                std::cerr << "[ERROR] Invalid config file: " << configPath << std::endl;
                return 1;
            }
        }
    }

    // CLI flags override / augment
    for (int i = 1; i < argc; ++i) {
        std::string arg = argv[i];
        if (arg == "--daemon" || arg == "--interactive") {
            daemonMode = true;
        } else if (arg == "--install-warmup") {
            installWarmup = true;
        } else if (arg == "--stream") {
            config.streamOutput = true;
        } else if (arg == "--events" && i + 1 < argc) {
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
            auto& source = config.source;
            if (src == "cascade" || src == "co60" || src == "Co60") {
                ConfigureCo60Source(source);
            } else if (src == "cs137" || src == "Cs137") {
                source.source_mode = "radioactive_decay";
                source.type = "ion";
                source.isotope = "Cs137";
                source.z = 55;
                source.a = 137;
                ResetSourceForCliOverride(source);
            } else if (src == "mono") {
                source.source_mode = "discrete_lines";
                source.type = "discrete";
                source.isotope = "mono";
                source.z = 0;
                source.a = 0;
                ResetSourceForCliOverride(source);
            } else {
                std::cerr << "[ERROR] Unsupported --source: " << src << std::endl;
                return 1;
            }
            sourceOverridden = true;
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
        } else if ((arg == "--time-window" || arg == "--coincidence-window") && i + 1 < argc) {
            config.time_window_seconds = std::stod(argv[++i]);
            g_TimeWindowSeconds.store(config.time_window_seconds, std::memory_order_release);
        } else if (arg == "--help" || arg == "-h") {
            PrintUsage(argv[0]);
            return 0;
        }
    }

    if (installWarmup) {
        ConfigureBundledDatasetEnvironment(argv[0]);
        ConfigureCo60Source(config.source);
        config.nEvents = 1;
        config.nThreads = 1;
        config.seed = 42;
        config.outputPath.clear();
        config.streamOutput = false;
        config.emitProgress = false;
        config.record_trajectories.enabled = false;
        config.record_trajectories.max_events = 0;
        config.saveEngineStatusPath.clear();
        config.restoreEngineStatusPath.clear();
        daemonMode = false;
        sourceOverridden = false;
    }

    if (sourceOverridden) {
        if (config.source.source_mode == "discrete_lines" &&
            (!std::isfinite(config.source.mono_energy_kev) || config.source.mono_energy_kev <= 0)) {
            std::cerr << "[ERROR] Monoenergetic photon energy must be positive and finite." << std::endl;
            return 1;
        }
        if (config.source.z == 55 && config.source.a == 137 &&
            config.source.timing_policy == "local_decay_block_v1") {
            std::cerr << "[ERROR] Cs-137 requires the explicit legacy timing policy." << std::endl;
            return 1;
        }
        if (config.source.record_decay_photons && (config.source.source_mode != "radioactive_decay" ||
            config.source.timing_policy != "local_decay_block_v1")) {
            std::cerr << "[ERROR] Decay-photon diagnostics require a local radioactive decay source." << std::endl;
            return 1;
        }
    }

    if (!std::isfinite(config.time_window_seconds) || config.time_window_seconds <= 0) {
        std::cerr << "ERROR:Coincidence window must be finite and positive." << std::endl;
        return 1;
    }

    if (daemonMode) {
        auto runManager = G4RunManagerFactory::CreateRunManager(G4RunManagerType::Default);
#if defined(G4MULTITHREADED)
        G4MTRunManager::SetSeedOncePerCommunication(0);
#endif
        DetectorConstruction* detector = nullptr;
        bool isInitialized = false;
        std::string savedMcaPrngState;

        std::mutex cmdMutex;
        std::condition_variable cmdCv;
        std::queue<std::string> cmdQueue;
        bool stdinClosed = false;

        std::thread stdinReader([&]() {
            std::string line;
            while (std::getline(std::cin, line)) {
                if (!line.empty() && line.back() == '\r') {
                    line.pop_back();
                }
                if (line.empty()) continue;
                if (line == "ABORT") {
                    g_AbortRequested.store(true, std::memory_order_relaxed);
                    continue;
                }
                {
                    std::lock_guard<std::mutex> lk(cmdMutex);
                    cmdQueue.push(std::move(line));
                }
                cmdCv.notify_one();
            }
            {
                std::lock_guard<std::mutex> lk(cmdMutex);
                stdinClosed = true;
            }
            cmdCv.notify_one();
        });
        stdinReader.detach();

        std::cout << "DAEMON_READY" << std::endl;

        auto ensureInitialized = [&]() {
            if (!isInitialized) {
                runManager->SetNumberOfThreads(config.nThreads);
                detector = new DetectorConstruction(config.detector, config.source, config.environment, config.custom_materials);
                runManager->SetUserInitialization(detector);
                runManager->SetUserInitialization(new PhysicsList(config.physics));
                runManager->SetUserInitialization(new ActionInitialization(detector, config));
                g_ActiveSimConfig = config;
                g_ConfigEpoch.fetch_add(1, std::memory_order_release);
                runManager->Initialize();
                auto ui = G4UImanager::GetUIpointer();
                if (ui) {
                    ui->ApplyCommand("/process/had/rdm/thresholdForVeryLongDecayTime 1.0e+60 year");
                    ui->ApplyCommand("/process/had/rdm/arm true");
                    std::string twCmd = "/process/had/rdm/timeWindow " + ([&]() { std::ostringstream value; value << std::setprecision(17) << config.time_window_seconds * 1.0e6; return value.str(); }()) + " microsecond";
                    ui->ApplyCommand(twCmd);
                    ui->ApplyCommand("/run/verbose 0");
                    ui->ApplyCommand("/event/verbose 0");
                    ui->ApplyCommand("/tracking/verbose 0");
                }
                isInitialized = true;
            }
        };

        while (true) {
            std::string cmdLine;
            {
                std::unique_lock<std::mutex> lk(cmdMutex);
                cmdCv.wait(lk, [&]() { return !cmdQueue.empty() || stdinClosed; });
                if (cmdQueue.empty() && stdinClosed) {
                    break;
                }
                cmdLine = std::move(cmdQueue.front());
                cmdQueue.pop();
            }

            if (cmdLine == "EXIT" || cmdLine == "QUIT") {
                std::cout << "OK:EXIT" << std::endl;
                break;
            } else if (cmdLine.rfind("CONFIG ", 0) == 0) {
                std::string jsonPayload = cmdLine.substr(7);
                SimConfig nextConfig;
                nextConfig.nThreads = config.nThreads;
                nextConfig.outputPath = "";
                nextConfig.streamOutput = true;
                nextConfig.emitProgress = true;
                nextConfig.record_trajectories.enabled = false;
                nextConfig.record_trajectories.max_events = 0;

                std::string parseError;
                if (!nextConfig.LoadFromJsonString(jsonPayload, &parseError)) {
                    std::cout << "ERROR:Invalid CONFIG JSON payload: " << parseError << std::endl;
                    continue;
                }
                nextConfig.streamOutput = true;
                if (isInitialized && config.physics != nextConfig.physics) {
                    std::cout << "ERROR:Physics change requires a fresh worker process" << std::endl;
                    continue;
                }
                // Geant4 materials are process-wide and immutable once physics
                // tables exist. Reject before changing geometry or random state.
                if (isInitialized && !config.HasSameCustomMaterials(nextConfig)) {
                    std::cout << "ERROR:Custom material changes require a fresh worker process" << std::endl;
                    continue;
                }
                try { ValidatePhysicsCheckpoint(nextConfig.restoreEngineStatusPath, nextConfig.physics, nextConfig.source.source_signature); }
                catch (const std::exception& ex) {
                    std::cout << "ERROR:" << ex.what() << std::endl;
                    continue;
                }
                try { PrimaryGeneratorAction::ValidateSourceIons(nextConfig.source); }
                catch (const std::exception& ex) {
                    std::cout << "ERROR:" << ex.what() << std::endl;
                    continue;
                }

                if (nextConfig.restorePrngAfterRun) {
                    std::ostringstream oss;
                    G4Random::saveFullState(oss);
                    savedMcaPrngState = oss.str();
                }

                if (!nextConfig.restoreEngineStatusPath.empty()) {
                    std::ifstream testFile(nextConfig.restoreEngineStatusPath);
                    if (testFile.good()) {
                        testFile.close();
                        G4Random::restoreEngineStatus(nextConfig.restoreEngineStatusPath.c_str());
                    } else if (!nextConfig.preservePrngState && nextConfig.seed > 0) {
                        G4Random::setTheSeed(nextConfig.seed);
                    }
                } else if (!nextConfig.preservePrngState && nextConfig.seed > 0) {
                    G4Random::setTheSeed(nextConfig.seed);
                }

                if (!isInitialized) {
                    config = nextConfig;
                    ensureInitialized();
                } else {
                    if (!config.HasSameGeometry(nextConfig)) {
                        bool matChanged = !config.HasSameMaterials(nextConfig);
                        detector->UpdateGeometryConfig(nextConfig.detector, nextConfig.source, nextConfig.environment, nextConfig.custom_materials);
                        runManager->ReinitializeGeometry(true);
                        if (matChanged) {
                            runManager->PhysicsHasBeenModified();
                        }
                    }
                    config = nextConfig;
                    g_ActiveSimConfig = config;
                    g_ConfigEpoch.fetch_add(1, std::memory_order_release);
                    if (config.time_window_seconds > 0.0) {
                        g_TimeWindowSeconds.store(config.time_window_seconds, std::memory_order_release);
                        auto ui = G4UImanager::GetUIpointer();
                        if (ui) {
                            std::string twCmd = "/process/had/rdm/timeWindow " + ([&]() { std::ostringstream value; value << std::setprecision(17) << config.time_window_seconds * 1.0e6; return value.str(); }()) + " microsecond";
                            ui->ApplyCommand(twCmd);
                        }
                    }
                }

                std::cout << "OK:CONFIG" << std::endl;
            } else if (cmdLine == "RUN" || cmdLine.rfind("RUN ", 0) == 0) {
                if (cmdLine.size() > 4) {
                    std::istringstream iss(cmdLine.substr(4));
                    long long runEvents = 0;
                    long long runOffset = 0;
                    if (iss >> runEvents) {
                        config.nEvents = runEvents;
                    }
                    if (iss >> runOffset) {
                        config.source.acquisition_history_offset = runOffset;
                    }
                }
                config.streamOutput = true;
                ensureInitialized();

                g_ActiveSimConfig = config;
                g_ConfigEpoch.fetch_add(1, std::memory_order_release);

                std::ostringstream prngSnap;
                G4Random::saveFullState(prngSnap);
                std::string preRunPrngState = prngSnap.str();

                g_AbortRequested.store(false, std::memory_order_relaxed);
                g_RunCompleted.store(false, std::memory_order_relaxed);
                ResetAllRunManagers(runManager);
                G4int evtsToRun = static_cast<G4int>(std::clamp(config.nEvents, 1LL, 2147483647LL));
                runManager->BeamOn(evtsToRun);

                if (!g_RunCompleted.load(std::memory_order_acquire)) {
                    ResetAllRunManagers(runManager);
                    std::istringstream iss(
                        (config.restorePrngAfterRun && !savedMcaPrngState.empty())
                            ? savedMcaPrngState
                            : preRunPrngState);
                    G4Random::restoreFullState(iss);
                    savedMcaPrngState.clear();
                    config.restorePrngAfterRun = false;
                    std::cout << "RUN_ABORTED" << std::endl;
                } else {
                    if (config.restorePrngAfterRun && !savedMcaPrngState.empty()) {
                        std::istringstream iss(savedMcaPrngState);
                        G4Random::restoreFullState(iss);
                        savedMcaPrngState.clear();
                        config.restorePrngAfterRun = false;
                    } else if (!config.saveEngineStatusPath.empty()) {
                        G4Random::saveEngineStatus(config.saveEngineStatusPath.c_str());
                    }
                    std::cout << "FRAME_END" << std::endl;
                }
            } else if (cmdLine.rfind("SAVE_PRNG ", 0) == 0) {
                std::string path = cmdLine.substr(10);
                if (!path.empty()) {
                    if (!isInitialized) {
                        std::cout << "ERROR:Initialize physics before saving a checkpoint" << std::endl;
                        continue;
                    }
                    G4Random::saveEngineStatus(path.c_str());
                    WritePhysicsCheckpoint(path, config.physics, config.source.source_signature);
                    std::cout << "OK:SAVE_PRNG" << std::endl;
                } else {
                    std::cout << "ERROR:Missing SAVE_PRNG path" << std::endl;
                }
            } else if (cmdLine.rfind("RESTORE_PRNG_B64 ", 0) == 0) {
                std::string b64 = cmdLine.substr(17);
                std::string decoded = Base64Decode(b64);
                if (!decoded.empty()) {
                    std::istringstream iss(decoded);
                    G4Random::restoreFullState(iss);
                    std::cout << "OK:RESTORE_PRNG_B64" << std::endl;
                } else {
                    std::cout << "ERROR:Invalid RESTORE_PRNG_B64 payload" << std::endl;
                }
            } else if (cmdLine.rfind("RESTORE_PRNG ", 0) == 0) {
                std::string path = cmdLine.substr(13);
                std::ifstream testFile(path);
                if (!path.empty() && testFile.good()) {
                    testFile.close();
                    try { ValidatePhysicsCheckpoint(path, config.physics, config.source.source_signature); }
                    catch (const std::exception& ex) {
                        std::cout << "ERROR:" << ex.what() << std::endl;
                        continue;
                    }
                    G4Random::restoreEngineStatus(path.c_str());
                    std::cout << "OK:RESTORE_PRNG" << std::endl;
                } else {
                    std::cout << "ERROR:RESTORE_PRNG file not found" << std::endl;
                }
            } else if (cmdLine.rfind("SEED ", 0) == 0) {
                long long newSeed = std::stoll(cmdLine.substr(5));
                G4Random::setTheSeed(newSeed);
                std::cout << "OK:SEED" << std::endl;
            }
        }

        delete runManager;
        return 0;
    }

    try { ValidatePhysicsCheckpoint(config.restoreEngineStatusPath, config.physics, config.source.source_signature); }
    catch (const std::exception& ex) {
        std::cerr << "[ERROR] " << ex.what() << std::endl;
        return 1;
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
    try { PrimaryGeneratorAction::ValidateSourceIons(config.source); }
    catch (const std::exception& ex) {
        std::cerr << "[ERROR] " << ex.what() << std::endl;
        delete runManager;
        return 1;
    }
    runManager->SetNumberOfThreads(config.nThreads);
    std::cout << "[G4Worker] Geant4 MT RunManager initialized with " << config.nThreads << " worker threads (" << config.nEvents << " events requested)." << std::endl;

    // Register parameterized detector geometry and physics
    auto detector = new DetectorConstruction(config.detector, config.source, config.environment, config.custom_materials);
    runManager->SetUserInitialization(detector);
    runManager->SetUserInitialization(new PhysicsList(config.physics));
    runManager->SetUserInitialization(new ActionInitialization(detector, config));
#if defined(G4MULTITHREADED)
    G4MTRunManager::SetSeedOncePerCommunication(0);
#endif

    g_ActiveSimConfig = config;
    g_ConfigEpoch.fetch_add(1, std::memory_order_release);

    runManager->Initialize();

    // Enable decays of long-lived radionuclides and atomic relaxation (ARM: X-rays, Auger)
    auto ui = G4UImanager::GetUIpointer();
    if (ui) {
        ui->ApplyCommand("/process/had/rdm/thresholdForVeryLongDecayTime 1.0e+60 year");
        ui->ApplyCommand("/process/had/rdm/arm true");
        std::string twCmd = "/process/had/rdm/timeWindow " + ([&]() { std::ostringstream value; value << std::setprecision(17) << config.time_window_seconds * 1.0e6; return value.str(); }()) + " microsecond";
        ui->ApplyCommand(twCmd);
    }

    G4int evtsToRun = static_cast<G4int>(std::clamp(config.nEvents, 1LL, 2147483647LL));
    runManager->BeamOn(evtsToRun);

    if (!config.saveEngineStatusPath.empty()) {
        std::cout << "[G4Worker] Saving random engine status to: " << config.saveEngineStatusPath << std::endl;
        G4Random::saveEngineStatus(config.saveEngineStatusPath.c_str());
    }
    if (config.streamOutput) {
        std::cout << "FRAME_END" << std::endl;
    }

    delete runManager;
    return 0;
}
