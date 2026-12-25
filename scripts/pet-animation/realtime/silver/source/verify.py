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
    neck = joints.index(bones["neck"]["node"])

    names = [doc["nodes"][node]["name"] for node in joints]
    extras = set(names)-set(bones)
    assert len(extras) == 21 and "Hem" in extras
    used = set()
    binds = doc["accessors"][doc["skins"][0]["inverseBindMatrices"]]
    offset = doc["bufferViews"][binds["bufferView"]]["byteOffset"]
    inverse = np.frombuffer(data, "<f4", 16*len(joints), offset).reshape(-1,16)
    for i,node in enumerate(joints):
        p = next((j for j in joints if node in doc["nodes"][j].get("children",[])), None)
        base = -inverse[joints.index(p),12:15] if p is not None else 0
        assert np.allclose(-inverse[i,12:15], base+np.array(doc["nodes"][node]["translation"]), atol=1e-6)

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
        used.update(names[i] for i in np.unique(bone[weights > 0]))
        if mesh["name"] == "Sailor collar and neck":
            # The collar remains rigid. The middle rings bend with the
            # neck and the uppermost rings must stay inside the moving jaw.
            acc = doc["accessors"][attrs["POSITION"]]
            view = doc["bufferViews"][acc["bufferView"]]
            y = np.frombuffer(data, "<f4", 3*acc["count"], view["byteOffset"]).reshape(-1,3)[:,1]
            assert np.all(bone[:,:3] == [chest, neck, head])
            assert np.all(weights[y < 1.212,0] == 255)
            assert np.all(weights[y > 1.284,2] == 255)
            assert weights[:,1].max() > 200
            assert np.any((weights[:,:3] > 0).all(axis=1))
        elif mesh["name"] in ("left tights", "right tights"):
            side = mesh["name"].split()[0]
            assert np.all(bone[:,:3] == [names.index(side+part) for part in ("UpperLeg","LowerLeg","Foot")])
            assert np.all(weights[:12*48,2] == 255)
            assert np.any(weights[:,0] == 255) and np.any(weights[:,1] == 255)
            for j in (0,1):
                assert np.any((weights[:,j] > 0) & (weights[:,j+1] > 0))
            assert not np.any((weights[:,0] > 0) & (weights[:,2] > 0))
            assert abs(inverse[names.index(side+"Toes"),13]) < 1e-6
        elif mesh["name"] == "Knit pullover":
            assert np.all(bone[:,:2] == [chest, joints.index(bones["hips"]["node"])])
            assert np.any(weights[:,1] == 255) and np.any(weights[:,0] == 255)
            assert np.any((weights[:,0] > 0) & (weights[:,1] > 0))
        elif mesh["name"] in {"left sleeve", "right sleeve"}:
            side = mesh["name"].split()[0]
            upper, lower = (joints.index(bones[side+name]["node"]) for name in ("UpperArm","LowerArm"))
            assert np.all(bone[:,:3] == [upper, lower, chest])
            assert np.any((weights[:,0] > 0) & (weights[:,1] > 0))
            assert np.any((weights[:,0] > 0) & (weights[:,2] > 0))
            acc = doc["accessors"][attrs["POSITION"]]
            offset = doc["bufferViews"][acc["bufferView"]]["byteOffset"]
            y = np.frombuffer(data, "<f4", 3*acc["count"], offset).reshape(-1,3)[:,1]
            assert np.all(weights[y < y.min()+.058,1] == 255)
        elif mesh["name"] == "Skirt folds":
            assert np.all(bone == [names.index(k) for k in ("hips","Hem","leftUpperLeg","rightUpperLeg")])
            assert weights[:,1].max() == 255 and weights[:,1].min() == 0
            assert np.all(weights[:,2:].max(axis=0) > 145)
            assert np.any((weights[:,2:] > 0).all(axis=1))
        elif mesh["name"].startswith(("Back fall","Sidelock")) or mesh["name"] in FRINGE | {
                "Crown tuft","Cheek curl","Temple","Framing lock","Flyaway","Silk wisp"}:
            assert np.all(bone[:,0] == head)
            assert weights[0,2:].sum() == 0
            if bone[0,1] == chest:
                assert np.all(bone[:,1] == chest)
                base = names[bone[0,2]]
                assert base.startswith(("Hair_Back","Hair_Front"))
                if base.startswith("Hair_Back"):
                    assert names[bone[0,3]] == base+"_Tip" and weights[-1,3] == 255
                else:
                    assert weights[-1,2] >= 250
            else:
                assert names[bone[0,1]].startswith("Hair_")
                assert weights[0,0] == 255 and weights[-1,1] == 255
        elif mesh["name"] in {"Porcelain","Honey iris","Amber L"}:
            assert np.all(bone[:,0] == head) and np.all(weights[:,0] == 255)
    assert extras <= used


