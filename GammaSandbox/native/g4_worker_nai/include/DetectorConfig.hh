#pragma once

#include <string>
#include <cmath>
#include <stdexcept>
#include <set>
#include <algorithm>

struct WellConfig {
    double radius_mm = 8.0;
    double depth_mm = 40.0;
    double liner_thickness_mm = 0.5;
    std::string liner_material = "G4_Al"; // "G4_Al", "G4_POLYETHYLENE", "G4_PLEXIGLASS", "G4_Be"
};

struct CoaxialConfig {
    double core_radius_mm = 4.35;
    double core_depth_mm = 32.6;
    double outer_dead_layer_mm = 1.3;
    double inner_dead_layer_mm = 0.3;
    double bullet_radius_mm = 8.0;
    double bore_tip_radius_mm = 5.0;         // Rounded inner bore tip radius: r_round >= core_radius_mm
    double contact_pin_radius_mm = 1.2;      // Central copper pin electrode radius
    double contact_pin_length_mm = 32.0;     // Central copper pin electrode length (clears rounded bore tip)
    double copper_cup_thickness_mm = 0.8;    // Electrolytic copper cup side wall
    double copper_cup_length_mm = 105.0;     // Copper cup length
    double copper_cup_bottom_mm = 3.0;       // Copper cup bottom flange thickness
};

struct ScintillatorConfig {
    double optical_window_thickness_mm = 3.0; // ~3 mm SiO2 quartz optical coupling interface
    std::string optical_window_material = "G4_SILICON_DIOXIDE";
    bool enable_pmt_backscatter = true;      // Optional PMT dynode array backscatter structure
    double pmt_length_mm = 20.0;             // PMT dynode array depth (15-25 mm)
    double pmt_density_g_cm3 = 0.6;          // Low-density Al/steel electron multiplier dynode mass
};

struct DetectorConfig {
    std::string shape = "cylindrical";
    double width_mm = 15.0, height_mm = 15.0, thickness_mm = 10.0;
    bool independent_geometry = false;
    bool allow_density_override = false;
    bool expanded_coaxial = false;
    double front_dead_layer_mm = 0.0, side_dead_layer_mm = 0.0, rear_dead_layer_mm = 0.0;
    std::string topology = "solid_cylinder"; // "solid_cylinder", "well_type", "coaxial"
    std::string material = "G4_SODIUM_IODIDE";
    double density_g_cm3 = 3.67;
    double radius_mm = 38.1;
    double length_mm = 76.2;
    double reflector_thickness_mm = 0.5;
    double casing_thickness_mm = 0.8;
    double window_thickness_mm = -1.0; // -1 means default to casing_thickness_mm unless explicitly set
    std::string window_material = "G4_Al"; // "G4_Al", "G4_Be", "G4_GRAPHITE" (Carbon Composite)
    double light_guide_thickness_mm = 3.0; // Rear optical glass exit window / light guide for scintillators
    double x_mm = 0.0;
    double y_mm = 0.0;
    double z_mm = 0.0;
    double theta_deg = 0.0;
    double phi_deg = 0.0;
    WellConfig well;
    CoaxialConfig coaxial;
    ScintillatorConfig scintillator;

    double EffectiveCopperCupThicknessMm() const {
        return coaxial.copper_cup_thickness_mm > 0.001 ? coaxial.copper_cup_thickness_mm : 0.8;
    }

    double MaxContactPinLengthMm(double pinRadiusMm) const {
        const double rRound = std::max(coaxial.core_radius_mm, coaxial.bore_tip_radius_mm);
        const double radialSq = std::max(0.0, rRound * rRound - pinRadiusMm * pinRadiusMm);
        return (coaxial.core_depth_mm - rRound) + std::sqrt(radialSq);
    }

