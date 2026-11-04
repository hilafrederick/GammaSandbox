#include "SimConfig.hh"
#include <iostream>

int main() {
    SimConfig original;
    if (!original.LoadFromJsonString("{\"detector\":{}}")) return 1;
    struct CupField { const char* name; double CoaxialConfig::* member; double value; };
    const CupField fields[] = {
        {"copper_cup_thickness_mm", &CoaxialConfig::copper_cup_thickness_mm, 1.7},
        {"copper_cup_length_mm", &CoaxialConfig::copper_cup_length_mm, 123.0},
        {"copper_cup_bottom_mm", &CoaxialConfig::copper_cup_bottom_mm, 4.5}
    };
    for (const auto& field : fields) {
        SimConfig changed = original;
        const auto json = std::string("{\"detector\":{\"coaxial\":{\"") + field.name + "\":" + std::to_string(field.value) + "}}}";
        if (!changed.LoadFromJsonString(json) || changed.detector.coaxial.*(field.member) != field.value ||
            original.HasSameGeometry(changed) || changed.HasSameGeometry(original)) {
            std::cerr << "Copper-cup JSON/geometry comparison failed: " << field.name << '\n';
            return 1;
        }
        changed.detector.coaxial.*(field.member) = original.detector.coaxial.*(field.member);
        if (!original.HasSameGeometry(changed) || !changed.HasSameGeometry(original)) {
            std::cerr << "Restoring copper-cup dimensions did not restore geometry identity\n";
            return 1;
        }
    }
    std::cout << "Copper-cup JSON parsing and geometry change detection passed\n";
}
