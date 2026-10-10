#pragma once

#include <string>
#include <vector>

struct TrajectoryStep {
    double x_mm = 0.0;
    double y_mm = 0.0;
    double z_mm = 0.0;
    double edep_keV = 0.0;
    std::string process;
    std::string volume;
};

struct TrackTrajectory {
    int track_id = 0;
    int parent_id = 0;
    std::string particle;
    double charge = 0.0;
    double initial_energy_keV = 0.0;
    std::vector<TrajectoryStep> steps;
};

struct EventTrajectory {
    long long event_id = 0;
    double total_edep_keV = 0.0;
    std::vector<TrackTrajectory> tracks;
};
