"""Black-box exporter checks. Run with a fresh output directory and the managed request fixtures."""
import argparse
import copy
import json
import math
import os
from pathlib import Path
import re
import struct
import subprocess
import time


def load(path):
    return json.loads(path.read_bytes())


def check_package(path, request):
    envelope = load(path / "manifest.json")
    assert envelope["schemaVersion"] == envelope["descriptorVersion"] == 1
    assert envelope["requestId"] == request["requestId"]
    assert envelope["requestDigest"] == request["requestDigest"]
    assert envelope["tessellation"] == request["tessellation"]
    assert re.fullmatch("[0-9A-F]{64}", envelope["physicalDigest"])
    assert re.fullmatch("[0-9A-F]{64}", envelope["nativeInputDigest"])
    assert envelope["binary"]["file"] == "meshes.bin"
    assert envelope["binary"]["byteOrder"] == "little"
    binary = (path / "meshes.bin").read_bytes()
    assert len(binary) == envelope["binary"]["byteLength"] <= 64 * 1024 * 1024
    assert sorted(item.name for item in path.iterdir()) == ["manifest.json", "meshes.bin"]
    last = 0
    for mesh_index, mesh in enumerate(envelope["meshes"]):
        assert mesh["id"] == mesh_index
        requested_steps = request["tessellation"]["rotationSteps"]
        assert requested_steps <= mesh["rotationSteps"] <= requested_steps + 16
        for key, stride in (("vertices", 24), ("triangles", 12), ("edges", 1)):
            buffer = mesh[key]
            start = int(buffer["offsetBytes"])
            length = int(buffer["byteLength"])
            assert buffer["strideBytes"] == stride
            assert buffer["count"] > 0 and length == buffer["count"] * stride
            assert last <= start <= last + 3 and start + length <= len(binary)
            assert all(value == 0 for value in binary[last:start])
            assert stride == 1 or start % 4 == 0
            last = start + length
            contents = memoryview(binary)[start:last]
            if key == "vertices":
                for x, y, z, nx, ny, nz in struct.iter_unpack("<6f", contents):
                    assert all(math.isfinite(value) for value in (x, y, z, nx, ny, nz))
                    assert abs(nx * nx + ny * ny + nz * nz - 1) < 1e-5
            elif key == "triangles":
                for i, j, k in struct.iter_unpack("<3I", contents):
                    assert len({i, j, k}) == 3 and max(i, j, k) < mesh["vertices"]["count"]
            else:
                assert buffer["count"] == mesh["triangles"]["count"]
                assert all(mask <= 7 for mask in contents)
                assert request["tessellation"]["includeBoundaryEdges"] or not any(contents)
    assert last == len(binary)

    placements = envelope["descriptor"]["placements"]
    ids = {p["id"]: p for p in placements}
    assert len(placements) == len(ids) == envelope["placementCount"]
    assert len(envelope["meshes"]) == envelope["meshCount"]
    assert len([p for p in placements if p["parentId"] is None]) == 1
    for placement in placements:
        parent_id = placement["parentId"]
        if parent_id is not None:
            assert placement["id"].startswith(parent_id + "/")
            assert placement["id"] in ids[parent_id]["daughterIds"]
        for daughter_id in placement["daughterIds"]:
            assert ids[daughter_id]["parentId"] == placement["id"]
        mesh_id = placement["meshId"]
        if mesh_id is None:
            assert placement["meshStatus"] == "unavailable" and placement["meshReason"]
            assert envelope["coverage"] == "partial"
        else:
            assert int(mesh_id) == mesh_id and 0 <= mesh_id < envelope["meshCount"]
            assert placement["meshRotationSteps"] == envelope["meshes"][int(mesh_id)]["rotationSteps"]
            if placement["meshRotationSteps"] > request["tessellation"]["rotationSteps"]:
                assert any(w["code"] == "booleanMeshRetessellated" and w["placementId"] == placement["id"]
                           for w in envelope["warnings"])
    for part in envelope["parts"]:
        group = [ids[placement_id] for placement_id in part["placementIds"]]
        assert group and all(p["semanticPartId"] == part["id"] for p in group)
        assert part["analyticComplete"] == all(p["analyticComplete"] for p in group)
        assert part["meshComplete"] == all(p["meshStatus"] == "complete" for p in group)
    return envelope


