#pragma once

#include "SimpleJson.hh"
#include <string>
#include <vector>
#include <fstream>
#include <iostream>

struct WellConfig {
    double radius_mm = 8.0;
    double depth_mm = 40.0;
    double liner_thickness_mm = 0.5;
};

struct CoaxialConfig {
    double core_radius_mm = 5.0;
    double core_depth_mm = 50.0;
    double outer_dead_layer_mm = 0.7;
    double inner_dead_layer_mm = 0.3;
};

struct DetectorConfig {
    std::string topology = "solid_cylinder"; // "solid_cylinder", "well_type", "coaxial"
    std::string material = "G4_SODIUM_IODIDE";
    double density_g_cm3 = 3.67;
    double radius_mm = 38.1;
    double length_mm = 76.2;
    double reflector_thickness_mm = 0.5;
    double casing_thickness_mm = 0.8;
    WellConfig well;
    CoaxialConfig coaxial;
};

struct DiscreteLine {
    double energy_keV = 661.657;
    double yield = 1.0;
};

struct SourceMatrixConfig {
    std::string material = "G4_WATER";
    double density_g_cm3 = 1.0;
    double fill_height_mm = 40.0;
    double container_wall_mm = 1.0;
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
    std::string type = "discrete";      // "discrete" or "ion"
    std::string geometry = "point_disk"; // "point_disk", "cylinder_vial", "marinelli"
    std::string isotope = "Co60";
    int z = 27;
    int a = 60;
    int isomer_level = 0;
    double isomer_energy_kev = 0.0;
    bool is_cascade = true;
    bool in_well = false;
    double disk_radius_mm = 2.5;
    std::vector<DiscreteLine> discrete_lines;
    double standoff_distance_mm = 1.0;
    double mono_energy_kev = 1332.5;

    SourceMatrixConfig matrix;
    VialConfig vial;
    MarinelliConfig marinelli;
};

struct TrajectoryConfig {
    bool enabled = true;
    int max_events = 25;
};

struct EnvironmentConfig {
    std::string preset = "bare"; // "bare", "lead_shield", "graded_shield", "counting_room", "custom"
    std::string atmosphere = "air"; // "air" (G4_AIR) or "vacuum" / "void" (G4_Galactic)
    double lead_thickness_mm = 100.0;
    double tin_thickness_mm = 0.0;
    double copper_thickness_mm = 0.0;
    double cavity_radius_mm = 100.0;
    double cavity_height_mm = 350.0;
    double table_thickness_mm = 25.0;
    double table_width_mm = 800.0;
    double room_distance_m = 1.8;
    double wall_thickness_mm = 150.0;

    void ApplyPresetDefaults() {
        if (preset == "bare" || preset == "bare_air" || preset == "floating_in_air") {
            preset = "bare";
            lead_thickness_mm = 0.0;
            tin_thickness_mm = 0.0;
            copper_thickness_mm = 0.0;
        } else if (preset == "lead_shield" || preset == "standard_lead" || preset == "lead_castle") {
            preset = "lead_shield";
            if (lead_thickness_mm <= 0.0) lead_thickness_mm = 100.0;
            tin_thickness_mm = 0.0;
            copper_thickness_mm = 0.0;
        } else if (preset == "graded_shield" || preset == "graded_cave") {
            preset = "graded_shield";
            if (lead_thickness_mm <= 0.0) lead_thickness_mm = 100.0;
            if (tin_thickness_mm <= 0.0) tin_thickness_mm = 1.5;
            if (copper_thickness_mm <= 0.0) copper_thickness_mm = 1.0;
        } else if (preset == "counting_room" || preset == "lab_bench") {
            preset = "counting_room";
            lead_thickness_mm = 0.0;
            tin_thickness_mm = 0.0;
            copper_thickness_mm = 0.0;
            if (table_thickness_mm <= 0.0) table_thickness_mm = 25.0;
            if (room_distance_m <= 0.0) room_distance_m = 1.8;
            if (wall_thickness_mm <= 0.0) wall_thickness_mm = 150.0;
        }
    }

    bool IsShieldEnclosure() const {
        return preset == "lead_shield" || preset == "graded_shield" || (preset == "custom" && lead_thickness_mm > 0.0);
    }
    bool IsGraded() const {
        return preset == "graded_shield" || (preset == "custom" && (tin_thickness_mm > 0.0 || copper_thickness_mm > 0.0));
    }
    bool IsCountingRoom() const {
        return preset == "counting_room";
    }
};

