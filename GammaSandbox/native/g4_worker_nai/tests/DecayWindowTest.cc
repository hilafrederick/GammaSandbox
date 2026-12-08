#include "DecayWindow.hh"
#include "SimConfig.hh"
#include <iostream>
#include <limits>
#include <string>

static bool CheckTimingValidationParity() {
    struct DelayedCase { const char* name; int z; int a; };
    const DelayedCase delayedCases[] = {
        {"Cs137", 55, 137}, {"Ce144", 58, 144}, {"Mo99", 42, 99}, {"Sn113", 50, 113},
        {"Cd109", 48, 109}, {"Bi207", 83, 207}, {"Zr89", 40, 89},
        {"Hf181", 72, 181}, {"Ga67",  31, 67},  {"Cs136", 55, 136}
    };

    for (const auto& c : delayedCases) {
        std::string err;
        // Single-nuclide fallback JSON (empty nuclides array) must reject local_decay_block_v1.
        SimConfig singleLocal;
        std::string singleJson =
            std::string("{\"source\":{\"source_mode\":\"radioactive_decay\",\"timing_policy\":\"local_decay_block_v1\",") +
            "\"isotope\":\"" + c.name + "\",\"z\":" + std::to_string(c.z) + ",\"a\":" + std::to_string(c.a) + "}}";
        if (singleLocal.LoadFromJsonString(singleJson, &err)) {
            std::cerr << "Single-nuclide fallback local_decay_block_v1 was unexpectedly accepted for " << c.name << "\n";
            return false;
        }

        // Explicit nuclides array must also reject unmigrated local_decay_block_v1.
        SimConfig mixLocal;
        std::string mixJson =
            std::string("{\"source\":{\"source_mode\":\"radioactive_decay\",\"timing_policy\":\"local_decay_block_v1\",") +
            "\"nuclides\":[{\"name\":\"" + c.name + "\",\"z\":" + std::to_string(c.z) + ",\"a\":" + std::to_string(c.a) + ",\"activity_kBq\":37}]}}";
        if (mixLocal.LoadFromJsonString(mixJson, &err)) {
            std::cerr << "Mixture row local_decay_block_v1 was unexpectedly accepted for " << c.name << "\n";
            return false;
        }

        // Explicit legacy policy must succeed.
        SimConfig legacy;
        std::string legacyJson =
            std::string("{\"source\":{\"source_mode\":\"radioactive_decay\",\"timing_policy\":\"legacy_mean_lifetime_window_v1\",") +
            "\"nuclides\":[{\"name\":\"" + c.name + "\",\"z\":" + std::to_string(c.z) + ",\"a\":" + std::to_string(c.a) + ",\"activity_kBq\":37}]}}";
        if (!legacy.LoadFromJsonString(legacyJson, &err)) {
            std::cerr << "Legacy policy unexpectedly failed for " << c.name << ": " << err << "\n";
            return false;
        }
    }

    // Extended equilibrium inventory members (including Th234 Z=90, A=234) MUST keep local_decay_block_v1.
    std::string u238EqJson = R"({
        "source": {
            "source_mode": "radioactive_decay",
            "source_model_version": 5,
            "source_signature": "0000000000000000000000000000000000000000000000000000000000000000",
            "evolve_activity": true,
            "timing_policy": "local_decay_block_v1",
            "nuclides": [
                {
                    "name": "Th234", "z": 90, "a": 234, "activity_kBq": 37.0,
                    "activity_model": "supported_equilibrium",
                    "activity_half_life_s": 1.409993568e17,
                    "support_parent_id": "U238",
                    "support_preset_id": "u238_eq_extended_main_branches"
                },
                {
                    "name": "Pa234m", "z": 91, "a": 234, "isomer_level": 1, "isomer_energy_kev": 73.92, "float_level_base": "X",
                    "activity_kBq": 37.0,
                    "activity_model": "supported_equilibrium",
                    "activity_half_life_s": 1.409993568e17,
                    "support_parent_id": "U238",
                    "support_preset_id": "u238_eq_extended_main_branches"
                }
            ]
        }
    })";
    SimConfig eqCfg;
    std::string eqErr;
    if (!eqCfg.LoadFromJsonString(u238EqJson, &eqErr)) {
        std::cerr << "Supported U-238 equilibrium Th234 failed under local_decay_block_v1: " << eqErr << "\n";
        return false;
    }

    // Even a delayed Z,A with explicit equilibrium support must not be blocked from local_decay_block_v1.
    std::string supportedDelayedJson = R"({
        "source": {
            "source_mode": "radioactive_decay",
            "source_model_version": 5,
            "source_signature": "0000000000000000000000000000000000000000000000000000000000000000",
            "evolve_activity": true,
            "timing_policy": "local_decay_block_v1",
            "nuclides": [
                {
                    "name": "Cd109", "z": 48, "a": 109, "activity_kBq": 37.0,
                    "activity_model": "supported_equilibrium",
                    "activity_half_life_s": 3.986e7,
                    "support_parent_id": "Cd109",
                    "support_preset_id": "migrated_cd109_ag109m_eq"
                }
            ]
        }
    })";
    SimConfig supCdCfg;
    if (!supCdCfg.LoadFromJsonString(supportedDelayedJson, &eqErr)) {
        std::cerr << "Supported equilibrium delayed nuclide was wrongly blocked: " << eqErr << "\n";
        return false;
    }

    return true;
}

int main() {
    const double window = 10e-6;
    if (InDecayWindow(-1e-20, window) || !InDecayWindow(0, window) ||
        !InDecayWindow(std::nextafter(window, 0.0), window) || InDecayWindow(window, window) ||
        InDecayWindow(std::nextafter(window, std::numeric_limits<double>::infinity()), window) ||
        InDecayWindow(std::numeric_limits<double>::quiet_NaN(), window) ||
        InDecayWindow(std::numeric_limits<double>::infinity(), window) ||
        InDecayWindow(0, 0) || InDecayWindow(0, -1) ||
        InDecayWindow(0, std::numeric_limits<double>::infinity())) {
        std::cerr << "Local [0,W) boundary or non-finite input handling failed\n";
        return 1;
    }
    if (!CheckTimingValidationParity()) {
        return 1;
    }
    std::cout << "Local window boundaries, non-finite timestamps, and delayed-isomer validation parity passed\n";
}
