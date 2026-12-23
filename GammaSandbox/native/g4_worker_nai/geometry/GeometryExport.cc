#include "WorldDescriptor.hh"
#include "GeometryMesh.hh"

#include "G4BooleanSolid.hh"
#include "G4GeometryManager.hh"
#include "G4LogicalVolumeStore.hh"
#include "G4PhysicalVolumeStore.hh"
#include "G4Polyhedron.hh"
#include "G4SolidStore.hh"
#include "G4StateManager.hh"
#include "G4VExceptionHandler.hh"
#include "G4Version.hh"

#include <cmath>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <set>
#include <stdexcept>
#include <unordered_map>

namespace gs::geometry {
namespace {
namespace fs = std::filesystem;
constexpr size_t MaxRequestBytes = 1024 * 1024;
constexpr size_t MaxManifestBytes = 32 * 1024 * 1024;

void Require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}
bool SafeToken(const std::string& value, size_t max) {
    return !value.empty() && value.size() <= max && value.find_first_not_of(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_") == std::string::npos;
}
void OnlyFields(const Json& value, const std::set<std::string>& allowed) {
    Require(value.is_object(), "Expected JSON object");
    for (const auto& [key, unused] : value.obj_val)
        if (allowed.count(key) == 0) throw std::runtime_error("Unsupported request field: " + key);
}

Json ReadRequest(const fs::path& path) {
    Require(fs::is_regular_file(path), "Request must be a regular file");
    std::ifstream input(path, std::ios::binary);
    std::string bytes(MaxRequestBytes + 1, '\0');
    input.read(bytes.data(), bytes.size());
    Require(input.eof() && !input.bad(), "Could not read request or byte limit exceeded");
    bytes.resize(static_cast<size_t>(input.gcount()));
    const auto root = Decode(bytes);
    OnlyFields(root, {"schemaVersion", "canonicalSchemaVersion", "requestId", "requestDigest", "tessellation", "geometry"});
    Require(root["schemaVersion"].get_double() == 1 && root["canonicalSchemaVersion"].get_double() == 1,
            "Unsupported request version");
    Require(SafeToken(root["requestId"].get_string(), 128), "Invalid request ID");
    const auto digest = root["requestDigest"].get_string();
    Require(digest.size() == 64 && digest.find_first_not_of("0123456789ABCDEF") == std::string::npos,
            "Invalid Stage 01 request digest");

    const auto& geometry = root["geometry"];
    OnlyFields(geometry, {"detector", "source", "environment", "custom_materials"});
    Require(geometry["detector"].is_object() && geometry["environment"].is_object() &&
            geometry["custom_materials"].is_array(), "Missing geometry inputs");
    OnlyFields(geometry["source"], {"geometry", "in_well", "disk_radius_mm", "standoff_distance_mm",
        "x_mm", "y_mm", "z_mm", "theta_deg", "phi_deg", "matrix", "encapsulation", "vial", "marinelli"});
    const auto kind = geometry["source"]["geometry"].get_string();
    Require(kind == "point_disk" || kind == "cylinder_vial" || kind == "marinelli", "Unsupported source geometry");
    const auto& tessellation = root["tessellation"];
    OnlyFields(tessellation, {"rotationSteps", "includeBoundaryEdges", "chordToleranceMm", "profileName"});
    const auto steps = tessellation["rotationSteps"].get_double();
    Require(steps >= 8 && steps <= 192 && std::floor(steps) == steps &&
            tessellation["includeBoundaryEdges"].type == json::Type::Boolean &&
            tessellation["chordToleranceMm"].get_double() > 0 &&
            SafeToken(tessellation["profileName"].get_string(), 64), "Invalid or unsupported tessellation policy");
    return root;
}

class ExceptionHandler final : public G4VExceptionHandler {
public:
    G4bool Notify(const char* origin, const char* code, G4ExceptionSeverity severity, const char* message) override {
        std::string context = std::string(origin) + " [" + code + "]: " + message;
        if (severity != JustWarning) throw std::runtime_error(context);
        warnings.arr_val.push_back(Object({{"code", String(code)}, {"message", String(std::move(context))}}));
        return false;
    }
    Json warnings = Array();
};

struct GeometryLifetime {
    ~GeometryLifetime() {
        G4GeometryManager::GetInstance()->OpenGeometry();
        G4PhysicalVolumeStore::GetInstance()->Clean();
        G4LogicalVolumeStore::GetInstance()->Clean();
        G4SolidStore::GetInstance()->Clean();
    }
};

MeshData ExtractMesh(const G4VSolid& solid, bool edges, int& actualSteps) {
    const auto requestedSteps = actualSteps;
    auto mesh = CopyMesh(solid.GetPolyhedron(), edges);
    if (mesh.failure != "nullPolyhedron" || !dynamic_cast<const G4BooleanSolid*>(&solid)) return mesh;

    // Geant4's Boolean polyhedron processor can fail at particular azimuth
    // subdivisions. Try a few finer subdivisions of the exact same solids.
    struct RestoreSteps {
        int requested;
        ~RestoreSteps() { G4Polyhedron::SetNumberOfRotationSteps(requested); }
    } restore{requestedSteps};
    for (const auto increment : {1, 2, 4, 8, 16}) {
        const auto finerSteps = requestedSteps + increment;
        G4Polyhedron::SetNumberOfRotationSteps(finerSteps);
        auto finer = CopyMesh(solid.GetPolyhedron(), edges);
        if (finer.failure.empty()) {
            actualSteps = finerSteps;
            return finer;
        }
    }
    return mesh;
}

void Export(const fs::path& input, const fs::path& output) {
    const auto request = ReadRequest(input);
    SimConfig config;
    std::string error;
    if (!config.LoadFromJsonValue(request["geometry"], &error, false))
        throw std::runtime_error("Invalid geometry config: " + error);
    Require(fs::create_directory(output), "Output directory must be new and have an existing parent");

    // The worker's optional audit uses stochastic overlap and volume queries.
    // Keep it outside the exporter even if inherited from the caller.
#ifdef _WIN32
    _putenv_s("GS_GEOMETRY_AUDIT", "");
#else
    unsetenv("GS_GEOMETRY_AUDIT");
#endif
    ExceptionHandler handler;
    DetectorConstruction detector(config.detector, config.source, config.environment, config.custom_materials);
    GeometryLifetime lifetime;
    auto* world = detector.Construct();
    Require(world != nullptr, "No world returned by detector construction");
    auto descriptor = DescribeWorld(*world, detector, config.source);
    auto& placements = descriptor.physical.obj_val.at("placements").arr_val;

    const auto& tessellation = request["tessellation"];
    const auto requestedSteps = tessellation["rotationSteps"].get_int();
    G4Polyhedron::SetNumberOfRotationSteps(requestedSteps);
    const bool edges = tessellation["includeBoundaryEdges"].get_bool();
    std::ofstream binary(output / "meshes.bin.part", std::ios::binary);
    binary.exceptions(std::ios::failbit | std::ios::badbit);
    uint64_t bytes = 0;
    auto meshes = Array();
    auto warnings = std::move(descriptor.warnings);
    bool meshesComplete = true;
    std::unordered_map<const G4VSolid*, Json> copied;
    std::map<std::string, Json> sameShapes;
    std::map<std::string, Json> partIndex;
    for (size_t i = 0; i < placements.size(); ++i) {
        auto& fields = placements[i].obj_val;
        auto [entry, added] = copied.try_emplace(descriptor.solids[i]);
        if (added) {
            const auto shape = placements[i]["analyticComplete"].bool_val ? Encode(placements[i]["shape"]) : std::string{};
            const auto known = sameShapes.find(shape);
            if (known != sameShapes.end()) {
                entry->second = known->second;
            } else {
                auto actualSteps = requestedSteps;
                auto mesh = ExtractMesh(*descriptor.solids[i], edges, actualSteps);
                if (mesh.failure.empty()) {
                    auto record = WriteMesh(binary, bytes, mesh);
                    const auto id = Number(static_cast<double>(meshes.arr_val.size()));
                    record.obj_val.emplace("id", id);
                    record.obj_val.emplace("rotationSteps", Number(actualSteps));
                    meshes.arr_val.push_back(std::move(record));
                    entry->second = Object({{"meshId", id}, {"meshStatus", String("complete")},
                        {"meshRotationSteps", Number(actualSteps)},
                        {"degenerateTrianglesSkipped", Number(mesh.skippedDegenerates)}});
                    if (!shape.empty()) sameShapes.emplace(shape, entry->second);
                } else {
                    entry->second = Object({{"meshId", Json{}}, {"meshStatus", String("unavailable")},
                        {"meshReason", String(mesh.failure)}});
                }
            }
        }
        fields.insert(entry->second.obj_val.begin(), entry->second.obj_val.end());
        const bool meshComplete = placements[i]["meshStatus"].get_string() == "complete";
        const auto partId = placements[i]["semanticPartId"].get_string();
        auto [part, first] = partIndex.try_emplace(partId);
        if (first) part->second = Object({{"id", String(partId)}, {"placementIds", Array()},
            {"analyticComplete", Boolean(true)}, {"meshComplete", Boolean(true)}});
        auto& partFields = part->second.obj_val;
        partFields.at("placementIds").arr_val.push_back(placements[i]["id"]);
        if (!placements[i]["analyticComplete"].bool_val) partFields.at("analyticComplete") = Boolean(false);
        if (!meshComplete) {
            partFields.at("meshComplete") = Boolean(false);
            meshesComplete = false;
            warnings.arr_val.push_back(Object({{"placementId", placements[i]["id"]}, {"code", String("meshUnavailable")},
                {"message", placements[i]["meshReason"]}}));
        }
        if (placements[i]["degenerateTrianglesSkipped"].get_double() > 0) {
            warnings.arr_val.push_back(Object({{"placementId", placements[i]["id"]}, {"code", String("degenerateTrianglesSkipped")},
                {"count", placements[i]["degenerateTrianglesSkipped"]}}));
        }
        const auto actualSteps = placements[i]["meshRotationSteps"].get_int();
        if (actualSteps > requestedSteps) {
            warnings.arr_val.push_back(Object({{"placementId", placements[i]["id"]}, {"code", String("booleanMeshRetessellated")},
                {"rotationSteps", Number(actualSteps)}}));
        }
    }
    binary.close();
    auto parts = Array();
    for (auto& entry : partIndex) parts.arr_val.push_back(std::move(entry.second));
    for (auto& warning : handler.warnings.arr_val) warnings.arr_val.push_back(std::move(warning));
    auto envelope = Object({{"schemaVersion", Number(1)}, {"canonicalSchemaVersion", Number(1)},
        {"exporterVersion", String("1")}, {"geometryBuild", String(GeometryBuild())}, {"toolkitVersion", String(G4Version)},
        {"requestId", request["requestId"]}, {"requestDigest", request["requestDigest"]},
        {"nativeInputDigest", String(Sha256(Encode(request["geometry"])))},
        {"descriptorVersion", Number(DescriptorVersion)}, {"physicalDigest", String(descriptor.fingerprint)},
        {"physicalCoverage", descriptor.physical["coverage"]},
        {"coverage", String(descriptor.complete && meshesComplete ? "complete" : "partial")},
        {"lengthUnit", String("mm")}, {"angleUnit", String("rad")}, {"axes", String("rightHandedXYZ_ZUp")},
        {"transformConvention", String("columnVector_localToParent_RpPlusT_rowMajorStorage")},
        {"boundsMm", placements.front()["worldBoundsMm"]}, {"tessellation", tessellation},
        {"placementCount", Number(static_cast<double>(placements.size()))},
        {"meshCount", Number(static_cast<double>(meshes.arr_val.size()))},
        {"binary", Object({{"file", String("meshes.bin")}, {"byteOrder", String("little")},
            {"byteLength", Number(static_cast<double>(bytes))}})},
        {"meshes", std::move(meshes)}, {"descriptor", std::move(descriptor.physical)},
        {"parts", std::move(parts)}, {"warnings", std::move(warnings)}});
    const auto manifest = Encode(envelope);
    Require(manifest.size() <= MaxManifestBytes, "Manifest byte limit exceeded");
    std::ofstream file(output / "manifest.json.part", std::ios::binary);
    file.exceptions(std::ios::failbit | std::ios::badbit);
    file.write(manifest.data(), manifest.size());
    file.close();
    fs::rename(output / "meshes.bin.part", output / "meshes.bin");
    fs::rename(output / "manifest.json.part", output / "manifest.json");
}
}
}

#ifdef _WIN32
int wmain(int argc, wchar_t* argv[]) {
#else
int main(int argc, char* argv[]) {
#endif
    try {
        if (argc != 3) throw std::runtime_error("Usage: g4_geometry_export REQUEST.json NEW_OUTPUT_DIRECTORY");
        gs::geometry::Export(argv[1], argv[2]);
        return 0;
    } catch (const std::exception& error) {
        std::cerr << gs::geometry::Encode(gs::geometry::Object({
            {"code", gs::geometry::String("exportFailed")}, {"message", gs::geometry::String(error.what())}})) << '\n';
        return 1;
    }
}
