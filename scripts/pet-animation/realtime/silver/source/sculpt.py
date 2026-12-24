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
        self.layers = []

    def finish(self):
        """Bake diffuse occlusion from neighbouring locks onto hair and skin.

        Sample the upper sky and ground with a spherical Fibonacci lattice.
        Each depth grid is in millimetres. A soft bias avoids self-shadowing
        within a cell. No screen-space darkening is needed at runtime.
        """
        p = np.concatenate([layer[0] for layer in self.layers])
        n = np.concatenate([layer[1] for layer in self.layers])
        blocked = np.zeros(len(p))
        total = np.zeros(len(p))
        samples = 64
        for i in range(samples):
            angle = i*np.pi*(3-np.sqrt(5))
            y = 2*(i+.5)/samples-1
            r = np.sqrt(1-y*y)
            light = np.array([r*np.cos(angle),y,r*np.sin(angle)])
            right = np.array([-np.sin(angle),0,np.cos(angle)])
            u,v,d = np.einsum("ij,kj->ik",np.stack([right,np.cross(light,right),light]),p)
            weight = (1+.46*y)*np.maximum(0,np.einsum("ij,j->i",n,light))
            cols,rows = (np.floor((q-q.min())/6).astype(int) for q in (u,v))
            cell = rows*(cols.max()+1)+cols
            depth = np.full(cell.max()+1,-np.inf)
            np.maximum.at(depth,cell,d)
            blocked += weight*np.clip((depth[cell]-d-4)/9,0,1)
            total += weight
        occlusion = np.clip(blocked/total-.025,0,1)
        start = 0
        for points,_,colors,mesh,shape in self.layers:
            # Soften the sampled shadows on each surface separately. The
            # final column repeats the first on these cylindrical grids.
            shade = occlusion[start:start+len(points)].reshape(shape)[:,:-1]
            skin = mesh['name']=='Porcelain'
            for _ in range(5 if skin else 2):
                rows = np.pad(shade,((1,1),(0,0)),mode='edge')
                shade = (rows[:-2] + 2*shade + rows[2:])*.25
                shade = (np.roll(shade,1,1) + 2*shade + np.roll(shade,-1,1))*.25
            shade = np.column_stack((shade,shade[:,0])).reshape(-1,1)
            strength = [.11,.18,.20] if skin else [.28,.30,.29]
            self.avatar.add(**mesh,colors=np.round(colors*(1-shade*strength),2))
            start += len(points)

    def surface(self, name, p, color, *, flip=False, poses=None, ink=False, normals=None, uv=None):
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
        points = p.reshape(-1,3)
        mesh = dict(name=name, vertices=(points+[0,1120,0])*.001, triangles=tri, color=color,
                    bone='head', morphs=morphs, unlit=ink,
                    uv=None if uv is None else uv.reshape(-1,2),
                    normals=None if normals is None else normals.reshape(-1,3))
        if uv is not None or name == 'Porcelain':
            self.layers.append((points,mesh['normals'],colors,mesh,(rows,cols)))
        else:
            self.avatar.add(**mesh,colors=colors)

    def oval(self, name, center, radii, color, n=28, m=18):
        a,b = grid(n,m)
        a = a * 2*np.pi
        b = (b-.5) * (np.pi-.0002)
        v = xyz(np.sin(a)*np.cos(b), np.sin(b), np.cos(a)*np.cos(b))
        self.surface(name, center+v*radii, color, normals=unit(v/radii))