struct SimConfig {
    long long nEvents = 100000;
    int nThreads = 4;
    long long seed = 12345;
    int nChannels = 2048;
    double maxEnergy_keV = 3000.0;
    std::string outputPath = "spectrum.json";
    bool emitProgress = false;

    DetectorConfig detector;
    SourceConfig source;
    EnvironmentConfig environment;
    TrajectoryConfig record_trajectories;

    bool LoadFromJson(const std::string& path) {
        std::ifstream file(path);
        if (!file.is_open()) {
            std::cerr << "[ERROR] Could not open config file: " << path << std::endl;
            return false;
        }

        std::stringstream ss;
        ss << file.rdbuf();
        std::string content = ss.str();

        try {
            auto root = json::Parser::parse(content);
            if (!root.is_object()) return false;

            // 1. run section
            if (root.has("run")) {
                auto run = root["run"];
                if (run.has("events")) nEvents = run["events"].get_int64(nEvents);
                if (run.has("threads")) nThreads = run["threads"].get_int(nThreads);
                if (run.has("seed")) seed = run["seed"].get_int64(seed);
            }

            // 2. detector section
            if (root.has("detector")) {
                auto det = root["detector"];
                if (det.has("topology")) detector.topology = det["topology"].get_string(detector.topology);
                if (det.has("material")) detector.material = det["material"].get_string(detector.material);
                if (det.has("density_g_cm3")) detector.density_g_cm3 = det["density_g_cm3"].get_double(detector.density_g_cm3);
                if (det.has("radius_mm")) detector.radius_mm = det["radius_mm"].get_double(detector.radius_mm);
                if (det.has("length_mm")) detector.length_mm = det["length_mm"].get_double(detector.length_mm);
                if (det.has("reflector_thickness_mm")) detector.reflector_thickness_mm = det["reflector_thickness_mm"].get_double(detector.reflector_thickness_mm);
                if (det.has("casing_thickness_mm")) detector.casing_thickness_mm = det["casing_thickness_mm"].get_double(detector.casing_thickness_mm);

                if (det.has("well")) {
                    auto w = det["well"];
                    if (w.has("radius_mm")) detector.well.radius_mm = w["radius_mm"].get_double(detector.well.radius_mm);
                    if (w.has("depth_mm")) detector.well.depth_mm = w["depth_mm"].get_double(detector.well.depth_mm);
                    if (w.has("liner_thickness_mm")) detector.well.liner_thickness_mm = w["liner_thickness_mm"].get_double(detector.well.liner_thickness_mm);
                }

                if (det.has("coaxial")) {
                    auto cx = det["coaxial"];
                    if (cx.has("core_radius_mm")) detector.coaxial.core_radius_mm = cx["core_radius_mm"].get_double(detector.coaxial.core_radius_mm);
                    if (cx.has("core_depth_mm")) detector.coaxial.core_depth_mm = cx["core_depth_mm"].get_double(detector.coaxial.core_depth_mm);
                    if (cx.has("outer_dead_layer_mm")) detector.coaxial.outer_dead_layer_mm = cx["outer_dead_layer_mm"].get_double(detector.coaxial.outer_dead_layer_mm);
                    if (cx.has("inner_dead_layer_mm")) detector.coaxial.inner_dead_layer_mm = cx["inner_dead_layer_mm"].get_double(detector.coaxial.inner_dead_layer_mm);
                }
            }

            // 3. source section
            if (root.has("source")) {
                auto src = root["source"];
                if (src.has("geometry")) source.geometry = src["geometry"].get_string(source.geometry);
                if (src.has("type")) source.type = src["type"].get_string(source.type);
                if (src.has("isotope")) source.isotope = src["isotope"].get_string(source.isotope);
                if (src.has("z")) source.z = src["z"].get_int(source.z);
                if (src.has("a")) source.a = src["a"].get_int(source.a);
                if (src.has("isomer_level")) source.isomer_level = src["isomer_level"].get_int(source.isomer_level);
                if (src.has("isomer_energy_kev")) source.isomer_energy_kev = src["isomer_energy_kev"].get_double(source.isomer_energy_kev);
                if (src.has("isomerEnergyKeV")) source.isomer_energy_kev = src["isomerEnergyKeV"].get_double(source.isomer_energy_kev);
                if (src.has("is_cascade")) source.is_cascade = src["is_cascade"].get_bool(source.is_cascade);
                if (src.has("in_well")) source.in_well = src["in_well"].get_bool(source.in_well);
                if (src.has("disk_radius_mm")) source.disk_radius_mm = src["disk_radius_mm"].get_double(source.disk_radius_mm);
                if (src.has("standoff_distance_mm")) source.standoff_distance_mm = src["standoff_distance_mm"].get_double(source.standoff_distance_mm);
                if (src.has("energy_kev")) source.mono_energy_kev = src["energy_kev"].get_double(source.mono_energy_kev);

                if (src.has("matrix")) {
                    auto m = src["matrix"];
                    if (m.has("material")) source.matrix.material = m["material"].get_string(source.matrix.material);
                    if (m.has("density_g_cm3")) source.matrix.density_g_cm3 = m["density_g_cm3"].get_double(source.matrix.density_g_cm3);
                    if (m.has("fill_height_mm")) source.matrix.fill_height_mm = m["fill_height_mm"].get_double(source.matrix.fill_height_mm);
                    if (m.has("container_wall_mm")) source.matrix.container_wall_mm = m["container_wall_mm"].get_double(source.matrix.container_wall_mm);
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

                // Legacy mode support
                if (src.has("mode")) {
                    std::string mode = src["mode"].get_string();
                    if (mode == "cascade") {
                        source.type = "discrete";
                        source.is_cascade = true;
                    } else if (mode == "cs137") {
                        source.type = "discrete";
                        source.is_cascade = false;
                        source.discrete_lines = { { 661.657, 0.851 } };
                    } else if (mode == "mono") {
                        source.type = "discrete";
                        source.is_cascade = false;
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
                            if (item.has("energy_kev")) line.energy_keV = item["energy_kev"].get_double();
                            if (item.has("yield")) line.yield = item["yield"].get_double(1.0);
                            source.discrete_lines.push_back(line);
                        }
                    }
                }
            }

            // 4. tally section
            if (root.has("tally")) {
                auto t = root["tally"];
                if (t.has("channels")) nChannels = t["channels"].get_int(nChannels);
                if (t.has("max_energy_kev")) maxEnergy_keV = t["max_energy_kev"].get_double(maxEnergy_keV);
            }

            // 5. top-level output and flags
            if (root.has("output")) outputPath = root["output"].get_string(outputPath);
            if (root.has("progress")) emitProgress = root["progress"].get_bool(emitProgress);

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
                if (env.has("atmosphere")) environment.atmosphere = env["atmosphere"].get_string(environment.atmosphere);
                environment.ApplyPresetDefaults();
                if (env.has("lead_thickness_mm")) environment.lead_thickness_mm = env["lead_thickness_mm"].get_double(environment.lead_thickness_mm);
                if (env.has("tin_thickness_mm")) environment.tin_thickness_mm = env["tin_thickness_mm"].get_double(environment.tin_thickness_mm);
                if (env.has("copper_thickness_mm")) environment.copper_thickness_mm = env["copper_thickness_mm"].get_double(environment.copper_thickness_mm);
                if (env.has("cavity_radius_mm")) environment.cavity_radius_mm = env["cavity_radius_mm"].get_double(environment.cavity_radius_mm);
                if (env.has("cavity_height_mm")) environment.cavity_height_mm = env["cavity_height_mm"].get_double(environment.cavity_height_mm);
                if (env.has("table_thickness_mm")) environment.table_thickness_mm = env["table_thickness_mm"].get_double(environment.table_thickness_mm);
                if (env.has("table_width_mm")) environment.table_width_mm = env["table_width_mm"].get_double(environment.table_width_mm);
                if (env.has("room_distance_m")) environment.room_distance_m = env["room_distance_m"].get_double(environment.room_distance_m);
                if (env.has("wall_thickness_mm")) environment.wall_thickness_mm = env["wall_thickness_mm"].get_double(environment.wall_thickness_mm);
            } else {
                environment.ApplyPresetDefaults();
            }

            return true;
        } catch (const std::exception& ex) {
            std::cerr << "[ERROR] Exception parsing config JSON: " << ex.what() << std::endl;
            return false;
        }
    }
};
