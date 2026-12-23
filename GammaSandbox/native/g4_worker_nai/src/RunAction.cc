#include "PhysicsList.hh"
#include "PhysicsReport.hh"
#include "PhysicsCheckpoint.hh"
#include "RunAction.hh"
#include "Run.hh"
#include "G4Run.hh"
#include "Randomize.hh"

#ifdef GS_RUN_GEOMETRY_IDENTITY
#include "WorldDescriptor.hh"
#include "G4RunManager.hh"
#include "G4RunManagerKernel.hh"
#include "G4Version.hh"
#include <cstdlib>
#endif

#include <fstream>
#include <sstream>
#include <iostream>
#include <iomanip>
#include <atomic>
#include <chrono>
#include <algorithm>
#include <cstdint>

SimConfig g_ActiveSimConfig;
std::atomic<uint64_t> g_ConfigEpoch{1};
std::atomic<bool> g_AbortRequested{false};
std::atomic<bool> g_RunCompleted{false};

std::atomic<long long> g_EventCounter{0};
std::chrono::steady_clock::time_point g_SimulationStartTime;
extern std::atomic<int> g_RecordedTrajectoryCount;

namespace {
#ifdef GS_RUN_GEOMETRY_IDENTITY
std::string CaptureGeometryIdentity(const SimConfig& config)
{
    if (!config.record_trajectories.enabled || config.record_trajectories.max_events <= 0)
        return {};
    if (const char* setting = std::getenv("GS_RUN_GEOMETRY_IDENTITY"); setting && std::string_view(setting) == "0")
        return {};

    using namespace gs::geometry;
    try {
        const auto* manager = G4RunManager::GetRunManager();
        const auto* detector = dynamic_cast<const DetectorConstruction*>(manager->GetUserDetectorConstruction());
        const auto* kernel = G4RunManagerKernel::GetRunManagerKernel();
        const auto* world = kernel ? kernel->GetCurrentWorld() : nullptr;
        if (!detector || !world) return {};
        const auto descriptor = DescribeWorld(*world, *detector, config.source);
#ifdef GS_TEST_RUN_GEOMETRY_DIAGNOSTICS
        if (std::getenv("GS_TEST_LOG_RUN_DESCRIPTOR"))
            std::cerr << "RUN_WORLD_DESCRIPTOR " << Encode(descriptor.physical) << '\n';
#endif
        return Encode(Object({{"descriptorVersion", Number(DescriptorVersion)},
            {"physicalDigest", String(descriptor.fingerprint)}, {"geometryBuild", String(GeometryBuild())},
            {"toolkitVersion", String(G4Version)}, {"coverage", descriptor.physical["coverage"]}}));
    } catch (const std::exception& error) {
        std::cerr << "Geometry identity unavailable: " << error.what() << '\n';
        return {};
    }
}
#endif

std::string DecayPhotonsJson(const Run* run, bool enabled) {
    if (!enabled) return "null";
    std::ostringstream out;
    out << std::setprecision(17) << "[";
    bool first = true;
    if (run) for (const auto& entry : run->GetDecayPhotons()) {
        if (!first) out << ",";
        first = false;
        out << "{\"energyKeV\":" << entry.first << ",\"photons\":" << entry.second << "}";
    }
    out << "]";
    return out.str();
}

std::string PhotonHistoriesJson(const Run* run) {
    std::ostringstream out;
    out << std::setprecision(17) << "[";
    bool first = true;
    if (run) for (const auto& entry : run->GetPrimaryPhotonHistories()) {
        if (!first) out << ",";
        first = false;
        out << "{\"energyKeV\":" << entry.first << ",\"histories\":" << entry.second << "}";
    }
    out << "]";
    return out.str();
}

std::string Base64Encode(const unsigned char* data, size_t len) {
    static constexpr char kTable[] =
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    if (len == 0) return "";
    std::string out;
    out.resize(((len + 2) / 3) * 4);
    size_t j = 0;
    for (size_t i = 0; i < len; i += 3) {
        uint32_t a = data[i];
        uint32_t b = (i + 1 < len) ? data[i + 1] : 0;
        uint32_t c = (i + 2 < len) ? data[i + 2] : 0;
        uint32_t triple = (a << 16) | (b << 8) | c;
        out[j++] = kTable[(triple >> 18) & 0x3F];
        out[j++] = kTable[(triple >> 12) & 0x3F];
        out[j++] = (i + 1 < len) ? kTable[(triple >> 6) & 0x3F] : '=';
        out[j++] = (i + 2 < len) ? kTable[triple & 0x3F] : '=';
    }
    return out;
}
} // namespace

