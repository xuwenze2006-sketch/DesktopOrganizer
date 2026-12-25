"""Small VRM 1.0 writer for the silver portrait study.

The model is authored in metres in world space (+Y up, +Z front). Long hair
blends head and chest weights. The source pose is the bind pose, so a viewer can
inspect the authored silhouette without running the desktop animation rig.
"""
import json
import struct

import numpy as np
import hair


def _hierarchy(bones):
    """Resolve optional joints by walking each chain from the torso outward."""
    def chain(parent, names, optional=()):
        for joint in names:
            if joint not in bones:
                if joint in optional:
                    continue
                raise ValueError(f"Missing humanoid bone: {joint}")
            yield joint, parent
            parent = joint

    yield from chain(None, ("hips", "spine", "chest", "upperChest", "neck", "head"),
                     ("chest", "upperChest", "neck"))
    torso = next(name for name in ("upperChest", "chest", "spine") if name in bones)
    for side in ("left", "right"):
        yield from chain(torso, [side + name for name in ("Shoulder", "UpperArm", "LowerArm", "Hand")],
                         (side + "Shoulder",))
        yield from chain("hips", [side + name for name in ("UpperLeg", "LowerLeg", "Foot", "Toes")],
                         (side + "Toes",))
        yield from chain("head", (side + "Eye",), (side + "Eye",))


def _linear(colors):
    """Convert artist sRGB swatches to glTF linear colour."""
    values = np.asarray(colors)
    if values.dtype.kind in "UO":
        values = np.array([list(bytes.fromhex(c.removeprefix("#"))) for c in values])
    c = np.clip(values, 0, 255).astype(float) / 255
    return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)


def _normals(points, faces, supplied):
    if supplied is None:
        a, b, c = points[faces].transpose(1, 0, 2)
        area = np.cross(b - a, c - a)
        result = np.zeros_like(points)
        for indices in faces.T:
            np.add.at(result, indices, area)
    else:
        result = np.array(supplied, dtype=float)
        if result.shape != points.shape:
            raise ValueError("Expected one normal per vertex")
    # Coincident end rings can leave an unused pole vertex.
    result[np.linalg.norm(result, axis=1) < 1e-15] = (0, 0, 1)
    return result / np.linalg.norm(result, axis=1, keepdims=True)


def _fade(height, base, top):
    t = np.clip((height-base)/(top-base),0,1)
    return np.rint(255*t*t*(3-2*t)).astype(np.uint8)


