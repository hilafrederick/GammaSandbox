#include "RunAction.hh"
#include "Run.hh"
#include "G4Run.hh"

#include <fstream>
#include <iostream>
#include <iomanip>
#include <atomic>
#include <chrono>
#include <algorithm>

std::atomic<long long> g_EventCounter{0};
std::chrono::steady_clock::time_point g_SimulationStartTime;
extern std::atomic<int> g_RecordedTrajectoryCount;

RunAction::RunAction(const SimConfig& config)
: G4UserRunAction(),
  fConfig(config)
{
}

G4Run* RunAction::GenerateRun()
{
    return new Run(fConfig.nChannels, fConfig.maxEnergy_keV);
}

void RunAction::BeginOfRunAction(const G4Run* /*run*/)
{
    if (IsMaster()) {
        fStartTime = std::chrono::steady_clock::now();
        g_SimulationStartTime = fStartTime;
        g_EventCounter.store(0);
        g_RecordedTrajectoryCount.store(0);

        if (fConfig.emitProgress) {
            std::cout << "PROGRESS:0.0:0.00" << std::endl;
        }
    }
}

void RunAction::EndOfRunAction(const G4Run* run)
{
    if (IsMaster()) {
        auto now = std::chrono::steady_clock::now();
        double elapsed = std::chrono::duration<double>(now - fStartTime).count();

        if (fConfig.emitProgress) {
            std::cout << "PROGRESS:100.0:" << std::fixed << std::setprecision(2) << elapsed << std::endl;
        }

        const auto masterRun = static_cast<const Run*>(run);
        WriteJsonOutput(masterRun, elapsed);

        std::cout << "COMPLETE:" << fConfig.outputPath << std::endl;
    }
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

    out << "{\n";
    out << "  \"metadata\": {\n";
    out << "    \"acquisitionClockVersion\": 1,\n";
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
    out << "    \"atmosphere\": \"" << fConfig.environment.atmosphere << "\"\n";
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
                    out << "            {\"x\":" << std::fixed << std::setprecision(2) << stp.x_mm
                        << ",\"y\":" << std::setprecision(2) << stp.y_mm
                        << ",\"z\":" << std::setprecision(2) << stp.z_mm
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