RunAction::RunAction(const SimConfig& config)
: G4UserRunAction(),
  fConfig(config)
{
}

G4Run* RunAction::GenerateRun()
{
    fConfig = g_ActiveSimConfig;
    return new Run(fConfig.nChannels, fConfig.maxEnergy_keV);
}

void RunAction::BeginOfRunAction(const G4Run* /*run*/)
{
    fConfig = g_ActiveSimConfig;
    if (IsMaster()) {
#ifdef GS_RUN_GEOMETRY_IDENTITY
        // Geant4 has initialized this run's master geometry before this callback.
        // Re-read the active source on every run, including reused worlds.
        fGeometryIdentity = CaptureGeometryIdentity(fConfig);
#endif
        fStartTime = std::chrono::steady_clock::now();
        g_SimulationStartTime = fStartTime;
        g_EventCounter.store(0);
        g_RecordedTrajectoryCount.store(0);
        g_RunCompleted.store(false, std::memory_order_relaxed);

        if (fConfig.emitProgress) {
            std::cout << "PROGRESS:0.0:0.00" << std::endl;
        }
    }
}

void RunAction::EndOfRunAction(const G4Run* run)
{
    fConfig = g_ActiveSimConfig;
    if (IsMaster()) {
        if (g_AbortRequested.load(std::memory_order_acquire)) {
            return;
        }
        g_RunCompleted.store(true, std::memory_order_release);

        auto now = std::chrono::steady_clock::now();
        double elapsed = std::chrono::duration<double>(now - fStartTime).count();

        if (fConfig.emitProgress) {
            std::cout << "PROGRESS:100.0:" << std::fixed << std::setprecision(2) << elapsed << std::endl;
        }

        const auto masterRun = static_cast<const Run*>(run);

        if (!fConfig.restorePrngAfterRun && !fConfig.saveEngineStatusPath.empty()) {
            G4Random::saveEngineStatus(fConfig.saveEngineStatusPath.c_str());
            WritePhysicsCheckpoint(fConfig.saveEngineStatusPath, fConfig.physics, fConfig.source.source_signature);
        }

        if (fConfig.streamOutput) {
            WriteStreamOutput(masterRun, elapsed);
        }

        if (!fConfig.outputPath.empty()) {
            WriteJsonOutput(masterRun, elapsed);
            std::cout << "COMPLETE:" << fConfig.outputPath << std::endl;
        }
    }
}

