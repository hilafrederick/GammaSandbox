#include "GeometryMesh.hh"
#include "G4Polyhedron.hh"
#include "G4SystemOfUnits.hh"
#include "G4ThreeVector.hh"

#include <array>
#include <cmath>
#include <cstring>
#include <limits>
#include <map>
#include <stdexcept>

namespace gs::geometry {
namespace {
constexpr int MaxPolyhedronVertices = 500000;
constexpr int MaxFacets = 250000;

MeshData Failed(const char* reason) {
    MeshData mesh;
    mesh.failure = reason;
    return mesh;
}

bool Finite(const G4ThreeVector& v) {
    return std::isfinite(v.x()) && std::isfinite(v.y()) && std::isfinite(v.z());
}
G4ThreeVector Normal(const std::array<G4ThreeVector, 4>& points, const std::array<int, 3>& triangle) {
    const auto& a = points[triangle[0]];
    return (points[triangle[1]] - a).cross(points[triangle[2]] - a);
}
void Write32(std::ostream& out, uint32_t value) {
    const char bytes[]{static_cast<char>(value), static_cast<char>(value >> 8),
                       static_cast<char>(value >> 16), static_cast<char>(value >> 24)};
    out.write(bytes, sizeof(bytes));
}
Json Span(uint64_t& offset, uint64_t count, uint64_t stride, const char* format) {
    if (offset > MaxMeshBytes || count > (MaxMeshBytes - offset) / stride)
        throw std::runtime_error("Mesh package byte limit exceeded");
    const auto bytes = count * stride;
    auto span = Object({{"offsetBytes", Number(static_cast<double>(offset))}, {"count", Number(static_cast<double>(count))},
        {"strideBytes", Number(static_cast<double>(stride))}, {"byteLength", Number(static_cast<double>(bytes))},
        {"format", String(format)}});
    offset += bytes;
    return span;
}
}

MeshData CopyMesh(const G4Polyhedron* polyhedron, bool boundaryEdges) {
    if (!polyhedron) return Failed("nullPolyhedron");
    const int count = polyhedron->GetNoVertices();
    const int facets = polyhedron->GetNoFacets();
    if (count == 0 || facets == 0) return Failed("emptyPolyhedron");
    if (count < 0 || count > MaxPolyhedronVertices || facets < 0 || facets > MaxFacets)
        return Failed("polyhedronLimitExceeded");

    MeshData mesh;
    std::map<std::array<float, 6>, uint32_t> vertices;
    for (int facet = 1; facet <= facets; ++facet) {
        int size = 0, nodes[4]{}, flags[4]{};
        polyhedron->GetFacet(facet, size, nodes, flags);
        if (size != 3 && size != 4) return Failed("invalidFacetSize");
        std::array<G4ThreeVector, 4> points;
        for (int i = 0; i < size; ++i) {
            if (nodes[i] < 1 || nodes[i] > count) return Failed("invalidFacetIndex");
            const auto p = polyhedron->GetVertex(nodes[i]);
            points[i].set(p.x()/mm, p.y()/mm, p.z()/mm);
            if (!Finite(points[i])) return Failed("nonFiniteVertex");
        }

        // Geant4 numbers facets and vertices from one. Flags belong to each outgoing
        // facet edge. Negative flags mean a smooth or hidden edge.
        constexpr std::array<std::array<int, 3>, 2> first{{{0, 1, 2}, {0, 2, 3}}};
        constexpr std::array<std::array<int, 3>, 2> second{{{0, 1, 3}, {1, 2, 3}}};
        auto split = first;
        if (size == 4 && Normal(points, first[0]).dot(Normal(points, first[1])) < 0) split = second;
        if (size == 4 && Normal(points, split[0]).dot(Normal(points, split[1])) < 0)
            return Failed("inconsistentQuadWinding");

        G4Point3D unused[4];
        G4Normal3D normals[4];
        polyhedron->GetFacet(facet, size, unused, nullptr, normals);
        for (int i = 0; i < size - 2; ++i) {
            const auto& triangle = split[i];
            const auto faceNormal = Normal(points, triangle);
            if (!Finite(faceNormal)) return Failed("invalidTriangle");
            if (faceNormal.mag2() <= 1e-36) {
                ++mesh.skippedDegenerates;
                continue;
            }

            uint8_t edgeMask = 0;
            std::array<G4ThreeVector, 3> encodedPoints;
            for (int k = 0; k < 3; ++k) {
                const auto j = triangle[k];
                const auto& p = points[j];
                auto n = G4ThreeVector(normals[j].x(), normals[j].y(), normals[j].z());
                if (!Finite(n) || n.mag2() < 0.5 || n.dot(faceNormal) <= 0) n = faceNormal.unit();
                std::array<float, 6> vertex{
                    static_cast<float>(p.x()), static_cast<float>(p.y()), static_cast<float>(p.z()),
                    static_cast<float>(n.x()), static_cast<float>(n.y()), static_cast<float>(n.z())};
                for (const auto component : vertex)
                    if (!std::isfinite(component)) return Failed("vertexOutsideFloatRange");
                encodedPoints[k].set(vertex[0], vertex[1], vertex[2]);
                auto [it, added] = vertices.emplace(vertex, static_cast<uint32_t>(vertices.size()));
                if (added) mesh.vertices.insert(mesh.vertices.end(), vertex.begin(), vertex.end());
                mesh.indices.push_back(it->second);

                const auto next = triangle[(k+1)%3];
                if (boundaryEdges && (j+1)%size == next && flags[j] > 0)
                    edgeMask |= static_cast<uint8_t>(1u << k);
            }
            if (Normal({encodedPoints[0], encodedPoints[1], encodedPoints[2], {}}, {0, 1, 2}).dot(faceNormal) <= 0)
                return Failed("floatTriangleCollapsedOrReversed");
            mesh.edgeMasks.push_back(edgeMask);
        }
    }
    if (mesh.indices.empty()) return Failed("noValidTriangles");
    return mesh;
}

Json WriteMesh(std::ostream& output, uint64_t& offset, const MeshData& mesh) {
    static_assert(sizeof(float) == 4 && std::numeric_limits<float>::is_iec559);
    // Store aligned vertex/index ranges as a convenience for mmap consumers.
    const auto padding = (4 - offset % 4) % 4;
    if (padding > MaxMeshBytes - offset) throw std::runtime_error("Mesh package byte limit exceeded");
    offset += padding;
    auto vertices = Span(offset, mesh.vertices.size()/6, 24, "float32x3PositionMm_float32x3Normal");
    auto indices = Span(offset, mesh.indices.size()/3, 12, "uint32x3Triangle");
    auto edges = Span(offset, mesh.edgeMasks.size(), 1, "uint8TriangleEdgeMask");
    for (uint64_t i = 0; i < padding; ++i) output.put(0);
    for (float value : mesh.vertices) {
        uint32_t bits;
        std::memcpy(&bits, &value, sizeof(bits));
        Write32(output, bits);
    }
    for (auto index : mesh.indices) Write32(output, index);
    output.write(reinterpret_cast<const char*>(mesh.edgeMasks.data()), mesh.edgeMasks.size());
    return Object({{"vertices", std::move(vertices)}, {"triangles", std::move(indices)}, {"edges", std::move(edges)},
                   {"degenerateTrianglesSkipped", Number(mesh.skippedDegenerates)}});
}
}
