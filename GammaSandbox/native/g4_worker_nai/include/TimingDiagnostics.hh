#pragma once
#include <algorithm>
#include <iomanip>
#include <map>
#include <sstream>
#include <string>

struct TimingDiagnostics {
    long long rootDecays = 0, lateTracks = 0, rejectedDepositSteps = 0;
    double rejectedEnergyKeV = 0, maximumScoredTimeSeconds = 0, maximumAcceptedDecayTimeSeconds = 0;
    std::map<std::string, long long> descendantDecays, lateDecays, boundaryDecays, independentlyOwnedDecays;
    void Merge(const TimingDiagnostics& other) {
        rootDecays += other.rootDecays; lateTracks += other.lateTracks; rejectedDepositSteps += other.rejectedDepositSteps;
        rejectedEnergyKeV += other.rejectedEnergyKeV;
        maximumScoredTimeSeconds = std::max(maximumScoredTimeSeconds, other.maximumScoredTimeSeconds);
        maximumAcceptedDecayTimeSeconds = std::max(maximumAcceptedDecayTimeSeconds, other.maximumAcceptedDecayTimeSeconds);
        auto merge = [](auto& target, const auto& source) { for (auto& e : source) target[e.first] += e.second; };
        merge(descendantDecays, other.descendantDecays); merge(lateDecays, other.lateDecays);
        merge(boundaryDecays, other.boundaryDecays); merge(independentlyOwnedDecays, other.independentlyOwnedDecays);
    }
    std::string Json() const {
        std::ostringstream out;
        out << std::setprecision(17) << "{\"rootDecays\":" << rootDecays << ",\"lateTracks\":" << lateTracks
            << ",\"rejectedDepositSteps\":" << rejectedDepositSteps << ",\"rejectedEnergyKeV\":" << rejectedEnergyKeV
            << ",\"maximumScoredTimeSeconds\":" << maximumScoredTimeSeconds
            << ",\"maximumAcceptedDecayTimeSeconds\":" << maximumAcceptedDecayTimeSeconds;
        auto write = [&](const char* name, const auto& entries) {
            out << ",\"" << name << "\":{";
            bool first = true;
            for (auto& e : entries) { if (!first) out << ","; first = false; out << "\"" << e.first << "\":" << e.second; }
            out << "}";
        };
        write("descendantDecays", descendantDecays); write("lateDecays", lateDecays);
        write("boundaryDecays", boundaryDecays); write("independentlyOwnedDecays", independentlyOwnedDecays);
        out << "}"; return out.str();
    }
};