void RunAction::WriteStreamOutput(const Run* masterRun, double elapsedSeconds)
{
    double kevPerChannel = fConfig.maxEnergy_keV / static_cast<double>(fConfig.nChannels);
    long long totalEvents = fConfig.nEvents;
    long long scoredEvents = masterRun ? masterRun->GetScoredEvents() : 0;

    std::string detDesc = fConfig.detector.topology + " " + fConfig.detector.material + " (" +
                          std::to_string(fConfig.detector.radius_mm * 2.0) + "x" +
                          std::to_string(fConfig.detector.length_mm) + " mm)";

    if(fConfig.detector.shape=="rectangular") detDesc = "rectangular " + fConfig.detector.material + " (" + std::to_string(fConfig.detector.width_mm) + "x" + std::to_string(fConfig.detector.height_mm) + "x" + std::to_string(fConfig.detector.thickness_mm) + " mm)";
    std::ostringstream meta;
    meta << "{" << "\"physics\":{\"requested\":" << fConfig.physics.Json() << ",\"constructorDefaults\":" << dynamic_cast<const PhysicsList*>(G4RunManager::GetRunManager()->GetUserPhysicsList())->ConstructorDefaultsJson() << ",\"effective\":" << EffectivePhysicsJson() << "},"
         << "\"acquisitionClockVersion\":1,"
         << "\"foilGeometryVersion\":1,\"sourceModelVersion\":5,\"sourceSignature\":\"" << fConfig.source.source_signature << "\","
         << "\"primaryPhotonHistories\":" << PhotonHistoriesJson(masterRun) << ","
         << "\"decayPhotons\":" << DecayPhotonsJson(masterRun, fConfig.source.record_decay_photons) << ","
         << "\"timingPolicy\":\"" << fConfig.source.timing_policy << "\",\"transportPolicy\":\"full_transport\","
         << "\"coincidenceWindowSeconds\":" << std::setprecision(17) << fConfig.time_window_seconds << ","
         << "\"decayOwnershipPolicy\":\"" << (fConfig.source.timing_policy == "local_decay_block_v1" ? "root_and_electromagnetic_deexcitation_plus_po212_po214_v1" : "legacy_recursive_isomers_v1") << "\","
         << "\"timingDiagnostics\":" << (masterRun ? masterRun->Timing().Json() : "{}") << ","
         << "\"transportProfile\":" << (fConfig.profile_transport && masterRun ? masterRun->Profile().Json() : "null") << ","
         << "\"primaryNuclideHistories\":{";
    bool firstPrimary = true;
    if (masterRun) {
        for (const auto& item : masterRun->GetPrimaryHistories()) {
            if (!firstPrimary) meta << ",";
            firstPrimary = false;
            meta << "\"" << item.first << "\":" << item.second;
        }
    }
    meta << "},"
         << "\"totalEvents\":" << totalEvents << ","
         << "\"scoredEvents\":" << scoredEvents << ","
         << "\"elapsedSeconds\":" << std::fixed << std::setprecision(4) << elapsedSeconds << ","
         << "\"threads\":" << fConfig.nThreads << ","
         << "\"channels\":" << fConfig.nChannels << ","
         << "\"maxEnergy_keV\":" << std::fixed << std::setprecision(2) << fConfig.maxEnergy_keV << ","
         << "\"keVPerChannel\":" << std::fixed << std::setprecision(6) << kevPerChannel << ","
         << "\"source\":\"" << fConfig.source.isotope << "\","
         << "\"detector\":\"" << detDesc << "\","
         << "\"environment\":\"" << fConfig.environment.preset << "\","
         << "\"atmosphere\":\"" << fConfig.environment.atmosphere << "\"";
    if (masterRun && !masterRun->GetTrajectories().empty() && !fGeometryIdentity.empty())
        meta << ",\"geometryIdentity\":" << fGeometryIdentity;
    meta << "}";
    std::string metaStr = meta.str();

    std::vector<int64_t> raw64;
    if (masterRun) {
        const auto& raw = masterRun->GetRawCounts();
        raw64.assign(raw.begin(), raw.end());
    } else {
        raw64.assign(fConfig.nChannels, 0);
    }
    std::string rawB64 = Base64Encode(
        reinterpret_cast<const unsigned char*>(raw64.data()),
        raw64.size() * sizeof(int64_t));

    std::cout << "FRAME_SPECTRUM:" << metaStr.size() << "\n"
              << metaStr << "\n"
              << rawB64 << "\n";

    if (fConfig.source.record_pulses && masterRun) {
        auto pulses = masterRun->GetPulses();
        std::sort(pulses.begin(), pulses.end(), [](const auto& a, const auto& b) { return a.history < b.history; });
        std::vector<int32_t> flatPulses;
        flatPulses.reserve(pulses.size() * 2);
        for (const auto& p : pulses) {
            flatPulses.push_back(static_cast<int32_t>(p.history));
            flatPulses.push_back(static_cast<int32_t>(p.channel));
        }
        std::string pulsesB64 = flatPulses.empty()
            ? ""
            : Base64Encode(reinterpret_cast<const unsigned char*>(flatPulses.data()),
                           flatPulses.size() * sizeof(int32_t));
        std::cout << "FRAME_PULSES:" << pulses.size() << ":" << pulsesB64 << "\n";
    }

    if (fConfig.record_trajectories.enabled && masterRun) {
        auto trajectories = masterRun->GetTrajectories();
        std::sort(trajectories.begin(), trajectories.end(), [](const auto& a, const auto& b) {
            return a.event_id < b.event_id;
        });
        if (trajectories.size() > static_cast<size_t>(fConfig.record_trajectories.max_events)) {
            trajectories.resize(fConfig.record_trajectories.max_events);
        }

        std::ostringstream trajOut;
        trajOut << "[";
        for (size_t i = 0; i < trajectories.size(); ++i) {
            const auto& evt = trajectories[i];
            if (i > 0) trajOut << ",";
            trajOut << "{\"event_id\":" << evt.event_id
                    << ",\"total_edep_keV\":" << std::fixed << std::setprecision(3) << evt.total_edep_keV
                    << ",\"tracks\":[";
            for (size_t t = 0; t < evt.tracks.size(); ++t) {
                const auto& trk = evt.tracks[t];
                if (t > 0) trajOut << ",";
                trajOut << "{\"track_id\":" << trk.track_id
                        << ",\"parent_id\":" << trk.parent_id
                        << ",\"particle\":\"" << trk.particle << "\""
                        << ",\"charge\":" << trk.charge
                        << ",\"initial_energy_keV\":" << std::fixed << std::setprecision(3) << trk.initial_energy_keV
                        << ",\"steps\":[";
                for (size_t s = 0; s < trk.steps.size(); ++s) {
                    const auto& stp = trk.steps[s];
                    if (s > 0) trajOut << ",";
                    trajOut << "{\"x\":" << std::fixed << std::setprecision(6) << stp.x_mm
                            << ",\"y\":" << std::setprecision(6) << stp.y_mm
                            << ",\"z\":" << std::setprecision(6) << stp.z_mm
                            << ",\"edep_keV\":" << std::setprecision(3) << stp.edep_keV
                            << ",\"process\":\"" << stp.process << "\""
                            << ",\"volume\":\"" << stp.volume << "\"}";
                }
                trajOut << "]}";
            }
            trajOut << "]}";
        }
        trajOut << "]";
        std::string trajStr = trajOut.str();
        std::cout << "FRAME_TRAJECTORIES:" << trajStr.size() << "\n"
                  << trajStr << "\n";
    }

    if (!fConfig.restorePrngAfterRun) {
        std::ostringstream prngOss;
        G4Random::saveFullState(prngOss);
        std::string prngState = prngOss.str();
        std::string prngB64 = Base64Encode(
            reinterpret_cast<const unsigned char*>(prngState.data()),
            prngState.size());
        std::cout << "FRAME_PRNG:" << prngB64 << "\n";
    }

    std::cout << std::flush;
}

