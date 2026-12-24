"""Exercise the packaged portrait without starting a browser or the desktop app."""
import base64
import gzip
import json
from pathlib import Path
import struct

from build import generate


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
