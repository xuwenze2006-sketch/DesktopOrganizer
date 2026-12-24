"""Relaxed hands, modelled in wrist-local millimetres, with +X towards the back of the hand."""
import numpy as np

from sculpt import bell, mix, ring_faces, spline, tint, unit, xyz


def _surface(add, name, side, wrist, sign, twist, points, colors, opened=None):
    """Wind both hands outwards. Share the seam and close both ends."""
    rows, cols = points.shape[:2]
    triangles = [ring_faces(rows,cols)]
    for i, rim in enumerate((np.arange(cols)[::-1], np.arange((rows-1)*cols,rows*cols))):
        triangles.append(xyz(rim, np.roll(rim,-1), rows*cols+i))
    faces = np.vstack(triangles)
    if sign < 0:
        faces = faces[:,::-1]
    rgb = np.vstack([colors.reshape(-1,3), colors[[0,-1]].mean(axis=1)])
    c,s = np.cos(twist), np.sin(twist)
    # The forward wrist flexes a little, the trailing hand settles back
    # toward the skirt. Apply the same rotation to the shading normals.
    pitch = -.03 if sign>0 else .055
    cp,sp = np.cos(pitch),np.sin(pitch)

    def flex(x,y,z):
        forward = s*x+c*z
        return xyz(sign*(c*x-s*z),cp*y+sp*forward,cp*forward-sp*y)

    def pose(rings):
        x,y,z = np.vstack([rings.reshape(-1,3), rings[[0,-1]].mean(axis=1)]).T
        vertices = wrist + .001*flex(1.035*x,1.15*y,1.035*z)
        # Blend the six surfaces into continuous lit skin at their junctions.
        loop = np.roll(rings,-1,axis=1)-np.roll(rings,1,axis=1)
        normal = unit(np.cross(loop,np.gradient(rings,axis=0)))
        normal = np.vstack([normal.reshape(-1,3), unit(normal[[0,-1]].mean(axis=1))])
        edge = (z-4)/23
        palm = unit(xyz((x-5)/12, -.09, edge**3))
        join = bell(((-y-55+4*edge**2)/12)**2) if name != "thumb" else 0
        web = bell(((-y-34)/12)**2)*bell((z-17)/14)*bell((x+5)/13)
        blend = np.maximum(join,web)
        # Only exposed surfaces share the palm normal. The inner finger walls
        # face each other, so their normals must retain the local direction.
        facing = np.clip(.77+np.sum(normal*palm, axis=1),0,1)
        normal = unit(mix(normal,palm,blend*facing))
        warmth = .34*bell((y+66)/9)*np.abs(normal[:,2])**3
        nx,ny,nz = normal.T
        return vertices, unit(flex(nx,ny*1.035/1.15,nz)), blend, warmth

    vertices, normal, blend, warmth = pose(points)
    rgb = mix(rgb,[255,214,193],.8*blend)
    if name != "palm":
        rgb = mix(rgb,[182,91,77],warmth)
    morphs = normals = None
    if opened is not None:
        spread, facing, _, _ = pose(opened)
        morphs = {"openHand": spread-vertices}
        normals = {"openHand": facing-normal}
    add(side+' '+name,vertices,faces,'#ffdac9',bone=side+'Hand',colors=rgb,
        normals=normal,morphs=morphs,normal_morphs=normals)


def _extend(axis, t, fan):
    """Uncurl from the knuckle out, preserving each segment's length in model space."""
    scale = np.array([1.035,1.15,1.035])
    steps = np.diff(axis,axis=0)*scale
    u = (t[1:]+t[:-1])/2
    direction = (xyz(-.22,-.52,.82) if fan is None else xyz(-.025-.16*u**2,-1.,fan))
    blend = np.clip((u-.1)/.24,0,1)
    heading = unit(mix(unit(steps),unit(direction),blend*blend*(3-2*blend)))
    moved = heading*np.linalg.norm(steps,axis=1,keepdims=True)/scale
    return np.vstack([axis[0],axis[0]+np.cumsum(moved,axis=0)])


