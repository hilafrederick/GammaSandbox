#pragma once
#include "DetectorConstruction.hh"
#include "SceneJson.hh"

class G4VSolid;

namespace gs::geometry {
inline constexpr int DescriptorVersion = 1;
inline constexpr size_t MaxPlacements = 4096;
inline constexpr size_t MaxDepth = 64;

struct WorldDescriptor {
    Json physical;
    Json warnings;
    std::string fingerprint;
    bool complete;
    // Borrowed from the world, ordered with physical["placements"]. Used only by the one-shot mesher.
    std::vector<const G4VSolid*> solids;
};

// Reads the live world and current source settings. Does not construct, sample, mesh, or mutate it.
WorldDescriptor DescribeWorld(const G4VPhysicalVolume& world, const DetectorConstruction& detector,
                              const SourceConfig& source);
std::string PhysicalFingerprint(const Json& physical);
const char* GeometryBuild();
}
