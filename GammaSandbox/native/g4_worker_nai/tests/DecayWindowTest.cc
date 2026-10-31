#include "DecayWindow.hh"
#include <iostream>
#include <limits>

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
    std::cout << "Local window boundaries and non-finite timestamps passed\n";
}
