"""Silver portrait. All eyelid, lash and iris poses use the same lid boundaries."""
import numpy as np
from sculpt import bell, grid, mix, spline, tint, unit, xyz

# Horizontal sections: height from chin, half-width, front and back profile.
PROFILE = np.array([
    # Keep a short, rounded tip. Carry the width up into the lower cheek
    # before turning in toward the ear, including in three-quarter views.
    [0,.1,100,99], [.56,8.3,102,95], [3.2,17.6,104,81], [8.5,29.4,106,58],
    [15.6,44.3,108,32], [24.6,62.4,110,4], [35,78.4,112,-24],
    [48,89.1,115,-53], [66,99,118,-96], [88,107,121,-129],
    [108,112,122,-140], [132,118,122,-146], [157,122,124,-150],
    [184,127,126,-149], [210,129,122,-145], [241,125,110,-130],
    [265,118,95,-115], [286,99,75,-96], [305,72,48,-73],
    [317,36,16,-48], [320,.1,-16,-16.1]
])
PROFILE = spline(PROFILE, np.linspace(0,1,650))


def section(y):
    return [np.interp(y, PROFILE[:,0], ref) for ref in PROFILE.T[1:]]


# Half-width, lower and upper opening, lift at the corners (mm).
MOUTH = {
    '':(13.4,.32,.21,1.96),'happy':(19,6,3,4),
    'puzzled':(10,2,1.4,-1.9),'surprised':(8,7,7,0)
}
MOUTH['blink'] = MOUTH['']


def mouth_edges(x, cue):
    width, lower, upper, smile = MOUTH[cue]
    a = np.clip(x/width,-1,1)
    base = 41+smile*a*a
    if cue == 'puzzled':
        base += 1.5*a
    gap = np.sqrt(1-a*a)
    return base-lower*gap, base+upper*gap


def front(x, y, cue=''):
    radius, z, back = section(y)
    q = np.minimum(.9999, np.abs(x)/radius)
    # The broad cheek plane softens into the temple beyond the outer eye corner.
    fullness = 2.85 + .50*bell((y-48)/34)
    base = (z+back)/2 + (z-back)/2*np.sqrt(1-q**fullness)
    # A low bridge, a rounded tip, and a shallow turn back under the nose.
    nose = 4.4*bell((y-99)/26)*bell(x/11.8) + 8.9*bell((y-80)/10.1)*bell(x/8.9)
    nose += 1.2*bell((y-76)/5)*bell((np.abs(x)-6)/4.2)
    lift = 1 if cue=='happy' else -.28 if cue=='surprised' else 0
    cheeks = (3.6+lift)*bell((np.abs(x)-65)/38)*bell((y-84-6*lift)/23)
    orbit = bell((np.abs(x)-57)/33)
    socket = orbit*(4.5*bell((y-124)/23)-1.25*bell((y-96)/7)-1.1*bell((y-148)/10))
    # Subtle changes in depth separate the two lips, the groove below them
    # and the chin. The same profile locates every expression's mouth line.
    lo,hi = mouth_edges(x,cue)
    upper = 1.35*bell((y-hi-2.85)/3.6)
    lower = 1.45*bell((y-lo+3.05)/3.3)
    groove = .65*bell((y-np.clip(y,lo,hi))/2.1)
    mouth = bell(x/(MOUTH[cue][0]+3))*(upper + lower - groove - .7*bell((y-lo+9)/5))
    mouth += 1.45*bell(x/24)*bell((y-43)/12)
    chin = 1.55*bell(x/25)*bell((y-14)/8)
    return base + nose + cheeks - socket + mouth + chin