    void Validate() const {
        auto positive=[](double x) { return std::isfinite(x) && x>0; };
        auto layer=[](double x) { return std::isfinite(x) && x>=0; };
        if (material.empty()) throw std::invalid_argument("Detector material must not be empty");
        if (shape!="cylindrical" && shape!="rectangular") throw std::invalid_argument("Unsupported detector shape: " + shape);
        if (topology!="solid_cylinder" && topology!="well_type" && topology!="coaxial") throw std::invalid_argument("Unsupported detector topology: " + topology);
        if (!positive(density_g_cm3) || !positive(radius_mm) || !positive(length_mm)) throw std::invalid_argument("Detector density/dimensions must be positive and finite");
        if (!layer(reflector_thickness_mm) || !layer(casing_thickness_mm) || (window_thickness_mm!=-1 && !layer(window_thickness_mm)) || !layer(light_guide_thickness_mm) || !layer(front_dead_layer_mm) || !layer(side_dead_layer_mm) || !layer(rear_dead_layer_mm)) throw std::invalid_argument("Invalid detector layer thickness");
        if (shape=="rectangular" && (topology!="solid_cylinder" || !positive(width_mm) || !positive(height_mm) || !positive(thickness_mm) || 2*side_dead_layer_mm>=std::min(width_mm,height_mm) || front_dead_layer_mm+rear_dead_layer_mm>=thickness_mm)) throw std::invalid_argument("Invalid rectangular active dimensions/topology");
        if ((independent_geometry || shape=="rectangular") && (reflector_thickness_mm!=0 || light_guide_thickness_mm!=0 || scintillator.optical_window_thickness_mm!=0 || scintillator.enable_pmt_backscatter)) throw std::invalid_argument("Independent semiconductor geometry requires disabled optical structures/PMT");
        if (independent_geometry && topology=="coaxial") throw std::invalid_argument("Use coaxial layer fields for rear-bore geometry");
        if (scintillator.enable_pmt_backscatter && !positive(scintillator.pmt_density_g_cm3)) throw std::invalid_argument("Invalid PMT effective density");
        if (topology=="coaxial" && (!layer(coaxial.bullet_radius_mm) || !positive(coaxial.bore_tip_radius_mm) || !positive(coaxial.contact_pin_radius_mm) || !positive(coaxial.contact_pin_length_mm) || !layer(coaxial.copper_cup_thickness_mm) || !layer(coaxial.copper_cup_length_mm) || !layer(coaxial.copper_cup_bottom_mm))) throw std::invalid_argument("Invalid coaxial bullet/contact dimensions");
        if (independent_geometry && (side_dead_layer_mm>=radius_mm || front_dead_layer_mm+rear_dead_layer_mm>=length_mm)) throw std::invalid_argument("No active cylindrical volume remains");
        if (topology=="well_type" && (!positive(well.radius_mm) || !positive(well.depth_mm) || !layer(well.liner_thickness_mm) || well.radius_mm+well.liner_thickness_mm+reflector_thickness_mm>=radius_mm-side_dead_layer_mm || well.depth_mm+well.liner_thickness_mm+reflector_thickness_mm>=length_mm-rear_dead_layer_mm)) throw std::invalid_argument("Invalid well dimensions/clearances");
        if (topology=="coaxial") {
            const double rRound = std::max(coaxial.core_radius_mm, coaxial.bore_tip_radius_mm);
            const double capHeightOuter = rRound - std::sqrt(std::max(0.0, rRound * rRound - coaxial.core_radius_mm * coaxial.core_radius_mm));
            const double rCoreAct = coaxial.core_radius_mm + coaxial.inner_dead_layer_mm;
            const double rRoundAct = rRound + coaxial.inner_dead_layer_mm;
            const double capHeightAct = rRoundAct - std::sqrt(std::max(0.0, rRoundAct * rRoundAct - rCoreAct * rCoreAct));
            const double maxPinLen = MaxContactPinLengthMm(coaxial.contact_pin_radius_mm);
            if (!positive(coaxial.core_radius_mm) || !positive(coaxial.core_depth_mm) || !layer(coaxial.outer_dead_layer_mm) || !layer(coaxial.inner_dead_layer_mm) ||
                coaxial.core_radius_mm + coaxial.inner_dead_layer_mm >= radius_mm ||
                coaxial.core_depth_mm + coaxial.inner_dead_layer_mm >= length_mm ||
                coaxial.bore_tip_radius_mm < coaxial.core_radius_mm ||
                coaxial.core_depth_mm <= capHeightOuter ||
                (coaxial.core_depth_mm + coaxial.inner_dead_layer_mm) <= capHeightAct ||
                coaxial.contact_pin_radius_mm >= coaxial.core_radius_mm ||
                coaxial.contact_pin_length_mm >= maxPinLen) {
                throw std::invalid_argument("Invalid coaxial bore/contact dimensions");
            }
        }
    }
};
