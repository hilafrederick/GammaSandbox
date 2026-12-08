#pragma once
#include "SimpleJson.hh"
#include <cmath>
#include <sstream>

enum class EmConstructor { Option1, Option2, Option3, Option4, Livermore, Penelope };
enum class ProcessOverride { Default, Enabled, Disabled };

struct PhysicsConfig {
    EmConstructor constructor = EmConstructor::Option4;
    double gammaCutMm = 0.1, electronCutMm = 0.1, positronCutMm = 0.1;
    ProcessOverride fluorescence = ProcessOverride::Default, auger = ProcessOverride::Default;
    ProcessOverride rayleigh = ProcessOverride::Default, bremsstrahlung = ProcessOverride::Default;
    bool correlatedGamma = true;
    static const char* Name(EmConstructor c) {
        switch(c) {
        case EmConstructor::Option1: return "standard_option1";
        case EmConstructor::Option2: return "standard_option2";
        case EmConstructor::Option3: return "standard_option3";
        case EmConstructor::Option4: return "standard_option4";
        case EmConstructor::Livermore: return "livermore";
        case EmConstructor::Penelope: return "penelope";
        }
        throw std::invalid_argument("Unknown electromagnetic constructor");
    }
    static const char* Name(ProcessOverride p) {
        switch(p) {
        case ProcessOverride::Default: return "default";
        case ProcessOverride::Enabled: return "enabled";
        case ProcessOverride::Disabled: return "disabled";
        }
        throw std::invalid_argument("Unknown process override");
    }
    bool HasRayleigh() const { return constructor != EmConstructor::Option1 && constructor != EmConstructor::Option2; }
    void Validate() const {
        (void)Name(constructor);
        for (auto p : { fluorescence, auger, rayleigh, bremsstrahlung }) (void)Name(p);
        for (double v : { gammaCutMm, electronCutMm, positronCutMm })
            if (!std::isfinite(v) || v < 0.000001 || v > 1000) throw std::invalid_argument("Production range cuts must be finite and between 0.000001 and 1000 mm");
        if (!HasRayleigh() && rayleigh == ProcessOverride::Enabled) throw std::invalid_argument("Option 1/2 do not register Rayleigh; Enabled is unsupported");
        bool fluo = fluorescence != ProcessOverride::Disabled;
        if (!fluo && auger == ProcessOverride::Enabled) throw std::invalid_argument("Auger Enabled requires fluorescence/atomic relaxation Enabled");
    }
    static std::string String(const json::Value& v) {
        if (v.type != json::Type::String) throw std::invalid_argument("Physics selections must be strings");
        return v.str_val;
    }
    static ProcessOverride Override(const json::Value& v) {
        auto s = String(v);
        if (s == "default") return ProcessOverride::Default;
        if (s == "enabled") return ProcessOverride::Enabled;
        if (s == "disabled") return ProcessOverride::Disabled;
        throw std::invalid_argument("Process override must be default, enabled or disabled");
    }
    void Load(const json::Value& v) {
        if (!v.is_object()) throw std::invalid_argument("physics must be an object");
        for (const auto& item : v.obj_val) {
            const auto& k = item.first; const auto& value = item.second;
            if (k == "constructor") {
                auto s = String(value); bool found = false;
                for (auto c : { EmConstructor::Option1, EmConstructor::Option2, EmConstructor::Option3, EmConstructor::Option4, EmConstructor::Livermore, EmConstructor::Penelope })
                    if (s == Name(c)) { constructor = c; found = true; break; }
                if (!found) throw std::invalid_argument("Unsupported electromagnetic constructor: " + s);
            } else if (k == "gammaCutMm" || k == "electronCutMm" || k == "positronCutMm") {
                if (value.type != json::Type::Number) throw std::invalid_argument(k + " must be a number in mm");
                if (k == "gammaCutMm") gammaCutMm = value.num_val;
                if (k == "electronCutMm") electronCutMm = value.num_val;
                if (k == "positronCutMm") positronCutMm = value.num_val;
            } else if (k == "fluorescence") fluorescence = Override(value);
            else if (k == "auger") auger = Override(value);
            else if (k == "rayleigh") rayleigh = Override(value);
            else if (k == "bremsstrahlung") bremsstrahlung = Override(value);
            else if (k == "correlatedGamma") {
                if (value.type != json::Type::Boolean) throw std::invalid_argument("correlatedGamma must be a boolean");
                correlatedGamma = value.bool_val;
            }
            else throw std::invalid_argument("Unsupported physics setting: " + k);
        }
        Validate();
    }
    std::string Json() const {
        std::ostringstream s; s.precision(17);
        s << std::boolalpha
          << "{\"constructor\":\"" << Name(constructor) << "\",\"gammaCutMm\":" << gammaCutMm
          << ",\"electronCutMm\":" << electronCutMm << ",\"positronCutMm\":" << positronCutMm
          << ",\"fluorescence\":\"" << Name(fluorescence) << "\",\"auger\":\"" << Name(auger)
          << "\",\"rayleigh\":\"" << Name(rayleigh) << "\",\"bremsstrahlung\":\"" << Name(bremsstrahlung)
          << "\",\"correlatedGamma\":" << correlatedGamma << "}";
        return s.str();
    }
    bool operator==(const PhysicsConfig& o) const { return Json() == o.Json(); }
    bool operator!=(const PhysicsConfig& o) const { return !(*this == o); }
};
