#include "WorldDescriptor.hh"
#include "GeometryMesh.hh"
#include "G4Box.hh"
#include "G4GeometryManager.hh"
#include "G4LogicalVolume.hh"
#include "G4LogicalVolumeStore.hh"
#include "G4Material.hh"
#include "G4Navigator.hh"
#include "G4Orb.hh"
#include "G4PVPlacement.hh"
#include "G4PVReplica.hh"
#include "G4PhysicalVolumeStore.hh"
#include "G4Polyhedron.hh"
#include "G4SolidStore.hh"
#include "G4SystemOfUnits.hh"
#include "G4Tubs.hh"
#include "Randomize.hh"

#include <cmath>
#include <iomanip>
#include <iostream>
#include <stdexcept>

using namespace gs::geometry;

namespace {
void Require(bool ok, const char* message) { if (!ok) throw std::runtime_error(message); }
void Near(double actual, double expected, double tolerance = 1e-6) {
    if (!std::isfinite(actual) || std::abs(actual - expected) > tolerance)
        throw std::runtime_error("Landmark mismatch: " + std::to_string(actual) + " versus " + std::to_string(expected));
}
void Near(const Json& location, const G4ThreeVector& p) {
    Near(location[0].get_double(), p.x()/mm);
    Near(location[1].get_double(), p.y()/mm);
    Near(location[2].get_double(), p.z()/mm);
}
const Json& Find(const WorldDescriptor& descriptor, const char* name) {
    for (const auto& p : descriptor.physical["placements"].arr_val)
        if (p["name"].str_val == name) return p;
    throw std::runtime_error("Missing named placement: " + std::string(name));
}
const G4VSolid& Solid(const WorldDescriptor& descriptor, const char* name) {
    const auto* placement = &Find(descriptor, name);
    const auto index = placement - descriptor.physical["placements"].arr_val.data();
    return *descriptor.solids.at(index);
}
void Owner(G4Navigator& navigator, const G4ThreeVector& point, const char* expected) {
    auto* volume = navigator.LocateGlobalPointAndSetup(point, nullptr, false);
    if (!volume || volume->GetName() != expected)
        throw std::runtime_error("Expected " + std::string(expected) + ", got " +
                                 (volume ? std::string(volume->GetName()) : "outside world"));
}
struct Fixture {
    explicit Fixture(const SimConfig& c)
        : detector(c.detector, c.source, c.environment, c.custom_materials), world(detector.Construct()) {}
    ~Fixture() {
        G4GeometryManager::GetInstance()->OpenGeometry();
        G4PhysicalVolumeStore::GetInstance()->Clean();
        G4LogicalVolumeStore::GetInstance()->Clean();
        G4SolidStore::GetInstance()->Clean();
    }
    DetectorConstruction detector;
    G4VPhysicalVolume* world;
    WorldDescriptor Describe() const { return DescribeWorld(*world, detector, detector.GetSourceConfig()); }
};

void Vial(const char* path, int steps) {
    SimConfig config;
    Require(config.LoadFromJson(path), "Audit fixture failed to load");
    Fixture f(config);
    const auto engineBefore = G4Random::getTheEngine()->put();
    const auto descriptor = f.Describe();
    Require(engineBefore == G4Random::getTheEngine()->put(), "Descriptor modified random state");
    Require(descriptor.complete, "Vial descriptor is incomplete");
    const auto& matrix = Find(descriptor, "VialMatrix_Phys");
    Near(matrix["shape"]["heightMm"].get_double(), 0.7);
    Near(matrix["shape"]["outerRadiusMm"].get_double(), 10);
    Near(matrix["worldTransform"]["translationMm"], {0, 50, 50.75});
    Near(descriptor.physical["emissionRegions"][0]["heightMm"].get_double(), 0.7);
    Near(descriptor.physical["emissionRegions"][0]["centerMm"], {0, 50, 50.75});
    G4Navigator navigator;
    navigator.SetWorldVolume(f.world);
    Owner(navigator, {0, 50, 50.4 + 0.65}, "VialMatrix_Phys");
    Owner(navigator, {0, 50, 50.4 + 0.85}, "VialOuter_Phys");
    Require(Solid(descriptor, "VialMatrix_Phys").Inside({0, 0, 0.85 - 0.35}) == kOutside, "0.85 mm is inside matrix");

    const auto& crystal = Find(descriptor, "Crystal_Phys");
    Near(crystal["worldBoundsMm"]["min"][1].get_double(), 11.9);
    Near(crystal["worldBoundsMm"]["max"][1].get_double(), 88.1);
    const auto& crystalSolid = Solid(descriptor, "Crystal_Phys");
    Require(crystalSolid.Inside({0, -50, 0}) == kOutside, "World Y=0 should miss the crystal");
    const auto chordHalf = std::sqrt(38.1*38.1 - 25*25);
    Near(crystalSolid.DistanceToOut({0, -25, 0}, {1, 0, 0}), chordHalf);
    Near(crystalSolid.DistanceToOut({0, 0, 0}, {1, 0, 0}), 38.1);

    G4Polyhedron::SetNumberOfRotationSteps(steps);
    const auto mesh = CopyMesh(crystalSolid.GetPolyhedron());
    Require(mesh.failure.empty(), "Crystal mesh missing");
    double maximum = 0;
    size_t rimEdges = 0;
    for (size_t t = 0; t < mesh.edgeMasks.size(); ++t) for (size_t k = 0; k < 3; ++k) {
        if ((mesh.edgeMasks[t] & (1u << k)) == 0) continue;
        const auto* a = &mesh.vertices[6*mesh.indices[3*t+k]];
        const auto* b = &mesh.vertices[6*mesh.indices[3*t+(k+1)%3]];
        if (std::abs(a[2] - b[2]) > 1e-5 || std::abs(std::hypot(a[0], a[1]) - 38.1) > 1e-5 ||
            std::abs(std::hypot(b[0], b[1]) - 38.1) > 1e-5) continue;
        ++rimEdges;
        maximum = std::max(maximum, 38.1 - std::hypot((double(a[0])+b[0])/2, (double(a[1])+b[1])/2));
    }
    const auto expected = 38.1 * (1 - std::cos(CLHEP::pi/steps));
    Require(rimEdges >= size_t(2*steps), "Feature flags lost a rim");
    Near(maximum, expected, 5e-6);
    Require(f.Describe().fingerprint == descriptor.fingerprint, "Meshing changed the physical descriptor");
    std::cout << std::setprecision(10) << "steps=" << steps << " vertices=" << mesh.vertices.size()/6
              << " triangles=" << mesh.indices.size()/3 << " rimErrorMm=" << maximum << " expected=" << expected
              << " physicalDigest=" << descriptor.fingerprint << '\n';
    std::cout << "Vial height and sampling 0.70 mm. Axis 0.85 mm outside. Crystal Y=[11.9,88.1] mm. "
                 "Y=0 empty, Y=50 diameter 76.2 mm, Y=25 chord " << 2*chordHalf << " mm.\n";
}
void Hpge() {
    SimConfig c;
    c.detector.topology = "coaxial";
    c.detector.material = "G4_Ge";
    c.detector.density_g_cm3 = 5.323;
    c.detector.length_mm = 76;
    c.detector.coaxial.core_radius_mm = 5;
    c.detector.coaxial.core_depth_mm = 40;
    c.detector.coaxial.outer_dead_layer_mm = 0.7;
    c.detector.coaxial.inner_dead_layer_mm = 0.3;
    c.detector.coaxial.contact_pin_length_mm = 20;
    Fixture f(c);
    const auto descriptor = f.Describe();
    const auto& active = Find(descriptor, "Crystal_Phys");
    const auto& dead = Find(descriptor, "DeadLayer_Phys");
    Require(active["sensitive"].bool_val && !dead["sensitive"].bool_val, "HPGe sensitive role mismatch");
    Require(active["parentId"].str_val == dead["id"].str_val, "HPGe daughter ownership missing");
    Require(active["material"]["name"].str_val == dead["material"]["name"].str_val, "Expected same Ge material");
    Require(active["shape"]["kind"].str_val == "G4SubtractionSolid", "HPGe bore operation missing");
    const auto& cut = active["shape"]["right"];
    Near(cut["operand"]["left"]["outerRadiusMm"].get_double(), 5.3);
    G4Navigator navigator;
    navigator.SetWorldVolume(f.world);
    Owner(navigator, {4.99, 0, -30}, "CryoVacuum_Phys");
    Owner(navigator, {5.01, 0, -30}, "DeadLayer_Phys");
    Owner(navigator, {5.29, 0, -30}, "DeadLayer_Phys");
    Owner(navigator, {5.31, 0, -30}, "Crystal_Phys");
    Owner(navigator, {38.09, 0, -30}, "Crystal_Phys");
    Owner(navigator, {38.11, 0, -30}, "DeadLayer_Phys");
    Near(Solid(descriptor, "Crystal_Phys").DistanceToIn({5.1, 0, -30}, {1, 0, 0}), 0.2);
    const auto mesh = CopyMesh(Solid(descriptor, "Crystal_Phys").GetPolyhedron());
    if (!mesh.failure.empty()) throw std::runtime_error("HPGe mesh: " + mesh.failure);
    std::cout << "HPGe: bore 5.0 mm, active boundary 5.3 mm, active outer radius 38.1 mm. "
                 "Deepest owner and sensitive role checked across all three boundaries.\n";
}

void Foil(const char* path, bool inverted) {
    SimConfig c;
    Require(c.LoadFromJson(path), "Foil fixture failed to load");
    c.source.encapsulation.inverted = inverted;
    c.detector.theta_deg = 30;
    c.detector.phi_deg = 90;
    c.detector.x_mm = 7;
    c.detector.y_mm = -2;
    c.detector.z_mm = 6;
    c.source.theta_deg = 20;
    c.source.phi_deg = 0;
    c.source.x_mm = 2;

    Fixture f(c);
    const auto descriptor = f.Describe();
    const auto& marker = descriptor.physical["emissionRegions"][0];
    Require(marker["kind"].str_val == "disk", "Foil emission is not planar");
    Near(marker["heightMm"].get_double(), 0);
    Near(marker["radiusMm"].get_double(), 1.5);
    const auto detToWorld = [](const G4ThreeVector& q) {
        return G4ThreeVector(7-q.y(), -2+std::sqrt(3.0)/2*q.x()+0.5*q.z(), 6-0.5*q.x()+std::sqrt(3.0)/2*q.z());
    };
    auto coordinate = [&](double z) {
        const auto offset = inverted ? -z : z;
        return detToWorld({2+offset*std::sin(20*deg), 0, 54.2449+offset*std::cos(20*deg)});
    };
    Near(marker["centerMm"], coordinate(0.0945));
    Near(marker["normal"], (coordinate(1)-coordinate(0)).unit());
    G4Navigator navigator;
    navigator.SetWorldVolume(f.world);
    Owner(navigator, coordinate(0.0945 + 0.001), "FoilDisk_Layer_1_Phys");
    Owner(navigator, coordinate(0.0945 - 0.001), "FoilDisk_Layer_2_Phys");
    const double thicknesses[]{0.0254, 0.065, 0.0254, 0.2540};
    for (int i=0; i<4; ++i) {
        const auto name = "FoilDisk_Layer_" + std::to_string(i) + "_Phys";
        Near(Find(descriptor, name.c_str())["shape"]["heightMm"].get_double(), thicknesses[i]);
    }
    for (const auto& volume : descriptor.physical["placements"].arr_val)
        Require(volume["semanticPartId"].str_val != "active", "Foil acquired an active solid");
    std::cout << "Four foil layers total 0.3698 mm. " << (inverted ? "Inverted" : "Normal")
              << " tilted interface at " << (inverted ? "0.0904" : "0.2794") << " mm from front, with Kapton/Al navigation on either side.\n";
}

void Well(double requested, double expected) {
    SimConfig c;
    c.detector.topology = "well_type";
    c.detector.well.radius_mm = 8.5;
    c.detector.well.depth_mm = 39;
    c.source.geometry = "cylinder_vial";
    c.source.in_well = true;
    c.source.vial.outer_radius_mm = 11;
    c.source.vial.height_mm = 30;
    c.source.standoff_distance_mm = 2;
    c.source.matrix.container_wall_mm = 1;
    c.source.matrix.fill_height_mm = requested;
    Fixture f(c);
    const auto descriptor = f.Describe();
    const auto& matrix = Find(descriptor, "VialMatrix_Phys");
    Near(matrix["shape"]["heightMm"].get_double(), expected);
    Near(matrix["shape"]["outerRadiusMm"].get_double(), 7.3);
    Near(matrix["worldTransform"]["translationMm"][2].get_double(), 38.1-39+2+1+expected/2);
    Near(descriptor.physical["emissionRegions"][0]["heightMm"].get_double(), expected);
    G4Navigator navigator;
    navigator.SetWorldVolume(f.world);
    Owner(navigator, {0, 0, 38.1-39+2+1+expected/2}, "VialMatrix_Phys");
    Owner(navigator, {0, 0, 38.1-39+2+1+expected+0.01}, "VialOuter_Phys");
    std::cout << "In-well radius 7.3 mm, requested fill " << requested << " mm, effective " << expected << " mm.\n";
}

void MeshFailures() {
    Require(Sha256("abc") == "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", "SHA-256 test vector");
    Require(Encode(Number(-0.0)) == Encode(Number(0.0)), "Signed zero changed canonical bytes");
    G4Polyhedron empty;
    Require(CopyMesh(nullptr).failure == "nullPolyhedron", "Null mesh not reported");
    Require(CopyMesh(&empty).failure == "emptyPolyhedron", "Empty mesh not reported");
    struct InvalidFacetFixture : G4Polyhedron {
        InvalidFacetFixture() : G4Polyhedron(3, 1) { pF[1] = G4Facet(1, 0, 2, 0, 4, 0); }
    };
    InvalidFacetFixture bad;
    bad.SetVertex(1, {0,0,0});
    bad.SetVertex(2, {1,0,0});
    bad.SetVertex(3, {2,0,0});
    Require(CopyMesh(&bad).failure == "invalidFacetIndex", "Invalid mesh index accepted");
    bad.SetFacet(1, 1, 2, 3);
    Require(CopyMesh(&bad).failure == "noValidTriangles", "Degenerate triangle accepted");
    std::cout << "Null and empty polyhedra, invalid index and degenerate triangle rejected.\n";
}

void FingerprintChanges() {
    const SimConfig config;
    Fixture fixture(config);
    const auto original = fixture.Describe();
    auto* crystal = G4PhysicalVolumeStore::GetInstance()->GetVolume("Crystal_Phys");
    const auto initial = crystal->GetObjectTranslation();
    crystal->SetTranslation(initial + G4ThreeVector(0.125 * mm, 0, 0));
    const auto displaced = fixture.Describe();
    Require(displaced.fingerprint != original.fingerprint, "Shifted live placement matched");
    crystal->SetTranslation(initial);

    auto* logical = crystal->GetLogicalVolume();
    auto* material = logical->GetMaterial();
    logical->SetMaterial(fixture.world->GetLogicalVolume()->GetMaterial());
    const auto changedMaterial = fixture.Describe();
    Require(changedMaterial.fingerprint != original.fingerprint, "Changed live material matched");
    logical->SetMaterial(material);
    Require(fixture.Describe().fingerprint == original.fingerprint, "Restored fixture should match");

    auto changedRole = original.physical;
    for (auto& p : changedRole.obj_val.at("placements").arr_val)
        if (p["sensitive"].bool_val) {
            p.obj_val.at("sensitive") = Boolean(false);
            p.obj_val.at("role") = String("inactive");
        }
    const auto roleDigest = PhysicalFingerprint(changedRole);
    Require(roleDigest != original.fingerprint, "Changed sensitive role matched");
    auto tilted = config.source;
    tilted.theta_deg = 17;
    const auto movedPlane = DescribeWorld(*fixture.world, fixture.detector, tilted);
    Require(movedPlane.fingerprint != original.fingerprint, "Changed source plane matched");
    const auto& baselinePlacements = original.physical["placements"];
    Require(Encode(movedPlane.physical["placements"]) == Encode(baselinePlacements), "Source-only control changed the solids");
    std::cout << Encode(Object({{"original", String(original.fingerprint)}, {"placement", String(displaced.fingerprint)},
        {"material", String(changedMaterial.fingerprint)}, {"role", String(roleDigest)}, {"sourcePlane", String(movedPlane.fingerprint)}}))
        << '\n';
}

void Hierarchy() {
    SimConfig c;
    CustomEnvironmentObjectConfig hollow;
    hollow.id = "box/one";
    hollow.name = "Hollow";
    hollow.shape = "hollow_box";
    hollow.enabled = true;
    hollow.outer_size_x_mm = 12;
    hollow.outer_size_y_mm = 16;
    hollow.outer_size_z_mm = 20;
    hollow.wall_thickness_mm = 1;
    hollow.open_ends = "z_ends";
    hollow.x_mm = 130;
    hollow.rot_y_deg = 90;
    c.environment.custom_objects.push_back(hollow);
    Fixture f(c);
    auto* world = f.world->GetLogicalVolume();
    auto* material = world->GetMaterial();
    auto* carrier = new G4LogicalVolume(new G4Box("carrier", 9, 10, 11), material, "carrier");
    auto* child = new G4LogicalVolume(new G4Box("child", 1, 2, 3), material, "child");
    G4RotationMatrix rz, ry;
    rz.rotateZ(90*deg);
    ry.rotateY(90*deg);
    new G4PVPlacement(G4Transform3D(ry, {2,3,4}), child, "repeated-leaf", carrier, false, 3);
    new G4PVPlacement(G4Transform3D(rz, {-100,-30,80}), carrier, "repeated-parent", world, false, 7);
    new G4PVPlacement(G4Transform3D(ry, {-140,-30,80}), carrier, "repeated-parent", world, false, 7);
    const auto descriptor = f.Describe();
    std::vector<const Json*> leaves;
    auto movedSource = c.source;
    movedSource.x_mm += 5;
    const auto moved = DescribeWorld(*f.world, f.detector, movedSource);
    Require(moved.fingerprint != descriptor.fingerprint, "Source-only change did not change the fingerprint");
    Near(moved.physical["emissionRegions"][0]["radiusMm"].get_double(), 2.5);
    Near(moved.physical["emissionRegions"][0]["centerMm"][0].get_double(), 5);
    for (const auto& p : descriptor.physical["placements"].arr_val)
        if (p["name"].str_val == "repeated-leaf") leaves.push_back(&p);
    Require(leaves.size() == 2 && (*leaves[0])["id"].str_val != (*leaves[1])["id"].str_val,
            "Repeated placement paths collided");
    Near((*leaves[0])["worldTransform"]["translationMm"], {-103,-28,84});
    Near((*leaves[1])["worldTransform"]["translationMm"], {-136,-27,78});
    const auto& orientation = (*leaves[0])["worldTransform"]["rotation"];
    Near(orientation[0].get_double()*1 + orientation[1].get_double()*2 + orientation[2].get_double()*3, -2);
    Near(orientation[3].get_double()*1 + orientation[4].get_double()*2 + orientation[5].get_double()*3, 3);
    Near(orientation[6].get_double()*1 + orientation[7].get_double()*2 + orientation[8].get_double()*3, -1);
    const auto& custom = Find(descriptor, "CustomEnv_0_box_one_Phys");
    Require(custom["objectId"].get_string() == hollow.id, "Stable custom object ID lost");
    const auto& solid = Solid(descriptor, "CustomEnv_0_box_one_Phys");
    Require(solid.Inside({0,0,0}) == kOutside && solid.Inside({5.5,0,0}) == kInside, "Hollow box wall/cavity mismatch");
    Require(CopyMesh(solid.GetPolyhedron()).failure.empty(), "Hollow subtraction mesh missing");
    auto* orb = new G4LogicalVolume(new G4Orb("orb", 1), material, "orb");
    auto* orbPlacement = new G4PVPlacement(nullptr, {-100,0,80}, orb, "unsupported-orb", world, false, 0);
    const auto incomplete = f.Describe();
    Require(!incomplete.complete && !Find(incomplete, "unsupported-orb")["analyticComplete"].bool_val,
        "Unsupported part disappeared or reported complete");

    G4RotationMatrix singular(CLHEP::HepRep3x3(0,0,0,0,0,0,0,0,0));
    orbPlacement->SetRotation(&singular);
    bool rejected = false;
    try { f.Describe(); } catch (const std::runtime_error& e) {
        rejected = std::string(e.what()) == "Invalid rigid transform";
    }
    Require(rejected, "Degenerate transform accepted");
    orbPlacement->SetRotation(nullptr);
    auto* replicatedMother = new G4LogicalVolume(new G4Box("replicatedMother", 2, 2, 2), material, "replicatedMother");
    auto* replicatedChild = new G4LogicalVolume(new G4Box("replicatedChild", 1, 2, 2), material, "replicatedChild");
    new G4PVPlacement(nullptr, {100,80,80}, replicatedMother, "replica-parent", world, false, 0);
    new G4PVReplica("replica", replicatedChild, replicatedMother, kXAxis, 2, 2*mm);
    rejected = false;
    try { f.Describe(); } catch (const std::runtime_error& e) {
        rejected = std::string(e.what()).find("Unsupported replica") == 0;
    }
    Require(rejected, "Replica accepted");
    std::cout << "Repeated daughter with asymmetric world landmarks. Open hollow box. "
                 "Unsupported part marked partial, singular transform and replica rejected.\n";
}
}
int main(int argc, char** argv) {
    try {
        Require(argc >= 2, "Missing test mode");
        const std::string mode = argv[1];
        if (mode == "vial" && argc == 4) Vial(argv[2], std::stoi(argv[3]));
        else if (mode == "hpge") Hpge();
        else if (mode == "foil" && argc == 4) Foil(argv[2], std::string(argv[3]) == "inverted");
        else if (mode == "well" && argc == 4) Well(std::stod(argv[2]), std::stod(argv[3]));
        else if (mode == "mesh-failures") MeshFailures();
        else if (mode == "fingerprint-changes") FingerprintChanges();
        else if (mode == "hierarchy") Hierarchy();
        else throw std::runtime_error("Unknown test mode");
    } catch (const std::exception& e) {
        std::cerr << e.what() << '\n';
        return 1;
    }
}
