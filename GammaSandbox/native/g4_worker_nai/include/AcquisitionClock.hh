#pragma once
#include <algorithm>
#include <cmath>
#include <limits>
#include <stdexcept>
#include <vector>

// Same integrated mean-exposure clock as Models/AcquisitionClock.cs.
// Absolute history coordinates make isotope selection independent of worker batches.
class AcquisitionClock {
public:
    struct Component { double activity; double lambda; };
    std::vector<Component> components;
    double InitialRate() const {
        double rate = 0; for (auto c : components) rate += c.activity; return rate;
    }
    double Rate(double t) const {
        double rate = 0; for (auto c : components) rate += c.activity * std::exp(-c.lambda * t); return rate;
    }
    double During(Component c, double start, double duration) const {
        return c.lambda == 0 ? c.activity * duration
            : c.activity * std::exp(-c.lambda * start) * -std::expm1(-c.lambda * duration) / c.lambda;
    }
    double Expected(double t) const {
        double n = 0; for (auto c : components) n += During(c, 0, t); return n;
    }
    double Time(double n) const {
        if (n == 0) return 0;
        double inventory = 0;
        for (auto c : components) inventory += c.lambda == 0 ? std::numeric_limits<double>::infinity() : c.activity / c.lambda;
        if (!std::isfinite(n) || n < 0 || n >= inventory || components.empty())
            throw std::invalid_argument("Requested histories exceed the source inventory");
        if (components.size() == 1) {
            auto c = components[0];
            return c.lambda == 0 ? n / c.activity : -std::log1p(-n * c.lambda / c.activity) / c.lambda;
        }
        double lo = 0, hi = n / InitialRate();
        while (Expected(hi) < n) hi *= 2;
        double t = (lo + hi) / 2;
        for (int i = 0; i < 100; ++i) {
            double error = Expected(t) - n;
            if (std::abs(error) <= 2e-13 * std::max(1.0, n)) return t;
            if (error < 0) lo = t; else hi = t;
            double candidate = t - error / Rate(t);
            t = std::isfinite(candidate) && candidate > lo && candidate < hi ? candidate : (lo + hi) / 2;
        }
        return t;
    }
    std::vector<double> Weights(double history) const {
        double start = Time(history), duration = Time(history + 1) - start;
        std::vector<double> weights;
        for (auto c : components) weights.push_back(During(c, start, duration));
        return weights;
    }
};
