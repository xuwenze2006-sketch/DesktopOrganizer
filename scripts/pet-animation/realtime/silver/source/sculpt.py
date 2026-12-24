"""Portrait surface helpers. Model in millimetres, from the chin, facing +Z."""
import numpy as np


# Preserve the finished portrait and all expression deltas in a common scale.
CHIN = 1.232
HEAD_SCALE = .71


def portrait(points):
    return points * (.001 * HEAD_SCALE) + [0, CHIN, 0]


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


def ring_faces(rows, cols, loop=False):
    """Join successive closed sections. Optionally return to the first section."""
    ids = np.arange(rows*cols).reshape(rows,cols)
    a = ids if loop else ids[:-1]
    a, b = a.ravel(), np.roll(a,-1,axis=1).ravel()
    c, d = (a+cols) % ids.size, (b+cols) % ids.size
    return np.vstack([xyz(a,b,c),xyz(b,d,c)])


def shell(add, name, bone, points, colors, reverse=False):
    """Join millimetre sections with a separate normal for each end cap."""
    rows, cols = points.shape[:2]
    colors = np.broadcast_to(colors, points.shape).reshape(-1,3)
    triangles = [ring_faces(rows,cols)]
    vertices = [points.reshape(-1,3)]
    swatches = [colors]
    for i, ring in enumerate((np.arange(cols)[::-1],np.arange((rows-1)*cols,rows*cols))):
        start = len(colors)+i*(cols+1)
        rim = start+np.arange(cols)
        triangles.append(xyz(rim,np.roll(rim,-1),start+cols))
        cap = vertices[0][ring]
        vertices.extend([cap,cap.mean(axis=0,keepdims=True)])
        swatches.extend([colors[ring]*.91,colors[ring].mean(axis=0,keepdims=True)*.84])
    faces = np.vstack(triangles)
    add(name, np.vstack(vertices)*.001, faces[:,::-1] if reverse else faces,
        '#ffffff', colors=np.vstack(swatches), bone=bone)


class Sculpt:
    def __init__(self, avatar):
        self.avatar = avatar
        self.layers = []

    def _fringe_shadow(self):
        """Soft cast shadows from the bangs, baked in head space.

        Use a light just above the forehead. Project only the near layers,
        so changing the pose of a long tail cannot darken the face. Sample
        between rings to cover wide triangles on the sparse hair meshes.
        """
        def project(p):
            x,y,z = p.T
            return np.rint(x+.14*z+200).astype(int),np.rint(y-.31*z).astype(int),z

        depth = np.full((384,416),-np.inf)
        v = np.arange(0,1,.125)[:,None,None,None]
        for points,_,_,mesh,shape in self.layers:
            if mesh['name'] in ('Porcelain','Hair crown','Sidelock') or mesh['name'].startswith('Back'):
                continue
            rings = points.reshape(*shape,3)
            # Bilinear subdivision to approximately one sample per mm.
            for u in np.arange(0,1,.2):
                strip = (1-u)*rings[:,:-1]+u*rings[:,1:]
                samples = (1-v)*strip[:-1]+v*strip[1:]
                x,y,z = project(samples.reshape(-1,3))
                keep = (x>=0)&(x<depth.shape[1])&(y>=0)&(y<depth.shape[0])&(z>40)
                np.maximum.at(depth,(y[keep],x[keep]),z[keep])

        def shadow(points, skin):
            x,y,z = project(points)
            margin = 15 if skin else 8
            active = ((x>=margin)&(x<depth.shape[1]-margin)&
                      (y>=margin)&(y<depth.shape[0]-margin)&(z>45))
            x,y,z = x[active],y[active],z[active]
            shade = np.zeros(len(points))

            def sample(step, near):
                # Distance from the casting strand to the skin determines
                # how much belongs in the contact or the diffuse lobe.
                accum = np.zeros(len(x))
                weight = 0
                for i in range(-3,4):
                    for j in range(-3,4):
                        w = np.exp(-(i*i+j*j)/4.5)
                        dz = depth[y+step*i,x+step*j]-z
                        blocked = np.clip((dz-2.4-.47*step*np.hypot(i,j))/4,0,1)
                        if skin:
                            spread = .26+.58*np.clip((dz-4)/28,0,1)
                            blocked *= 1-spread if near else spread
                        accum += w*blocked
                        weight += w
                return accum/weight

            cast = sample(2,True)
            if skin:
                cast += sample(5,False)
                # Fade toward the ear and keep a little reflected light
                # under the loose curls at the cheek.
                px,py,_ = points[active].T
                bounce = np.clip((np.abs(px)-40)/40,0,1)*bell((py-83)/42)
                cast *= np.clip((z-45)/28,0,1)*(1-.42*bounce)
            shade[active] = np.minimum(1,cast)
            return shade
        return shadow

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
        shadow = self._fringe_shadow()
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
            strength = [.085,.135,.145] if skin else [.28,.30,.29]
            colors = colors*(1-shade*strength)
            cast = shadow(points,skin)[:,None]
            colors *= 1-cast*([.093,.175,.18] if skin else [.155,.165,.16])
            self.avatar.add(**mesh,colors=np.round(colors,2))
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
        morphs = {cue: (dest-p).reshape(-1,3) * (.001 * HEAD_SCALE) for cue, dest in (poses or {}).items()}
        points = p.reshape(-1,3)
        mesh = dict(name=name, vertices=portrait(points), triangles=tri, color=color,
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
