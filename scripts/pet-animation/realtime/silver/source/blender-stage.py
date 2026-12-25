"""Build an editable motion reference in background Blender with the VRM add-on."""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector


def to_blender(point):
    x, y, z = point
    return Vector((x, -z, y))


def animate(arm, meshes, frames):
    # The VRM has translation-only rest nodes. Blender points each bone's
    # local Y along its tail, so conjugate by that bone's own rest basis.
    basis = {b.name: b.matrix_local.to_quaternion() for b in arm.data.bones}
    shapes = [k for o in meshes if o.data.shape_keys
              for k in list(o.data.shape_keys.key_blocks)[1:]]
    if set(basis) != set(frames[0]["pose"]) or {k.name for k in shapes} != set(frames[0]["keys"]):
        raise ValueError("The imported armature or shape keys differ from the stage")
    pelvis = arm.pose.bones["hips"]
    origin = pelvis.bone.head_local.copy()
    for i, frame in enumerate(frames):
        pelvis.location = basis["hips"].inverted() @ (to_blender(frame["pose"]["hips"][0]) - origin)
        pelvis.keyframe_insert("location", frame=i)
        for name, (_, (x, y, z, w)) in frame["pose"].items():
            bone = arm.pose.bones[name]
            q = basis[name].inverted() @ Quaternion((w, x, -z, y)) @ basis[name]
            if q.dot(bone.rotation_quaternion) < 0:
                q.negate()
            bone.rotation_mode = "QUATERNION"
            bone.rotation_quaternion = q
            bone.keyframe_insert("rotation_quaternion", frame=i)
        for k in shapes:
            value = frame["keys"][k.name]
            if value < 0:
                k.slider_min = -1
            k.value = value
            k.keyframe_insert("value", frame=i)

    # Check actual evaluated joints, including the tip chains and toe pivots.
    worst = 0
    for i in (0, 1, 17, 36, 68, 91, 128, 165, 223, len(frames)-1):
        bpy.context.scene.frame_set(i)
        for name, (position, _) in frames[i]["pose"].items():
            error = (arm.pose.bones[name].head - to_blender(position)).length
            worst = max(worst, error)
        for key in shapes:
            if abs(key.value - frames[i]["keys"][key.name]) > 1e-5:
                raise ValueError(f"Shape key mismatch at frame {i}: {key.name}")
    print(f"Rig: {len(basis)} bones, {len(shapes)} shape keys, peak joint error {1000*worst:.5f} mm")
    if worst > .0001:
        raise ValueError("The imported bind pose is incompatible with the stage")


def bounds(objects):
    deps = bpy.context.evaluated_depsgraph_get()
    points = [ev.matrix_world @ Vector(p) for o in objects if o.type == "MESH"
              for ev in [o.evaluated_get(deps)] for p in ev.bound_box]
    if not points:
        raise ValueError("The reference has no mesh")
    low = Vector(map(min, zip(*points)))
    high = Vector(map(max, zip(*points)))
    return Vector(((low.x+high.x)/2, (low.y+high.y)/2, low.z)), high.z-low.z


def add_reference(source, meshes):
    layer = bpy.data.collections.new("Tripo | 外形参照")
    bpy.context.scene.collection.children.link(layer)
    if not source:
        return
    # Only accept self-contained binary glTF. Never import over the VRM rig.
    with source.open("rb") as stream:
        magic, version, size, length, kind = struct.unpack("<4sIII4s", stream.read(20))
        if (magic, version, size, kind) != (b"glTF", 2, source.stat().st_size, b"JSON"):
            raise ValueError("Expected a GLB 2.0 file")
        doc = json.loads(stream.read(length))
    if any("uri" in part for key in ("buffers", "images") for part in doc.get(key, [])):
        raise ValueError("Export the reference as a GLB with embedded resources")
    before = set(bpy.context.scene.objects)
    if bpy.ops.import_scene.gltf(filepath=str(source), import_pack_images=True) != {"FINISHED"}:
        raise ValueError("Could not import reference GLB")
    group = set(bpy.context.scene.objects) - before
    center, height = bounds(group)
    base, target = bounds(meshes)
    if height < 1e-6:
        raise ValueError("Reference has zero height")
    root = bpy.data.objects.new("Tripo | 对齐身高和鞋底", None)
    layer.objects.link(root)
    for obj in group:
        for old in list(obj.users_collection):
            old.objects.unlink(obj)
        layer.objects.link(obj)
        if obj.parent not in group:
            obj.parent = root
    root.matrix_world = Matrix.Translation(base) @ Matrix.Scale(target/height, 4) @ Matrix.Translation(-center)
    bpy.context.view_layer.update()
    aligned, result = bounds(group)
    if abs(result-target) > .0001 or (aligned-base).length > .0001:
        raise ValueError("Could not align reference height and ground")
    layer.hide_render = True
    layer.hide_viewport = True
    print(f"Reference: {len(group)} objects, height {result:.4f} m")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("vrm", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--reference", type=Path)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background or bpy.data.filepath:
        raise RuntimeError("Start a fresh background Blender process")
    if args.output.suffix.lower() != ".blend" or args.output.exists():
        raise ValueError("Choose a new .blend filename")

    script = Path(__file__).with_name("sample-motion.cjs")
    clip = json.loads(subprocess.check_output(["node", str(script)]))
    if hashlib.sha256(args.vrm.read_bytes()).hexdigest() != clip["sha256"]:
        raise ValueError("Use the same silver VRM as avatar.js")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    if bpy.ops.import_scene.vrm(filepath=str(args.vrm.resolve())) != {"FINISHED"}:
        raise RuntimeError("Could not import VRM")
    scene = bpy.context.scene
    arm, = [o for o in scene.objects if o.type == "ARMATURE"]
    meshes = [o for o in scene.objects if o.type == "MESH"]
    for obj in meshes:
        mesh = obj.data
        if not mesh.color_attributes and obj.active_material:
            data = mesh.color_attributes.new(name="Studio", type="FLOAT_COLOR", domain="POINT")
            data.data.foreach_set("color", list(obj.active_material.diffuse_color)*len(mesh.vertices))
            mesh.color_attributes.active_color = data
    scene.render.fps = clip["fps"]
    scene.frame_start, scene.frame_end = 1, len(clip["frames"])-1
    for i, name in [(0,"Tripo 对齐"), (1,"挥手"), (91,"倾听"), (211,"右脚承重"),
                    (307,"双脚站稳"), (424,"重心回左"), (491,"右脚提踵"), (615,"落跟")]:
        scene.timeline_markers.new(name, frame=i)
    animate(arm, meshes, clip["frames"])
    scene.frame_set(0)
    add_reference(args.reference.resolve() if args.reference else None, meshes)
    scene.frame_set(1)
    for area in bpy.context.screen.areas:
        if area.type == "VIEW_3D":
            space = area.spaces.active
            space.overlay.show_overlays = False
            space.shading.type = "SOLID"
            space.shading.light = "FLAT"
            space.shading.color_type = "VERTEX"
            space.region_3d.view_distance = 2.16
            space.region_3d.view_location = (0, 0, .77)
            space.region_3d.view_perspective = "ORTHO"
            space.region_3d.view_rotation = (.70710678, .70710678, 0, 0)
    if bpy.ops.wm.save_as_mainfile(filepath=str(args.output.resolve()), compress=True) != {"FINISHED"}:
        raise RuntimeError("Could not save Blender project")


if __name__ == "__main__":
    main()