void RunAction::WriteJsonOutput(const Run* masterRun, double elapsedSeconds)
{
    std::ofstream out(fConfig.outputPath);
    if (!out.is_open()) {
        std::cerr << "[ERROR] Unable to open output file: " << fConfig.outputPath << std::endl;
        return;
    }

    double kevPerChannel = fConfig.maxEnergy_keV / static_cast<double>(fConfig.nChannels);
    long long totalEvents = fConfig.nEvents;
    long long scoredEvents = masterRun ? masterRun->GetScoredEvents() : 0;

    std::string detDesc = fConfig.detector.topology + " " + fConfig.detector.material + " (" + 
                          std::to_string(fConfig.detector.radius_mm * 2.0) + "x" + 
                          std::to_string(fConfig.detector.length_mm) + " mm)";

    if(fConfig.detector.shape=="rectangular") detDesc = "rectangular " + fConfig.detector.material + " (" + std::to_string(fConfig.detector.width_mm) + "x" + std::to_string(fConfig.detector.height_mm) + "x" + std::to_string(fConfig.detector.thickness_mm) + " mm)";
    out << "{\n";
    out << "  \"metadata\": {\n";
    out << "    \"physics\":{\"requested\":" << fConfig.physics.Json() << ",\"constructorDefaults\":" << dynamic_cast<const PhysicsList*>(G4RunManager::GetRunManager()->GetUserPhysicsList())->ConstructorDefaultsJson() << ",\"effective\":" << EffectivePhysicsJson() << "},\n";
    out << "    \"acquisitionClockVersion\": 1,\n";
    out << "    \"foilGeometryVersion\":1,\"sourceModelVersion\":5,\"sourceSignature\":\"" << fConfig.source.source_signature << "\",\n";
    out << "    \"primaryPhotonHistories\":" << PhotonHistoriesJson(masterRun) << ",\n";
    out << "    \"decayPhotons\":" << DecayPhotonsJson(masterRun, fConfig.source.record_decay_photons) << ",\n";
    out << "    \"timingPolicy\":\"" << fConfig.source.timing_policy << "\",\"transportPolicy\":\"full_transport\",\n";
    out << "    \"coincidenceWindowSeconds\":" << std::setprecision(17) << fConfig.time_window_seconds << ",\n";
    out << "    \"decayOwnershipPolicy\":\"" << (fConfig.source.timing_policy == "local_decay_block_v1" ? "root_and_electromagnetic_deexcitation_plus_po212_po214_v1" : "legacy_recursive_isomers_v1") << "\",\n";
    out << "    \"timingDiagnostics\":" << (masterRun ? masterRun->Timing().Json() : "{}") << ",\n";
    out << "    \"transportProfile\":" << (fConfig.profile_transport && masterRun ? masterRun->Profile().Json() : "null") << ",\n";
    out << "    \"primaryNuclideHistories\": {";
    bool firstPrimary = true;
    if (masterRun) for (const auto& item : masterRun->GetPrimaryHistories()) {
        if (!firstPrimary) out << ",";
        firstPrimary = false;
        out << "\"" << item.first << "\":" << item.second;
    }
    out << "},\n";
    out << "    \"totalEvents\": " << totalEvents << ",\n";
    out << "    \"scoredEvents\": " << scoredEvents << ",\n";
    out << "    \"elapsedSeconds\": " << std::fixed << std::setprecision(4) << elapsedSeconds << ",\n";
    out << "    \"threads\": " << fConfig.nThreads << ",\n";
    out << "    \"channels\": " << fConfig.nChannels << ",\n";
    out << "    \"maxEnergy_keV\": " << std::fixed << std::setprecision(2) << fConfig.maxEnergy_keV << ",\n";
    out << "    \"keVPerChannel\": " << std::fixed << std::setprecision(6) << kevPerChannel << ",\n";
    out << "    \"source\": \"" << fConfig.source.isotope << "\",\n";
    out << "    \"detector\": \"" << detDesc << "\",\n";
    out << "    \"environment\": \"" << fConfig.environment.preset << "\",\n";
    out << "    \"atmosphere\": \"" << fConfig.environment.atmosphere << "\"";
    if (masterRun && !masterRun->GetTrajectories().empty() && !fGeometryIdentity.empty())
        out << ",\n    \"geometryIdentity\":" << fGeometryIdentity;
    out << '\n';
    out << "  },\n";

    if (fConfig.source.record_pulses && masterRun) {
        auto pulses = masterRun->GetPulses();
        std::sort(pulses.begin(), pulses.end(), [](const auto& a, const auto& b) { return a.history < b.history; });
        out << "  \"pulses\": [";
        for (size_t i = 0; i < pulses.size(); ++i) {
            if (i) out << ",";
            out << "[" << pulses[i].history << "," << pulses[i].channel << "]";
        }
        out << "],\n";
    }

    // Write raw physical energy deposition counts
    out << "  \"edep_raw\": [";
    if (masterRun) {
        const auto& raw = masterRun->GetRawCounts();
        for (size_t i = 0; i < raw.size(); ++i) {
            out << raw[i];
            if (i + 1 < raw.size()) out << ", ";
        }
    }
    out << "],\n";

    // Empty smeared array (calculated in real time by C# GUI)
    out << "  \"edep_smeared\": [],\n";

    // Write recorded 3D particle trajectories
    out << "  \"trajectories\": [\n";
    if (masterRun) {
        auto trajectories = masterRun->GetTrajectories();
        std::sort(trajectories.begin(), trajectories.end(), [](const auto& a, const auto& b) {
            return a.event_id < b.event_id;
        });
        if (trajectories.size() > static_cast<size_t>(fConfig.record_trajectories.max_events)) {
            trajectories.resize(fConfig.record_trajectories.max_events);
        }

        for (size_t i = 0; i < trajectories.size(); ++i) {
            const auto& evt = trajectories[i];
            out << "    {\n";
            out << "      \"event_id\": " << evt.event_id << ",\n";
            out << "      \"total_edep_keV\": " << std::fixed << std::setprecision(3) << evt.total_edep_keV << ",\n";
            out << "      \"tracks\": [\n";
            for (size_t t = 0; t < evt.tracks.size(); ++t) {
                const auto& trk = evt.tracks[t];
                out << "        {\n";
                out << "          \"track_id\": " << trk.track_id << ",\n";
                out << "          \"parent_id\": " << trk.parent_id << ",\n";
                out << "          \"particle\": \"" << trk.particle << "\",\n";
                out << "          \"charge\": " << trk.charge << ",\n";
                out << "          \"initial_energy_keV\": " << std::fixed << std::setprecision(3) << trk.initial_energy_keV << ",\n";
                out << "          \"steps\": [\n";
                for (size_t s = 0; s < trk.steps.size(); ++s) {
                    const auto& stp = trk.steps[s];
                    out << "            {\"x\":" << std::fixed << std::setprecision(6) << stp.x_mm
                        << ",\"y\":" << std::setprecision(6) << stp.y_mm
                        << ",\"z\":" << std::setprecision(6) << stp.z_mm
                        << ",\"edep_keV\":" << std::setprecision(3) << stp.edep_keV
                        << ",\"process\":\"" << stp.process << "\""
                        << ",\"volume\":\"" << stp.volume << "\"}";
                    if (s + 1 < trk.steps.size()) out << ",";
                    out << "\n";
                }
                out << "          ]\n";
                out << "        }";
                if (t + 1 < evt.tracks.size()) out << ",";
                out << "\n";
            }
            out << "      ]\n";
            out << "    }";
            if (i + 1 < trajectories.size()) out << ",";
            out << "\n";
        }
    }
    out << "  ]\n";
    out << "}\n";

    out.close();
}
