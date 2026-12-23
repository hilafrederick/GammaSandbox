#pragma once

#include "SimpleJson.hh"
#include "PhysicsConfig.hh"
#include "DetectorConfig.hh"
#include <string>
#include <vector>
#include <fstream>
#include <iostream>
#include <atomic>
#include <cstdint>
#include <cmath>

inline std::atomic<double> g_TimeWindowSeconds{10.0e-6};

inline void ValidateFloatingState(const std::string& value, double energyKeV) {
    if (!value.empty() && (value.size() != 1 || std::string("XYZUVWRSTABCDE").find(value[0]) == std::string::npos ||
        !std::isfinite(energyKeV) || energyKeV <= 0))
        throw std::invalid_argument("Invalid nuclear floating level identity");
}

struct NuclideSourceConfig {
    std::string name = "cs137";
    int z = 0;
    int a = 0;
    int isomer_level = 0;
    double isomer_energy_kev = 0.0;
    std::string float_level_base;
    double activity_kBq = 37.0;
    double weight = 1.0;
    double half_life_s = 0.0;
    std::string activity_model = "independent_inventory";
    double activity_half_life_s = 0.0;
    std::string support_parent_id;
    std::string support_preset_id;
};

inline void ValidateNuclideIsomerFields(const NuclideSourceConfig& n) {
    if (n.isomer_level < 0 || !std::isfinite(n.isomer_energy_kev) || n.isomer_energy_kev < 0.0) {
        throw std::invalid_argument("Invalid nuclear isomer state for '" + n.name + "'");
    }
    ValidateFloatingState(n.float_level_base, n.isomer_energy_kev);
}

struct DiscreteLine {
    double energy_keV = 661.657;
    double intensity = 1.0;
    double yield = 1.0;
};

struct SpectrumBin {
    double e_min_keV = 0.0;
    double e_max_keV = 0.0;
    double weight = 1.0;
};