class Avatar:
    def __init__(self, bones):
        self.data = bytearray()
        self.bones = bones = dict(bones)
        self.joints = {}
        self.expressions = {}
        self.materials = {}
        self.doc = {
            "asset": {"version": "2.0", "generator": "DesktopOrganizer / Silver portrait"},
            "scene": 0, "scenes": [{"nodes": [0]}], "nodes": [], "meshes": [],
            "materials": [], "accessors": [], "bufferViews": [],
            "extensionsUsed": ["VRMC_vrm"],
        }
        nodes = self.doc["nodes"]
        links = list(_hierarchy(bones))
        humanoid = set(bones)
        for name,parent,pivot in hair.rig():
            bones[name] = pivot
            links.append((name,parent))
        for name, parent in links:
            i = self.joints[name] = len(nodes)
            offset = np.asarray(bones[name], dtype=float)
            if parent:
                nodes[self.joints[parent]].setdefault("children", []).append(i)
                offset = offset - bones[parent]
            nodes.append({"name": name, "translation": offset.tolist()})

        # All rest rotations are identity. Translation occupies the last column
        # of each column-major inverse bind matrix, even for non-root joints.
        inverse = np.tile(np.eye(4).ravel(), (len(nodes), 1))
        inverse[:, 12:15] = -np.array([bones[name] for name in self.joints], dtype=float)
        self.doc["skins"] = [{"joints": list(self.joints.values()), "skeleton": self.joints["hips"],
                              "inverseBindMatrices": self._store(inverse, "MAT4")}]
        self.doc["extensions"] = {"VRMC_vrm": {
            "specVersion": "1.0",
            "meta": {"name": "Silver study companion", "version": "1.0",
                     "authors": ["DesktopOrganizer"], "licenseUrl": "https://vrm.dev/licenses/1.0/"},
            "humanoid": {"humanBones": {k: {"node": i} for k, i in self.joints.items() if k in humanoid}},
            "expressions": self.expressions,
        }}

    def _store(self, values, kind, *, component=5126, bounds=False, normalized=False):
        a = np.ascontiguousarray(values, dtype={5126: "<f4", 5125: "<u4", 5123: "<u2", 5121: "u1"}[component])
        if not np.isfinite(a).all():
            raise ValueError("Non-finite mesh data")
        views = self.doc["bufferViews"]
        self.data.extend(bytes(-len(self.data) % 4))
        views.append({"buffer": 0, "byteOffset": len(self.data), "byteLength": a.nbytes})
        self.data.extend(a.tobytes())
        accessor = {"type": kind, "componentType": component, "count": len(a), "bufferView": len(views) - 1}
        if normalized:
            accessor["normalized"] = True
        if bounds:
            accessor.update(min=a.min(axis=0).tolist(), max=a.max(axis=0).tolist())
        self.doc["accessors"].append(accessor)
        return len(self.doc["accessors"]) - 1

    def _material(self, color, unlit, toon):
        key = color, unlit, toon
        if key not in self.materials:
            rgb = _linear([color])[0].tolist()
            material = {"name": ("Ink " if unlit else "Satin ") + color, "doubleSided": True,
                        "pbrMetallicRoughness": {"baseColorFactor": rgb + [1],
                                                 "metallicFactor": 0, "roughnessFactor": .95}}
            if unlit:
                material["extensions"] = {"KHR_materials_unlit": {}}
                if "KHR_materials_unlit" not in self.doc["extensionsUsed"]:
                    self.doc["extensionsUsed"].append("KHR_materials_unlit")
            elif toon:
                # Use soft cel shadows on the portrait. Ink is unaffected by the key light.
                ext = "VRMC_materials_mtoon"
                if ext not in self.doc["extensionsUsed"]:
                    self.doc["extensionsUsed"].append(ext)
                material["name"] = toon
                material["extensions"] = {ext: {
                    "specVersion": "1.0", "shadeColorFactor":
                        [.75,.61,.60] if toon == "Skin" else [.49,.42,.50],
                    "shadingToonyFactor": .30 if toon == "Skin" else .53,
                    "shadingShiftFactor": -.12,
                    "giEqualizationFactor": .65,
                    "parametricRimColorFactor": [.08,.056,.046],
                    "parametricRimFresnelPowerFactor": 4,
                    "outlineWidthMode": "worldCoordinates",
                    "outlineWidthFactor": .0008 if toon == "Skin" else .00066,
                    "outlineColorFactor": [.29,.095,.079] if toon == "Skin" else [.135,.076,.091],
                }}
            self.materials[key] = len(self.doc["materials"])
            self.doc["materials"].append(material)
        return self.materials[key]

    def add(self, name, vertices, triangles, color, bone="hips", colors=None,
            morphs=None, normals=None, unlit=False, uv=None, normal_morphs=None, cloth=None):
        """Attach one indexed surface. Expressions use position and optional normal deltas."""
        v = np.asarray(vertices, dtype=float)
        f = np.asarray(triangles, dtype=int)
        if (v.ndim != 2 or v.shape[1] != 3 or f.ndim != 2 or f.shape[1] != 3
                or not f.size or f.min() < 0 or f.max() >= len(v)):
            raise ValueError(f"Invalid vertices or triangles: {name}")
        joints = np.zeros((len(v), 4), dtype=np.uint8)
        joints[:, 0] = self.joints[bone]
        weights = np.zeros_like(joints)
        weights[:, 0] = 255
        if name == "Sailor collar and neck":
            # Keep the red collar on the torso. Two overlapping rotations
            # bring the top of the throat inside the skull in a tilted pose.
            joints[:,1] = self.joints["neck"]
            joints[:,2] = self.joints["head"]
            weights[:,0] = 255-_fade(v[:,1],1.212,1.251)
            weights[:,2] = _fade(v[:,1],1.24,1.284)
            weights[:,1] = 255-weights[:,0]-weights[:,2]
        elif name in ("left tights", "right tights"):
            # Two separate blends keep the instep inside the shoe and
            # spread knee flexion over the neighbouring stocking rings.
            side = name.split()[0]
            shin, foot = side+"LowerLeg", side+"Foot"
            joints[:,1] = self.joints[shin]
            joints[:,2] = self.joints[foot]
            weights[:,0] = _fade(v[:,1]-self.bones[shin][1],-.054,.064)
            weights[:,2] = 255-_fade(v[:,1]-self.bones[foot][1],.030,.074)
            weights[:,1] = 255-weights[:,0]-weights[:,2]
        elif name == "Knit pullover":
            # Keep the folded hem against the skirt as the torso leans in.
            joints[:,1] = self.joints["hips"]
            weights[:,0] = _fade(v[:,1],.899,1.014)
            weights[:,1] = 255-weights[:,0]
        elif name in ("left sleeve", "right sleeve"):
            # The cuff and the gathered hem travel together. Let the elbow
            # flex over several knit rings, keeping the inner shoulder seated
            # in the pullover while the outside follows the lifted arm.
            forearm = name.split()[0]+"LowerArm"
            elbow = self.bones[forearm]
            shoulder = self.bones[bone]
            inset = (shoulder[0]-v[:,0])*np.sign(shoulder[0])
            joints[:,1] = self.joints[forearm]
            joints[:,2] = self.joints["chest"]
            # Spread the turn over both sides of the elbow. A narrow blend
            # folds the inside of the sleeve through itself at full flexion.
            weights[:,1] = 255-_fade(v[:,1]-elbow[1],-.104,.104)
            weights[:,2] = _fade(v[:,1]-shoulder[1]+.65*inset,-.054,.027)
            weights[:,2] = np.minimum(weights[:,2],255-weights[:,1])
            weights[:,0] = 255-weights[:,1]-weights[:,2]
        elif name == "Skirt folds":
            joints[:,1] = self.joints["Hem"]
            # The forward panels ride over the thighs. Blend continuously
            # across the centre so the returns move with the pleat faces.
            joints[:,2] = self.joints["leftUpperLeg"]
            joints[:,3] = self.joints["rightUpperLeg"]
            drape = 255-_fade(v[:,1],.59,.814)
            follow = np.rint(.74*drape*_fade(v[:,2],-.085,.063)/255)
            weights[:,2] = np.rint(follow*_fade(v[:,0],-.064,.104)/255)
            weights[:,3] = follow-weights[:,2]
            weights[:,1] = drape-follow
            weights[:,0] = 255-drape
        elif bone == "head" and uv is not None and (lock := hair.bundle(name, v)):
            if lock.startswith(("Hair_Back","Hair_Front")):
                joints[:,1] = self.joints["chest"]
                joints[:,2] = self.joints[lock]
                y = v[:,1]
                # Keep the original head/chest split at the neck. Below it,
                # hand the free part to the upper joint, then the tip.
                weights[:,0] = _fade(y,1.084,1.285)
                free = np.minimum(255-weights[:,0], 255-_fade(y,1.084,1.21))
                weights[:,1] = 255-weights[:,0]-free
                if lock.startswith("Hair_Back"):
                    joints[:,3] = self.joints[lock+"_Tip"]
                    weights[:,3] = 255-_fade(y,.935,1.04)
                weights[:,2] = free-weights[:,3]
            else:
                joints[:,1] = self.joints[lock]
                weights[:,1] = _fade(uv[:,1],.12,1.)
                weights[:,0] = 255-weights[:,1]
        normal = _normals(v,f,normals)
        if cloth:
            # Standard glTF shape keys, deliberately outside VRM expressions.
            # Change the lit surface along with the displaced knit and pleats.
            morphs = cloth
            normal_morphs = {key: _normals(v+delta,f,None)-normal for key,delta in cloth.items()}
        attrs = {
            "POSITION": self._store(v, "VEC3", bounds=True),
            "NORMAL": self._store(normal, "VEC3"),
            "JOINTS_0": self._store(joints, "VEC4", component=5121),
            "WEIGHTS_0": self._store(weights, "VEC4", component=5121, normalized=True),
        }
        if uv is not None:
            if uv.shape != (len(v), 2) or not np.all((uv >= 0) & (uv <= 1)):
                raise ValueError(f"Expected one normalized UV pair per vertex: {name}")
            attrs["TEXCOORD_0"] = self._store(np.rint(65535*uv), "VEC2", component=5123, normalized=True)
        if colors is not None:
            rgb = _linear(colors)
            if rgb.shape != v.shape:
                raise ValueError(f"Expected one RGB swatch per vertex: {name}")
            attrs["COLOR_0"] = self._store(rgb, "VEC3")
            color = "#ffffff"
        toon = None
        if bone == "head" and not unlit and colors is not None and name != "Amber L":
            toon = "Skin" if name == "Porcelain" else "Silver"
        primitive = {"attributes": attrs, "material": self._material(color, unlit, toon),
                     "indices": self._store(f.ravel(), "SCALAR", component=5123 if len(v) < 65536 else 5125)}
        mesh = {"name": name, "primitives": [primitive]}
        node = len(self.doc["nodes"])
        if morphs:
            mesh.update(weights=[0] * len(morphs), extras={"targetNames": list(morphs)})
            primitive["targets"] = []
            for i, (cue, delta) in enumerate(morphs.items()):
                if np.shape(delta) != v.shape:
                    raise ValueError(f"Invalid {cue} deltas for {name}")
                target = {"POSITION": self._store(delta, "VEC3", bounds=True)}
                if normal_morphs and cue in normal_morphs:
                    change = normal_morphs[cue]
                    if np.shape(change) != v.shape:
                        raise ValueError(f"Invalid {cue} normal deltas for {name}")
                    target["NORMAL"] = self._store(change, "VEC3")
                primitive["targets"].append(target)
                if cloth:
                    continue
                group = "preset" if cue in ("happy", "blink", "surprised", "relaxed") else "custom"
                entry = self.expressions.setdefault(group, {}).setdefault(cue, {"morphTargetBinds": []})
                entry["morphTargetBinds"].append({"node": node, "index": i, "weight": 1})
        self.doc["scenes"][0]["nodes"].append(node)
        self.doc["nodes"].append({"name": name, "mesh": len(self.doc["meshes"]), "skin": 0})
        self.doc["meshes"].append(mesh)

    def bytes(self):
        """Serialize GLB 2.0 with 4-byte aligned chunks and no external URIs."""
        if not self.doc["meshes"]:
            raise ValueError("Empty avatar")
        doc = dict(self.doc, buffers=[{"byteLength": len(self.data)}])
        metadata = json.dumps(doc, separators=(",", ":"), allow_nan=False).encode()
        metadata += b" " * (-len(metadata) % 4)
        binary = bytes(self.data) + bytes(-len(self.data) % 4)
        return (struct.pack("<4sIII4s", b"glTF", 2, 28 + len(metadata) + len(binary), len(metadata), b"JSON")
                + metadata + struct.pack("<I4s", len(binary), b"BIN\0") + binary)
