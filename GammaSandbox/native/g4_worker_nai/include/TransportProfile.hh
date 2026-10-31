#pragma once
#include <array>
#include <chrono>
#include <iomanip>
#include <sstream>

// Per-worker, opt-in instrumentation. Track times exclude subsequently tracked secondaries.
struct TransportProfile {
    struct Category { long long tracks{0}, steps{0}; double seconds{0}; };
    std::array<Category, 7> categories{};
    double generationSeconds{0}, weightSeconds{0}, ionLookupSeconds{0};
    void Merge(const TransportProfile& other) {
        generationSeconds += other.generationSeconds;
        weightSeconds += other.weightSeconds;
        ionLookupSeconds += other.ionLookupSeconds;
        for (size_t i = 0; i < categories.size(); ++i) {
            categories[i].tracks += other.categories[i].tracks;
            categories[i].steps += other.categories[i].steps;
            categories[i].seconds += other.categories[i].seconds;
        }
    }
    std::string Json() const {
        static const char* names[] = {"primary_ion", "alpha", "daughter_ion", "gamma", "electron", "positron", "other"};
        std::ostringstream out;
        out << std::setprecision(17) << "{\"generationSeconds\":" << generationSeconds
            << ",\"weightSeconds\":" << weightSeconds << ",\"ionLookupSeconds\":" << ionLookupSeconds << ",\"categories\":{";
        for (size_t i = 0; i < categories.size(); ++i) {
            if (i) out << ",";
            out << "\"" << names[i] << "\":{\"tracks\":" << categories[i].tracks
                << ",\"steps\":" << categories[i].steps << ",\"seconds\":" << categories[i].seconds << "}";
        }
        out << "}}";
        return out.str();
    }
};

class ProfileTimer {
    using Clock = std::chrono::steady_clock;
    double* destination;
    Clock::time_point start;
public:
    explicit ProfileTimer(double* value) : destination(value) { if (destination) start = Clock::now(); }
    ~ProfileTimer() { if (destination) *destination += std::chrono::duration<double>(Clock::now() - start).count(); }
};
