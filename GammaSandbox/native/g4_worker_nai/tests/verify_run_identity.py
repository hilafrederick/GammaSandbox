"""Compare independently built Geant4 worlds and verify native trace protocol parity."""
import argparse
import copy
import json
import os
from pathlib import Path
import subprocess
import time


def store(path, value):
    path.write_text(json.dumps(value, indent=2), encoding="utf-8")


def normalize_frames(raw):
    marker = b"FRAME_SPECTRUM:"
    lines = raw.splitlines()
    start = [i for i, line in enumerate(lines) if line.startswith(marker)]
    runs = []
    for i in start:
        end = lines.index(b"FRAME_END", i)
        metadata = json.loads(lines[i + 1])
        assert int(lines[i][len(marker):]) == len(lines[i+1])
        del metadata["elapsedSeconds"]
        identity = metadata.pop("geometryIdentity", None)
        payload = lines[i+2:end]
        for k, line in enumerate(payload):
            prefix = b"FRAME_TRAJECTORIES:"
            if line.startswith(prefix):
                assert int(line[len(prefix):]) == len(payload[k+1])
                events = json.loads(payload[k+1])
                assert [e["event_id"] for e in events] == sorted(e["event_id"] for e in events)
                assert events and any(e["tracks"] for e in events)
        runs.append((identity, (metadata, payload)))
    return runs


def extract_descriptors(raw):
    prefix = b"RUN_WORLD_DESCRIPTOR "
    return [json.loads(line[len(prefix):]) for line in raw.splitlines() if line.startswith(prefix)]


def invoke(args, env, stdin=None):
    result = subprocess.run(args, input=stdin, capture_output=True, timeout=105, env=env)
    assert result.returncode == 0, (args, result.returncode, result.stderr[-2500:])
    return result


def no_mesh(descriptor):
    descriptor = copy.deepcopy(descriptor)
    for placement in descriptor["placements"]:
        for key in ("meshId", "meshStatus", "meshReason", "meshRotationSteps", "degenerateTrianglesSkipped"):
            placement.pop(key, None)
    return descriptor


def export_scene(helper, path, config, steps=48):
    source = ("geometry", "in_well", "disk_radius_mm", "standoff_distance_mm", "x_mm", "y_mm", "z_mm",
              "theta_deg", "phi_deg", "matrix", "encapsulation", "vial", "marinelli")
    geometry = {key: config[key] for key in ("detector", "environment", "custom_materials")}
    geometry["source"] = {key: config["source"][key] for key in source if key in config["source"]}
    request = path.with_suffix(".json")
    store(request, {
        "schemaVersion": 1, "canonicalSchemaVersion": 1, "requestId": path.name,
        "requestDigest": "0" * 64, "geometry": geometry,
        "tessellation": {"rotationSteps": steps, "profileName": "test",
                         "includeBoundaryEdges": True, "chordToleranceMm": 0.1}
    })
    invoke([helper, request, path], os.environ)
    return json.loads((path / "manifest.json").read_bytes())


