#include "WorldDescriptor.hh"
#include "SourcePlacement.hh"

#include "G4BooleanSolid.hh"
#include "G4Box.hh"
#include "G4Cons.hh"
#include "G4DisplacedSolid.hh"
#include "G4Isotope.hh"
#include "G4LogicalVolume.hh"
#include "G4Material.hh"
#include "G4Polycone.hh"
#include "G4PolyconeHistorical.hh"
#include "G4Sphere.hh"
#include "G4Tubs.hh"
#include "G4VPhysicalVolume.hh"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <stdexcept>

namespace gs::geometry {
namespace {
struct Transform {
    G4RotationMatrix rotation;
    G4ThreeVector offset;
};

Json Vector(const G4ThreeVector& p, double unit = mm) {
    return List({p.x() / unit, p.y() / unit, p.z() / unit});
}

Json TransformValue(const Transform& t) {
    const auto& r = t.rotation;
    const auto x = r.colX(), y = r.colY(), z = r.colZ();
    const auto determinant = x.dot(y.cross(z));
    if (!std::isfinite(determinant) || std::abs(determinant - 1) > 1e-9 ||
        std::abs(x.mag2() - 1) > 1e-9 || std::abs(y.mag2() - 1) > 1e-9 ||
        std::abs(z.mag2() - 1) > 1e-9 || std::abs(x.dot(y)) > 1e-9 ||
        std::abs(x.dot(z)) > 1e-9 || std::abs(y.dot(z)) > 1e-9)
        throw std::runtime_error("Invalid rigid transform");
    return Object({{"rotation", List({r.xx(), r.xy(), r.xz(), r.yx(), r.yy(), r.yz(), r.zx(), r.zy(), r.zz()})},
                   {"translationMm", Vector(t.offset)}});
}

Json Bounds(const G4ThreeVector& low, const G4ThreeVector& high) {
    return Object({{"min", Vector(low)}, {"max", Vector(high)}});
}

Json WorldBounds(const G4ThreeVector& low, const G4ThreeVector& high, const Transform& t) {
    G4ThreeVector min = t.rotation * low + t.offset;
    G4ThreeVector max = min;
    for (int i = 1; i < 8; ++i) {
        const auto p = t.rotation * G4ThreeVector(i & 1 ? high.x() : low.x(),
                                                 i & 2 ? high.y() : low.y(),
                                                 i & 4 ? high.z() : low.z()) + t.offset;
        min.set(std::min(min.x(), p.x()), std::min(min.y(), p.y()), std::min(min.z(), p.z()));
        max.set(std::max(max.x(), p.x()), std::max(max.y(), p.y()), std::max(max.z(), p.z()));
    }
    return Bounds(min, max);
}

Json Shape(const G4VSolid& solid, bool& complete, size_t depth = 0) {
    if (depth >= MaxDepth) throw std::runtime_error("Solid nesting limit exceeded");
    const auto n = [](double v) { return Number(v / mm); };
    const auto a = [](double v) { return Number(v / rad); };
    if (auto p = dynamic_cast<const G4Box*>(&solid))
        return Object({{"kind", String("box")}, {"halfLengthsMm", List({p->GetXHalfLength()/mm,
            p->GetYHalfLength()/mm, p->GetZHalfLength()/mm})}});
    if (auto p = dynamic_cast<const G4Tubs*>(&solid))
        return Object({{"kind", String("tube")}, {"innerRadiusMm", n(p->GetInnerRadius())},
            {"outerRadiusMm", n(p->GetOuterRadius())}, {"heightMm", n(2*p->GetZHalfLength())},
            {"startPhiRad", a(p->GetStartPhiAngle())}, {"deltaPhiRad", a(p->GetDeltaPhiAngle())}});
    if (auto p = dynamic_cast<const G4Cons*>(&solid))
        return Object({{"kind", String("cone")}, {"innerRadiusBottomMm", n(p->GetInnerRadiusMinusZ())},
            {"outerRadiusBottomMm", n(p->GetOuterRadiusMinusZ())}, {"innerRadiusTopMm", n(p->GetInnerRadiusPlusZ())},
            {"outerRadiusTopMm", n(p->GetOuterRadiusPlusZ())}, {"heightMm", n(2*p->GetZHalfLength())},
            {"startPhiRad", a(p->GetStartPhiAngle())}, {"deltaPhiRad", a(p->GetDeltaPhiAngle())}});
    if (auto p = dynamic_cast<const G4Sphere*>(&solid))
        return Object({{"kind", String("sphere")}, {"innerRadiusMm", n(p->GetInnerRadius())},
            {"outerRadiusMm", n(p->GetOuterRadius())}, {"startPhiRad", a(p->GetStartPhiAngle())},
            {"deltaPhiRad", a(p->GetDeltaPhiAngle())}, {"startThetaRad", a(p->GetStartThetaAngle())},
            {"deltaThetaRad", a(p->GetDeltaThetaAngle())}});
    if (auto p = dynamic_cast<const G4Polycone*>(&solid)) {
        const auto* parameters = p->GetOriginalParameters();
        if (parameters && parameters->Num_z_planes > 0 && parameters->Num_z_planes <= 4096) {
            auto profile = Array();
            for (int i = 0; i < parameters->Num_z_planes; ++i)
                profile.arr_val.push_back(List({parameters->Z_values[i]/mm, parameters->Rmin[i]/mm, parameters->Rmax[i]/mm}));
            return Object({{"kind", String("polycone")}, {"profileZInnerOuterMm", std::move(profile)},
                {"startPhiRad", a(parameters->Start_angle)}, {"deltaPhiRad", a(parameters->Opening_angle)}});
        }
    }
    const auto type = solid.GetEntityType();
    if (auto p = dynamic_cast<const G4BooleanSolid*>(&solid)) {
        if (type == "G4SubtractionSolid" || type == "G4UnionSolid" || type == "G4IntersectionSolid")
            return Object({{"kind", String(type)}, {"left", Shape(*p->GetConstituentSolid(0), complete, depth + 1)},
                {"right", Shape(*p->GetConstituentSolid(1), complete, depth + 1)}});
    }
    if (auto p = dynamic_cast<const G4DisplacedSolid*>(&solid))
        return Object({{"kind", String("transformed")}, {"transform", TransformValue({p->GetObjectRotation(), p->GetObjectTranslation()})},
            {"operand", Shape(*p->GetConstituentMovedSolid(), complete, depth + 1)}});
    complete = false;
    return Object({{"kind", String("unsupported")}, {"nativeType", String(type)}});
}

Json Material(const G4Material& material) {
    auto elements = Array();
    for (size_t i = 0; i < material.GetNumberOfElements(); ++i) {
        const auto& element = *material.GetElement(i);
        auto isotopes = Array();
        for (size_t j = 0; j < element.GetNumberOfIsotopes(); ++j) {
            const auto& isotope = *element.GetIsotope(static_cast<int>(j));
            isotopes.arr_val.push_back(List({static_cast<double>(isotope.GetN()), isotope.GetA()/(g/mole),
                                             element.GetRelativeAbundanceVector()[j]}));
        }
        elements.arr_val.push_back(Object({{"symbol", String(element.GetSymbol())},
            {"z", Number(element.GetZ())}, {"aGPerMol", Number(element.GetA()/(g/mole))},
            {"massFraction", Number(material.GetFractionVector()[i])}, {"isotopes", std::move(isotopes)}}));
    }
    return Object({{"name", String(material.GetName())}, {"densityGcm3", Number(material.GetDensity()/(g/cm3))},
        {"state", Number(material.GetState())}, {"temperatureK", Number(material.GetTemperature()/kelvin)},
        {"pressurePa", Number(material.GetPressure()/pascal)}, {"elements", std::move(elements)}});
}

std::string EscapeId(std::string_view value) {
    constexpr char digits[] = "0123456789ABCDEF";
    std::string escaped;
    for (unsigned char c : value) {
        if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
            escaped += static_cast<char>(c);
        else {
            escaped += '%';
            escaped += digits[c >> 4];
            escaped += digits[c & 15];
        }
    }
    return escaped;
}
struct Part {
    std::string key;
    std::string role = "solid";
    std::string setupField;
    std::string object;
};

Part PartFor(const G4VPhysicalVolume& volume, const DetectorConstruction& detector, bool sensitive) {
    const std::string name = volume.GetName();
    const auto starts = [&](std::string_view prefix) { return name.compare(0, prefix.size(), prefix) == 0; };
    if (sensitive) return {"crystal", "sensitive", "Detector"};
    if (name == "World_Phys") return {"world", "world", "Environment.Atmosphere"};
    if (name == "DetectorEnvelope_Phys") return {"detector", "envelope", "Detector"};
    if (name == "CryoVacuum_Phys") return {"cryostat-vacuum", "void", "Detector"};
    if (name == "DeadLayer_Phys" || name == "InactiveHost_Phys") return {"dead", "inactive", "Detector"};
    if (name == "VialOuter_Phys") return {"source", "container", "Vial"};
    if (name == "VialMatrix_Phys" || starts("MarAnnMat") || starts("MarTopMat")) return {"matrix", "sample", "Matrix.FillHeightMm"};
    if (starts("Mar")) return {"source", "container", "Marinelli"};
    if (starts("FoilDisk_Layer_")) {
        const auto& layers = detector.GetSourceConfig().encapsulation.foil_layers;
        const auto copy = static_cast<size_t>(volume.GetCopyNo());
        if (copy < layers.size()) return {"foil/" + layers[copy].material, "solid", "Encapsulation.FoilLayers"};
    }
    if (name == "FoilDisk_Envelope_Phys" || name == "Encapsulation_Envelope_Phys")
        return {"source", "envelope", "Encapsulation"};
    if (starts("Enc_Active")) return {"active", "solid", "Encapsulation.ActiveDiameterMm"};
    if (starts("Enc_Window")) return {"cover", "solid", "Encapsulation.WindowThicknessMm"};
    if (starts("Enc_Backing")) return {"backing", "solid", "Encapsulation.BackingThicknessMm"};
    if (starts("Enc_WellPlug")) return {"plug", "solid", "Encapsulation"};
    if (starts("Enc_")) return {"source", "solid", "Encapsulation"};
    if (starts("Ref")) return {"reflector", "solid", "ReflectorThicknessMm"};
    if (starts("Al") || starts("CryoMantle") || starts("CryoRear") || starts("Housing") || starts("Backplate"))
        return {"housing", "solid", "CasingThicknessMm"};
    if (starts("EntranceWindow") || starts("CryoFront")) return {"window", "solid", "WindowThicknessMm"};
    if (starts("LightGuide")) return {"optical", "solid", "Scintillator.OpticalWindowThicknessMm"};
    if (starts("PMT")) return {"pmt", "solid", "Scintillator.PmtLengthMm"};
    if (starts("Well")) return {"well", "solid", "Well"};
    if (starts("Room")) return {"room", "solid", "Environment"};
    if (starts("Table")) return {"bench", "solid", "Environment"};
    if (starts("CustomEnv_")) {
        size_t index{};
        const auto stop = name.find('_', 10);
        if (stop != std::string::npos) {
            const auto parsed = std::from_chars(name.data()+10, name.data()+stop, index);
            const auto objects = detector.GetEnvConfig().EnabledCustomObjects();
            if (parsed.ec == std::errc{} && parsed.ptr == name.data()+stop && index < objects.size()) {
                const auto& object = *objects[index];
                const auto& id = object.id.empty() ? object.name : object.id;
                if (!id.empty()) return {"object/" + id, "solid", "Environment.CustomObjects", id};
            }
        }
    }
    return {"native/" + name};
}

Json Sources(const DetectorConstruction& detector, const SourceConfig& source, bool& complete) {
    auto regions = Array();
    const auto* rotation = detector.GetDetectorRotation();
    const auto& config = detector.GetConfig();
    const G4ThreeVector detOffset(config.x_mm * mm, config.y_mm * mm, config.z_mm * mm);
    const auto bounds = detector.GetMatrixSamplingBounds();
    const G4ThreeVector sourceOffset(source.x_mm * mm, source.y_mm * mm, 0);
    const auto srcRotation = SourceRotation(source, false);
    auto add = [&](const char* kind, const char* part, const G4RotationMatrix& rot, double pivot, double z,
                   double inner, double outer, double height) {
        const auto local = sourceOffset + G4ThreeVector(0, 0, pivot) + rot * G4ThreeVector(0, 0, z);
        const auto normal = rot * G4ThreeVector(0, 0, 1);
        regions.arr_val.push_back(Object({{"kind", String(kind)}, {"semanticPartId", String(part)},
            {"classification", String("emissionRegion")}, {"provenance", String("nativeSampling")},
            {"centerMm", Vector(detOffset + (rotation ? *rotation * local : local))},
            {"normal", Vector(rotation ? *rotation * normal : normal, 1)},
            {"innerRadiusMm", Number(inner/mm)}, {"radiusMm", Number(outer/mm)}, {"heightMm", Number(height/mm)}}));
    };
    if (source.geometry != bounds.geometry) complete = false;
    else if (bounds.geometry == "cylinder_vial") {
        add("cylinder", "matrix", srcRotation, bounds.z_center,
            (bounds.z_bot + bounds.z_top)/2 - bounds.z_center, 0, bounds.r_matrix, bounds.h_fill);
    } else if (bounds.geometry == "marinelli") {
        if (bounds.v_ann > 0)
            add("annulus", "matrix", srcRotation, bounds.z_mar_center,
                (bounds.z_ann_bot + bounds.z_ann_top)/2 - bounds.z_mar_center,
                bounds.r_ann_in, bounds.r_ann_out, bounds.z_ann_top - bounds.z_ann_bot);
        if (bounds.v_top > 0)
            add("cylinder", "matrix", srcRotation, bounds.z_mar_center,
                (bounds.z_top_bot + bounds.z_top_top)/2 - bounds.z_mar_center,
                0, bounds.r_top, bounds.z_top_top - bounds.z_top_bot);
        if (bounds.v_total <= 0)
            add("point", "matrix", {}, detector.GetFrontWindowZ() + 1.0 * mm, 0, 0, 0, 0);
    } else if (bounds.geometry == "point_disk") {
        const auto disk = ResolveDiskSourcePlacement(&detector, source, detector.GetSourceRadius());
        add(disk.depth > 0 ? "cylinder" : disk.radius > 0 ? "disk" : "point", "active",
            SourceRotation(source, source.encapsulation.enabled && source.encapsulation.inverted),
            disk.baseZ + disk.bodyThickness / 2.0, disk.activeZ, 0, disk.radius, disk.depth);
    } else complete = false;
    return regions;
}

void Walk(const G4VPhysicalVolume& volume, const DetectorConstruction& detector, const Transform& parent,
          const std::string& parentId, std::map<std::string, unsigned>& siblings,
          WorldDescriptor& result, size_t depth) {
    if (depth >= MaxDepth || result.solids.size() >= MaxPlacements)
        throw std::runtime_error("Placement traversal limit exceeded");
    if (volume.IsReplicated() || volume.IsParameterised())
        throw std::runtime_error("Unsupported replica or parameterized placement: " + std::string(volume.GetName()));
    const auto* logical = volume.GetLogicalVolume();
    const auto* solid = logical->GetSolid();
    const auto* material = logical->GetMaterial();
    if (!solid || !material) throw std::runtime_error("Placement has no solid or material");
    const Transform local{volume.GetObjectRotationValue(), volume.GetObjectTranslation()};
    const Transform world{parent.rotation * local.rotation, parent.rotation * local.offset + parent.offset};
    const bool sensitive = logical == detector.GetCrystalVolume();
    const auto part = PartFor(volume, detector, sensitive);
    const auto key = EscapeId(part.object.empty() ? std::string(volume.GetName()) : "object/" + part.object) +
                     ":" + std::to_string(volume.GetCopyNo());
    const auto id = parentId + "/" + key + ":" + std::to_string(siblings[key]++);
    G4ThreeVector low, high;
    solid->BoundingLimits(low, high);
    bool complete = true;
    auto shape = Shape(*solid, complete);
    if (!complete) {
        result.complete = false;
        result.warnings.arr_val.push_back(Object({{"placementId", String(id)}, {"code", String("unsupportedSolid")},
            {"message", String(solid->GetEntityType())}}));
    }
    auto children = Array();
    const auto index = result.solids.size();
    result.solids.push_back(solid);
    auto& placements = result.physical.obj_val.at("placements").arr_val;
    placements.push_back(Object({{"id", String(id)}, {"parentId", parentId.empty() ? Json{} : String(parentId)},
        {"name", String(volume.GetName())}, {"copyNumber", Number(volume.GetCopyNo())},
        {"semanticPartId", String(part.key)}, {"objectId", String(part.object)}, {"role", String(part.role)},
        {"setupFieldId", String(part.setupField)}, {"sensitive", Boolean(sensitive)}, {"analyticComplete", Boolean(complete)},
        {"classification", String("physicalSectionInput")}, {"provenance", String("constructedSolid")},
        {"shape", std::move(shape)}, {"material", Material(*material)}, {"localTransform", TransformValue(local)},
        {"worldTransform", TransformValue(world)}, {"localBoundsMm", Bounds(low, high)}, {"worldBoundsMm", WorldBounds(low, high, world)}}));
    std::map<std::string, unsigned> childKeys;
    for (size_t i = 0; i < logical->GetNoDaughters(); ++i) {
        const auto childIndex = placements.size();
        Walk(*logical->GetDaughter(i), detector, world, id, childKeys, result, depth + 1);
        children.arr_val.push_back(placements[childIndex]["id"]);
    }
    placements[index].obj_val.emplace("daughterIds", std::move(children));
}
}

WorldDescriptor DescribeWorld(const G4VPhysicalVolume& world, const DetectorConstruction& detector,
                              const SourceConfig& source) {
    WorldDescriptor result{Object({{"descriptorVersion", Number(DescriptorVersion)}, {"lengthUnit", String("mm")},
        {"angleUnit", String("rad")}, {"placements", Array()}}), Array(), {}, true, {}};
    std::map<std::string, unsigned> roots;
    Walk(world, detector, {}, "", roots, result, 0);
    bool sourceComplete = true;
    result.physical.obj_val.emplace("emissionRegions", Sources(detector, source, sourceComplete));
    if (!sourceComplete) {
        result.complete = false;
        result.warnings.arr_val.push_back(Object({{"code", String("unsupportedSource")}, {"message", String(source.geometry)}}));
    }
    result.physical.obj_val.emplace("coverage", String(result.complete ? "complete" : "partial"));
    result.fingerprint = PhysicalFingerprint(result.physical);
    return result;
}

std::string PhysicalFingerprint(const Json& physical) {
    // Fingerprint only the physical description. Traversal order and derived bounds
    // are useful for display/audit and do not belong in the identity.
    auto canonical = physical;
    auto& placements = canonical.obj_val.at("placements").arr_val;
    const auto byString = [](const Json& a, const Json& b) { return a.str_val < b.str_val; };
    for (auto& placement : placements) {
        auto& fields = placement.obj_val;
        for (const char* key : {"name", "setupFieldId", "classification", "provenance", "worldTransform",
                               "worldBoundsMm", "localBoundsMm", "semanticPartId"})
            fields.erase(key);
        auto& ids = fields.at("daughterIds").arr_val;
        std::sort(ids.begin(), ids.end(), byString);
    }
    std::sort(placements.begin(), placements.end(), [&](const Json& a, const Json& b) { return byString(a["id"], b["id"]); });
    return Sha256(Encode(canonical));
}
const char* GeometryBuild() { return GS_GEOMETRY_BUILD; }
}