def skin(model):
    # Concentrate rings at the mouth and samples along the midline, so a
    # millimetre of relief survives in profile without subdividing the skull.
    u,v = grid(176,132)
    a = (2*u-1)*np.pi
    angle = a-.44*np.sin(a)-.08*np.sin(2*a)
    y = np.interp(v,[0,.023,.053,.11,.16,.34,.43,.5,.55,.76,.89,1],
                  [0,.55,4,17,30,54,75,89,100,164,252,320])
    rx, z, back = section(y)
    x = rx*np.sin(angle)
    f = np.cos(angle)
    # Round the underside without pulling the chin into a point.
    bottom = (1-f)**1.65*5.3*np.maximum(0,1-y/100)**2
    neutral = front(x,y)
    z = np.where(f>0,neutral,(z+back)/2+(z-back)/2*f)
    # Turn the jaw up towards the ear behind the cheek. Ease this lift
    # to zero before the lips and the socket so the features stay seated.
    def ease(t):
        t = np.clip(t,0,1)
        return t*t*(3-2*t)
    jaw = 27*ease((97-z)/65)*ease((112-y)/68)*ease(np.abs(x)/57)
    p = xyz(x,y+bottom+jaw,z)
    # A warm, very soft gradient around the nose, cheeks and eye sockets.
    fade = np.clip(f*2,0,1)
    c = mix([218,204,196],[184,156,148],np.clip(1-f,0,1)**1.85)
    # Let the cheek wash fade into the lit plane under the lower lid.
    cheek = (np.abs(x)-65)/39
    c = mix(c,[222,152,135],.34*fade*bell(cheek)*bell((y-86-3*cheek)/23))
    c = mix(c,[236,206,191],.16*fade*bell(cheek)*bell((y-99)/7))
    c = mix(c,[169,104,84],.40*fade*bell((np.abs(x)-63)/40)*bell((y-135)/15))
    c = mix(c,[175,117,106],.10*fade*bell((y-180)/34))
    # Paint both the halo and the small crest directly on the curved nose.
    # They now take the same light and occlusion as the rest of the face.
    c = mix(c,[230,173,153],.105*fade*bell(x/15)*bell((y-79)/12))
    c = mix(c,[240,217,203],.33*fade*bell((x+3)/8.6)*bell((y-86)/9.3))
    c = mix(c,[244,227,219],.49*fade*bell((x+3.1)/4.3)*bell((y-84.5)/5.3))
    c = mix(c,[209,133,117],.13*fade*bell((x-3)/4.1)*bell((y-77)/3.6))
    c = mix(c,[228,153,138],.13*fade*bell(x/14)*bell((y-40)/4.8))
    c = mix(c,[197,136,115],.043*fade*bell(x/11)*bell((y-33)/3.3))
    n = unit(np.cross(np.gradient(p,axis=1),np.gradient(p,axis=0)))
    # Keep the jaw's turning plane, soften only the central facial relief.
    plane = unit(xyz(x*.004,(y-119)*.002,.92*f))
    n = unit(mix(n,plane,.74+.12*fade*bell(x/80)*bell((y-86)/64)))
    # Move only the front surface. Keep the neck, ears and cranial seam
    # fixed, and carry the same depth change into the painted features.
    mask = fade*np.clip(z/50,0,1)
    poses = {}
    for cue in ('happy','puzzled','surprised'):
        dest = p.copy()
        dest[:,:,2] += mask*(front(x,y,cue)-neutral)
        poses[cue] = dest
    model.surface("Porcelain",p,c,normals=n,poses=poses)
    for side in (-1,1):
        model.oval("Ear", [side*114,103,-6],[16,30,13],"#f3bcac")
        model.oval("Ear concha",[side*124,105,1],[6,18,8],"#d78279")


POSES = ('happy','blink','puzzled','surprised')


def feature(model, name, side, surface, color, n=32, m=3, cues=POSES):
    u,v = grid(n,m)
    def coords(cue):
        x,y,h = surface(u,v,cue)
        return xyz(side*x,y,front(x,y,cue)+h)
    p = coords('')
    poses = {cue:coords(cue) for cue in cues}
    if callable(color):
        color = color(u,v)
    model.surface(name,p,color,flip=side<0,poses=poses,ink=True)