def check_outfit(parts, read):
    """Measure the rest mesh, independently of the authoring control points."""
    def surface(name):
        mesh = parts[name]["primitives"][0]
        attrs = mesh["attributes"]
        points = read(attrs["POSITION"], "<f4", 3)
        colors = read(attrs["COLOR_0"], "<f4", 3)
        assert np.isfinite(points).all() and np.isfinite(colors).all(), name
        assert len(points) == len(colors) and np.all((colors >= 0) & (colors <= 1)), name
        return points, colors

    def height(name):
        y = surface(name)[0][:,1]
        return y.min(), y.max()

    def check_closed(name):
        """Check winding, end caps and overlaps of coincident rim indices."""
        mesh = parts[name]["primitives"][0]
        points = surface(name)[0]
        # VRM export uses unsigned short indices for these small components.
        assert len(points) < 65536
        faces = read(mesh["indices"],"<u2",1).reshape(-1,3)
        a,b,c = points[faces].transpose(1,0,2)
        cross = np.cross(b-a,c-a)
        assert np.all(np.linalg.norm(cross,axis=1) > 1e-12), name
        assert np.sum(a*cross) > 0, name
        # The sharp end caps duplicate points, so weld by position first.
        _, ids = np.unique(points,axis=0,return_inverse=True)
        triangles = ids.ravel()[faces]
        edges = np.stack([triangles,np.roll(triangles,-1,axis=1)],axis=-1).reshape(-1,2)
        forward = edges[:,0]*len(points)+edges[:,1]
        backward = edges[:,1]*len(points)+edges[:,0]
        assert len(np.unique(forward)) == len(forward), name
        assert np.array_equal(np.sort(forward),np.sort(backward)), name

    def gap(a,b):
        p,q = surface(a)[0],surface(b)[0]
        return np.linalg.norm(p[:,None]-q,axis=2).min()

    chin, skull = height("Porcelain")
    crown = height("Hair crown")[1]
    # Measure what is visible in the standing concept. Exclude the loose tuft.
    assert chin < skull < crown < height("Crown tuft")[1]
    assert 6.02 < crown/(crown-chin) < 6.2
    assert .12 < np.ptp(surface("Porcelain")[0][:,0])/crown < .132
    assert .52 < height("Back fall 0")[0]/crown < .56
    hem, shoulders = height("Knit pullover")
    collar, throat = height("Sailor collar and neck")
    skirt, waist = height("Skirt folds")
    assert .365 < skirt/crown < .38 and .57 < hem/crown < .58
    assert .012 < waist-hem < .035
    check_closed("Skirt folds")
    folds = surface("Skirt folds")[0]
    assert np.ptp(folds[folds[:,1] < skirt+.025,0]) > .32
    assert np.ptp(folds[folds[:,1] > hem,0]) < .28
    knit = surface("Knit pullover")[0]
    def depth(points, y):
        return np.ptp(points[np.abs(points[:,1]-y)<.012,2])
    assert depth(knit,1.09) > depth(knit,.98)+.025
    assert depth(folds,.59) > .24 and depth(folds,.74) > .19
    assert collar < shoulders < chin < throat
    neck = surface("Sailor collar and neck")[0]
    throat_band = neck[(neck[:,1] > 1.24) & (neck[:,1] < 1.254)]
    assert .048 < np.ptp(throat_band[:,0]) < .056
    # The supporting hip and the opposite shoulder are raised.
    assert .008 < height("right sleeve")[1]-height("left sleeve")[1] < .025
    assert .008 < folds[folds[:,0] > .1,1].max()-folds[folds[:,0] < -.08,1].max() < .025
    knot, top = height("Ribbon knot")
    knot_x = surface("Ribbon knot")[0][:,0].mean()
    assert knot < top < chin and top < shoulders
    assert .745 < (knot+top)/(2*crown) < .765
    assert gap("Ribbon knot","Knit pullover") < .005
    for part, sign in (("left",1), ("right",-1)):
        sleeve, shoulder = height(part+" sleeve")
        cuff, seam = height(part+" cuff")
        palm, wrist = height(part+" palm")
        fingers = [f"{part} finger {i}" for i in range(4)]
        for piece in fingers+[part+" "+key for key in
                              ("palm","thumb","tights","shoe","vamp","strap","clasp","pin")]:
            check_closed(piece)
        tips = [height(f)[0] for f in fingers]
        assert tips[0] > tips[1] > tips[2] < tips[3] < height(part+" thumb")[0]
        assert all(height(f)[1] > palm for f in fingers+[part+" thumb"])
        # Keep the stocking visible between the toe and the strap. Both
        # fittings must be close to their mounts, on the outside of the foot.
        sole = surface(part+" shoe")[0]
        contact = sole[sole[:,1] < 1e-5]
        assert abs(sole[:,1].min()) < 1e-6 and len(contact)
        assert np.ptp(contact[:,2]) > .09 and np.ptp(contact[:,0]) > .05
        # The instep strap crosses above the front opening, even when tilted.
        vamp = surface(part+" vamp")[0]
        assert height(part+" strap")[1] > vamp[vamp[:,2] > vamp[:,2].max()-.04,1].max()+.012
        assert sign*(surface(part+" clasp")[0][:,0].mean()-sole[:,0].mean()) > .02
        assert gap(part+" clasp",part+" strap") < .001
        assert gap(part+" pin",part+" clasp") < .001
        tip = min(tips)
        assert skirt < tip < palm < cuff < wrist < sleeve < seam < shoulder < chin
        assert .443 < tip/crown < .467 and abs(shoulders-shoulder) < .04
        assert height(part+" tights")[1] > skirt
        shin = surface(part+" tights")[0]
        rings = shin[:60*48].reshape(60,48,3)
        width = np.ptp(rings[:,:,0],axis=1)
        ankle,calf,knee,lower_thigh = width[[16,28,40,50]]
        assert .055 < ankle < .060 and .083 < knee < .091
        assert .102 < calf < .111 and .107 < lower_thigh < .116
        assert .114 < np.ptp(rings[28,:,2]) < .125
        thigh = shin[(shin[:,1] > skirt+.01) & (shin[:,1] < hem)]
        assert thigh[:,2].max() < .084 and thigh[:,2].min() > -.08
        for piece in ("Bow loop ", "Ribbon "):
            points = surface(piece+str(sign))[0]
            # Measure from the shifted knot, allowing a small overlap
            # at the centre where the fabric tucks under the knot.
            offset = (points[:,0]-knot_x)*sign
            assert offset.min() > -.0005 and offset.mean() > .015
            assert points[:,1].min() < knot < points[:,1].max()
            assert points[:,2].min() > .055
        # Contrasting yarn runs down the front and sides, including the cuffs.
        for name in (part+" sleeve",part+" cuff","Knit pullover"):
            _, rgb = surface(name)
            red = rgb[:,0]-rgb[:,1] > .26
            assert .015 < red.mean() < .5, name


