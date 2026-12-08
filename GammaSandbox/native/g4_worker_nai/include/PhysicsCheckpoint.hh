#pragma once
#include "PhysicsConfig.hh"
#include "PhysicsReport.hh"
#include <fstream>

inline void ValidatePhysicsCheckpoint(const std::string& path, const PhysicsConfig& physics, const std::string& sourceSignature = "") {
    std::ifstream state(path);
    if (!state.good()) return; // Retain the existing missing-file seed fallback.
    std::ifstream metadata(path + ".physics.json");
    if (!metadata.good()) throw std::invalid_argument("Random-engine checkpoint has no physics provenance; start a new acquisition");
    std::ostringstream contents; contents << metadata.rdbuf();
    auto root = json::Parser::parse(contents.str());
    if (!root.has("requested") || !root.has("effective")) throw std::invalid_argument("Invalid checkpoint physics provenance");
    const auto& req = root["requested"];
    const auto& eff = root["effective"];
    if (!req.is_object() || !eff.is_object()) throw std::invalid_argument("Invalid checkpoint physics provenance");
    bool hasRequestedCorr = req.has("correlatedGamma") && !req["correlatedGamma"].is_null();
    bool hasEffectiveCorr = eff.has("correlatedGamma") && !eff["correlatedGamma"].is_null();
    PhysicsConfig stored; stored.Load(req);
    if (!hasRequestedCorr) stored.correlatedGamma = false;
    if (eff["geant4Version"].get_string() != G4Version)
        throw std::invalid_argument("Random-engine checkpoint physics or Geant4 version is incompatible; start a new acquisition");
    if (!hasRequestedCorr || !hasEffectiveCorr)
        throw std::invalid_argument("Random-engine checkpoint predates correlatedGamma provenance (recorded under legacy default false); start a new acquisition");
    if (eff["correlatedGamma"].type != json::Type::Boolean || eff["correlatedGamma"].bool_val != stored.correlatedGamma)
        throw std::invalid_argument("Random-engine checkpoint effective correlatedGamma provenance is incompatible; start a new acquisition");
    if (stored != physics)
        throw std::invalid_argument("Random-engine checkpoint physics or Geant4 version is incompatible; start a new acquisition");
    std::ifstream sourceFile(path + ".source.json");
    if (sourceFile.good()) {
        std::ostringstream sourceContents; sourceContents << sourceFile.rdbuf();
        if (json::Parser::parse(sourceContents.str()).get_string() != sourceSignature)
            throw std::invalid_argument("Checkpoint source/timing model differs; start a new acquisition");
    } else if (!sourceSignature.empty()) {
        throw std::invalid_argument("Checkpoint has no source provenance; start a new acquisition");
    }
}

inline void WritePhysicsCheckpoint(const std::string& path, const PhysicsConfig& physics, const std::string& sourceSignature = "") {
    std::ofstream out(path + ".physics.json");
    if (!out.good()) throw std::runtime_error("Cannot write checkpoint physics provenance");
    out << "{\"requested\":" << physics.Json() << ",\"effective\":" << EffectivePhysicsJson() << "}";
    std::ofstream sourceFile(path + ".source.json");
    if (!sourceFile.good()) throw std::runtime_error("Cannot write checkpoint source provenance");
    sourceFile << "\"" << sourceSignature << "\"";
}
