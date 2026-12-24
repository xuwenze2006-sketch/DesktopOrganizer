"""Portrait surface helpers. Model in millimetres, from the chin, facing +Z."""
import numpy as np


def grid(n, m):
    """n by m grid squares. The first parameter runs along each row."""
    return np.meshgrid(np.linspace(0, 1, n+1), np.linspace(0, 1, m+1))


def xyz(*coords):
    return np.stack(np.broadcast_arrays(*coords), axis=-1)


def unit(v):
    return v / np.maximum(1e-10, np.linalg.norm(v, axis=-1, keepdims=True))


def bell(t):
    return np.exp(-np.square(t))


def mix(a, b, t):
    return np.asarray(a) + np.asarray(t)[..., None] * (np.array(b) - a)


def tint(t, *stops):
    k, rgb = zip(*stops)
    return xyz(*(np.interp(t, k, values) for values in zip(*rgb)))


def spline(points, t):
    """Cubic Hermite through artist control rings, with one-sided end tangents."""
    p = np.asarray(points, dtype=float)
    d = np.gradient(p, axis=0)
    t = np.clip(t, 0, 1) * (len(p)-1)
    i = np.minimum(t.astype(int), len(p)-2)
    f = (t-i)[..., None]
    return (p[i] * (1+2*f) + d[i]*f)*(1-f)**2 + (p[i+1]*(3-2*f) - d[i+1]*(1-f))*f*f


class Sculpt:
    def __init__(self, avatar):
        self.avatar = avatar

    def surface(self, name, p, color, *, flip=False, poses=None, ink=False, normals=None):
        rows, cols, _ = p.shape
        a = np.arange(rows*cols).reshape(rows, cols)[:-1, :-1].reshape(-1, 1)
        tri = np.vstack([a+[0,1,cols], a+[cols,1,cols+1]])
        if flip:
            tri = tri[:, ::-1]
        colors = None
        if not isinstance(color, str):
            colors = np.broadcast_to(color, p.shape).reshape(-1,3)
            color = '#ffffff'
        morphs = {cue: (dest-p).reshape(-1,3) * .001 for cue, dest in (poses or {}).items()}
        self.avatar.add(name, (p.reshape(-1,3)+[0,1120,0])*.001, tri, color, 'head',
                        colors=colors, morphs=morphs, unlit=ink,
                        normals=None if normals is None else normals.reshape(-1,3))

    def oval(self, name, center, radii, color, n=28, m=18):
        a,b = grid(n,m)
        a = a * 2*np.pi
        b = (b-.5) * (np.pi-.0002)
        v = xyz(np.sin(a)*np.cos(b), np.sin(b), np.cos(a)*np.cos(b))
        self.surface(name, center+v*radii, color, normals=unit(v/radii))