inline bool ResolveNuclideByName(const std::string& rawName, int& z, int& a, int& isomerLevel, double& isomerEnergyKeV, std::string* floatLevelBase = nullptr) {
    std::string s;
    for (char c : rawName) {
        if (c != '-' && c != '_' && c != ' ') s += (char)std::tolower((unsigned char)c);
    }
    if (floatLevelBase) floatLevelBase->clear();
    if (s == "am241" || s == "americium241") { z = 95; a = 241; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "cd109" || s == "cadmium109") { z = 48; a = 109; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "co57" || s == "cobalt57") { z = 27; a = 57; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ba133" || s == "barium133") { z = 56; a = 133; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "cs137" || s == "cesium137") { z = 55; a = 137; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "mn54" || s == "manganese54") { z = 25; a = 54; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "co60" || s == "cobalt60") { z = 27; a = 60; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "na22" || s == "sodium22") { z = 11; a = 22; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "eu152" || s == "europium152") { z = 63; a = 152; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "k40" || s == "potassium40") { z = 19; a = 40; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "in116m" || s == "in116m1") { z = 49; a = 116; isomerLevel = 1; isomerEnergyKeV = 127.267; return true; }
    if (s == "in116" || s == "indium116") { z = 49; a = 116; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "te123m") { z = 52; a = 123; isomerLevel = 1; isomerEnergyKeV = 247.45; return true; }
    if (s == "kr81m") { z = 36; a = 81; isomerLevel = 1; isomerEnergyKeV = 190.64; return true; }
    if (s == "tc99m") { z = 43; a = 99; isomerLevel = 1; isomerEnergyKeV = 142.6836; return true; }
    if (s == "ag110m") { z = 47; a = 110; isomerLevel = 1; isomerEnergyKeV = 117.59; return true; }
    if (s == "pa234m") { z = 91; a = 234; isomerLevel = 1; isomerEnergyKeV = 73.92; if (floatLevelBase) *floatLevelBase = "X"; return true; }
    if (s == "tl208" || s == "thallium208") { z = 81; a = 208; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "pb212" || s == "lead212") { z = 82; a = 212; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "bi212" || s == "bismuth212") { z = 83; a = 212; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ac228" || s == "actinium228") { z = 89; a = 228; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ra228" || s == "radium228") { z = 88; a = 228; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "th228" || s == "thorium228") { z = 90; a = 228; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "th232" || s == "thorium232" || s == "th232series" || s == "th232progeny") { z = 90; a = 232; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "pb214" || s == "lead214") { z = 82; a = 214; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "bi214" || s == "bismuth214") { z = 83; a = 214; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ra226" || s == "radium226") { z = 88; a = 226; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "u238" || s == "uranium238" || s == "u238series" || s == "u238progeny") { z = 92; a = 238; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "cs134" || s == "cesium134") { z = 55; a = 134; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "i131" || s == "iodine131") { z = 53; a = 131; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "au198" || s == "gold198") { z = 79; a = 198; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "bi207" || s == "bismuth207") { z = 83; a = 207; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ce144" || s == "cerium144" || s == "pr144" || s == "praseodymium144") { z = 58; a = 144; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "fe55" || s == "iron55") { z = 26; a = 55; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ga66" || s == "gallium66") { z = 31; a = 66; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "i125" || s == "iodine125") { z = 53; a = 125; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ir192" || s == "iridium192") { z = 77; a = 192; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "mo99" || s == "molybdenum99") { z = 42; a = 99; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "na24" || s == "sodium24") { z = 11; a = 24; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "sn113" || s == "tin113" || s == "in113m") { z = 50; a = 113; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "yb169" || s == "ytterbium169") { z = 70; a = 169; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "zr89" || s == "zirconium89") { z = 40; a = 89; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "hf181" || s == "hafnium181") { z = 72; a = 181; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ga67" || s == "gallium67") { z = 31; a = 67; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "cs136" || s == "cesium136") { z = 55; a = 136; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "sr85" || s == "strontium85") { z = 38; a = 85; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "sb125" || s == "antimony125") { z = 51; a = 125; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "i133" || s == "iodine133") { z = 53; a = 133; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "zr95" || s == "zirconium95") { z = 40; a = 95; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "th234" || s == "thorium234") { z = 90; a = 234; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "pa234" || s == "protactinium234") { z = 91; a = 234; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "pu239" || s == "plutonium239") { z = 94; a = 239; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "ru103" || s == "ruthenium103") { z = 44; a = 103; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "se75" || s == "selenium75") { z = 34; a = 75; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    if (s == "la140" || s == "lanthanum140") { z = 57; a = 140; isomerLevel = 0; isomerEnergyKeV = 0.0; return true; }
    return false;
}

struct SourceMatrixConfig {
    std::string material = "G4_WATER";
    double density_g_cm3 = 1.0;
    double fill_height_mm = 40.0;
    double container_wall_mm = 1.0;
    std::string container_wall_material = "G4_POLYETHYLENE";
};

struct SourceFoilLayer {
    std::string name;
    std::string material;
    double thickness_mm = 0;
    double density_g_cm3 = 0;
};

struct EncapsulationConfig {
    bool enabled = false;
    std::string preset = "bare";
    bool inverted = false;
    std::string body_material = "G4_PLEXIGLASS";
    double body_diameter_mm = 25.4;
    double body_thickness_mm = 3.18;
    double well_diameter_mm = 6.35;
    double window_thickness_mm = 0.38;
    std::string window_material = "G4_PLEXIGLASS";
    std::string plug_material = "Epoxy";
    double active_diameter_mm = 5.0;
    double active_thickness_mm = 0.10;
    std::string backing_material = "G4_PLEXIGLASS";
    double backing_thickness_mm = 0.0;
    std::vector<SourceFoilLayer> foil_layers; // Rear (+Z) to front (-Z).
    double active_plane_from_front_mm = 0;

    double FoilThicknessMm() const {
        double result = 0;
        for (const auto& layer : foil_layers) result += layer.thickness_mm;
        return result;
    }

    void ValidateFoils() const {
        if (foil_layers.empty()) {
            if (enabled && preset == "ez_type_m_foil_disk")
                throw std::invalid_argument("Type M source requires explicit foil_layers");
            return;
        }
        if (foil_layers.size() > 32 || !std::isfinite(body_diameter_mm) || body_diameter_mm <= 0 ||
            !std::isfinite(active_diameter_mm) || active_diameter_mm <= 0 || active_diameter_mm > body_diameter_mm)
            throw std::invalid_argument("Invalid composite foil disk dimensions");
        for (const auto& layer : foil_layers) {
            if (layer.material.empty() || !std::isfinite(layer.thickness_mm) || layer.thickness_mm <= 1e-6 ||
                !std::isfinite(layer.density_g_cm3) || layer.density_g_cm3 <= 0)
                throw std::invalid_argument("Foil layers require a material, thickness > 1 nm and positive density");
        }
        double total = FoilThicknessMm();
        if (!std::isfinite(active_plane_from_front_mm) || active_plane_from_front_mm <= 0 || active_plane_from_front_mm >= total)
            throw std::invalid_argument("Active foil plane must lie at an internal layer interface");
        double boundary = total;
        bool interfaceFound = false;
        for (size_t i = 0; i + 1 < foil_layers.size(); ++i) {
            boundary -= foil_layers[i].thickness_mm;
            if (std::abs(boundary - active_plane_from_front_mm) < 1e-9) interfaceFound = true;
        }
        if (!interfaceFound) throw std::invalid_argument("Active foil plane must coincide with a layer interface");
    }

    bool SameMaterials(const EncapsulationConfig& o) const {
        if (enabled != o.enabled || body_material != o.body_material || window_material != o.window_material ||
            backing_material != o.backing_material || plug_material != o.plug_material || foil_layers.size() != o.foil_layers.size()) return false;
        for (size_t i = 0; i < foil_layers.size(); ++i)
            if (foil_layers[i].material != o.foil_layers[i].material || foil_layers[i].density_g_cm3 != o.foil_layers[i].density_g_cm3) return false;
        return true;
    }

    bool SameGeometry(const EncapsulationConfig& o) const {
        if (!SameMaterials(o) || preset != o.preset || inverted != o.inverted || body_diameter_mm != o.body_diameter_mm ||
            body_thickness_mm != o.body_thickness_mm || well_diameter_mm != o.well_diameter_mm ||
            window_thickness_mm != o.window_thickness_mm || active_diameter_mm != o.active_diameter_mm ||
            active_thickness_mm != o.active_thickness_mm || backing_thickness_mm != o.backing_thickness_mm ||
            active_plane_from_front_mm != o.active_plane_from_front_mm) return false;
        for (size_t i = 0; i < foil_layers.size(); ++i)
            if (foil_layers[i].thickness_mm != o.foil_layers[i].thickness_mm) return false;
        return true;
    }
};

struct VialConfig {
    double outer_radius_mm = 12.0;
    double height_mm = 50.0;
};

struct MarinelliConfig {
    double outer_radius_mm = 65.0;
    double total_height_mm = 100.0;
    double well_depth_mm = 65.0;
    double annular_gap_mm = 2.0;
};

struct SourceConfig {
    int source_model_version = 0; // Legacy CLI input is accepted; output identifies current support.
    std::string source_signature;
    std::string timing_policy = "legacy_mean_lifetime_window_v1";
    bool evolve_activity = false;
    bool record_pulses = false;
    bool record_decay_photons = false;
    long long acquisition_history_offset = 0;
    std::string source_mode = "radioactive_decay"; // "radioactive_decay", "discrete_lines", "histogram_spectrum"
    std::string type = "discrete";      // "discrete" or "ion"
    std::string geometry = "point_disk"; // "point_disk", "cylinder_vial", "marinelli"
    std::string isotope = "Co60";
    int z = 27;
    int a = 60;
    int isomer_level = 0;
    double isomer_energy_kev = 0.0;
    std::string float_level_base;
    bool in_well = false;
    double disk_radius_mm = 2.5;
    std::vector<NuclideSourceConfig> nuclides;
    std::vector<DiscreteLine> discrete_lines;
    std::vector<SpectrumBin> spectrum_bins;
    double standoff_distance_mm = 1.0;
    double mono_energy_kev = 1332.5;
    double x_mm = 0.0;
    double y_mm = 0.0;
    double z_mm = 0.0;
    double theta_deg = 0.0;
    double phi_deg = 0.0;

    SourceMatrixConfig matrix;
    VialConfig vial;
    MarinelliConfig marinelli;
    EncapsulationConfig encapsulation;
};

inline std::vector<NuclideSourceConfig> ResolveEffectiveRadioactiveNuclides(const SourceConfig& src) {
    auto resolveFields = [](NuclideSourceConfig& n) {
        if (n.z <= 0 || n.a <= 0) {
            int rZ = 0, rA = 0, rIsoL = 0; double rIsoE = 0.0; std::string rFloat;
            if (ResolveNuclideByName(n.name, rZ, rA, rIsoL, rIsoE, &rFloat)) {
                n.z = rZ;
                n.a = rA;
                if (n.isomer_level == 0) n.isomer_level = rIsoL;
                if (n.isomer_energy_kev <= 0.0) n.isomer_energy_kev = rIsoE;
                if (n.float_level_base.empty()) n.float_level_base = rFloat;
            }
        }
        ValidateNuclideIsomerFields(n);
        if (n.z <= 0 || n.a <= 0 || n.a > 999) {
            throw std::invalid_argument("Unknown or invalid radioactive nuclide: '" + n.name + "'");
        }
        if (n.isomer_level > 0 && n.isomer_energy_kev <= 0.0) {
            throw std::invalid_argument("Isomer level " + std::to_string(n.isomer_level) +
                " for '" + n.name + "' requires a positive isomer_energy_kev");
        }
    };

    std::vector<NuclideSourceConfig> resolved;
    if (!src.nuclides.empty()) {
        for (auto n : src.nuclides) {
            resolveFields(n);
            resolved.push_back(std::move(n));
        }
        return resolved;
    }

    NuclideSourceConfig single;
    single.name = src.isotope;
    single.z = src.z;
    single.a = src.a;
    single.isomer_level = src.isomer_level;
    single.isomer_energy_kev = src.isomer_energy_kev;
    single.float_level_base = src.float_level_base;
    single.activity_kBq = 37.0;
    single.weight = 1.0;
    resolveFields(single);
    resolved.push_back(std::move(single));
    return resolved;
}

inline bool IsUnmigratedDelayedIsomerSource(const NuclideSourceConfig& n) {
    if (n.isomer_level != 0) return false;
    // Supported equilibrium inventories retain local decay-block ownership and are never forced to legacy timing.
    if (!n.support_preset_id.empty() || n.activity_model == "supported_equilibrium") return false;
    return (n.z == 55 && n.a == 137) || // Cs-137 -> Ba-137m
           (n.z == 58 && n.a == 144) || // Ce-144 -> Pr-144m
           (n.z == 42 && n.a == 99)  || // Mo-99  -> Tc-99m
           (n.z == 50 && n.a == 113) || // Sn-113 -> In-113m
           (n.z == 48 && n.a == 109) || // Cd-109 -> Ag-109m
           (n.z == 83 && n.a == 207) || // Bi-207 -> Pb-207m
           (n.z == 40 && n.a == 89)  || // Zr-89  -> Y-89m
           (n.z == 72 && n.a == 181) || // Hf-181 -> Ta-181[615.19/6.24]
           (n.z == 31 && n.a == 67)  || // Ga-67  -> Zn-67[93.312]
           (n.z == 55 && n.a == 136);   // Cs-136 -> Ba-136m
}

inline void ValidateRadioactiveDecayTiming(const SourceConfig& source) {
    if (source.source_mode != "radioactive_decay") return;
    std::vector<NuclideSourceConfig> fallback;
    const auto* list = &source.nuclides;
    if (list->empty()) {
        NuclideSourceConfig single;
        single.name = source.isotope;
        single.z = source.z;
        single.a = source.a;
        single.isomer_level = source.isomer_level;
        single.isomer_energy_kev = source.isomer_energy_kev;
        single.float_level_base = source.float_level_base;
        if ((single.z <= 0 || single.a <= 0) && !single.name.empty()) {
            int rZ = 0, rA = 0, rIsoL = 0; double rIsoE = 0.0; std::string rFloat;
            if (ResolveNuclideByName(single.name, rZ, rA, rIsoL, rIsoE, &rFloat)) {
                single.z = rZ; single.a = rA;
                if (single.isomer_level == 0) single.isomer_level = rIsoL;
            }
        }
        fallback.push_back(std::move(single));
        list = &fallback;
    }
    for (const auto& n : *list) {
        if ((n.support_preset_id == "th232_eq_extended_main_branches" || n.support_preset_id == "u238_eq_extended_main_branches") &&
            source.timing_policy != "local_decay_block_v1")
            throw std::invalid_argument("Extended actinide inventories require local decay-block timing");
        if (source.timing_policy == "local_decay_block_v1" && IsUnmigratedDelayedIsomerSource(n))
            throw std::invalid_argument("This delayed calibration source requires the explicit legacy timing policy");
        std::string name;
        for (char c : n.name) if (c != '-' && c != '_' && c != ' ')
            name += static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
        if (name == "th232series" || name == "th232progeny" || name == "u238series" || name == "u238progeny")
            throw std::invalid_argument("Series aliases require an explicit equilibrium inventory or photon source");
        if (n.activity_model == "supported_equilibrium" && !source.evolve_activity)
            throw std::invalid_argument("Supported equilibrium requires activity evolution");
    }
}

struct TrajectoryConfig {
    bool enabled = true;
    int max_events = 25;
};

struct MaterialElementConfig {
    std::string symbol = "H";
    double mass_fraction = 1.0;
};

struct CustomMaterialConfig {
    std::string id = "";
    std::string name = "";
    double density_g_cm3 = 1.0;
    std::string category = "General";
    std::vector<MaterialElementConfig> elements;
};

struct CustomEnvironmentObjectConfig {
    std::string id = "";
    std::string name = "";
    bool enabled = true;
    bool accessory_object = false;
    std::string shape = "cylinder";
    std::string material = "G4_Pb";
    double radius_mm = 0.0;
    double inner_radius_mm = 0.0;
    double outer_radius_mm = 0.0;
    double height_mm = 0.0;
    double start_phi_deg = 0.0;
    double delta_phi_deg = 360.0;
    double inner_radius_bottom_mm = 0.0;
    double outer_radius_bottom_mm = 0.0;
    double inner_radius_top_mm = 0.0;
    double outer_radius_top_mm = 0.0;
    double size_x_mm = 0.0;
    double size_y_mm = 0.0;
    double size_z_mm = 0.0;
    double outer_size_x_mm = 0.0;
    double outer_size_y_mm = 0.0;
    double outer_size_z_mm = 0.0;
    double wall_thickness_mm = 0.0;
    std::string open_ends = "none";
    double x_mm = 0.0;
    double y_mm = 0.0;
    double z_mm = 0.0;
    double rot_x_deg = 0.0;
    double rot_y_deg = 0.0;
    double rot_z_deg = 0.0;

    static bool NearVal(double a, double b, double eps = 1e-6) {
        return std::abs(a - b) <= eps;
    }

    static std::string NormalizeToken(const std::string& raw) {
        size_t start = 0;
        while (start < raw.size() && std::isspace(static_cast<unsigned char>(raw[start]))) ++start;
        size_t end = raw.size();
        while (end > start && std::isspace(static_cast<unsigned char>(raw[end - 1]))) --end;
        std::string out;
        out.reserve(end - start);
        for (size_t i = start; i < end; ++i) {
            out += static_cast<char>(std::tolower(static_cast<unsigned char>(raw[i])));
        }
        return out;
    }

    std::string NormalizedShape() const { return NormalizeToken(shape); }
    std::string NormalizedOpenEnds() const { return NormalizeToken(open_ends); }

    double EffectiveSphereOuterRadiusMm() const {
        return outer_radius_mm > 0.0 ? outer_radius_mm : radius_mm;
    }

    double MaxBoundingRadiusMm() const {
        const std::string s = NormalizedShape();
        if (s == "cylinder") {
            return std::hypot(std::max(0.0, radius_mm), 0.5 * std::max(0.0, height_mm));
        }
        if (s == "tube") {
            return std::hypot(std::max(0.0, outer_radius_mm), 0.5 * std::max(0.0, height_mm));
        }
        if (s == "cone") {
            const double rMax = std::max({0.0, outer_radius_bottom_mm, outer_radius_top_mm});
            return std::hypot(rMax, 0.5 * std::max(0.0, height_mm));
        }
        if (s == "sphere") {
            return std::max(0.0, EffectiveSphereOuterRadiusMm());
        }
        if (s == "box") {
            const double sx = std::max(0.0, size_x_mm);
            const double sy = std::max(0.0, size_y_mm);
            const double sz = std::max(0.0, size_z_mm);
            return 0.5 * std::sqrt(sx * sx + sy * sy + sz * sz);
        }
        if (s == "hollow_box") {
            const double sx = std::max(0.0, outer_size_x_mm);
            const double sy = std::max(0.0, outer_size_y_mm);
            const double sz = std::max(0.0, outer_size_z_mm);
            return 0.5 * std::sqrt(sx * sx + sy * sy + sz * sz);
        }
        return 0.0;
    }

    void Validate() const {
        auto label = [&]() -> std::string {
            if (!name.empty()) return name;
            if (!id.empty()) return id;
            return "custom_object";
        };
        auto checkFinite = [&](double v, const char* field) {
            if (!std::isfinite(v))
                throw std::invalid_argument(label() + ": " + field + " must be finite");
        };
        auto checkPositive = [&](double v, const char* field) {
            if (!std::isfinite(v) || v <= 0.0)
                throw std::invalid_argument(label() + ": " + field + " must be finite and > 0");
        };
        auto checkNonNegative = [&](double v, const char* field) {
            if (!std::isfinite(v) || v < 0.0)
                throw std::invalid_argument(label() + ": " + field + " must be finite and >= 0");
        };

        checkFinite(x_mm, "x_mm");
        checkFinite(y_mm, "y_mm");
        checkFinite(z_mm, "z_mm");
        checkFinite(rot_x_deg, "rot_x_deg");
        checkFinite(rot_y_deg, "rot_y_deg");
        checkFinite(rot_z_deg, "rot_z_deg");
        checkFinite(start_phi_deg, "start_phi_deg");
        if (!std::isfinite(delta_phi_deg) || delta_phi_deg <= 0.0 || delta_phi_deg > 360.0) {
            throw std::invalid_argument(label() + ": delta_phi_deg must be finite and within (0, 360]");
        }
        if (material.empty()) {
            throw std::invalid_argument(label() + ": material must not be empty");
        }

        const std::string s = NormalizedShape();
        if (s == "cylinder") {
            checkPositive(radius_mm, "radius_mm");
            checkPositive(height_mm, "height_mm");
        } else if (s == "tube") {
            checkNonNegative(inner_radius_mm, "inner_radius_mm");
            checkPositive(outer_radius_mm, "outer_radius_mm");
            if (inner_radius_mm >= outer_radius_mm)
                throw std::invalid_argument(label() + ": inner_radius_mm must be < outer_radius_mm");
            checkPositive(height_mm, "height_mm");
        } else if (s == "cone") {
            checkNonNegative(inner_radius_bottom_mm, "inner_radius_bottom_mm");
            checkNonNegative(outer_radius_bottom_mm, "outer_radius_bottom_mm");
            checkNonNegative(inner_radius_top_mm, "inner_radius_top_mm");
            checkNonNegative(outer_radius_top_mm, "outer_radius_top_mm");
            checkPositive(height_mm, "height_mm");
            if (outer_radius_bottom_mm <= 0.0 && outer_radius_top_mm <= 0.0)
                throw std::invalid_argument(label() + ": cone must have positive outer radius on at least one end");
            if (outer_radius_bottom_mm > 0.0 && inner_radius_bottom_mm >= outer_radius_bottom_mm)
                throw std::invalid_argument(label() + ": inner_radius_bottom_mm must be < outer_radius_bottom_mm");
            if (outer_radius_bottom_mm == 0.0 && inner_radius_bottom_mm > 0.0)
                throw std::invalid_argument(label() + ": inner_radius_bottom_mm must be 0 when outer_radius_bottom_mm is 0");
            if (outer_radius_top_mm > 0.0 && inner_radius_top_mm >= outer_radius_top_mm)
                throw std::invalid_argument(label() + ": inner_radius_top_mm must be < outer_radius_top_mm");
            if (outer_radius_top_mm == 0.0 && inner_radius_top_mm > 0.0)
                throw std::invalid_argument(label() + ": inner_radius_top_mm must be 0 when outer_radius_top_mm is 0");
        } else if (s == "sphere") {
            checkNonNegative(inner_radius_mm, "inner_radius_mm");
            checkNonNegative(outer_radius_mm, "outer_radius_mm");
            checkNonNegative(radius_mm, "radius_mm");
            const double effectiveOuter = EffectiveSphereOuterRadiusMm();
            checkPositive(effectiveOuter, "outer_radius_mm");
            if (inner_radius_mm >= effectiveOuter)
                throw std::invalid_argument(label() + ": sphere inner_radius_mm must be < outer radius");
        } else if (s == "box") {
            checkPositive(size_x_mm, "size_x_mm");
            checkPositive(size_y_mm, "size_y_mm");
            checkPositive(size_z_mm, "size_z_mm");
        } else if (s == "hollow_box") {
            checkPositive(outer_size_x_mm, "outer_size_x_mm");
            checkPositive(outer_size_y_mm, "outer_size_y_mm");
            checkPositive(outer_size_z_mm, "outer_size_z_mm");
            checkPositive(wall_thickness_mm, "wall_thickness_mm");
            const std::string oe = NormalizedOpenEnds();
            if (oe != "none" && oe != "z_ends")
                throw std::invalid_argument(label() + ": open_ends must be 'none' or 'z_ends'");
            const double minHalfSpan = 0.5 * std::min({outer_size_x_mm, outer_size_y_mm, outer_size_z_mm});
            if (wall_thickness_mm >= minHalfSpan)
                throw std::invalid_argument(label() + ": wall_thickness_mm must be < half of smallest outer size");
        } else {
            throw std::invalid_argument(label() + ": unsupported custom object shape '" + shape + "'");
        }
    }

    // Geometry, dimensions, material, and transform comparison (explicitly excludes cosmetic id/name).
    bool operator==(const CustomEnvironmentObjectConfig& o) const {
        return enabled == o.enabled &&
               accessory_object == o.accessory_object &&
               NormalizedShape() == o.NormalizedShape() &&
               material == o.material &&
               NearVal(radius_mm, o.radius_mm) &&
               NearVal(inner_radius_mm, o.inner_radius_mm) &&
               NearVal(outer_radius_mm, o.outer_radius_mm) &&
               NearVal(height_mm, o.height_mm) &&
               NearVal(start_phi_deg, o.start_phi_deg) &&
               NearVal(delta_phi_deg, o.delta_phi_deg) &&
               NearVal(inner_radius_bottom_mm, o.inner_radius_bottom_mm) &&
               NearVal(outer_radius_bottom_mm, o.outer_radius_bottom_mm) &&
               NearVal(inner_radius_top_mm, o.inner_radius_top_mm) &&
               NearVal(outer_radius_top_mm, o.outer_radius_top_mm) &&
               NearVal(size_x_mm, o.size_x_mm) &&
               NearVal(size_y_mm, o.size_y_mm) &&
               NearVal(size_z_mm, o.size_z_mm) &&
               NearVal(outer_size_x_mm, o.outer_size_x_mm) &&
               NearVal(outer_size_y_mm, o.outer_size_y_mm) &&
               NearVal(outer_size_z_mm, o.outer_size_z_mm) &&
               NearVal(wall_thickness_mm, o.wall_thickness_mm) &&
               NormalizedOpenEnds() == o.NormalizedOpenEnds() &&
               NearVal(x_mm, o.x_mm) &&
               NearVal(y_mm, o.y_mm) &&
               NearVal(z_mm, o.z_mm) &&
               NearVal(rot_x_deg, o.rot_x_deg) &&
               NearVal(rot_y_deg, o.rot_y_deg) &&
               NearVal(rot_z_deg, o.rot_z_deg);
    }

    bool operator!=(const CustomEnvironmentObjectConfig& o) const {
        return !(*this == o);
    }
};

struct EnvironmentConfig {
    std::string preset = "bare"; // Legacy fallback: "bare", "lead_shield", "graded_shield", "counting_room", "custom"
    std::string shield_enclosure = "none"; // "none", "lead_castle", "graded_cave" (or legacy "lead_shield", "graded_shield")
    std::string surroundings = "open_atmosphere"; // "open_atmosphere", "vacuum_chamber", "counting_room"
    std::string atmosphere = "air"; // "air" (G4_AIR) or "vacuum" / "void" (G4_Galactic)
    std::string shield_material = "G4_Pb";
    std::string tin_liner_material = "G4_Sn";
    std::string copper_liner_material = "G4_Cu";
    std::string table_material = "G4_Al";
    std::string wall_material = "G4_CONCRETE";
    double lead_thickness_mm = 100.0;
    double tin_thickness_mm = 0.0;
    double copper_thickness_mm = 0.0;
    double cavity_radius_mm = 100.0;
    double cavity_height_mm = 350.0;
    double table_thickness_mm = 25.0;
    double table_width_mm = 800.0;
    double table_height_mm = 750.0;
    double room_distance_m = 1.8;
    double ceiling_height_m = 3.6;
    double wall_thickness_mm = 150.0;
    std::vector<CustomEnvironmentObjectConfig> custom_objects;

    void ApplyPresetDefaults() {
        if (shield_enclosure == "lead_castle" || shield_enclosure == "lead_shield") {
            if (lead_thickness_mm <= 0.0) lead_thickness_mm = 100.0;
        } else if (shield_enclosure == "graded_cave" || shield_enclosure == "graded_shield") {
            if (lead_thickness_mm <= 0.0) lead_thickness_mm = 100.0;
            if (tin_thickness_mm <= 0.0) tin_thickness_mm = 1.5;
            if (copper_thickness_mm <= 0.0) copper_thickness_mm = 1.0;
        } else if (shield_enclosure == "none" || shield_enclosure == "bare") {
            lead_thickness_mm = 0.0;
            tin_thickness_mm = 0.0;
            copper_thickness_mm = 0.0;
        }

        if (surroundings == "counting_room" || surroundings == "lab_bench") {
            if (table_thickness_mm <= 0.0) table_thickness_mm = 25.0;
            if (table_height_mm <= 0.0) table_height_mm = 750.0;
            if (room_distance_m <= 0.0) room_distance_m = 1.8;
            if (ceiling_height_m <= 0.0) ceiling_height_m = 3.6;
            if (wall_thickness_mm <= 0.0) wall_thickness_mm = 150.0;
        } else if (surroundings == "vacuum_chamber") {
            atmosphere = "vacuum";
        }

        // Backward compatibility fallback for legacy 'preset' when shield_enclosure / surroundings were unassigned
        if (shield_enclosure == "none" && surroundings == "open_atmosphere") {
            if (preset == "bare" || preset == "bare_air" || preset == "floating_in_air") {
                lead_thickness_mm = 0.0;
                tin_thickness_mm = 0.0;
                copper_thickness_mm = 0.0;
            } else if (preset == "lead_shield" || preset == "standard_lead" || preset == "lead_castle") {
                shield_enclosure = "lead_castle";
                if (lead_thickness_mm <= 0.0) lead_thickness_mm = 100.0;
                tin_thickness_mm = 0.0;
                copper_thickness_mm = 0.0;
            } else if (preset == "graded_shield" || preset == "graded_cave") {
                shield_enclosure = "graded_cave";
                if (lead_thickness_mm <= 0.0) lead_thickness_mm = 100.0;
                if (tin_thickness_mm <= 0.0) tin_thickness_mm = 1.5;
                if (copper_thickness_mm <= 0.0) copper_thickness_mm = 1.0;
            } else if (preset == "counting_room" || preset == "lab_bench") {
                surroundings = "counting_room";
                lead_thickness_mm = 0.0;
                tin_thickness_mm = 0.0;
                copper_thickness_mm = 0.0;
                if (table_thickness_mm <= 0.0) table_thickness_mm = 25.0;
                if (table_height_mm <= 0.0) table_height_mm = 750.0;
                if (room_distance_m <= 0.0) room_distance_m = 1.8;
                if (ceiling_height_m <= 0.0) ceiling_height_m = 3.6;
                if (wall_thickness_mm <= 0.0) wall_thickness_mm = 150.0;
            }
        }
    }

    bool IsShieldEnclosure() const {
        return shield_enclosure == "lead_castle" || shield_enclosure == "graded_cave"
            || shield_enclosure == "lead_shield" || shield_enclosure == "graded_shield"
            || (shield_enclosure != "none" && shield_enclosure != "bare" && lead_thickness_mm > 0.0)
            || preset == "lead_shield" || preset == "graded_shield"
            || (preset == "custom" && lead_thickness_mm > 0.0);
    }
    bool IsGraded() const {
        return shield_enclosure == "graded_cave" || shield_enclosure == "graded_shield"
            || (IsShieldEnclosure() && (tin_thickness_mm > 0.0 || copper_thickness_mm > 0.0))
            || preset == "graded_shield"
            || (preset == "custom" && (tin_thickness_mm > 0.0 || copper_thickness_mm > 0.0));
    }
    bool IsCountingRoom() const {
        return surroundings == "counting_room" || surroundings == "lab_bench" || preset == "counting_room" || preset == "lab_bench";
    }

    std::vector<const CustomEnvironmentObjectConfig*> EnabledCustomObjects() const {
        std::vector<const CustomEnvironmentObjectConfig*> active;
        for (const auto& obj : custom_objects) {
            if (obj.enabled) active.push_back(&obj);
        }
        return active;
    }

    void ValidateCustomObjects() const {
        for (const auto& obj : custom_objects) {
            obj.Validate();
        }
    }

    bool HasSameCustomObjectMaterials(const EnvironmentConfig& o) const {
        auto a = EnabledCustomObjects();
        auto b = o.EnabledCustomObjects();
        if (a.size() != b.size()) return false;
        for (size_t i = 0; i < a.size(); ++i) {
            if (a[i]->material != b[i]->material) return false;
        }
        return true;
    }

    bool operator==(const EnvironmentConfig& o) const {
        auto nearVal = [](double a, double b) { return CustomEnvironmentObjectConfig::NearVal(a, b); };
        if (preset != o.preset ||
            shield_enclosure != o.shield_enclosure ||
            surroundings != o.surroundings ||
            atmosphere != o.atmosphere ||
            shield_material != o.shield_material ||
            tin_liner_material != o.tin_liner_material ||
            copper_liner_material != o.copper_liner_material ||
            table_material != o.table_material ||
            wall_material != o.wall_material ||
            !nearVal(lead_thickness_mm, o.lead_thickness_mm) ||
            !nearVal(tin_thickness_mm, o.tin_thickness_mm) ||
            !nearVal(copper_thickness_mm, o.copper_thickness_mm) ||
            !nearVal(cavity_radius_mm, o.cavity_radius_mm) ||
            !nearVal(cavity_height_mm, o.cavity_height_mm) ||
            !nearVal(table_thickness_mm, o.table_thickness_mm) ||
            !nearVal(table_width_mm, o.table_width_mm) ||
            !nearVal(table_height_mm, o.table_height_mm) ||
            !nearVal(room_distance_m, o.room_distance_m) ||
            !nearVal(ceiling_height_m, o.ceiling_height_m) ||
            !nearVal(wall_thickness_mm, o.wall_thickness_mm)) {
            return false;
        }
        auto a = EnabledCustomObjects();
        auto b = o.EnabledCustomObjects();
        if (a.size() != b.size()) return false;
        for (size_t i = 0; i < a.size(); ++i) {
            if (!(*a[i] == *b[i])) return false;
        }
        return true;
    }

    bool operator!=(const EnvironmentConfig& o) const {
        return !(*this == o);
    }
};

struct SimConfig {
    PhysicsConfig physics;
    long long nEvents = 100000;
    int nThreads = 4;
    long long seed = 12345;
    int nChannels = 2048;
    double maxEnergy_keV = 3000.0;
    std::string outputPath = "spectrum.json";
    bool emitProgress = false;
    bool profile_transport = false;
    bool streamOutput = false;
    bool preservePrngState = false;
    bool restorePrngAfterRun = false;
    std::string saveEngineStatusPath = "";
    std::string restoreEngineStatusPath = "";
    double time_window_seconds = 10.0e-6;

    DetectorConfig detector;
    SourceConfig source;
    EnvironmentConfig environment;
    TrajectoryConfig record_trajectories;
    std::vector<CustomMaterialConfig> custom_materials;

    static bool NearVal(double a, double b, double eps = 1e-6) {
        return std::abs(a - b) <= eps;
    }

    bool HasSameCustomMaterials(const SimConfig& o) const {
        if (custom_materials.size() != o.custom_materials.size()) return false;
        for (size_t i = 0; i < custom_materials.size(); ++i) {
            if (custom_materials[i].id != o.custom_materials[i].id ||
                custom_materials[i].name != o.custom_materials[i].name ||
                custom_materials[i].density_g_cm3 != o.custom_materials[i].density_g_cm3 ||
                custom_materials[i].elements.size() != o.custom_materials[i].elements.size()) return false;
            for (size_t j = 0; j < custom_materials[i].elements.size(); ++j) {
                if (custom_materials[i].elements[j].symbol != o.custom_materials[i].elements[j].symbol ||
                    custom_materials[i].elements[j].mass_fraction != o.custom_materials[i].elements[j].mass_fraction)
                    return false;
            }
        }
        return true;
    }

    bool HasSameMaterials(const SimConfig& o) const {
        if (!HasSameCustomMaterials(o) ||
            !source.encapsulation.SameMaterials(o.source.encapsulation) ||
            !environment.HasSameCustomObjectMaterials(o.environment)) {
            return false;
        }
        return detector.material == o.detector.material &&
               detector.scintillator.pmt_density_g_cm3 == o.detector.scintillator.pmt_density_g_cm3 &&
               detector.allow_density_override == o.detector.allow_density_override &&
               NearVal(detector.density_g_cm3, o.detector.density_g_cm3) &&
               detector.window_material == o.detector.window_material &&
               detector.scintillator.optical_window_material == o.detector.scintillator.optical_window_material &&
               detector.well.liner_material == o.detector.well.liner_material &&
               environment.atmosphere == o.environment.atmosphere &&
               environment.shield_material == o.environment.shield_material &&
               environment.tin_liner_material == o.environment.tin_liner_material &&
               environment.copper_liner_material == o.environment.copper_liner_material &&
               environment.table_material == o.environment.table_material &&
               environment.wall_material == o.environment.wall_material &&
               source.matrix.material == o.source.matrix.material &&
               NearVal(source.matrix.density_g_cm3, o.source.matrix.density_g_cm3);
    }

    bool HasSameGeometry(const SimConfig& o) const {
        if (!HasSameMaterials(o) || !source.encapsulation.SameGeometry(o.source.encapsulation)) return false;
        if (detector.shape != o.detector.shape || detector.independent_geometry != o.detector.independent_geometry ||
            detector.expanded_coaxial != o.detector.expanded_coaxial ||
            !NearVal(detector.width_mm,o.detector.width_mm) || !NearVal(detector.height_mm,o.detector.height_mm) || !NearVal(detector.thickness_mm,o.detector.thickness_mm) ||
            !NearVal(detector.front_dead_layer_mm,o.detector.front_dead_layer_mm) || !NearVal(detector.side_dead_layer_mm,o.detector.side_dead_layer_mm) || !NearVal(detector.rear_dead_layer_mm,o.detector.rear_dead_layer_mm)) return false;
        if (detector.topology != o.detector.topology ||
            !NearVal(detector.radius_mm, o.detector.radius_mm) ||
            !NearVal(detector.length_mm, o.detector.length_mm) ||
            !NearVal(detector.reflector_thickness_mm, o.detector.reflector_thickness_mm) ||
            !NearVal(detector.casing_thickness_mm, o.detector.casing_thickness_mm) ||
            !NearVal(detector.window_thickness_mm, o.detector.window_thickness_mm) ||
            !NearVal(detector.light_guide_thickness_mm, o.detector.light_guide_thickness_mm) ||
            !NearVal(detector.x_mm, o.detector.x_mm) ||
            !NearVal(detector.y_mm, o.detector.y_mm) ||
            !NearVal(detector.z_mm, o.detector.z_mm) ||
            !NearVal(detector.theta_deg, o.detector.theta_deg) ||
            !NearVal(detector.phi_deg, o.detector.phi_deg)) {
            return false;
        }
        if (!NearVal(detector.well.radius_mm, o.detector.well.radius_mm) ||
            !NearVal(detector.well.depth_mm, o.detector.well.depth_mm) ||
            !NearVal(detector.well.liner_thickness_mm, o.detector.well.liner_thickness_mm)) {
            return false;
        }
        if (!NearVal(detector.coaxial.core_radius_mm, o.detector.coaxial.core_radius_mm) ||
            !NearVal(detector.coaxial.core_depth_mm, o.detector.coaxial.core_depth_mm) ||
            !NearVal(detector.coaxial.outer_dead_layer_mm, o.detector.coaxial.outer_dead_layer_mm) ||
            !NearVal(detector.coaxial.inner_dead_layer_mm, o.detector.coaxial.inner_dead_layer_mm) ||
            !NearVal(detector.coaxial.bullet_radius_mm, o.detector.coaxial.bullet_radius_mm) ||
            !NearVal(detector.coaxial.bore_tip_radius_mm, o.detector.coaxial.bore_tip_radius_mm) ||
            !NearVal(detector.coaxial.contact_pin_radius_mm, o.detector.coaxial.contact_pin_radius_mm) ||
            !NearVal(detector.coaxial.contact_pin_length_mm, o.detector.coaxial.contact_pin_length_mm) ||
            !NearVal(detector.coaxial.copper_cup_thickness_mm, o.detector.coaxial.copper_cup_thickness_mm) ||
            !NearVal(detector.coaxial.copper_cup_length_mm, o.detector.coaxial.copper_cup_length_mm) ||
            !NearVal(detector.coaxial.copper_cup_bottom_mm, o.detector.coaxial.copper_cup_bottom_mm)) {
            return false;
        }
        if (!NearVal(detector.scintillator.optical_window_thickness_mm, o.detector.scintillator.optical_window_thickness_mm) ||
            detector.scintillator.optical_window_material != o.detector.scintillator.optical_window_material ||
            detector.scintillator.enable_pmt_backscatter != o.detector.scintillator.enable_pmt_backscatter ||
            !NearVal(detector.scintillator.pmt_length_mm, o.detector.scintillator.pmt_length_mm) ||
            !NearVal(detector.scintillator.pmt_density_g_cm3, o.detector.scintillator.pmt_density_g_cm3)) {
            return false;
        }
        if (environment != o.environment) {
            return false;
        }
        if (source.geometry != o.source.geometry ||
            source.in_well != o.source.in_well ||
            !NearVal(source.disk_radius_mm, o.source.disk_radius_mm) ||
            !NearVal(source.standoff_distance_mm, o.source.standoff_distance_mm) ||
            !NearVal(source.x_mm, o.source.x_mm) ||
            !NearVal(source.y_mm, o.source.y_mm) ||
            !NearVal(source.z_mm, o.source.z_mm) ||
            !NearVal(source.theta_deg, o.source.theta_deg) ||
            !NearVal(source.phi_deg, o.source.phi_deg) ||
            !NearVal(source.matrix.fill_height_mm, o.source.matrix.fill_height_mm) ||
            !NearVal(source.matrix.container_wall_mm, o.source.matrix.container_wall_mm) ||
            !NearVal(source.vial.outer_radius_mm, o.source.vial.outer_radius_mm) ||
            !NearVal(source.vial.height_mm, o.source.vial.height_mm) ||
            !NearVal(source.marinelli.outer_radius_mm, o.source.marinelli.outer_radius_mm) ||
            !NearVal(source.marinelli.total_height_mm, o.source.marinelli.total_height_mm) ||
            !NearVal(source.marinelli.well_depth_mm, o.source.marinelli.well_depth_mm) ||
            !NearVal(source.marinelli.annular_gap_mm, o.source.marinelli.annular_gap_mm)) {
            return false;
        }
        return true;
    }

    bool LoadFromJson(const std::string& path) {
        std::ifstream file(path);
        if (!file.is_open()) {
            std::cerr << "[ERROR] Could not open config file: " << path << std::endl;
            return false;
        }

        std::stringstream ss;
        ss << file.rdbuf();
        return LoadFromJsonString(ss.str());
    }

    bool LoadFromJsonString(const std::string& content, std::string* outError = nullptr) {
        try {
            return LoadFromJsonValue(json::Parser::parse(content), outError);
        } catch (const std::exception& ex) {
            std::cerr << "[ERROR] Exception parsing config JSON: " << ex.what() << std::endl;
            if (outError) *outError = ex.what();
            return false;
        }
    }

    bool LoadFromJsonValue(const json::Value& root, std::string* outError = nullptr,
                           bool updateRunTiming = true) {
        try {
            if (root.has("profile_transport")) profile_transport = root["profile_transport"].get_bool(false);
            if (root.has("physics")) physics.Load(root["physics"]);
            if (!root.is_object()) {
                if (outError) *outError = "Root JSON token is not an object";
                return false;
            }

            // 1. run section
            if (root.has("run")) {
                auto run = root["run"];
                if (run.has("events")) nEvents = run["events"].get_int64(nEvents);
                if (run.has("threads")) nThreads = run["threads"].get_int(nThreads);
                if (run.has("seed")) seed = run["seed"].get_int64(seed);
                if (run.has("preserve_prng")) preservePrngState = run["preserve_prng"].get_bool(preservePrngState);
                if (run.has("restore_prng_after_run")) restorePrngAfterRun = run["restore_prng_after_run"].get_bool(restorePrngAfterRun);
                if (run.has("save_engine_status")) saveEngineStatusPath = run["save_engine_status"].get_string(saveEngineStatusPath);
                if (run.has("restore_engine_status")) restoreEngineStatusPath = run["restore_engine_status"].get_string(restoreEngineStatusPath);
                if (run.has("time_window_seconds")) time_window_seconds = run["time_window_seconds"].get_double(time_window_seconds);
                else if (run.has("coincidence_window_seconds")) time_window_seconds = run["coincidence_window_seconds"].get_double(time_window_seconds);
                else if (run.has("time_window_us")) time_window_seconds = run["time_window_us"].get_double(10.0) * 1.0e-6;
                else if (run.has("coincidence_window_us")) time_window_seconds = run["coincidence_window_us"].get_double(10.0) * 1.0e-6;
            }

            // 2. detector section
            if (root.has("detector")) {
                auto det = root["detector"];
                // Missing new fields mean the historical cylindrical geometry.
                detector.shape = det.has("shape") ? det["shape"].get_string("cylindrical") : "cylindrical";
                detector.independent_geometry = det.has("independent_geometry") && det["independent_geometry"].get_bool(false);
                detector.allow_density_override = det.has("allow_density_override") && det["allow_density_override"].get_bool(false);
                detector.expanded_coaxial = det.has("expanded_coaxial") && det["expanded_coaxial"].get_bool(false);
                detector.width_mm = det.has("width_mm") ? det["width_mm"].get_double(15) : 15;
                detector.height_mm = det.has("height_mm") ? det["height_mm"].get_double(15) : 15;
                detector.thickness_mm = det.has("thickness_mm") ? det["thickness_mm"].get_double(10) : 10;
                detector.front_dead_layer_mm = det.has("front_dead_layer_mm") ? det["front_dead_layer_mm"].get_double(0) : 0;
                detector.side_dead_layer_mm = det.has("side_dead_layer_mm") ? det["side_dead_layer_mm"].get_double(0) : 0;
                detector.rear_dead_layer_mm = det.has("rear_dead_layer_mm") ? det["rear_dead_layer_mm"].get_double(0) : 0;
                if (det.has("topology")) detector.topology = det["topology"].get_string(detector.topology);
                if (det.has("material")) detector.material = det["material"].get_string(detector.material);
                if (det.has("density_g_cm3")) detector.density_g_cm3 = det["density_g_cm3"].get_double(detector.density_g_cm3);
                if (det.has("radius_mm")) detector.radius_mm = det["radius_mm"].get_double(detector.radius_mm);
                if (det.has("length_mm")) detector.length_mm = det["length_mm"].get_double(detector.length_mm);
                if (det.has("reflector_thickness_mm")) detector.reflector_thickness_mm = det["reflector_thickness_mm"].get_double(detector.reflector_thickness_mm);
                if (det.has("casing_thickness_mm")) detector.casing_thickness_mm = det["casing_thickness_mm"].get_double(detector.casing_thickness_mm);
                if (det.has("window_thickness_mm")) detector.window_thickness_mm = det["window_thickness_mm"].get_double(detector.window_thickness_mm);
                if (det.has("window_material")) detector.window_material = det["window_material"].get_string(detector.window_material);
                if (det.has("light_guide_thickness_mm")) detector.light_guide_thickness_mm = det["light_guide_thickness_mm"].get_double(detector.light_guide_thickness_mm);
                if (det.has("x_mm")) detector.x_mm = det["x_mm"].get_double(detector.x_mm);
                else if (det.has("x")) detector.x_mm = det["x"].get_double(detector.x_mm);
                if (det.has("y_mm")) detector.y_mm = det["y_mm"].get_double(detector.y_mm);
                else if (det.has("y")) detector.y_mm = det["y"].get_double(detector.y_mm);
                if (det.has("z_mm")) detector.z_mm = det["z_mm"].get_double(detector.z_mm);
                else if (det.has("z")) detector.z_mm = det["z"].get_double(detector.z_mm);
                if (det.has("theta_deg")) detector.theta_deg = det["theta_deg"].get_double(detector.theta_deg);
                else if (det.has("theta")) detector.theta_deg = det["theta"].get_double(detector.theta_deg);
                else if (det.has("tilt_deg")) detector.theta_deg = det["tilt_deg"].get_double(detector.theta_deg);
                if (det.has("phi_deg")) detector.phi_deg = det["phi_deg"].get_double(detector.phi_deg);
                else if (det.has("phi")) detector.phi_deg = det["phi"].get_double(detector.phi_deg);
                else if (det.has("azimuth_deg")) detector.phi_deg = det["azimuth_deg"].get_double(detector.phi_deg);

                if (detector.window_thickness_mm < 0.0) {
                    detector.window_thickness_mm = detector.casing_thickness_mm;
                }

                if (det.has("well")) {
                    auto w = det["well"];
                    if (w.has("radius_mm")) detector.well.radius_mm = w["radius_mm"].get_double(detector.well.radius_mm);
                    if (w.has("depth_mm")) detector.well.depth_mm = w["depth_mm"].get_double(detector.well.depth_mm);
                    if (w.has("liner_thickness_mm")) detector.well.liner_thickness_mm = w["liner_thickness_mm"].get_double(detector.well.liner_thickness_mm);
                    if (w.has("liner_material")) detector.well.liner_material = w["liner_material"].get_string(detector.well.liner_material);
                }

                if (det.has("coaxial")) {
                    auto cx = det["coaxial"];
                    if (cx.has("core_radius_mm")) detector.coaxial.core_radius_mm = cx["core_radius_mm"].get_double(detector.coaxial.core_radius_mm);
                    if (cx.has("core_depth_mm")) detector.coaxial.core_depth_mm = cx["core_depth_mm"].get_double(detector.coaxial.core_depth_mm);
                    if (cx.has("outer_dead_layer_mm")) detector.coaxial.outer_dead_layer_mm = cx["outer_dead_layer_mm"].get_double(detector.coaxial.outer_dead_layer_mm);
                    if (cx.has("inner_dead_layer_mm")) detector.coaxial.inner_dead_layer_mm = cx["inner_dead_layer_mm"].get_double(detector.coaxial.inner_dead_layer_mm);
                    if (cx.has("bullet_radius_mm")) detector.coaxial.bullet_radius_mm = cx["bullet_radius_mm"].get_double(detector.coaxial.bullet_radius_mm);
                    if (cx.has("bore_tip_radius_mm")) detector.coaxial.bore_tip_radius_mm = cx["bore_tip_radius_mm"].get_double(detector.coaxial.bore_tip_radius_mm);
                    else if (cx.has("bore_rounding_radius_mm")) detector.coaxial.bore_tip_radius_mm = cx["bore_rounding_radius_mm"].get_double(detector.coaxial.bore_tip_radius_mm);
                    if (cx.has("contact_pin_radius_mm")) detector.coaxial.contact_pin_radius_mm = cx["contact_pin_radius_mm"].get_double(detector.coaxial.contact_pin_radius_mm);
                    if (cx.has("contact_pin_length_mm")) detector.coaxial.contact_pin_length_mm = cx["contact_pin_length_mm"].get_double(detector.coaxial.contact_pin_length_mm);
                    if (cx.has("copper_cup_thickness_mm")) detector.coaxial.copper_cup_thickness_mm = cx["copper_cup_thickness_mm"].get_double(detector.coaxial.copper_cup_thickness_mm);
                    if (cx.has("copper_cup_length_mm")) detector.coaxial.copper_cup_length_mm = cx["copper_cup_length_mm"].get_double(detector.coaxial.copper_cup_length_mm);
                    if (cx.has("copper_cup_bottom_mm")) detector.coaxial.copper_cup_bottom_mm = cx["copper_cup_bottom_mm"].get_double(detector.coaxial.copper_cup_bottom_mm);
                }

                if (det.has("scintillator")) {
                    auto sc = det["scintillator"];
                    if (sc.has("optical_window_thickness_mm")) {
                        detector.scintillator.optical_window_thickness_mm = sc["optical_window_thickness_mm"].get_double(detector.scintillator.optical_window_thickness_mm);
                        detector.light_guide_thickness_mm = detector.scintillator.optical_window_thickness_mm;
                    } else if (det.has("light_guide_thickness_mm")) {
                        detector.scintillator.optical_window_thickness_mm = detector.light_guide_thickness_mm;
                    }
                    if (sc.has("optical_window_material")) detector.scintillator.optical_window_material = sc["optical_window_material"].get_string(detector.scintillator.optical_window_material);
                    if (sc.has("enable_pmt_backscatter")) detector.scintillator.enable_pmt_backscatter = sc["enable_pmt_backscatter"].get_bool(detector.scintillator.enable_pmt_backscatter);
                    if (sc.has("pmt_length_mm")) detector.scintillator.pmt_length_mm = sc["pmt_length_mm"].get_double(detector.scintillator.pmt_length_mm);
                    if (sc.has("pmt_density_g_cm3")) detector.scintillator.pmt_density_g_cm3 = sc["pmt_density_g_cm3"].get_double(detector.scintillator.pmt_density_g_cm3);
                } else if (det.has("light_guide_thickness_mm")) {
                    detector.scintillator.optical_window_thickness_mm = detector.light_guide_thickness_mm;
                }
            }

            // 3. source section
            if (root.has("source")) {
                auto src = root["source"];
                if (src.has("evolve_activity")) source.evolve_activity = src["evolve_activity"].get_bool(false);
                if (src.has("record_pulses")) source.record_pulses = src["record_pulses"].get_bool(false);
                if (src.has("record_decay_photons")) source.record_decay_photons = src["record_decay_photons"].get_bool(false);
                if (src.has("acquisition_history_offset")) source.acquisition_history_offset = src["acquisition_history_offset"].get_int64(0);
                if (src.has("geometry")) source.geometry = src["geometry"].get_string(source.geometry);
                if (src.has("type")) source.type = src["type"].get_string(source.type);
                if (src.has("isotope")) source.isotope = src["isotope"].get_string(source.isotope);
                if (src.has("z")) source.z = src["z"].get_int(source.z);
                if (src.has("a")) source.a = src["a"].get_int(source.a);
                if (src.has("isomer_level")) source.isomer_level = src["isomer_level"].get_int(source.isomer_level);
                if (src.has("isomer_energy_kev")) source.isomer_energy_kev = src["isomer_energy_kev"].get_double(source.isomer_energy_kev);
                if (src.has("isomerEnergyKeV")) source.isomer_energy_kev = src["isomerEnergyKeV"].get_double(source.isomer_energy_kev);
                if (src.has("float_level_base")) source.float_level_base = src["float_level_base"].get_string();
                if (source.isomer_level < 0 || !std::isfinite(source.isomer_energy_kev) || source.isomer_energy_kev < 0.0)
                    throw std::invalid_argument("Invalid nuclear isomer state");
                ValidateFloatingState(source.float_level_base, source.isomer_energy_kev);
                if (src.has("in_well")) source.in_well = src["in_well"].get_bool(source.in_well);
                if (src.has("disk_radius_mm")) source.disk_radius_mm = src["disk_radius_mm"].get_double(source.disk_radius_mm);
                if (src.has("standoff_distance_mm")) source.standoff_distance_mm = src["standoff_distance_mm"].get_double(source.standoff_distance_mm);
                if (src.has("energy_kev")) source.mono_energy_kev = src["energy_kev"].get_double(source.mono_energy_kev);
                if (src.has("x_mm")) source.x_mm = src["x_mm"].get_double(source.x_mm);
                else if (src.has("x")) source.x_mm = src["x"].get_double(source.x_mm);
                if (src.has("y_mm")) source.y_mm = src["y_mm"].get_double(source.y_mm);
                else if (src.has("y")) source.y_mm = src["y"].get_double(source.y_mm);
                if (src.has("z_mm")) source.z_mm = src["z_mm"].get_double(source.z_mm);
                else if (src.has("z_offset_mm")) source.z_mm = src["z_offset_mm"].get_double(source.z_mm);
                if (src.has("theta_deg")) source.theta_deg = src["theta_deg"].get_double(source.theta_deg);
                else if (src.has("theta")) source.theta_deg = src["theta"].get_double(source.theta_deg);
                else if (src.has("tilt_deg")) source.theta_deg = src["tilt_deg"].get_double(source.theta_deg);
                if (src.has("phi_deg")) source.phi_deg = src["phi_deg"].get_double(source.phi_deg);
                else if (src.has("phi")) source.phi_deg = src["phi"].get_double(source.phi_deg);
                else if (src.has("azimuth_deg")) source.phi_deg = src["azimuth_deg"].get_double(source.phi_deg);

                if (src.has("matrix")) {
                    auto m = src["matrix"];
                    if (m.has("material")) source.matrix.material = m["material"].get_string(source.matrix.material);
                    if (m.has("density_g_cm3")) source.matrix.density_g_cm3 = m["density_g_cm3"].get_double(source.matrix.density_g_cm3);
                    if (m.has("fill_height_mm")) source.matrix.fill_height_mm = m["fill_height_mm"].get_double(source.matrix.fill_height_mm);
                    if (m.has("container_wall_mm")) source.matrix.container_wall_mm = m["container_wall_mm"].get_double(source.matrix.container_wall_mm);
                    if (m.has("container_wall_material")) source.matrix.container_wall_material = m["container_wall_material"].get_string(source.matrix.container_wall_material);
                    if (m.has("containerWallMaterial")) source.matrix.container_wall_material = m["containerWallMaterial"].get_string(source.matrix.container_wall_material);
                }

                if (src.has("vial")) {
                    auto v = src["vial"];
                    if (v.has("outer_radius_mm")) source.vial.outer_radius_mm = v["outer_radius_mm"].get_double(source.vial.outer_radius_mm);
                    if (v.has("height_mm")) source.vial.height_mm = v["height_mm"].get_double(source.vial.height_mm);
                }

                if (src.has("marinelli")) {
                    auto mar = src["marinelli"];
                    if (mar.has("outer_radius_mm")) source.marinelli.outer_radius_mm = mar["outer_radius_mm"].get_double(source.marinelli.outer_radius_mm);
                    if (mar.has("total_height_mm")) source.marinelli.total_height_mm = mar["total_height_mm"].get_double(source.marinelli.total_height_mm);
                    if (mar.has("well_depth_mm")) source.marinelli.well_depth_mm = mar["well_depth_mm"].get_double(source.marinelli.well_depth_mm);
                    if (mar.has("annular_gap_mm")) source.marinelli.annular_gap_mm = mar["annular_gap_mm"].get_double(source.marinelli.annular_gap_mm);
                }

                if (src.has("encapsulation") || root.has("encapsulation")) {
                    auto enc = src.has("encapsulation") ? src["encapsulation"] : root["encapsulation"];
                    if (enc.has("enabled")) source.encapsulation.enabled = enc["enabled"].get_bool(source.encapsulation.enabled);
                    if (enc.has("preset")) source.encapsulation.preset = enc["preset"].get_string(source.encapsulation.preset);
                    if (enc.has("inverted")) source.encapsulation.inverted = enc["inverted"].get_bool(source.encapsulation.inverted);
                    if (enc.has("body_material")) source.encapsulation.body_material = enc["body_material"].get_string(source.encapsulation.body_material);
                    if (enc.has("bodyMaterial")) source.encapsulation.body_material = enc["bodyMaterial"].get_string(source.encapsulation.body_material);
                    if (enc.has("body_diameter_mm")) source.encapsulation.body_diameter_mm = enc["body_diameter_mm"].get_double(source.encapsulation.body_diameter_mm);
                    if (enc.has("bodyDiameterMm")) source.encapsulation.body_diameter_mm = enc["bodyDiameterMm"].get_double(source.encapsulation.body_diameter_mm);
                    if (enc.has("body_thickness_mm")) source.encapsulation.body_thickness_mm = enc["body_thickness_mm"].get_double(source.encapsulation.body_thickness_mm);
                    if (enc.has("bodyThicknessMm")) source.encapsulation.body_thickness_mm = enc["bodyThicknessMm"].get_double(source.encapsulation.body_thickness_mm);
                    if (enc.has("well_diameter_mm")) source.encapsulation.well_diameter_mm = enc["well_diameter_mm"].get_double(source.encapsulation.well_diameter_mm);
                    if (enc.has("wellDiameterMm")) source.encapsulation.well_diameter_mm = enc["wellDiameterMm"].get_double(source.encapsulation.well_diameter_mm);
                    if (enc.has("window_thickness_mm")) source.encapsulation.window_thickness_mm = enc["window_thickness_mm"].get_double(source.encapsulation.window_thickness_mm);
                    if (enc.has("windowThicknessMm")) source.encapsulation.window_thickness_mm = enc["windowThicknessMm"].get_double(source.encapsulation.window_thickness_mm);
                    if (enc.has("window_material")) source.encapsulation.window_material = enc["window_material"].get_string(source.encapsulation.window_material);
                    if (enc.has("windowMaterial")) source.encapsulation.window_material = enc["windowMaterial"].get_string(source.encapsulation.window_material);
                    if (enc.has("plug_material")) source.encapsulation.plug_material = enc["plug_material"].get_string(source.encapsulation.plug_material);
                    if (enc.has("plugMaterial")) source.encapsulation.plug_material = enc["plugMaterial"].get_string(source.encapsulation.plug_material);
                    if (enc.has("active_diameter_mm")) source.encapsulation.active_diameter_mm = enc["active_diameter_mm"].get_double(source.encapsulation.active_diameter_mm);
                    if (enc.has("activeDiameterMm")) source.encapsulation.active_diameter_mm = enc["activeDiameterMm"].get_double(source.encapsulation.active_diameter_mm);
                    if (enc.has("active_thickness_mm")) source.encapsulation.active_thickness_mm = enc["active_thickness_mm"].get_double(source.encapsulation.active_thickness_mm);
                    if (enc.has("activeThicknessMm")) source.encapsulation.active_thickness_mm = enc["activeThicknessMm"].get_double(source.encapsulation.active_thickness_mm);
                    if (enc.has("backing_material")) source.encapsulation.backing_material = enc["backing_material"].get_string(source.encapsulation.backing_material);
                    if (enc.has("backingMaterial")) source.encapsulation.backing_material = enc["backingMaterial"].get_string(source.encapsulation.backing_material);
                    if (enc.has("backing_thickness_mm")) source.encapsulation.backing_thickness_mm = enc["backing_thickness_mm"].get_double(source.encapsulation.backing_thickness_mm);
                    if (enc.has("backingThicknessMm")) source.encapsulation.backing_thickness_mm = enc["backingThicknessMm"].get_double(source.encapsulation.backing_thickness_mm);
                    source.encapsulation.foil_layers.clear();
                    source.encapsulation.active_plane_from_front_mm = enc["active_plane_from_front_mm"].get_double(0);
                    if (enc.has("foil_layers")) {
                        if (!enc["foil_layers"].is_array()) throw std::invalid_argument("foil_layers must be an array");
                        for (const auto& layer : enc["foil_layers"].arr_val) {
                            source.encapsulation.foil_layers.push_back({ layer["name"].get_string(), layer["material"].get_string(),
                                layer["thickness_mm"].get_double(), layer["density_g_cm3"].get_double() });
                        }
                    }
                    source.encapsulation.ValidateFoils();
                }

                source.source_model_version = src.has("source_model_version") ? src["source_model_version"].get_int() : 0;
                source.source_signature = src.has("source_signature") ? src["source_signature"].get_string() : "";
                if (source.source_model_version != 0 && source.source_model_version != 2 && source.source_model_version != 3 && source.source_model_version != 4 && source.source_model_version != 5)
                    throw std::invalid_argument("Unsupported source model version");
                if (source.source_model_version >= 2 && (source.source_signature.size() != 64 ||
                    source.source_signature.find_first_not_of("0123456789ABCDEF") != std::string::npos))
                    throw std::invalid_argument("Source signature must be a SHA-256 identifier");
                source.timing_policy = src.has("timing_policy") ? src["timing_policy"].get_string() : "legacy_mean_lifetime_window_v1";
                if ((source.source_model_version >= 4 && !src.has("timing_policy")) ||
                    (source.timing_policy != "local_decay_block_v1" && source.timing_policy != "legacy_mean_lifetime_window_v1"))
                    throw std::invalid_argument("An explicit supported decay timing policy is required");
                if (src.has("source_mode")) source.source_mode = src["source_mode"].get_string(source.source_mode);
                if (src.has("sourceMode")) source.source_mode = src["sourceMode"].get_string(source.source_mode);

                // Parse nuclides mixture array
                if (src.has("nuclides")) {
                    auto nuclsArr = src["nuclides"];
                    if (nuclsArr.is_array()) {
                        source.nuclides.clear();
                        for (size_t k = 0; k < nuclsArr.size(); ++k) {
                            auto item = nuclsArr[k];
                            NuclideSourceConfig n;
                            if (item.has("name")) n.name = item["name"].get_string();
                            if (item.has("isotope")) n.name = item["isotope"].get_string();
                            if (item.has("z")) n.z = item["z"].get_int();
                            if (item.has("a")) n.a = item["a"].get_int();
                            if (item.has("isomer_level")) n.isomer_level = item["isomer_level"].get_int();
                            if (item.has("isomer_energy_kev")) n.isomer_energy_kev = item["isomer_energy_kev"].get_double();
                            if (item.has("isomerEnergyKeV")) n.isomer_energy_kev = item["isomerEnergyKeV"].get_double();
                            if (item.has("float_level_base")) n.float_level_base = item["float_level_base"].get_string();
                            ValidateNuclideIsomerFields(n);
                            if (item.has("activity_kBq")) n.activity_kBq = item["activity_kBq"].get_double(37.0);
                            if (item.has("weight")) n.weight = item["weight"].get_double(n.activity_kBq);
                            else n.weight = n.activity_kBq;
                            if (item.has("half_life_s")) n.half_life_s = item["half_life_s"].get_double();
                            if (item.has("activity_model")) n.activity_model = item["activity_model"].get_string();
                            if (item.has("activity_half_life_s")) n.activity_half_life_s = item["activity_half_life_s"].get_double();
                            if (item.has("support_parent_id")) n.support_parent_id = item["support_parent_id"].get_string();
                            if (item.has("support_preset_id")) n.support_preset_id = item["support_preset_id"].get_string();
                            if (n.activity_model != "independent_inventory" && n.activity_model != "supported_equilibrium")
                                throw std::invalid_argument("Unknown inventory activity model");
                            if (n.activity_model == "supported_equilibrium" &&
                                (source.source_model_version < 2 || n.support_parent_id.empty() ||
                                 !std::isfinite(n.activity_half_life_s) || n.activity_half_life_s <= 0 ||
                                 !std::isfinite(n.activity_kBq) || n.activity_kBq <= 0))
                                throw std::invalid_argument("Supported equilibrium requires an explicit parent activity law and source version 2 or 3");

                            // Auto-resolve Z and A from name if omitted
                            if (n.z <= 0 || n.a <= 0) {
                                int rZ = 0, rA = 0, rIsoL = 0; double rIsoE = 0.0; std::string rFloat;
                                if (ResolveNuclideByName(n.name, rZ, rA, rIsoL, rIsoE, &rFloat)) {
                                    n.z = rZ;
                                    n.a = rA;
                                    if (n.isomer_level == 0) n.isomer_level = rIsoL;
                                    if (n.isomer_energy_kev <= 0.0) n.isomer_energy_kev = rIsoE;
                                    if (n.float_level_base.empty()) n.float_level_base = rFloat;
                                }
                            }
                            source.nuclides.push_back(n);
                        }
                    }
                }

                // Legacy mode support
                if (src.has("mode")) {
                    std::string mode = src["mode"].get_string();
                    if (mode == "cascade") {
                        source.type = "discrete";
                        source.source_mode = "discrete_lines";
                    } else if (mode == "cs137") {
                        source.type = "discrete";
                        source.source_mode = "discrete_lines";
                        source.discrete_lines = { { 661.657, 0.851, 0.851 } };
                    } else if (mode == "mono") {
                        source.type = "discrete";
                        source.source_mode = "discrete_lines";
                    }
                }

                // Parse discrete_lines array
                if (src.has("discrete_lines")) {
                    auto linesArr = src["discrete_lines"];
                    if (linesArr.is_array()) {
                        source.discrete_lines.clear();
                        for (size_t k = 0; k < linesArr.size(); ++k) {
                            auto item = linesArr[k];
                            DiscreteLine line;
                            if (item.has("energy_keV")) line.energy_keV = item["energy_keV"].get_double();
                            else if (item.has("energy_kev")) line.energy_keV = item["energy_kev"].get_double();
                            else if (item.has("energy")) line.energy_keV = item["energy"].get_double();

                            if (item.has("intensity")) {
                                line.intensity = item["intensity"].get_double(1.0);
                                line.yield = line.intensity;
                            } else if (item.has("yield")) {
                                line.yield = item["yield"].get_double(1.0);
                                line.intensity = line.yield;
                            }

                            // Obsolete cascade/group fields in saved configs are ignored.
                            source.discrete_lines.push_back(line);
                        }
                    }
                }

                // Parse spectrum_bins array
                if (src.has("spectrum_bins")) {
                    auto binsArr = src["spectrum_bins"];
                    if (binsArr.is_array()) {
                        source.spectrum_bins.clear();
                        for (size_t k = 0; k < binsArr.size(); ++k) {
                            auto item = binsArr[k];
                            SpectrumBin bin;
                            if (item.is_object()) {
                                if (item.has("e_min_keV")) bin.e_min_keV = item["e_min_keV"].get_double();
                                else if (item.has("e_min_kev")) bin.e_min_keV = item["e_min_kev"].get_double();
                                else if (item.has("emin")) bin.e_min_keV = item["emin"].get_double();
                                else if (item.has("e_min")) bin.e_min_keV = item["e_min"].get_double();

                                if (item.has("e_max_keV")) bin.e_max_keV = item["e_max_keV"].get_double();
                                else if (item.has("e_max_kev")) bin.e_max_keV = item["e_max_kev"].get_double();
                                else if (item.has("emax")) bin.e_max_keV = item["emax"].get_double();
                                else if (item.has("e_max")) bin.e_max_keV = item["e_max"].get_double();

                                if (item.has("weight")) bin.weight = item["weight"].get_double(1.0);
                                else if (item.has("intensity")) bin.weight = item["intensity"].get_double(1.0);
                                else if (item.has("counts")) bin.weight = item["counts"].get_double(1.0);
                            } else if (item.is_array() && item.size() >= 3) {
                                bin.e_min_keV = item[0].get_double();
                                bin.e_max_keV = item[1].get_double();
                                bin.weight = item[2].get_double();
                            }
                            if (bin.e_max_keV > bin.e_min_keV && bin.weight >= 0.0) {
                                source.spectrum_bins.push_back(bin);
                            }
                        }
                    }
                }

                // Deduce / normalize source_mode if not explicit
                if (!src.has("source_mode") && !src.has("sourceMode")) {
                    if (source.type == "ion" || !source.nuclides.empty()) {
                        source.source_mode = "radioactive_decay";
                    } else if (!source.spectrum_bins.empty()) {
                        source.source_mode = "histogram_spectrum";
                    } else {
                        source.source_mode = "discrete_lines";
                    }
                }

                // If in radioactive_decay mode and nuclides list is empty, populate from single isotope
                if (source.source_mode == "radioactive_decay" && source.nuclides.empty()) {
                    NuclideSourceConfig n;
                    n.name = source.isotope;
                    n.z = source.z;
                    n.a = source.a;
                    n.isomer_level = source.isomer_level;
                    n.isomer_energy_kev = source.isomer_energy_kev;
                    n.float_level_base = source.float_level_base;
                    n.activity_kBq = 37.0;
                    n.weight = 1.0;
                    if (n.z <= 0 || n.a <= 0) {
                        int rZ = 0, rA = 0, rIsoL = 0; double rIsoE = 0.0; std::string rFloat;
                        if (ResolveNuclideByName(n.name, rZ, rA, rIsoL, rIsoE, &rFloat)) {
                            n.z = rZ;
                            n.a = rA;
                            if (n.isomer_level == 0) n.isomer_level = rIsoL;
                            if (n.isomer_energy_kev <= 0.0) n.isomer_energy_kev = rIsoE;
                            if (n.float_level_base.empty()) n.float_level_base = rFloat;
                        }
                    }
                    source.nuclides.push_back(n);
                }
            }

            // 4. tally section
            if (root.has("tally")) {
                auto t = root["tally"];
                if (t.has("channels")) nChannels = t["channels"].get_int(nChannels);
                if (t.has("max_energy_kev")) maxEnergy_keV = t["max_energy_kev"].get_double(maxEnergy_keV);
                else if (t.has("max_energy_KeV")) maxEnergy_keV = t["max_energy_KeV"].get_double(maxEnergy_keV);
                else if (t.has("maxEnergyKeV")) maxEnergy_keV = t["maxEnergyKeV"].get_double(maxEnergy_keV);
                else if (t.has("max_energy")) maxEnergy_keV = t["max_energy"].get_double(maxEnergy_keV);
            }

            // 5. top-level output and flags
            if (root.has("output")) outputPath = root["output"].get_string(outputPath);
            if (root.has("progress")) emitProgress = root["progress"].get_bool(emitProgress);
            if (root.has("stream_output")) streamOutput = root["stream_output"].get_bool(streamOutput);

            // 6. trajectory recording section
            if (root.has("record_trajectories")) {
                auto tj = root["record_trajectories"];
                if (tj.has("enabled")) record_trajectories.enabled = tj["enabled"].get_bool(record_trajectories.enabled);
                if (tj.has("max_events")) record_trajectories.max_events = tj["max_events"].get_int(record_trajectories.max_events);
            }

            // 7. environment section
            if (root.has("environment")) {
                auto env = root["environment"];
                if (env.has("preset")) environment.preset = env["preset"].get_string(environment.preset);
                if (env.has("shield_enclosure")) environment.shield_enclosure = env["shield_enclosure"].get_string(environment.shield_enclosure);
                if (env.has("surroundings")) environment.surroundings = env["surroundings"].get_string(environment.surroundings);
                if (env.has("atmosphere")) environment.atmosphere = env["atmosphere"].get_string(environment.atmosphere);
                environment.ApplyPresetDefaults();
                if (env.has("lead_thickness_mm")) environment.lead_thickness_mm = env["lead_thickness_mm"].get_double(environment.lead_thickness_mm);
                if (env.has("tin_thickness_mm")) environment.tin_thickness_mm = env["tin_thickness_mm"].get_double(environment.tin_thickness_mm);
                if (env.has("copper_thickness_mm")) environment.copper_thickness_mm = env["copper_thickness_mm"].get_double(environment.copper_thickness_mm);
                if (env.has("cavity_radius_mm")) environment.cavity_radius_mm = env["cavity_radius_mm"].get_double(environment.cavity_radius_mm);
                if (env.has("cavity_height_mm")) environment.cavity_height_mm = env["cavity_height_mm"].get_double(environment.cavity_height_mm);
                if (env.has("table_thickness_mm")) environment.table_thickness_mm = env["table_thickness_mm"].get_double(environment.table_thickness_mm);
                if (env.has("table_width_mm")) environment.table_width_mm = env["table_width_mm"].get_double(environment.table_width_mm);
                if (env.has("table_height_mm")) environment.table_height_mm = env["table_height_mm"].get_double(environment.table_height_mm);
                if (env.has("room_distance_m")) environment.room_distance_m = env["room_distance_m"].get_double(environment.room_distance_m);
                if (env.has("ceiling_height_m")) environment.ceiling_height_m = env["ceiling_height_m"].get_double(environment.ceiling_height_m);
                if (env.has("wall_thickness_mm")) environment.wall_thickness_mm = env["wall_thickness_mm"].get_double(environment.wall_thickness_mm);
                if (env.has("shield_material")) environment.shield_material = env["shield_material"].get_string(environment.shield_material);
                if (env.has("tin_liner_material")) environment.tin_liner_material = env["tin_liner_material"].get_string(environment.tin_liner_material);
                if (env.has("copper_liner_material")) environment.copper_liner_material = env["copper_liner_material"].get_string(environment.copper_liner_material);
                if (env.has("table_material")) environment.table_material = env["table_material"].get_string(environment.table_material);
                if (env.has("wall_material")) environment.wall_material = env["wall_material"].get_string(environment.wall_material);
                if (env.has("custom_objects")) {
                    auto objsArr = env["custom_objects"];
                    if (!objsArr.is_array()) {
                        throw std::invalid_argument("environment.custom_objects must be a JSON array");
                    }
                    environment.custom_objects.clear();
                    for (size_t i = 0; i < objsArr.size(); ++i) {
                        auto item = objsArr[i];
                        if (!item.is_object()) {
                            throw std::invalid_argument("environment.custom_objects[" + std::to_string(i) + "] must be a JSON object");
                        }
                        CustomEnvironmentObjectConfig obj;
                        if (item.has("id")) obj.id = item["id"].get_string(obj.id);
                        if (item.has("name")) obj.name = item["name"].get_string(obj.name);
                        if (item.has("enabled")) obj.enabled = item["enabled"].get_bool(obj.enabled);
                        if (item.has("accessory_object")) obj.accessory_object = item["accessory_object"].get_bool(obj.accessory_object);
                        if (item.has("shape")) obj.shape = item["shape"].get_string(obj.shape);
                        if (item.has("material")) obj.material = item["material"].get_string(obj.material);
                        if (item.has("radius_mm")) obj.radius_mm = item["radius_mm"].get_double(obj.radius_mm);
                        if (item.has("inner_radius_mm")) obj.inner_radius_mm = item["inner_radius_mm"].get_double(obj.inner_radius_mm);
                        if (item.has("outer_radius_mm")) obj.outer_radius_mm = item["outer_radius_mm"].get_double(obj.outer_radius_mm);
                        if (item.has("height_mm")) obj.height_mm = item["height_mm"].get_double(obj.height_mm);
                        if (item.has("start_phi_deg")) obj.start_phi_deg = item["start_phi_deg"].get_double(obj.start_phi_deg);
                        if (item.has("delta_phi_deg")) obj.delta_phi_deg = item["delta_phi_deg"].get_double(obj.delta_phi_deg);
                        if (item.has("inner_radius_bottom_mm")) obj.inner_radius_bottom_mm = item["inner_radius_bottom_mm"].get_double(obj.inner_radius_bottom_mm);
                        if (item.has("outer_radius_bottom_mm")) obj.outer_radius_bottom_mm = item["outer_radius_bottom_mm"].get_double(obj.outer_radius_bottom_mm);
                        if (item.has("inner_radius_top_mm")) obj.inner_radius_top_mm = item["inner_radius_top_mm"].get_double(obj.inner_radius_top_mm);
                        if (item.has("outer_radius_top_mm")) obj.outer_radius_top_mm = item["outer_radius_top_mm"].get_double(obj.outer_radius_top_mm);
                        if (item.has("size_x_mm")) obj.size_x_mm = item["size_x_mm"].get_double(obj.size_x_mm);
                        if (item.has("size_y_mm")) obj.size_y_mm = item["size_y_mm"].get_double(obj.size_y_mm);
                        if (item.has("size_z_mm")) obj.size_z_mm = item["size_z_mm"].get_double(obj.size_z_mm);
                        if (item.has("outer_size_x_mm")) obj.outer_size_x_mm = item["outer_size_x_mm"].get_double(obj.outer_size_x_mm);
                        if (item.has("outer_size_y_mm")) obj.outer_size_y_mm = item["outer_size_y_mm"].get_double(obj.outer_size_y_mm);
                        if (item.has("outer_size_z_mm")) obj.outer_size_z_mm = item["outer_size_z_mm"].get_double(obj.outer_size_z_mm);
                        if (item.has("wall_thickness_mm")) obj.wall_thickness_mm = item["wall_thickness_mm"].get_double(obj.wall_thickness_mm);
                        if (item.has("open_ends")) obj.open_ends = item["open_ends"].get_string(obj.open_ends);
                        if (item.has("x_mm")) obj.x_mm = item["x_mm"].get_double(obj.x_mm);
                        if (item.has("y_mm")) obj.y_mm = item["y_mm"].get_double(obj.y_mm);
                        if (item.has("z_mm")) obj.z_mm = item["z_mm"].get_double(obj.z_mm);
                        if (item.has("rot_x_deg")) obj.rot_x_deg = item["rot_x_deg"].get_double(obj.rot_x_deg);
                        if (item.has("rot_y_deg")) obj.rot_y_deg = item["rot_y_deg"].get_double(obj.rot_y_deg);
                        if (item.has("rot_z_deg")) obj.rot_z_deg = item["rot_z_deg"].get_double(obj.rot_z_deg);
                        environment.custom_objects.push_back(std::move(obj));
                    }
                }
            } else {
                environment.ApplyPresetDefaults();
            }

            // 8. custom_materials section
            if (root.has("custom_materials")) {
                auto matsArr = root["custom_materials"];
                if (matsArr.is_array()) {
                    custom_materials.clear();
                    for (size_t k = 0; k < matsArr.size(); ++k) {
                        auto item = matsArr[k];
                        CustomMaterialConfig cm;
                        if (item.has("id")) cm.id = item["id"].get_string();
                        if (item.has("name")) cm.name = item["name"].get_string();
                        if (cm.id.empty() && !cm.name.empty()) cm.id = cm.name;
                        if (item.has("density_g_cm3")) cm.density_g_cm3 = item["density_g_cm3"].get_double(1.0);
                        if (item.has("category")) cm.category = item["category"].get_string();
                        if (item.has("elements")) {
                            auto elArr = item["elements"];
                            if (elArr.is_array()) {
                                for (size_t j = 0; j < elArr.size(); ++j) {
                                    auto elItem = elArr[j];
                                    MaterialElementConfig el;
                                    if (elItem.has("symbol")) el.symbol = elItem["symbol"].get_string();
                                    else if (elItem.has("element_symbol")) el.symbol = elItem["element_symbol"].get_string();
                                    else if (elItem.has("elementSymbol")) el.symbol = elItem["elementSymbol"].get_string();

                                    double frac = 0.0;
                                    if (elItem.has("mass_fraction")) frac = elItem["mass_fraction"].get_double();
                                    else if (elItem.has("fraction")) frac = elItem["fraction"].get_double();
                                    else if (elItem.has("mass_fraction_percent")) frac = elItem["mass_fraction_percent"].get_double() / 100.0;
                                    else if (elItem.has("massFractionPercent")) frac = elItem["massFractionPercent"].get_double() / 100.0;
                                    else if (elItem.has("percent")) frac = elItem["percent"].get_double() / 100.0;
                                    if (frac > 1.0) frac /= 100.0;
                                    el.mass_fraction = frac;
                                    if (!el.symbol.empty() && el.mass_fraction > 0.0) {
                                        cm.elements.push_back(el);
                                    }
                                }
                            }
                        }
                        if (!cm.name.empty() || !cm.id.empty()) {
                            custom_materials.push_back(cm);
                        }
                    }
                }
            }

            if (root.has("time_window_seconds")) time_window_seconds = root["time_window_seconds"].get_double(time_window_seconds);
            else if (root.has("coincidence_window_seconds")) time_window_seconds = root["coincidence_window_seconds"].get_double(time_window_seconds);
            else if (root.has("time_window_us")) time_window_seconds = root["time_window_us"].get_double(10.0) * 1.0e-6;
            else if (root.has("coincidence_window_us")) time_window_seconds = root["coincidence_window_us"].get_double(10.0) * 1.0e-6;

            if (!std::isfinite(time_window_seconds) || time_window_seconds <= 0)
                throw std::invalid_argument("Coincidence window must be positive and finite");
            if (source.record_decay_photons && (source.source_mode != "radioactive_decay" || source.timing_policy != "local_decay_block_v1"))
                throw std::invalid_argument("Decay-photon diagnostics require a local radioactive decay source");

            // Also validate fallback single-isotope input, not just explicit mixture rows.
            ValidateRadioactiveDecayTiming(source);
            detector.Validate();
            environment.ValidateCustomObjects();
            if (updateRunTiming)
                g_TimeWindowSeconds.store(time_window_seconds, std::memory_order_release);
            return true;
        } catch (const std::exception& ex) {
            std::cerr << "[ERROR] Exception parsing config JSON: " << ex.what() << std::endl;
            if (outError) *outError = ex.what();
            return false;
        }
    }
};

extern SimConfig g_ActiveSimConfig;
extern std::atomic<uint64_t> g_ConfigEpoch;
extern std::atomic<bool> g_AbortRequested;
extern std::atomic<bool> g_RunCompleted;