def compare(identity, observed, exported):
    assert identity is not None
    assert {key: identity[key] for key in ("descriptorVersion", "physicalDigest", "geometryBuild", "toolkitVersion")} == {
        key: exported[key] for key in ("descriptorVersion", "physicalDigest", "geometryBuild", "toolkitVersion")}
    assert identity["coverage"] == exported["physicalCoverage"] == "complete"
    expected_by_id = {p["id"]: p for p in no_mesh(exported["descriptor"])["placements"]}
    assert len(observed["placements"]) == len(expected_by_id)
    for placement in observed["placements"]:
        assert placement == expected_by_id[placement["id"]], placement["id"]
    assert observed["emissionRegions"] == exported["descriptor"]["emissionRegions"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("worker", "baseline", "helper", "archive", "foil", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    args.output.mkdir()
    old_env = {**os.environ, "GS_RUN_GEOMETRY_IDENTITY": "0"}
    disabled = old_env.copy()
    enabled = {**os.environ, "GS_RUN_GEOMETRY_IDENTITY": "1", "GS_TEST_LOG_RUN_DESCRIPTOR": "1"}
    archived = json.loads(args.archive.read_bytes())
    foil = json.loads(args.foil.read_bytes())
    for name in ("vial", "inverted-foil", "hpge", "rotated-custom"):
        config = copy.deepcopy(archived)
        config.update(progress=False, stream_output=True, output="")
        config["run"].update(events=512, threads=1, seed=38516)
        config["record_trajectories"] = dict(enabled=True, max_events=5)
        if name in ("inverted-foil", "hpge"):
            config["source"] = copy.deepcopy(foil["source"])
            config["source"]["encapsulation"]["inverted"] = True
            config["source"]["theta_deg"] = 20
            config["detector"].update(theta_deg=19, phi_deg=41)
        if name == "hpge":
            config["detector"].update(topology="coaxial", material="G4_Ge", density_g_cm3=5.323)
        if name == "rotated-custom":
            config["detector"].update(theta_deg=24, phi_deg=60)
            config["environment"]["custom_objects"] = [dict(
                id="rotated-hollow", name="Rotated hollow box", enabled=True, shape="hollow_box",
                open_ends="z_ends", material="G4_Al", x_mm=150, y_mm=-90, z_mm=10,
                outer_size_x_mm=30, outer_size_y_mm=40, outer_size_z_mm=50, wall_thickness_mm=2,
                rot_x_deg=11, rot_y_deg=37, rot_z_deg=21)]
        fixture = args.output / f"{name}.json"
        store(fixture, config)
        exported = export_scene(args.helper, args.output / f"{name}-48", config)
        actual = invoke([args.worker, "--config", fixture], enabled)
        baseline = invoke([args.baseline, "--config", fixture], old_env)
        [(identity, payload)] = normalize_frames(actual.stdout)
        assert normalize_frames(baseline.stdout) == [(None, payload)]
        [descriptor] = extract_descriptors(actual.stderr)
        compare(identity, descriptor, exported)
        store(args.output / f"{name}-worker-descriptor.json", descriptor)
        store(args.output / f"{name}-worker-identity.json", identity)
        print(f"{name}: matching descriptor across {len(descriptor['placements'])} placements, {identity['physicalDigest']}")
        print(f"{name}: old and new streams match across spectra, physics, source, ordered trajectories and PRNG")

        if name in ("vial", "inverted-foil"):
            finer = export_scene(args.helper, args.output / f"{name}-192", config, 192)
            compare(identity, descriptor, finer)
            print(f"{name}: finer tessellation preserved physical identity")
        if name == "vial":
            file = args.output / "worker-result.json"
            store(fixture, {**config, "output": str(file)})
            invoke([args.worker, "--config", fixture], enabled)
            saved = json.loads(file.read_bytes())
            assert saved["metadata"]["geometryIdentity"] == identity
            frame_payload = payload[1]
            i = next(i for i, line in enumerate(frame_payload) if line.startswith(b"FRAME_TRAJECTORIES:"))
            assert saved["trajectories"] == json.loads(frame_payload[i+1])
            print("File metadata and trajectories matched stream")
            store(fixture, config)

    # A source-only offset smaller than HasSameGeometry's 1e-6 mm tolerance
    # reuses the solid tree while the generator reads the new active X offset.
    config = copy.deepcopy(archived)
    config.update(progress=False, output="")
    config["run"].update(events=96, threads=1, seed=12324)
    config["source"] = {"geometry": "point_disk", "source_mode": "discrete_lines",
                        "standoff_distance_mm": 10, "x_mm": 0, "disk_radius_mm": 2.5,
                        "discrete_lines": [{"energy_keV": 661.7, "intensity": 1}]}
    config["record_trajectories"] = dict(enabled=True, max_events=5)
    def sequence(label):
        checkpoint = args.output / f"{label}-checkpoint.rndm"
        return [
            "CONFIG " + json.dumps(config), "RUN 96 0", f"SAVE_PRNG {checkpoint}",
            "RUN 96 96", f"RESTORE_PRNG {checkpoint}", "RUN 96 96",
            "CONFIG " + json.dumps({**config, "source": {**config["source"], "x_mm": 0.0000005}}),
            "RUN 96 0",
            "CONFIG " + json.dumps({**config, "detector": {**config["detector"], "y_mm": 59}}),
            "RUN 96 0",
            "CONFIG " + json.dumps({**config, "record_trajectories": {"enabled": False, "max_events": 0}}),
            "RUN 96 0", "EXIT"]
    def run_sequence(label, env):
        result = invoke([args.worker, "--daemon", "--threads", "1"], env,
                        ("\n".join(sequence(label)) + "\n").encode())
        assert b"ERROR:" not in result.stdout
        assert b"OK:SAVE_PRNG" in result.stdout and b"OK:RESTORE_PRNG" in result.stdout
        return result

    active = run_sequence("active", enabled)
    inactive = run_sequence("disabled", disabled)
    frames = normalize_frames(active.stdout)
    plain = normalize_frames(inactive.stdout)
    assert len(frames) == len(plain) == 6
    assert [(None, payload) for _, payload in frames] == plain
    assert frames[1][1] == frames[2][1]
    assert frames[0][0] == frames[1][0] == frames[2][0]
    assert frames[3][0] != frames[0][0] and frames[4][0] != frames[0][0] and frames[5][0] is None
    descriptors = extract_descriptors(active.stderr)
    assert len(descriptors) == 5 and not extract_descriptors(inactive.stderr)
    assert descriptors[0]["placements"] == descriptors[3]["placements"]
    assert descriptors[0]["emissionRegions"] != descriptors[3]["emissionRegions"]
    assert descriptors[0]["placements"] != descriptors[4]["placements"]
    for extension in ("", ".physics.json", ".source.json"):
        assert (args.output / ("active-checkpoint.rndm" + extension)).read_bytes() == (
            args.output / ("disabled-checkpoint.rndm" + extension)).read_bytes()
    print("Resident worker: repeated run, restored continuation, reused-world source-only change, rebuild, and MCA-only run verified")
    print("Checkpoint and both provenance sidecars are byte-identical with metadata enabled and disabled")

    # Measure warm run delta from batched calls on one worker. Diagnostics disabled
    # in both cases so full descriptor logging is outside this measurement.
    for label, extra in (("enabled", "1"), ("disabled", "0")):
        environment = {**os.environ, "GS_RUN_GEOMETRY_IDENTITY": extra}
        environment.pop("GS_TEST_LOG_RUN_DESCRIPTOR", None)
        tokens = ["CONFIG " + json.dumps(config), "RUN 96 0", "RUN 96 96"]
        tokens.extend(f"RUN 96 {96 * i}" for i in range(2, 22))
        tokens.append("EXIT")
        times = []
        for _ in range(3):
            start = time.perf_counter()
            result = invoke([args.worker, "--daemon", "--threads", "1"], environment,
                            ("\n".join(tokens) + "\n").encode())
            assert len(normalize_frames(result.stdout)) == 22 and b"ERROR:" not in result.stdout
            times.append(round((time.perf_counter() - start) * 1000, 1))
        print(f"{label}: 22-run worker session times including startup ms {times}")


if __name__ == "__main__":
    main()
