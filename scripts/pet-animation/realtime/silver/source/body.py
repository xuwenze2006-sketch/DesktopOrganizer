"""Standing silhouette for the silver companion, in metres, facing +Z."""
from hands import hand
from shoes import leg
from uniform import skirt, sleeve, sweater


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


def build(add):
    sweater(add)
    skirt(add)
    for side, s in (("left", 1), ("right", -1)):
        wrist = BONES[side+"Hand"]
        sleeve(add, side, s, wrist)
        hand(add, side, s, wrist)
        leg(add, side, s, BONES)
