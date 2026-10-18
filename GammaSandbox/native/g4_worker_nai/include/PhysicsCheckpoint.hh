#pragma once
#include "PhysicsConfig.hh"
#include "PhysicsReport.hh"
#include <fstream>

inline void ValidatePhysicsCheckpoint(const std::string& path, const PhysicsConfig& physics) {
    std::ifstream state(path);
    if (!state.good()) return; // Retain the existing missing-file seed fallback.
    std::ifstream metadata(path + ".physics.json");
    if (!metadata.good()) throw std::invalid_argument("Random-engine checkpoint has no physics provenance; start a new acquisition");
    std::ostringstream contents; contents << metadata.rdbuf();
    auto root = json::Parser::parse(contents.str());
    if (!root.has("requested") || !root.has("effective")) throw std::invalid_argument("Invalid checkpoint physics provenance");
    PhysicsConfig stored; stored.Load(root["requested"]);
    if (stored != physics || root["effective"]["geant4Version"].get_string() != G4Version)
        throw std::invalid_argument("Random-engine checkpoint physics or Geant4 version is incompatible; start a new acquisition");
}

inline void WritePhysicsCheckpoint(const std::string& path, const PhysicsConfig& physics) {
    std::ofstream out(path + ".physics.json");
    if (!out.good()) throw std::runtime_error("Cannot write checkpoint physics provenance");
    out << "{\"requested\":" << physics.Json() << ",\"effective\":" << EffectivePhysicsJson() << "}";
}
