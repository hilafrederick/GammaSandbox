#pragma once

#include <string>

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
    double contact_pin_length_mm = 32.6;     // Central copper pin electrode length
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
};
