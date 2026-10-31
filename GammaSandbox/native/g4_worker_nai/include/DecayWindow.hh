#pragma once
#include <cmath>

// Local times are relative to the conditioned initiating decay or photon emission.
inline bool InDecayWindow(double localTime, double window) {
    return std::isfinite(localTime) && std::isfinite(window) && window > 0 && localTime >= 0 && localTime < window;
}
