#pragma once

#include "G4UserRunAction.hh"
#include "SimConfig.hh"
#include <chrono>

class Run;

class RunAction : public G4UserRunAction {
public:
    explicit RunAction(const SimConfig& config);
    ~RunAction() override = default;

    G4Run* GenerateRun() override;
    void BeginOfRunAction(const G4Run* run) override;
    void EndOfRunAction(const G4Run* run) override;

private:
    void WriteJsonOutput(const Run* masterRun, double elapsedSeconds);
    void WriteStreamOutput(const Run* masterRun, double elapsedSeconds);

    SimConfig fConfig;
    std::string fGeometryIdentity;
    std::chrono::steady_clock::time_point fStartTime;
};
