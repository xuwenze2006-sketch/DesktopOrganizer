"""Exercise the packaged portrait without starting a browser or the desktop app."""
import base64
import gzip
import json
from pathlib import Path
import struct

import numpy as np

from build import generate
from hair import FRINGE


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
        elif mesh["name"] in FRINGE or mesh["name"] in {"Porcelain", "Honey iris", "Crown tuft", "Amber L"}:
            assert np.all(bone[:, 0] == head) and np.all(weights[:, 0] == 255)


def check_details(doc, data):
    def read(index, dtype, width):
        acc = doc["accessors"][index]
        view = doc["bufferViews"][acc["bufferView"]]
        return np.frombuffer(data, dtype, width*acc["count"], view["byteOffset"]).reshape(-1,width)

    locks = set()
    for mesh in doc["meshes"]:
        surface = mesh["primitives"][0]
        attrs = surface["attributes"]
        if doc["materials"][surface["material"]]["name"] == "Silver":
            locks.add(mesh["name"])
            uv = doc["accessors"][attrs["TEXCOORD_0"]]
            assert uv["type"] == "VEC2" and uv["componentType"] == 5123 and uv["normalized"]
            coord = read(attrs["TEXCOORD_0"], "<u2", 2)
            pos = read(attrs["POSITION"], "<f4", 3)
            assert len(coord) == len(pos) and np.isfinite(pos).all()
            if mesh["name"] in FRINGE:
                # The final ring of each bang must taper below 0.3 mm.
                tip = pos[coord[:,1] == 65535]
                assert np.ptp(tip, axis=0).max() < .0003, mesh["name"]
            # Both sides of the wrap must meet, with increasing root-to-tip V.
            start, end = coord[:,0] == 0, coord[:,0] == 65535
            assert np.allclose(pos[start],pos[end],atol=1e-7,rtol=0)
            assert np.array_equal(coord[start,1],coord[end,1])
            v = coord[start,1].astype(int)
            assert v[0] == 0 and v[-1] == 65535 and np.all(np.diff(v)>0)
        if mesh["name"] in {"Honey iris","Sclera","Catchlight"}:
            pos = read(attrs["POSITION"], "<f4", 3)
            for cue in ("happy","blink"):
                i = mesh["extras"]["targetNames"].index(cue)
                closed = pos+read(surface["targets"][i]["POSITION"], "<f4", 3)
                # Each vertical column collapses to one point when lids meet.
                columns = len(np.unique(pos[:,0]))
                span = np.ptp(closed.reshape(-1,columns,3),axis=0).max()
                assert span < 1e-6, (mesh['name'],cue,span)
    assert FRINGE | {"Crown tuft","Cheek curl","Hair crown"} <= locks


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
    data = memoryview(raw)[28 + length:]
    check_pose(doc, data)
    check_details(doc, data)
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