def check_details(doc, data):
    def read(index, dtype, width):
        acc = doc["accessors"][index]
        view = doc["bufferViews"][acc["bufferView"]]
        return np.frombuffer(data, dtype, width*acc["count"], view["byteOffset"]).reshape(-1,width)

    def posed(mesh, cue):
        surface = mesh["primitives"][0]
        pos = read(surface["attributes"]["POSITION"], "<f4", 3)
        if not cue:
            return pos
        i = mesh["extras"]["targetNames"].index(cue)
        return pos+read(surface["targets"][i]["POSITION"], "<f4", 3)

    # Garment keys must stay independent of facial expressions. Check the
    # actual displacements, cuff seating, and normals used by the GPU.
    cloth = {
        "left sleeve": ["clothBendLeft"], "right sleeve": ["clothBendRight"],
        "Knit pullover": ["clothReach","clothLean"], "Skirt folds": ["clothSweep","clothDrape"]
    }
    for mesh in doc["meshes"]:
        name = mesh["name"]
        if name not in cloth:
            continue
        surface = mesh["primitives"][0]
        attrs = surface["attributes"]
        base = read(attrs["POSITION"],"<f4",3)
        normals = read(attrs["NORMAL"],"<f4",3)
        assert mesh["extras"]["targetNames"] == cloth[name]
        assert len(surface["targets"]) == len(cloth[name])
        for cue,target in zip(cloth[name],surface["targets"]):
            delta = read(target["POSITION"],"<f4",3)
            tilt = read(target["NORMAL"],"<f4",3)
            assert .004 < np.linalg.norm(delta,axis=1).max() < .027, cue
            assert np.allclose(np.linalg.norm(normals+tilt,axis=1),1,atol=1e-5), cue
            assert np.linalg.norm(tilt,axis=1).max() > .01, cue
            if name.endswith(" sleeve"):
                assert not delta[:72].any(), "Sleeve separates from cuff"
            elif name == "Skirt folds":
                assert not delta[base[:,1]>.83].any(), "Skirt waistband moves"
            else:
                assert not delta[base[:,1]>1.165].any(), "Neckline moves"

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
            if mesh["name"] in FRINGE or mesh["name"].startswith(("Back fall", "Sidelock")):
                # The final ring of each lock must taper below 0.3 mm.
                tip = pos[coord[:,1] == 65535]
                assert np.ptp(tip, axis=0).max() < .0003, mesh["name"]
            # Both sides of the wrap must meet, with increasing root-to-tip V.
            start, end = coord[:,0] == 0, coord[:,0] == 65535
            assert np.allclose(pos[start],pos[end],atol=1e-7,rtol=0)
            assert np.array_equal(coord[start,1],coord[end,1])
            v = coord[start,1].astype(int)
            assert v[0] == 0 and v[-1] == 65535 and np.all(np.diff(v)>0)
        if mesh["name"] == "Upper lashes":
            # The wing should turn gradually, with both strokes tapering
            # to a single point even when the lid closes.
            columns = len(np.unique(posed(mesh,"")[:,0]))
            side = np.sign(posed(mesh,"")[0,0])
            strokes = [m for m in doc["meshes"] if m["name"] in {"Lash tip","Lash flick"}
                       and posed(m,"")[0,0]*side > 0]
            assert sorted(m["name"] for m in strokes) == ["Lash flick"]+["Lash tip"]*3
            for cue in ("","happy","blink","surprised","puzzled"):
                rows = posed(mesh,cue).reshape(-1,columns,3)
                width = np.ptp(rows[:,:,1],axis=0)
                assert width[[0,-1]].max() < 1e-6 and np.all(width[1:-1] > 0)
                assert np.all(np.diff(width[width.argmax():]) < 0), cue
                x,y = rows[:,columns//2:,:2].mean(axis=0).T
                angle = np.arctan2(np.diff(y),np.abs(np.diff(x)))
                assert np.max(np.abs(np.diff(angle))) < np.deg2rad(7), cue
                # The first cross-section must sit inside the moving lid
                # and the last one must converge to a single fine tip.
                along = np.abs(rows[0,:,0])
                for stroke in strokes:
                    points = posed(stroke,cue)
                    xx = np.abs(points[:,0])
                    root = points[xx == xx[0],1]
                    bottom,top = (np.interp(xx[0],along,y) for y in rows[[0,-1],:,1])
                    assert bottom < root.min() and root.max() < top, (cue,stroke["name"])
                    assert np.ptp(points[xx == xx[-1]],axis=0).max() < 1e-6, (cue,stroke["name"])
        if mesh["name"] == "Outer corner":
            # No sliver of white below the ink, even with the eye wide open.
            side = np.sign(posed(mesh,"")[0,0])
            eye = {m["name"]:m for m in doc["meshes"] if m["name"] in {"Sclera","Upper lashes"}
                   and posed(m,"")[0,0]*side > 0}
            def grid_rows(part, cue):
                points = posed(part,cue)
                return points.reshape(-1,len(np.unique(points[:,0])),3)

            for cue in ("","surprised","puzzled"):
                rim = grid_rows(mesh,cue)
                white = grid_rows(eye["Sclera"],cue)
                liner = grid_rows(eye["Upper lashes"],cue)
                x = np.abs(rim[0,:,0])
                sx = np.abs(white[0,:,0])
                assert np.all(rim[-1,:,1] >= rim[0,:,1]-1e-6), (side,cue)
                mask = sx >= x[0]
                edge = np.interp(sx[mask],x,rim[0,:,1])
                assert np.all(white[0,mask,1] >= edge-1e-5), (side,cue)
                # The corner and the white together must reach the liner.
                samples = np.linspace(x[0],sx[-1],128)
                cover = np.maximum(np.interp(samples,x,rim[-1,:,1]),
                                   np.interp(samples,sx,white[-1,:,1]))
                assert np.all(cover >= np.interp(samples,np.abs(liner[0,:,0]),liner[0,:,1])), (side,cue)
        if mesh["name"] in {"Honey iris","Sclera"}:
            # The painted lid shadow must extend over both eye surfaces.
            rgb = read(attrs["COLOR_0"], "<f4", 3)
            y = posed(mesh, "")[:,1]
            low, high = np.quantile(y, [.25,.75])
            assert np.isfinite(rgb).all() and rgb[y <= low].mean() > rgb[y >= high].mean()
        if mesh["name"] in {"Honey iris","Sclera","Catchlight","Lid light","Outer corner",
                            "Lash flick","Lower lash tip"}:
            pos = posed(mesh, "")
            for cue in ("happy","blink"):
                closed = posed(mesh, cue)
                # Each vertical column collapses to one point when lids meet.
                columns = len(np.unique(pos[:,0]))
                span = np.ptp(closed.reshape(-1,columns,3),axis=0).max()
                assert span < 1e-6, (mesh['name'],cue,span)
    assert FRINGE | {"Crown tuft","Cheek curl","Hair crown"} <= locks

    parts = {m["name"]:m for m in doc["meshes"]}
    check_outfit(parts, read)
    # Catchlights shrink around the same centre as their respective iris.
    irises = [m for m in doc["meshes"] if m["name"] == "Honey iris"]
    for iris in irises:
        x = posed(iris, "")[:,0]
        centre = (x.min()+x.max())/2
        scale = np.ptp(posed(iris, "surprised")[:,0])/np.ptp(x)
        assert 0 < scale < 1
        glints = [m for m in doc["meshes"] if m["name"] == "Catchlight"
                  and np.mean(posed(m, "")[:,0])*centre > 0]
        assert glints
        for cue, sign in (("glanceLeft",1),("glanceRight",-1)):
            offset = posed(iris, cue)[:,0] - x
            assert np.all((offset*sign > .003) & (offset*sign < .005))
            for glint in glints:
                delta = posed(glint, cue)[:,0] - posed(glint, "")[:,0]
                assert np.allclose(delta, offset.mean(), atol=1e-7, rtol=0)
        for cue, sign in (("glanceUp",1),("glanceDown",-1)):
            for mesh in [iris,*glints]:
                delta = (posed(mesh, cue)-posed(mesh, "")) * sign
                assert np.all(delta[:,0] == 0)
                # Lower reflections may hit the lid before the iris centre.
                assert delta[:,1].min() >= -1e-7
                assert (.0029 if mesh is iris else .0014) < delta[:,1].max() < .0031
        for glint in glints:
            rest = posed(glint, "")[:,0]
            expanded = posed(glint, "surprised")[:,0]
            assert np.allclose(expanded-centre, (rest-centre)*scale, atol=1e-7, rtol=0)
    for cue in ("","happy","blink","surprised","puzzled"):
        mouth = posed(parts["Smile"], cue)
        gloss = posed(parts["Lower lip"], cue)
        # The glint must sit just below the lip at the same horizontal
        # position, even when the corners have different heights.
        x, columns = np.unique(mouth[:,0], return_inverse=True)
        bottom = np.full(len(x), np.inf)
        np.minimum.at(bottom, columns.reshape(-1), mouth[:,1])
        gap = np.interp(gloss[:,0], x, bottom)-gloss[:,1]
        assert np.all((gap > .00071) & (gap < .00284)), (cue, gap.min(), gap.max())
    for name in ("Smile","Lip line","Lower lip"):
        assert np.array_equal(posed(parts[name], ""), posed(parts[name], "blink"))
    skin = parts["Porcelain"]
    neutral = posed(skin, "")
    # Each pair of neighbouring skin rings is joined by two triangles
    # per quad. Lifting the jaw must not fold them back over each other.
    indices = skin["primitives"][0]["indices"]
    dtype = {5123:"<u2",5125:"<u4"}[doc["accessors"][indices]["componentType"]]
    triangles = read(indices,dtype,1).reshape(-1,3)
    for cue in ("","happy","puzzled","surprised"):
        face = posed(skin,cue)
        # In the lowest 2 mm the chin must roll under the jaw, with
        # enough depth in profile and a narrow, rounded front silhouette.
        tip = face[face[:,1] < face[:,1].min()+.002]
        assert .012 < np.ptp(tip[:,0]) < .02, cue
        assert .008 < np.ptp(tip[:,2]) < .015, cue
        a,b,c = face[triangles].transpose(1,0,2)
        first,second = np.split(np.cross(b-a,c-a),2)
        assert np.all((first*second).sum(axis=1) > 0), cue
    for cue in ("happy","puzzled","surprised"):
        change = posed(skin,cue)-neutral
        assert np.max(np.abs(change[:,2])) > .0005
        assert not np.any(change[neutral[:,2] < 0]), "Back of the head must stay fixed"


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
    assert set(expressions) == {"blink", "happy", "puzzled", "surprised", "openHand",
                                "glanceLeft", "glanceRight", "glanceUp", "glanceDown"}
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
        if cue.startswith("glance"):
            assert affected.count("Honey iris") == 2 and affected.count("Catchlight") >= 2
            assert set(affected) == {"Honey iris", "Catchlight"}
            continue
        if cue == "openHand":
            assert sorted(affected) == [f"right finger {i}" for i in range(4)] + ["right thumb"]
            continue
        assert affected.count("Honey iris") == affected.count("Upper lashes") == 2
        assert {"Smile","Lip line","Lower lip"} <= set(affected)
        assert affected.count("Lid light") == affected.count("Outer corner") == 2
        if cue != "blink":
            assert "Porcelain" in affected
    print(f"VRM 1.0: {len(meshes)} meshes, {len(expressions)} expression bindings plus neutral")


if __name__ == "__main__":
    package = Path(__file__).resolve().parents[1] / "avatar.js"
    payload = package.read_text(encoding="ascii").split('avatarGzip:"', 1)[1].split('"', 1)[0]
    model = gzip.decompress(base64.b64decode(payload, validate=True))
    check(model)
    assert generate() == model, "The installed geometry differs from this local build"
    print("Packaged model matches the local generator byte for byte.")