def eye(model, side):
    # u runs from the inner corner to the outer corner. Use the same map for
    # all shapes, so there is no gap between the eyeliner and a closing eyelid.
    inner, width, center = 29., 62., 55.1

    def lids(u,cue):
        a = np.clip(u,0,1)
        arc = np.sin(np.pi*a).clip(0)**.66
        high, low, tilt = {
            '':(14.25,16.85,0),'blink':(-6,6,0),'happy':(8,-8,0),
            'puzzled':(14+side*3.6,14.5,1),'surprised':(23,16,1)
        }[cue]
        base = 117.2 + 5*a + tilt
        if not cue:
            # Rest the outer corner slightly lower without drooping the
            # whole upper lid or changing the more alert poses.
            base += 1.05*(1-a)**3 - .92*a**2
        lo = base-low*arc
        hi = base+high*arc
        if cue not in ('blink','happy'):
            lo -= 11*a**4*arc
            hi += arc*(1.55*a + 2.55*bell((a-.21)/.24) + 2.2*a**4)
            if not cue:
                hi += .79*arc*bell((a-.49)/.26)
        return lo,hi

    def plane(u,v,cue):
        lo,hi = lids(u,cue)
        return inner+width*u,lo+(hi-lo)*v

    def globe(u,v,cue):
        x,y = plane(u,v,cue)
        # Collapse depth too, so closed eyes leave no white fin in profile.
        bulge = 0 if cue in ('blink','happy') else 1.67*np.sin(u*np.pi)*np.sin(v*np.pi)
        return x,y,1.12+bulge

    def lid_shadow(u,v):
        # Both materials follow the same curved band below the lashes.
        # The vertex colours describe the resting pose.
        return v**2.65 * (.90+.10*np.cos(2*np.pi*u))

    def white(u,v):
        shadow = .97*lid_shadow(u,v) + .28*u**4 + .05*u + .14*(1-u)**6
        return mix([252,239,233],[128,82,73],np.minimum(shadow,1))
    feature(model,'Sclera',side,globe,white,44,12)

    def iris_point(dx,dy,cue):
        # Reflections and their painted halos stay in the same iris space
        # when the eye widens. Clip both to the moving eyelids.
        shrink = .84 if cue=='surprised' else 1
        column = (center+dx*17.2*shrink-inner)/width
        lo,hi = lids(column,cue)
        y = np.clip(119.45+dy*20.1*shrink,lo,hi)
        return column, (y-lo)/np.maximum(hi-lo,.001)

    def disk(u,v):
        dx = 2*u-1
        return dx, (2*v-1)*np.sqrt(np.maximum(0,1-dx**2))

    def pigment(u,v):
        dx,dy = disk(u,v)
        r = np.hypot(dx,dy)
        # Dark tea under the lid, with uneven amber rays and a transmitted
        # crescent at the bottom. Keep the rim darker than the centre.
        gold = tint(dy,(-1,[240,188,125]),(-.58,[219,155,88]),(-.15,[182,121,63]),
                    (.15,[149,96,55]),(.34,[99,71,55]),(.52,[77,57,47]),(1,[53,35,37]))
        theta = np.arctan2(dx,dy)
        # A broad pool of transmitted light, leaving fine fibres at its
        # edge. The centre remains quiet even at the smallest preview size.
        honey = bell((dy+.72+.29*dx**2)/.44)*bell(dx/.85)
        gold = mix(gold,[253,218,160],.89*honey)
        grain = .048*np.cos(17*theta+2*r)+.032*np.cos(35*theta+.8)+.022*np.sin(49*theta)
        gold *= 1+(grain*bell((r-.74)/.15))[...,None]
        facets = np.maximum(0,np.cos(19*theta+.8*np.sin(7*theta)))**3
        gold = mix(gold,[255,234,181],.14*facets*bell((r-.72)/.14)*bell((dy+.55)/.45))
        rim = np.clip((r-.71)*3.4,0,1)*np.clip(.67+dy,0,1)
        gold = mix(gold,[78,44,32],rim)
        gold = mix(gold,[75,44,31],np.clip((r-.884)*8.6,0,1))
        a,b = iris_point(dx,dy,'')
        gold = mix(gold,[56,33,32],.58*lid_shadow(a,b))
        pupil = np.hypot(dx/.21,(dy-.03)/.302)
        tea = tint(dy,(-.32,[146,93,52]),(0,[111,73,46]),(.27,[80,53,38]))
        tea = mix(tea,[68,42,28],.46*bell((pupil-1)/.17))
        gold = mix(gold,tea,np.clip((1.17-pupil)*4.8,0,1))
        # The curved reflection cuts across the dark under-lid shadow.
        glint = bell((dy-.41+.13*dx**2)/.126)*(.4+.60*bell((np.abs(dx)-.57)/.36))
        gold = mix(gold,[201,193,200],.34*glint)
        halo = bell((dx+.065*side)/.105)*bell((dy-.323)/.127)
        return mix(gold,[255,227,189],.48*halo)

    def gem(u,v,cue):
        a,b = iris_point(*disk(u,v),cue)
        x,y,h = globe(a,b,cue)
        return x,y,h+.48
    feature(model,'Honey iris',side,gem,pigment,78,60)

    for x0,y0,w,h,color in [(-.065,.323,.062,.063,'#fff1dd'),
                             (.565,.323,.114,.057,'#d6c6b8'),
                             (.413,-.38,.035,.041,'#ffedbe'),
                             (-.248,-.67,.039,.027,'#ffeabc'),
                             (.562,-.52,.026,.021,'#fff5e0')]:
        def glint(u,v,cue):
            dx,dy = disk(u,v)
            a,b = iris_point(x0*side+w*dx,y0+h*dy-.16*side*w*dx,cue)
            x,y,depth = globe(a,b,cue)
            return x,y,depth+.72
        feature(model,'Catchlight',side,glint,color,14,4)

    # The longer fringe on the left needs a shorter, earlier turn.
    wing_end = 1.118 if side < 0 else 1.223

    def wing(t,cue):
        # Leave the lid tangentially and sweep to a fine point. A cubic
        # controls the dip and the exit stroke separately for each pose.
        join = .855 if side < 0 else .88
        _,y = lids(np.minimum(t,join),cue)
        _,root = lids(join,cue)
        _,before = lids(join-.001,cue)
        u = np.clip((t-join)/(wing_end-join),0,1)
        tangent = (root-before)*(wing_end-join)/.001
        if cue in ('blink','happy'):
            dip, lift = -.35,3.1
        elif side < 0:
            dip, lift = -3.82,4.6
        else:
            dip, lift = -1.60,8.10
        sweep = tangent*u*(1-u)**2 + dip*u*u*(3-2*u) - lift*u*u*(1-u)
        return y+sweep,u

    def liner_shape(t,cue):
        y,up = wing(t,cue)
        # Follow the lid closely while varying pressure at each fan.
        crown = bell((t-.47-.025*side)/.18)
        fan = bell((t-.86+.022*side)/.16)
        pressure = (5.98+1.23*crown+3.22*fan)*(1-np.exp(-6.15*t))
        pressure *= (1-up)**1.15*(1+1.15*up)
        if cue in ('happy','blink'):
            pressure *= .53
        return y-(.32+.03*fan)*pressure, pressure

    def liner(u,v,cue):
        t = u*wing_end
        edge,pressure = liner_shape(t,cue)
        return inner+width*t, edge+v*pressure, 2.66

    def graphite(u,v):
        # Broad matte fill. Let the dry edge weave into the dark root
        # in two places, with broken oblique marks instead of a light band.
        edge = .16+.075*bell((u-.39)/.145)+.038*np.cos(14*u+.9*side)
        wash = np.clip((v-edge)*16,0,1)*np.clip((.965-v)*14,0,1)
        ink = mix([38,22,24],[73,51,48],wash)
        arch = bell((u-.403-.068*side)/.14)
        stroke = bell((v-.43-.52*u)/.108)*arch
        fleck = bell((v-.94+.64*u)/.069)*bell((u-.67+.019*side)/.09)
        ink = mix(ink,[143,109,98],.40*stroke+.20*fleck)
        trace = bell((v-.49+.37*u)/.063)*bell((u-.49)/.226)
        ink = mix(ink,[37,20,22],.81*trace+.17*bell((u-.73)/.095))
        return mix(ink,[192,117,91],.69*(1-u)**12)
    feature(model,'Upper lashes',side,liner,graphite,92,14)

    # Draw in lid space so the base stays in the painted line as the
    # eyelid moves. One edge rises early, the other follows into the tip.
    def tuft(root,control,tip,height,spread):
        def strand(u,v,cue):
            t = root*(1-u)**2 + 2*control*u*(1-u) + tip*u*u
            edge,pressure = liner_shape(t,cue)
            curl = height*u**1.70 + spread*(v-.5)*(.59+1.72*u)*(1-u)**1.24
            scale = .46 if cue in ('happy','blink') else 1
            return inner+width*t, edge+.65*pressure+scale*curl, 2.54
        def paint(u,v):
            ink = mix([46,26,29],[96,65,57],.66*bell((v-.53)/.27))
            return mix(ink,[130,78,60],.34*u**4)
        feature(model,'Lash tip',side,strand,paint,22,4)

    # The two fans accent different parts of the arch. The small outward
    # sweep breaks the contour just before the longer wing tapers off.
    if side < 0:
        tuft(.482,.558,.606,7.1,3.22)
        tuft(.666,.808,.911,8.77,6.1)
        tuft(.858,.954,1.041,3.78,2.10)
    else:
        tuft(.421,.603,.652,8.17,5.83)
        tuft(.744,.858,.928,8.72,3.6)
        tuft(.877,.98,1.057,3.15,2.15)

    def flick(u,v,cue):
        # A fine return stroke above the inner corner, leaving a narrow
        # crescent of skin before it meets the body of the line.
        t = .435-(.394-.012*side)*u
        edge,pressure = liner_shape(t,cue)
        lift = (3.78+.23*side)*u**1.43
        weight = 1.22*np.sin(np.pi*u)**.86
        offset = 0 if cue in ('happy','blink') else lift+(v-.5)*weight
        return inner+width*t,edge+.79*pressure+offset,2.55
    feature(model,'Lash flick',side,flick,lambda u,v:mix([57,33,30],[160,92,68],u**2),32,2)

    def lower(u,v,cue):
        t = .30+.65*u
        lo,_ = lids(t,cue)
        w = (.42+.55*u**6)*np.sin(np.pi*u)**.57
        return inner+width*t,lo+w*(v-.31),1.97
    def lower_ink(u,v):
        touch = .51*bell((u-.29)/.15)+.76*bell((u-.86-.04*side)/.16)
        return mix([254,207,183],[159,82,65],touch)
    feature(model,'Lower lashes',side,lower,lower_ink,44,2)

    def waterline(u,v,cue):
        t = .24+.42*u
        lo,_ = lids(t,cue)
        depth = 0 if cue in ('blink','happy') else (1.25+v*.56)*np.sin(np.pi*u)
        return inner+width*t,lo-depth,1.13
    feature(model,'Lid light',side,waterline,'#ffe3d6',32,2)
    def tail(u,v,cue):
        t = .766+.234*u
        lo,_ = lids(t,cue)
        hi = lo if cue in ('happy','blink') else wing(t,cue)[0]
        return inner+width*t,lo+(hi-lo)*v*u**(1.53+.11*side),2.38
    def corner_ink(u,v):
        # Let the line curl around the white and fade into the lower lid.
        ink = mix([217,122,97],[70,35,32],np.minimum(1,.56*u+.74*v))
        edge = .82*v**2+.18*bell((u-.953)/.05)
        return mix(ink,[46,25,27],edge)
    feature(model,'Outer corner',side,tail,corner_ink,28,6)

    for start,reach,drop in ((.56+.018*side,.032,1.87),(.702-.017*side,.039,1.88),(.786,.032,1.23)):
        def lower_tip(u,v,cue):
            t = start+reach*u
            lo,_ = lids(t,cue)
            stroke = 0 if cue in ('blink','happy') else 1
            return inner+width*t,lo+stroke*(.86*(v-.45)*(1-u)-drop*u**.74),2.1
        feature(model,'Lower lash tip',side,lower_tip,lambda u,v:mix([183,103,88],[242,176,154],u),10,1)

    def crease(u,v,cue):
        t = .035+(.754-.012*side)*u
        _,base = lids(t,cue)
        if cue in ('happy','blink'):
            base = 122+7*np.sin(np.pi*t)
        depth = 8.62+1.62*bell((u-.31-.07*side)/.35)
        weight = 2.4*bell((u-.555-.08*side)/.54)*np.sin(u*np.pi)**.64
        return inner+width*t,base+depth+(v-.5)*weight,1.3
    def crease_ink(u,v):
        return mix([238,174,153],[169,96,78],.74*np.sin(u*np.pi)**.73*bell((v-.51)/.32))
    feature(model,'Eyelid',side,crease,crease_ink,48,6)

    def brow(u,v,cue):
        tilt = 0 if cue!='puzzled' else 10*side*(1-u)
        y = 166.5+5.8*np.sin(np.pi*u)-8*u+tilt+{'surprised':8,'happy':3,'blink':-4}.get(cue,0)
        return 20+80*u,y+(v-.5)*3.08*np.sin(np.pi*u)**.68,1.6
    feature(model,'Brow',side,brow,lambda u,v:mix([91,62,59],[179,154,147],v))
    for x0,y0,length in ((62,85,3.1),(66,83,5.4),(70,82,6.7),(74,84,4.9),(78,85,2.8)):
        def blush(u,v,cue):
            lift = 2.5 if cue=='happy' else 0
            return x0+u*length*.58,y0+lift+u*length+(v-.5)*.88*np.sin(u*np.pi),.88
        feature(model,'Blush',side,blush,'#e8a090',6,1,('happy','surprised'))