def run_helper(helper, request, output, should_pass=True):
    # Deliberately inherit the worker audit flag. The export runner must suppress it.
    environment = {**os.environ, "GS_GEOMETRY_AUDIT": "1"}
    for name in list(environment):
        if name.startswith("G4") and name.endswith("DATA"):
            environment.pop(name)
    environment.pop("GEANT4_DATA_DIR", None)
    start = time.perf_counter()
    process = subprocess.run([helper, request, output], capture_output=True, timeout=45, env=environment)
    elapsed_ms = (time.perf_counter() - start) * 1000
    if should_pass:
        assert process.returncode == 0, (request.name, process.returncode, process.stdout, process.stderr)
        assert b"GEOMETRY_AUDIT" not in process.stderr and b"FRAME_" not in process.stdout
        envelope = check_package(output, load(request))
        print(f"{request.stem}: {envelope['coverage']}, {int(envelope['placementCount'])} placements,"
              f" {int(envelope['meshCount'])} meshes, {elapsed_ms:.1f} ms"
              f" ({len(process.stdout)} stdout bytes, {len(process.stderr)} stderr bytes)")
        return envelope
    assert process.returncode != 0, request.name
    diagnostic = json.loads(process.stderr.splitlines()[-1])
    assert diagnostic["code"] == "exportFailed" and diagnostic["message"]
    print(f"{request.stem}: rejected, {diagnostic['message']}")
    return None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("helper", type=Path)
    parser.add_argument("requests", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.mkdir()
    envelopes = {}
    for path in sorted(args.requests.glob("*.json")):
        envelopes[path.stem] = run_helper(args.helper, path, args.output / path.stem)
    assert all(package["coverage"] == "complete" for package in envelopes.values())

    vial = envelopes["vial-48"]
    assert vial["coverage"] == "complete"
    for steps in (48, 96, 192):
        sample = envelopes[f"vial-{steps}"]
        assert sample["physicalDigest"] == vial["physicalDigest"]
        assert sample["nativeInputDigest"] == vial["nativeInputDigest"]
        assert sample["requestDigest"] == vial["requestDigest"]
        crystal = next(p for p in sample["descriptor"]["placements"] if p["semanticPartId"] == "crystal")
        matrix = next(p for p in sample["descriptor"]["placements"] if p["semanticPartId"] == "matrix")
        assert math.isclose(matrix["shape"]["heightMm"], .7, abs_tol=1e-6)
        assert math.isclose(crystal["worldBoundsMm"]["min"][1], 11.9, abs_tol=1e-6)
        assert math.isclose(crystal["worldBoundsMm"]["max"][1], 88.1, abs_tol=1e-6)
        assert sample["meshes"][int(crystal["meshId"])]["triangles"]["count"] == 4 * steps

    baseline = load(args.requests / "vial-48.json")
    negative = args.output / "negative-request.json"
    for name, content in (
        ("wrong-schema", json.dumps({**baseline, "schemaVersion": 42})),
        ("acquisition-fields", json.dumps({**baseline, "run": {"seed": 2}})),
        ("bad-digest", json.dumps({**baseline, "requestDigest": "bad"})),
        ("duplicate-key", '{"requestId":"duplicated",' + json.dumps(baseline)[1:]),
        ("trailing-data", json.dumps(baseline) + "{"),
        ("truncated", '{"requestId": "truncated"'),
        ("invalid-numeric-token", '{"numeric": 1e9999}'),
        ("over-limit", " " * (1024 * 1024 + 1)),
    ):
        file = args.output / f"{name}.json"
        target = args.output / f"failed-{name}"
        file.write_text(content, encoding="utf-8")
        run_helper(args.helper, file, target, should_pass=False)
        assert not (target / "manifest.json").exists()
        file.unlink()
    original = (args.output / "vial-48" / "manifest.json").read_bytes()
    run_helper(args.helper, args.requests / "vial-96.json", args.output / "vial-48", should_pass=False)
    assert (args.output / "vial-48" / "manifest.json").read_bytes() == original
    assert vial["requestId"] != envelopes["vial-96"]["requestId"]

    changed = copy.deepcopy(baseline)
    changed["requestId"] = "mesh-dedup-check"
    changed["tessellation"]["includeBoundaryEdges"] = False
    changed["geometry"]["environment"]["custom_objects"] = [
        dict(id=object_id, name=object_id, enabled=True, shape="box", material="G4_Al",
             size_x_mm=10, size_y_mm=20, size_z_mm=30, x_mm=position, y_mm=0, z_mm=0,
             rot_x_deg=0, rot_y_deg=15, rot_z_deg=37)
        for object_id, position in (("box1", 200), ("box2", 300))]
    negative.write_text(json.dumps(changed), encoding="utf-8")
    dedup = run_helper(args.helper, negative, args.output / "mesh-dedup")
    objects = [p for p in dedup["descriptor"]["placements"] if p["objectId"]]
    assert len(objects) == 2 and objects[0]["meshId"] == objects[1]["meshId"]
    assert dedup["physicalDigest"] != vial["physicalDigest"]
    assert dedup["nativeInputDigest"] != vial["nativeInputDigest"]
    print("Same-shape instances share a buffer and preserve distinct placements. Disabled edge policy yields zero edge masks.")
    print("Resolution changes preserve physical identity; malformed requests and pre-existing output publish no new manifest.")


if __name__ == "__main__":
    main()
