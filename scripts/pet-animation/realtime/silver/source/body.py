"""Proportion study for the silver companion, in metres, facing +Z.

The simple standing proxy lets the portrait be judged with its collar and
overall silhouette. Meshes are attached rigidly for this first study.
"""
from math import cos, sin, tau


BONES = {
    "hips": (0, .659, 0), "spine": (0, .751, 0), "chest": (0, .902, 0),
    "neck": (0, 1.076, 0), "head": (0, 1.15, 0),
}
for side, s in (("left", 1), ("right", -1)):
    BONES.update({
        side + "UpperArm": (.122*s, 1.035, .002),
        side + "LowerArm": (.164*s, .854, .005),
        side + "Hand": (.184*s, .657, .058 if s > 0 else .039),
        side + "UpperLeg": (.068*s, .656, 0),
        side + "LowerLeg": (.048*s, .318, .021 if s > 0 else .008),
        side + "Foot": (.043 if s > 0 else -.129, .078, .012 if s > 0 else -.027),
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


def _sections(add, name, bone, rows, count=20, angle=0, pinstripes=False):
    """Bottom-to-top elliptical sections: y, centre x/z, radii x/z, colour."""
    samples = [(i, False) for i in range(count)]
    if pinstripes:
        samples = [(i + phase, is_red) for i in range(count)
                   for phase, is_red in ((-.04, False), (-.013, True),
                                         (.013, True), (.04, False), (.5, False))]
    ca, sa = cos(angle), sin(angle)
    rings = []
    for y, cx, cz, rx, rz, color in rows:
        ring = []
        for i, stripe in samples:
            t = tau*i/count
            x, z = rx*sin(t), rz*cos(t)
            point = (cx + x*ca + z*sa, y, cz + z*ca - x*sa)
            shade = .944 + .056*cos(t)
            ring.append((point, _tone("#da998a" if stripe else color, shade)))
        rings.append(ring)
    _surface(add, name, bone, rings)


def _uniform(add):
    ivory = "#fff4e9"
    _sections(add, "Knit pullover", "chest", [
        (.699, 0, 0, .141, .093, "#ccaca4"),
        (.703, 0, 0, .145, .096, "#eedacf"),
        (.710, 0, 0, .145, .096, ivory),
        (.738, 0, 0, .137, .091, "#f2ddd3"),
        (.742, 0, 0, .134, .089, "#cfaca0"),
        (.747, 0, 0, .142, .094, "#e7cfc4"),
        (.758, 0, 0, .149, .097, "#fff0e6"),
        (.779, 0, 0, .145, .095, ivory),
        (.817, 0, 0, .131, .086, ivory),
        (.879, 0, 0, .121, .083, ivory),
        (.946, 0, .004, .130, .094, "#fae8de"),
        (.977, 0, .005, .135, .092, ivory),
        (1.000, 0, .003, .139, .081, "#ffede0"),
        (1.028, 0, .002, .140, .066, "#e2c7be"),
        (1.047, 0, .001, .134, .057, ivory),
        (1.056, 0, .000, .117, .049, "#eed4c6"),
        (1.064, 0, .000, .084, .043, "#e1c1b7"),
        (1.071, 0, .000, .041, .030, "#e1c1b7"),
    ], count=16, pinstripes=True)

    # V-shaped front of the sailor collar flattens towards the shoulders.
    rings = []
    for f, color in ((1.04, "#77343a"), (1.01, "#90383f"), (.99, "#9c4247"), (.925, "#b65354"),
                     (.915, ivory), (.83, ivory), (.82, "#a44649"),
                     (.755, "#b45352"), (.745, ivory), (.665, ivory),
                     (.655, "#b85857"), (.30, "#bd5959"), (.06, "#a64449"),
                     (0, "#84363c"), (-.01, "#e8ad99")):
        ring = []
        for i in range(64):
            t = tau*i/64
            front = max(cos(t), 0)
            tip = (1-abs(sin(t))) * front
            x = (.059+.072*f)*sin(t)
            y = 1.092 - .033*f - (.068-.011*f)*tip - .009*max(-cos(t), 0)
            z = (.053+.017*f)*cos(t) + .021*front**3 - .004*max(-cos(t), 0)
            if f > 1.03:
                y -= .013
                x *= .96
                z *= .98
            ring.append(((x, y, z), _tone(color, .95 + .05*front)))
        rings.append(ring)
    for y, radius, color in ((1.102, .042, "#ffd8c7"), (1.128, .040, "#eab09f"),
                             (1.153, .042, "#d9998e"), (1.182, .045, "#eda18c")):
        rings.append([((radius*sin(tau*i/64), y, radius*cos(tau*i/64)), color)
                      for i in range(64)])
    _surface(add, "Sailor collar and neck", "neck", rings)

    for s in (-1, 1):
        # Each bow loop flares from the compressed knot, with a soft rolled edge.
        loops = []
        for x, h, d, color in ((.005, .009, .005, "#76303b"), (.016, .016, .010, "#a24348"),
                               (.037, .024, .014, "#bf5659"), (.058, .030, .013, "#ca6263"),
                               (.068, .030, .011, "#ac444d"), (.071, .028, .008, "#8c363f"),
                               (.072, .022, .003, "#662836")):
            ring = []
            for i in range(20):
                a = tau*i/20
                y = .969 + .03*x + h*sin(a)
                z = .116 - 1.7*x*x + d*(cos(a) - .18*cos(4*a))
                ring.append(((s*x, y, z), _tone(color, .94+.09*sin(a))))
            loops.append(ring)
        _surface(add, f"Bow loop {s}", "chest", loops, reverse=s>0)
        _sections(add, f"Ribbon {s}", "chest", [
            (.883, .046*s, .091, .018, .003, "#7d3039"),
            (.887, .046*s, .094, .023, .005, "#ab444b"),
            (.911, .039*s, .100, .024, .006, "#b75056"),
            (.947, .024*s, .103, .018, .006, "#9e404a"),
            (.968, .013*s, .108, .011, .006, "#752c38"),
        ], 12, angle=.26*s)
    _sections(add, "Ribbon knot", "chest", [
        (.951, 0, .118, .009, .007, "#742e38"),
        (.954, 0, .118, .014, .013, "#973b41"),
        (.968, 0, .118, .015, .016, "#c15b5e"),
        (.980, 0, .118, .014, .014, "#ce706d"),
        (.985, 0, .118, .010, .008, "#9b3e46"),
    ])

    pleats = []
    for y, w, d, shade in ((.485, .18, .109, .74), (.488, .184, .112, .87),
                           (.502, .183, .112, .98), (.624, .160, .103, 1.0),
                           (.685, .144, .096, .91), (.707, .138, .088, .68),
                           (.733, .129, .085, .6)):
        row = []
        for i in range(20):
            for f, depth, color in ((0, .968, "#75313e"), (.11, .975, "#943b45"),
                                    (.70, 1, "#b34c53"), (.88, 1.015, "#bd595e"),
                                    (.92, 1.012, "#ab4751"), (.97, .965, "#712d39")):
                a = tau*(i+f+.5)/20
                point = (w*depth*sin(a), y-.005*sin(a), (.013 if y<.68 else .002) + d*.92*depth*cos(a))
                row.append((point, _tone(color, shade)))
        pleats.append(row)
    _surface(add, "Skirt folds", "hips", pleats)


def _arm(add, side, s):
    wrist = BONES[side+"Hand"]
    z = wrist[2]
    ivory = "#fff5ec"
    _sections(add, side + " sleeve", side+"UpperArm", [
        (.691, .184*s, z, .031, .032, "#c88b82"),
        (.700, .185*s, z, .040, .040, "#e9cfc4"),
        (.718, .185*s, z-.002, .050, .048, ivory),
        (.744, .181*s, z-.010, .048, .049, ivory),
        (.801, .170*s, z*.52, .043, .046, ivory),
        (.856, .163*s, .005, .043, .046, "#f5ded3"),
        (.864, .163*s, .005, .044, .047, "#f8e8de"),
        (.886, .158*s, .002, .043, .047, ivory),
        (.964, .140*s, .000, .046, .056, ivory),
        (1.006, .131*s, 0, .045, .055, ivory),
        (1.028, .126*s, 0, .041, .047, ivory),
        (1.043, .120*s, 0, .032, .037, ivory),
        (1.052, .114*s, 0, .015, .020, "#ead1c7"),
        (1.053, .111*s, 0, .004, .004, "#e8ccc1"),
    ], count=8, pinstripes=True)
    _sections(add, side + " cuff", side+"LowerArm", [
        (y, .184*s, z, r, r*1.07, color)
        for y, r, color in ((.651, .023, "#ba8279"), (.653, .033, "#d3a89c"),
                            (.658, .034, ivory), (.680, .033, ivory),
                            (.681, .033, "#ad5151"), (.688, .033, "#a7434a"),
                            (.689, .033, ivory), (.697, .034, "#f1dacf"),
                            (.700, .032, "#c39284"))
    ])
    _sections(add, side+" palm", side+"Hand", [
        (.593, .187*s, z+.004, .008, .017, "#f3b49d"),
        (.601, .189*s, z+.005, .015, .024, "#ffd6bf"),
        (.621, .188*s, z+.002, .017, .026, "#ffdac6"),
        (.646, .184*s, z, .015, .018, "#f8c1aa"),
        (.668, .184*s, z, .018, .019, "#d99082"),
    ], 14)
    for j, tip in enumerate((.563,.556,.553,.559)):
        dz = (j-1.5)*.011
        _sections(add, side+f" finger {j}", side+"Hand", [
            (tip, .174*s, z+.005+dz, .002, .002, "#d08f83"),
            (tip+.004, .176*s, z+.005+dz, .005, .005, "#fac0ab"),
            (.581, .188*s, z+.005+dz, .006, .006, "#ffd2bd"),
            (.601, .191*s, z+.005+dz, .006, .006, "#ffd2bd"),
            (.614, .189*s, z+.004+dz, .006, .006, "#fbc3ac"),
        ], 8)
    _sections(add, side+" thumb", side+"Hand", [
        (.584, .169*s, z+.032, .002, .003, "#da9183"),
        (.588, .169*s, z+.032, .006, .007, "#ffd1bb"),
        (.609, .173*s, z+.026, .009, .009, "#ffceb7"),
        (.629, .181*s, z+.014, .009, .009, "#ffc2aa"),
    ], 10)


def _leg(add, side, s):
    ax, _, az = BONES[side+"Foot"]
    kx, _, kz = BONES[side+"LowerLeg"]
    rows = []
    for y, f, radius, color in ((.044, 0, .030, "#baa099"), (.083, 0, .029, "#e2ccc6"),
                                (.113, .06, .029, "#f5efee"), (.185, .34, .040, "#fff8f6"),
                                (.237, .60, .044, "#fff6f3"), (.271, .80, .041, "#fff7f4"),
                                (.306, .96, .039, "#fff5f1"), (.317, 1, .040, "#fcf0ec"),
                                (.331, 1, .040, "#f3e3e2")):
        rows.append((y, ax+(kx-ax)*f, az+(kz-az)*f, radius, radius*1.04, color))
    for y, x, radius, color in ((.348, .049, .041, "#fff4f1"), (.374, .050, .043, "#fff6f2"),
                                (.420, .054, .048, "#f8eaea"), (.473, .059, .053, "#e2c8c6"),
                                (.509, .061, .056, "#c2a6a6"), (.600, .067, .060, "#ac8d90")):
        rows.append((y, s*x, kz, radius, radius*1.09, color))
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
    _uniform(add)
    for side, s in (("left", 1), ("right", -1)):
        _arm(add, side, s)
        _leg(add, side, s)