def build(model):
    skin(model)
    for side in (-1,1):
        eye(model,side)

    def lips(u,v,cue):
        x = (2*u-1)*MOUTH[cue][0]
        lower,upper = mouth_edges(x,cue)
        return x,lower+(upper-lower)*v,1.04
    def inner_lip(u,v):
        return mix([249,145,131],[116,48,48],np.clip(v**1.3+.33*(2*u-1)**2,0,1))
    feature(model,'Smile',1,lips,inner_lip,40,8)
    def lip(u,v,cue):
        x,y,_ = lips(u,1,cue)
        width = .64+.56*bell((np.abs(2*u-1)-.87)/.17)
        return x,y+width*(v-.47)*np.sin(np.pi*u)**.2,1.32
    def lip_ink(u,v):
        return mix([221,129,115],[98,43,36],np.abs(2*u-1)**1.8)
    feature(model,'Lip line',1,lip,lip_ink,42,3)
    def sheen(u,v,cue):
        # Slide with the lower lip when the mouth opens.
        x,y,_ = lips(.46+.19*u,0,cue)
        return x,y-2.45+(v-.5)*.74*np.sin(np.pi*u),.79
    feature(model,'Lower lip',1,sheen,'#ffefde',12,2)
    def nose(u,v,cue):
        return 2.85+.68*u+.83*v*np.sin(np.pi*u)**.59,79.8-3.6*u,.55
    feature(model,'Nose tip',1,nose,'#b96550',10,2,())