def hand(add, side, s, wrist):
    # Turn each hand a little to show the thumb web in front view.
    twist = .31 if s > 0 else .51

    # The palm widens below the wrist, then narrows into the four knuckles.
    # Each section describes drop, outward and forward offsets and both radii.
    palm = [(-11,0,0,17,19), (0,0,0,16,18), (13,1,1,14.7,17.4),
            (24,2.6,2,14.4,19.1), (36,4.6,3.2,14.7,22.5),
            (46,5.7,4.1,14.1,23.8), (52,6,4.6,12.8,23.3),
            (57,5.8,5.3,10.4,22), (61,5.1,5.7,7,18.6),
            (63,4.5,6,3.7,11.5), (63.6,4,6,.6,3)]
    d,x,z,w,h = np.moveaxis(spline(palm,np.linspace(0,1,24)[:,None]),-1,0)
    angle = np.arange(32)[None,:]*np.pi/16
    c,r = np.cos(angle), np.sin(angle)
    # A flatter back with a short ridge at each knuckle, and a rounded thumb pad.
    z = z+h*r
    ridge = bell((d-53+3*r**2)/8)*np.cos((z-10.6)*np.pi/5.6)
    x = x+w*c*(1+.26*r*r)+.75*ridge*np.maximum(c,0)
    x -= 3.8*bell((d-39)/14)*bell((r-.61)/.35)*np.maximum(-c,0)
    y = -d+3*((z-4)/23)**2*bell((d-61)/11)
    skin = tint(d,(-10,[188,104,91]),(5,[223,145,124]),(17,[255,208,185]),
                (35,[255,220,201]),(53,[255,211,190]),(64,[253,212,188]))
    colors = mix(skin,[202,112,98],.12*np.maximum(-c,0)+.076*(1-ridge)*bell((d-58)/7))
    _surface(add,'palm',side,wrist,s,twist,xyz(x,y,z),colors)

    def digit(name, controls, fan=None):
        # Carry the section along the tangent so a curled tip stays rounded.
        t = np.linspace(0,1,28)
        d,x,z,w,h = spline(controls,t).T
        axis = xyz(x,-d,z)
        angle = np.arange(16)[None,:]*np.pi/8
        c,r = np.cos(angle),np.sin(angle)

        def sections(path):
            tangent = unit(np.gradient(path,axis=0))
            lateral = unit(np.cross(tangent,[1,0,0]))
            dorsal = np.cross(lateral,tangent)
            return (path[:,None,:] + dorsal[:,None,:]*(w[:,None]*c)[...,None]
                    + lateral[:,None,:]*(h[:,None]*r)[...,None])

        points = sections(axis)
        opened = sections(_extend(axis,t,fan)) if side == 'right' else None
        # Blush at the joints, a warm contact shade between digits, and
        # a translucent nail bed on the outer side of the last phalanx.
        u = t[:,None]
        joints = bell((u-.4)/.071)+.62*bell((u-.6)/.056)
        shade = .14*np.maximum(-c,0) + .41*r**4*(1-.45*u) + .22*joints + .34*u**7
        colors = mix([255,216,197],[206,109,96],shade)
        face = np.cos(angle-(1.31 if name == 'thumb' else 0))
        nail = bell(((u-.76)/.115)**2)*np.maximum(face,0)**3
        colors = mix(colors,[237,157,145],nail)
        colors = mix(colors,[255,238,224],.86*nail*bell((u-.78)/.095))
        _surface(add,name,side,wrist,s,twist,points,colors,opened)

    # Little to index. The shorter fingers curl more closely into the palm.
    # Advance the index slightly, leaving a little air between the two tips.
    for i,(z0,length,bend,width) in enumerate([
            (-10.3,88,20,4.45), (0,99,20,5.0), (11.3,105,17,5.25), (22.7,99,11,5.05)]):
        curl = bend + (1.6 if s < 0 else 0)
        reach = length-54
        fan = (i-1.5)*.94
        digit('finger '+str(i),[
            (42,5,z0*.72,6.2,width*.82),
            (53,6.8,z0*.94,9,width*1.1),
            (54+.2*reach,7.7,z0+fan*.24,7.18,width*1.04),
            (54+.44*reach,6.9-.1*curl,z0+fan*.52,5.7,width*.94),
            (54+.56*reach,5.2-.19*curl,z0+fan*.67,5.9,width*.98),
            (54+.76*reach,4-.42*curl,z0+fan*.78,5.05,width*.87),
            (length-5,3-.70*curl,z0+fan*.9,4.68,width*.87),
            (length-2,3-.88*curl,z0+fan*.96,3.44,width*.70),
            (length,3-curl,z0+fan,.48,.48)],fan=(-.39,-.14,.047,.27)[i])
    digit('thumb',[(24,0,11,5,6), (34,-3.1,15,8.6,9), (43,-6,21,9,9),
                   (50,-9,26,7.3,7.1), (57,-9.3,29,6.4,6.2),
                   (63,-9,30.5,6.5,6), (69,-9.6,31.1,5.9,5.9),
                   (72,-10.7,31.4,4.3,4), (74,-11.7,31.5,.6,.6)])
