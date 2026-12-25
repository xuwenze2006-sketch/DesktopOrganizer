"""Standing silhouette for the silver companion, in metres, facing +Z."""
import numpy as np

from hands import hand
from sculpt import CHIN, HEAD_SCALE, xyz
from shoes import ankle_height, leg, toe_contact
from uniform import folds, skirt, sleeve, sweater


def balance(points):
    """Let the shoulders slope against the raised hip of the supporting leg."""
    x,y,z = np.asarray(points).T
    t = np.clip((y-.835)/.34,0,1)
    t = t*t*(3-2*t)
    # Carry the waist toward the planted foot and let the upper chest
    # drift back toward the centre. Fade into the unrotated head socket.
    rise = np.clip((y-.53)/.27,0,1)
    settle = np.clip((1.255-y)/.055,0,1)
    shift = rise*(.017-.011*t)
    roll = rise*(.049-.115*t)
    turn = rise*(-.04+.115*t)
    return xyz(x+settle*(shift+turn*z),y+settle*roll*x,z-settle*turn*x)


BONES = {
    "hips": (.009, .791, 0), "spine": (.005, .928, 0), "chest": (0, 1.068, 0),
    "neck": (0, 1.196, 0), "head": (0, CHIN+.030*HEAD_SCALE, 0),
}
for side, s in (("left", 1), ("right", -1)):
    # Weight over the left foot, right knee forward and right heel lifted.
    BONES.update({
        side + "UpperArm": (.105*s, 1.157, 0),
        side + "LowerArm": (.14*s, .984, -.013 if s>0 else -.007),
        side + "Hand": (.178 if s>0 else -.181, .793-.016*s, .034 if s>0 else .060),
        side + "UpperLeg": (.009+.07*s, .792, 0),
        side + "LowerLeg": (.054, .481, .015) if s>0 else (-.042, .477, .04),
        side + "Foot": (.009 if s>0 else -.158, ankle_height(s), .009 if s>0 else -.128),
    })
    BONES[side+"Toes"] = toe_contact(s,BONES[side+"Foot"])

BONES = {name: balance(p) for name,p in BONES.items()}


def build(add):
    def tailored(name, vertices, *args, **kwargs):
        add(name, vertices, *args, cloth=folds(name,vertices,BONES), **kwargs)

    def drape(name, vertices, *args, **kwargs):
        tailored(name, balance(vertices), *args, **kwargs)

    sweater(drape)
    skirt(drape)
    for side, s in (("left", 1), ("right", -1)):
        wrist = BONES[side+"Hand"]
        sleeve(tailored, side, s, wrist, BONES[side+"LowerArm"], BONES[side+"UpperArm"])
        hand(add, side, s, wrist)
        leg(add, side, s, BONES)
