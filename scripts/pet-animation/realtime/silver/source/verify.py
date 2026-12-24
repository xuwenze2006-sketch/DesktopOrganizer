"""Exercise the packaged portrait without starting a browser or the desktop app."""
import base64
import gzip
import json
from pathlib import Path
import struct

import numpy as np

from build import generate


def check_pose(doc, data):
    """The face and clip turn together. Long hair must settle at the chest."""
    bones = doc["extensions"]["VRMC_vrm"]["humanoid"]["humanBones"]
    joints = doc["skins"][0]["joints"]
    head = joints.index(bones["head"]["node"])
    chest = joints.index(bones["chest"]["node"])
    assert bones["neck"]["node"] in joints

    def vector(index):
        acc = doc["accessors"][index]
        view = doc["bufferViews"][acc["bufferView"]]
        assert acc["componentType"] == 5121 and acc["type"] == "VEC4"
        return np.frombuffer(data, np.uint8, 4 * acc["count"], view["byteOffset"]).reshape(-1, 4)

    for mesh in doc["meshes"]:
        attrs = mesh["primitives"][0]["attributes"]
        weights = vector(attrs["WEIGHTS_0"])
        bone = vector(attrs["JOINTS_0"])
        assert np.all(weights.sum(axis=1) == 255)
        if mesh["name"].startswith(("Back fall", "Sidelock")):
            assert np.all(bone[:, 0] == head) and np.all(bone[:, 1] == chest)
            assert np.any((weights[:, 0] > 0) & (weights[:, 0] < 255))
        elif mesh["name"] in {"Porcelain", "Honey iris", "Crown tuft", "Amber L"}:
            assert np.all(bone[:, 0] == head) and np.all(weights[:, 0] == 255)


def check(raw):
    magic, version, size, length, kind = struct.unpack_from("<4sIII4s", raw)
    assert (magic, version, size, kind) == (b"glTF", 2, len(raw), b"JSON")
    doc = json.loads(raw[20:20 + length])
    binary, kind = struct.unpack_from("<I4s", raw, 20 + length)
    assert kind == b"BIN\0" and 28 + length + binary == size
    assert doc["buffers"] == [{"byteLength": binary}]
    assert all(view["byteOffset"] + view["byteLength"] <= binary for view in doc["bufferViews"])
    meshes = doc["meshes"]
    names = {mesh["name"] for mesh in meshes}
    assert {"Porcelain", "Honey iris", "Crown tuft", "Amber L"} <= names
    vrm = doc["extensions"]["VRMC_vrm"]
    assert vrm["specVersion"] == "1.0"
    check_pose(doc, memoryview(raw)[28 + length:])
    cues = vrm["expressions"]
    expressions = {**cues["preset"], **cues["custom"]}
    assert set(expressions) == {"blink", "happy", "puzzled", "surprised"}
    for cue, expression in expressions.items():
        affected = []
        for bind in expression["morphTargetBinds"]:
            mesh = meshes[doc["nodes"][bind["node"]]["mesh"]]
            i = bind["index"]
            assert mesh["extras"]["targetNames"][i] == cue
            surface = mesh["primitives"][0]
            points = doc["accessors"][surface["attributes"]["POSITION"]]
            delta = doc["accessors"][surface["targets"][i]["POSITION"]]
            assert points["count"] == delta["count"]
            affected.append(mesh["name"])
        assert affected.count("Honey iris") == affected.count("Upper lashes") == 2
        assert "Smile" in affected
    print(f"VRM 1.0: {len(meshes)} meshes, {len(expressions)} expression bindings plus neutral")


if __name__ == "__main__":
    package = Path(__file__).resolve().parents[1] / "avatar.js"
    payload = package.read_text(encoding="ascii").split('avatarGzip:"', 1)[1].split('"', 1)[0]
    model = gzip.decompress(base64.b64decode(payload, validate=True))
    check(model)
    assert generate() == model, "The installed geometry differs from this local build"
    print("Packaged model matches the local generator byte for byte.")
