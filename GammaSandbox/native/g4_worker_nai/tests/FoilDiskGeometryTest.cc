#include "DetectorConstruction.hh"
#include "PrimaryGeneratorAction.hh"
#include "G4Event.hh"
#include "G4Gamma.hh"
#include "G4RunManager.hh"
#include "FTFP_BERT.hh"
#include "G4GeometryManager.hh"
#include "G4LogicalVolumeStore.hh"
#include "G4PhysicalVolumeStore.hh"
#include "G4SolidStore.hh"
#include "G4LogicalVolume.hh"
#include "G4Material.hh"
#include "G4PrimaryVertex.hh"
#include "G4Tubs.hh"
#include "G4SystemOfUnits.hh"
#include "Randomize.hh"
#include <cmath>
#include <iostream>
#include <stdexcept>

SimConfig g_ActiveSimConfig;
std::atomic<uint64_t> g_ConfigEpoch{0};

static void Require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

int main(int argc, char** argv) {
    try {
        Require(argc == 2, "Supply the Type M benchmark JSON fixture");
        SimConfig benchmark;
        Require(benchmark.LoadFromJson(argv[1]), "Cannot parse benchmark fixture");
        auto& enc = benchmark.source.encapsulation;
        Require(enc.foil_layers.size() == 4, "Exactly four foil strata required");
        Require(std::abs(enc.FoilThicknessMm() - 0.3698) < 1e-12, "Incorrect total foil thickness");
        auto changed = benchmark;
        changed.source.encapsulation.foil_layers[0].thickness_mm += 0.001;
        Require(!benchmark.HasSameGeometry(changed), "Foil thickness must invalidate warm geometry");
        changed = benchmark;
        changed.source.encapsulation.foil_layers[0].density_g_cm3 += 0.1;
        Require(!benchmark.HasSameMaterials(changed), "Foil density must invalidate material tables");
        changed = benchmark;
        changed.source.encapsulation.inverted = true;
        Require(!benchmark.HasSameGeometry(changed), "Inversion must invalidate warm geometry");
        changed = benchmark;
        changed.source.encapsulation.active_plane_from_front_mm = 0.1;
        bool rejected = false;
        try { changed.source.encapsulation.ValidateFoils(); } catch (const std::invalid_argument&) { rejected = true; }
        Require(rejected, "A deposit inside a layer must be rejected");

        G4RunManager runManager;
        runManager.SetUserInitialization(new FTFP_BERT(0));
        G4Gamma::GammaDefinition();
        G4Random::setTheSeed(12345);
        for (bool inverted : {false, true}) for (bool tilted : {false, true}) {
            auto config = benchmark;
            config.source.encapsulation.inverted = inverted;
            if (tilted) {
                config.source.theta_deg = 37; config.source.phi_deg = 23;
                config.detector.theta_deg = 19; config.detector.phi_deg = 41;
                config.detector.x_mm = 7; config.detector.z_mm = -4;
                config.source.x_mm = 2; config.source.y_mm = -1;
            }
            DetectorConstruction detector(config.detector, config.source, config.environment);
            detector.Construct();
            auto store = G4PhysicalVolumeStore::GetInstance();
            auto envelope = store->GetVolume("FoilDisk_Envelope_Phys", false);
            Require(envelope != nullptr, "Foil envelope missing");
            Require(std::abs(static_cast<G4Tubs*>(envelope->GetLogicalVolume()->GetSolid())->GetZHalfLength()/mm - 0.1849) < 1e-12,
                "Foil envelope must not use legacy 0.5 mm minimum");
            double rear = 0.3698 / 2;
            for (size_t i = 0; i < enc.foil_layers.size(); ++i) {
                auto volume = store->GetVolume("FoilDisk_Layer_" + std::to_string(i) + "_Phys", false);
                Require(volume != nullptr, "Foil layer missing");
                auto solid = dynamic_cast<G4Tubs*>(volume->GetLogicalVolume()->GetSolid());
                const auto& layer = enc.foil_layers[i];
                Require(solid && std::abs(solid->GetZHalfLength()/mm * 2 - layer.thickness_mm) < 1e-12,
                    "Physical layer thickness differs from benchmark");
                Require(std::abs(solid->GetOuterRadius()/mm - 12.7) < 1e-12, "Foil radius differs from benchmark");
                Require(std::abs(volume->GetLogicalVolume()->GetMaterial()->GetDensity()/(g/cm3) - layer.density_g_cm3) < 1e-10,
                    "Foil density override differs from benchmark");
                Require(std::abs(volume->GetTranslation().z()/mm - (rear - layer.thickness_mm/2)) < 1e-12,
                    "Foil strata are not contiguous in the correct order");
                Require(!volume->CheckOverlaps(1000, 0, false), "Overlapping foil strata");
                rear -= layer.thickness_mm;
            }
            Require(!envelope->CheckOverlaps(1000, 0, false), "Source overlaps detector or world");

            PrimaryGeneratorAction generator(&detector, config);
            G4RotationMatrix sourceRotation;
            if (inverted) sourceRotation.rotateY(180 * deg);
            sourceRotation.rotateY(config.source.theta_deg * deg);
            sourceRotation.rotateZ(config.source.phi_deg * deg);
            double radiusSquaredSum = 0;
            const int count = 20000;
            for (int eventId = 0; eventId < count; ++eventId) {
                G4Event event(eventId);
                generator.GeneratePrimaries(&event);
                Require(event.GetNumberOfPrimaryVertex() == 1, "Expected one 59.54 keV primary");
                auto position = event.GetPrimaryVertex()->GetPosition();
                if (!tilted && !inverted)
                    Require(std::abs(position.z()/mm - 54.3394) < 1e-10, "Benchmark active plane must be z=54.3394 mm");
                position -= G4ThreeVector(config.detector.x_mm*mm, config.detector.y_mm*mm, config.detector.z_mm*mm);
                if (detector.GetDetectorRotation()) position = detector.GetDetectorRotation()->inverse() * position;
                position -= G4ThreeVector(config.source.x_mm*mm, config.source.y_mm*mm,
                    detector.GetSourceZPosition(config.source.standoff_distance_mm*mm, false) + 0.1849*mm);
                position = sourceRotation.inverse() * position;
                Require(std::abs(position.z()/mm - 0.0945) < 1e-10, "Vertex is not on the transformed interface plane");
                double radiusSquared = (position.x()*position.x() + position.y()*position.y())/mm2;
                Require(radiusSquared <= 2.25 + 1e-12, "Vertex is outside the 3 mm active disk");
                radiusSquaredSum += radiusSquared;
            }
            Require(std::abs(radiusSquaredSum/count - 1.125) < 0.025, "Disk sampling is not uniform in area");
            G4GeometryManager::GetInstance()->OpenGeometry();
            G4PhysicalVolumeStore::GetInstance()->Clean();
            G4LogicalVolumeStore::GetInstance()->Clean();
            G4SolidStore::GetInstance()->Clean();
        }
        // Zero standoff must refer to the real cryostat face, not an inferred
        // crystal face or a non-existent 60-micron front contact sheet.
        for (bool expanded : {false, true}) for (bool foil : {false, true}) for (double window : {0.0, 0.9}) {
            auto config = benchmark;
            config.detector = DetectorConfig{};
            config.detector.topology = "coaxial";
            config.detector.material = "G4_Ge";
            config.detector.density_g_cm3 = 5.323;
            config.detector.radius_mm = 29.5;
            config.detector.length_mm = 46.6;
            config.detector.reflector_thickness_mm = 0;
            config.detector.casing_thickness_mm = 1.6;
            config.detector.window_thickness_mm = window;
            config.detector.window_material = "G4_GRAPHITE";
            config.detector.expanded_coaxial = expanded;
            config.source.standoff_distance_mm = 0;
            config.source.encapsulation.enabled = foil;
            DetectorConstruction detector(config.detector, config.source, config.environment);
            detector.Construct();
            auto store = G4PhysicalVolumeStore::GetInstance();
            auto envelope = store->GetVolume("DetectorEnvelope_Phys", false);
            auto front = store->GetVolume("CryoFront_Phys", false);
            Require(envelope && front, "Coaxial cryostat front is missing");
            auto frontSolid = static_cast<G4Tubs*>(front->GetLogicalVolume()->GetSolid());
            double physicalFace = envelope->GetTranslation().z() + front->GetTranslation().z() + frontSolid->GetZHalfLength();
            Require(std::abs(detector.GetFrontWindowZ() - physicalFace) < 1e-10 * mm,
                "Source anchor differs from the constructed cryostat face");
            Require(std::abs(detector.GetSourceZPosition(0, false) - physicalFace) < 1e-10 * mm,
                "Zero-standoff source must touch the actual window");
            if (foil) {
                auto capsule = store->GetVolume("FoilDisk_Envelope_Phys", false);
                Require(capsule != nullptr, "Coaxial foil capsule missing");
                auto capsuleSolid = static_cast<G4Tubs*>(capsule->GetLogicalVolume()->GetSolid());
                Require(std::abs(capsule->GetTranslation().z() - capsuleSolid->GetZHalfLength() - physicalFace) < 1e-10 * mm,
                    "Composite foil face must touch the coaxial window");
                Require(!capsule->CheckOverlaps(1000, 0, false), "Touching capsule overlaps the cryostat");
            }
            PrimaryGeneratorAction generator(&detector, config);
            for (int i = 0; i < 25; ++i) {
                G4Event event(i);
                generator.GeneratePrimaries(&event);
                double expected = physicalFace + (foil ? config.source.encapsulation.active_plane_from_front_mm * mm : 0);
                Require(std::abs(event.GetPrimaryVertex()->GetZ0() - expected) < 1e-10 * mm,
                    "Primary source plane differs from the touching disk/capsule geometry");
            }
            G4GeometryManager::GetInstance()->OpenGeometry();
            G4PhysicalVolumeStore::GetInstance()->Clean();
            G4LogicalVolumeStore::GetInstance()->Clean();
            G4SolidStore::GetInstance()->Clean();
        }
        std::cout << "Passed foil geometry/80,000 transformed vertices and coaxial disk/capsule contact at zero standoff.\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
