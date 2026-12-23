#pragma once
#include "SceneJson.hh"
#include <cstdint>
#include <ostream>
#include <vector>

class G4Polyhedron;

namespace gs::geometry {
inline constexpr uint64_t MaxMeshBytes = 64 * 1024 * 1024;
struct MeshData {
    // Interleaved position (mm) and normal. A position can have multiple hard-edge normals.
    std::vector<float> vertices;
    std::vector<uint32_t> indices;
    std::vector<uint8_t> edgeMasks;
    std::string failure;
    unsigned skippedDegenerates = 0;
};

MeshData CopyMesh(const G4Polyhedron* polyhedron, bool boundaryEdges = true);
Json WriteMesh(std::ostream& output, uint64_t& offset, const MeshData& mesh);
}
