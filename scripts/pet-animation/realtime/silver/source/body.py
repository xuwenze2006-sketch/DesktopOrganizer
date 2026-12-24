"""Standing silhouette for the silver companion, in metres, facing +Z."""
from math import cos, sin, tau

from uniform import sleeve, sweater


BONES = {
    "hips": (.009, .694, 0), "spine": (.005, .822, 0), "chest": (0, .937, 0),
    "neck": (0, 1.076, 0), "head": (0, 1.15, 0),
}
for side, s in (("left", 1), ("right", -1)):
    # Weight over the left foot, right knee forward and right toe turned out.
    BONES.update({
        side + "UpperArm": (.118*s, 1.024, 0),
        side + "LowerArm": (.157*s, .878, .006),
        side + "Hand": (.184*s+.008, .711-.007*s, .044 if s>0 else .053),
        side + "UpperLeg": (.009+.073*s, .696, 0),
        side + "LowerLeg": (.047, .378, .019) if s>0 else (-.043, .367, .032),
        side + "Foot": (.034, .078, .009) if s>0 else (-.122, .078, -.041),
    })


def _tone(color, amount):
    return "#" + "".join(f"{min(255, round(int(color[i:i+2], 16) * amount)):02x}"
                         for i in (1, 3, 5))


def _surface(add, name, bone, rings, reverse=False):
    """Join ordered closed sections. Each sample contains a point and a colour."""
    n = len(rings[0])
    points = [point for ring in rings for point, _ in ring]
    colors = [color for ring in rings for _, color in ring]
    faces = []
    for j in range(len(rings)-1):
        for i in range(n):
            a, b = j*n + i, j*n + (i+1) % n
            faces.extend(((a, b, a+n), (b, b+n, a+n)))
    # Independent rims preserve the silhouette when viewed from above or below.
    for ring, sign in ((rings[0], -1), (rings[-1], 1)):
        start = len(points)
        points.extend(point for point, _ in ring)
        center = tuple(sum(axis) / n for axis in zip(*points[start:]))
        points.append(center)
        colors.extend([_tone(ring[0][1], .83)]*(n+1))
        for i in range(n):
            faces.append((start+n, start+i, start+(i+sign) % n))
    if reverse:
        faces = [(a, c, b) for a, b, c in faces]
    add(name, points, faces, colors[0], bone=bone, colors=colors)


def _sections(add, name, bone, rows, count=20, angle=0):
    """Bottom-to-top elliptical sections: y, centre x/z, radii x/z, colour."""
    ca, sa = cos(angle), sin(angle)
    rings = []
    for y, cx, cz, rx, rz, color in rows:
        ring = []
        for i in range(count):
            t = tau*i/count
            x, z = rx*sin(t), rz*cos(t)
            point = (cx + x*ca + z*sa, y, cz + z*ca - x*sa)
            shade = .944 + .056*cos(t)
            ring.append((point, _tone(color, shade)))
        rings.append(ring)
    _surface(add, name, bone, rings)


def _skirt(add):
    pleats = []
    for y, w, d, shade in ((.503, .174, .108, .74), (.506, .180, .112, .87),
                           (.520, .179, .112, .98), (.670, .153, .100, 1.0),
                           (.743, .134, .094, .93), (.767, .127, .086, .70),
                           (.783, .124, .081, .60)):
        row = []
        for i in range(20):
            for f, depth, color in ((0, .968, "#75313e"), (.11, .975, "#943b45"),
                                    (.70, 1, "#b34c53"), (.88, 1.015, "#bd595e"),
                                    (.92, 1.012, "#ab4751"), (.97, .965, "#712d39")):
                a = tau*(i+f+.5)/20
                point = (.008+w*depth*sin(a), y-.005*sin(a), (.009 if y<.68 else .001) + d*.92*depth*cos(a))
                row.append((point, _tone(color, shade)))
        pleats.append(row)
    _surface(add, "Skirt folds", "hips", pleats)


