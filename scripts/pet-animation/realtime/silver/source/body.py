"""Standing silhouette for the silver companion, in metres, facing +Z."""
from hands import hand
from sculpt import CHIN, HEAD_SCALE
from shoes import ankle_height, leg
from uniform import skirt, sleeve, sweater


BONES = {
    "hips": (.009, .791, 0), "spine": (.005, .928, 0), "chest": (0, 1.068, 0),
    "neck": (0, 1.196, 0), "head": (0, CHIN+.030*HEAD_SCALE, 0),
}
for side, s in (("left", 1), ("right", -1)):
    # Weight over the left foot, right knee forward and right heel lifted.
    BONES.update({
        side + "UpperArm": (.105*s, 1.157, 0),
        side + "LowerArm": (.138*s, .986, .006),
        side + "Hand": (.169*s+.008, .791-.007*s, .037 if s>0 else .046),
        side + "UpperLeg": (.009+.07*s, .792, 0),
        side + "LowerLeg": (.041, .481, .012) if s>0 else (-.044, .477, .04),
        side + "Foot": (.002 if s>0 else -.153, ankle_height(s), .009 if s>0 else -.128),
    })


def build(add):
    sweater(add)
    skirt(add)
    for side, s in (("left", 1), ("right", -1)):
        wrist = BONES[side+"Hand"]
        sleeve(add, side, s, wrist)
        hand(add, side, s, wrist)
        leg(add, side, s, BONES)