def _arm(add, side, s):
    wrist = BONES[side+"Hand"]
    sleeve(add, side, s, wrist)
    wx, wy, z = wrist

    def hand(part, rows, count):
        # Keep the palm, fingertips and sleeve opening on one wrist axis.
        _sections(add, side+part, side+"Hand",
                  [(wy+y, wx+(x+.063*y)*s, z+dz-.04*y, w, d, color)
                   for y, x, dz, w, d, color in rows], count)

    hand(" palm", [
        (-.064, .003, .004, .008, .017, "#f3b49d"),
        (-.056, .005, .005, .015, .024, "#ffd6bf"),
        (-.036, .004, .002, .017, .026, "#ffdac6"),
        (-.011, 0, 0, .015, .018, "#f8c1aa"),
        (.011, 0, 0, .018, .019, "#d99082"),
    ], 14)
    for j, tip in enumerate((-.094,-.101,-.104,-.098)):
        dz = (j-1.5)*.011
        hand(f" finger {j}", [
            (tip, -.01, .005+dz, .002, .002, "#d08f83"),
            (tip+.004, -.008, .005+dz, .005, .005, "#fac0ab"),
            (-.076, .004, .005+dz, .006, .006, "#ffd2bd"),
            (-.056, .007, .005+dz, .006, .006, "#ffd2bd"),
            (-.043, .005, .004+dz, .006, .006, "#fbc3ac"),
        ], 8)
    hand(" thumb", [
        (-.073, -.015, .032, .002, .003, "#da9183"),
        (-.069, -.015, .032, .006, .007, "#ffd1bb"),
        (-.048, -.011, .026, .009, .009, "#ffceb7"),
        (-.028, -.003, .014, .009, .009, "#ffc2aa"),
    ], 10)


def _leg(add, side, s):
    ax, ay, az = BONES[side+"Foot"]
    kx, ky, kz = BONES[side+"LowerLeg"]
    tx, ty, tz = BONES[side+"UpperLeg"]
    rows = []
    for f, radius, color in ((-.11,.027,"#baa099"), (0,.029,"#e2ccc6"),
                             (.12,.029,"#f5efee"), (.33,.035,"#fff8f6"),
                             (.53,.043,"#fff6f3"), (.64,.044,"#fff7f4"),
                             (.75,.042,"#fff7f4"), (.88,.038,"#fff5f1"),
                             (.97,.039,"#fcf0ec"), (1,.040,"#f6e7e5")):
        t = max(f, 0)
        fz = az+(kz-az)*t-.013*sin(t*tau/2)
        rows.append((ay+(ky-ay)*f, ax+(kx-ax)*t, fz, radius, radius*1.04, color))
    for f, radius, color in ((.05,.041,"#fff4f1"), (.13,.043,"#fff6f2"),
                             (.24,.048,"#f8eaea"), (.34,.053,"#e2c8c6"),
                             (.45,.056,"#c2a6a6"), (.75,.060,"#ac8d90")):
        rows.append((ky+(ty-ky)*f, kx+(tx-kx)*f, kz+(tz-kz)*f, radius, radius*1.09, color))
    _sections(add, side+" tights", side+"UpperLeg", rows)

    # A low vamp, rounded sole and one narrow strap describe each Mary Jane.
    angle = .11 if s>0 else -.36
    rows = []
    for y, f, w, d, c in ((0,.032,.039,.071,"#301f25"),(.005,.032,.045,.077,"#2e2128"),
                          (.014,.032,.046,.078,"#342831"),(.018,.032,.046,.078,"#251d24"),
                          (.021,.032,.046,.078,"#5a4243"),(.036,.031,.046,.076,"#634849"),
                          (.047,.028,.044,.072,"#61494a"),(.054,.022,.041,.063,"#554144"),
                          (.056,.013,.038,.053,"#46373b"),(.064,0,.034,.039,"#382930"),
                          (.076,-.005,.034,.035,"#50383c"),(.078,-.005,.030,.033,"#312327")):
        rows.append((y, ax+sin(angle)*f, az+cos(angle)*f, w, d, c))
    _sections(add, side+" shoe", side+"Foot", rows, 24, angle)
    _sections(add, side+" strap", side+"Foot", [
        (y, ax, az, r, r, c) for y,r,c in ((.078,.033,"#3b282b"),(.080,.035,"#483337"),
                                            (.092,.035,"#694d4a"),(.094,.032,"#372630"))
    ])
    _sections(add, side+" clasp", side+"Foot", [
        (y, ax+.029*s, az+.019, r, r, c) for y,r,c in
        ((.079,.003,"#8b5633"),(.085,.007,"#dfa14d"),(.090,.006,"#ffda87"),(.093,.002,"#c38543"))
    ], 10)


def build(add):
    sweater(add)
    _skirt(add)
    for side, s in (("left", 1), ("right", -1)):
        _arm(add, side, s)
        _leg(add, side, s)
