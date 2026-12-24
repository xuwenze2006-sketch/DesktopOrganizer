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

    wing_end = 1.225

    def wing(t,cue):
        # Leave the lid tangentially and sweep to a fine point. A cubic
        # controls the dip and the exit stroke separately for each pose.
        join = .88
        _,y = lids(np.minimum(t,join),cue)
        _,root = lids(join,cue)
        _,before = lids(join-.001,cue)
        u = np.clip((t-join)/(wing_end-join),0,1)
        tangent = (root-before)*(wing_end-join)/.001
        closed = cue in ('blink','happy')
        dip, lift = (-.32,3.7) if closed else (-2.1,9.5)
        sweep = tangent*u*(1-u)**2 + dip*u*u*(3-2*u) - lift*u*u*(1-u)
        return y+sweep,u

    def liner(u,v,cue):
        t = u*wing_end
        y,up = wing(t,cue)
        # Build pressure gradually from the inner canthus. Release it
        # before the upswing so the tail reads as a single pen stroke.
        weight = (7.2 + 1.97*bell((t-.85)/.185))*(1-np.exp(-4.85*t))
        weight *= (1-up)**1.42*(1+1.42*up)
        if cue in ('happy','blink'):
            weight *= .58
        return inner+width*t, y+(v-.32)*weight, 2.66

    def graphite(u,v):
        # A darker edge along the waterline and a broken, warm reflection
        # on the arch. Avoid a uniform highlight running down the lash.
        ink = mix([43,26,28],[80,55,50],np.clip((v-.15)*3.85,0,1))
        ink = mix(ink,[44,27,26],np.clip((v-.75)*4.7,0,1))
        gleam = .43*bell((u-.325)/.15)+.23*bell((u-.617)/.061)
        ink = mix(ink,[128,96,84],gleam*bell((v-.67+.21*u)/.175))
        return mix(ink,[155,95,75],.42*(1-u)**12)
    feature(model,'Upper lashes',side,liner,graphite,88,10)

    # Sweep the lashes outward from a shared root on the liner. Curve
    # each stroke toward its tip, keeping the breaks between tufts uneven.
    for start,reach,height in ((.51,.165,9.75),(.782,.167,8.78),(.85,.184,5.1)):
        def lashes(u,v,cue):
            t = start+reach*(.71*u+.29*u**2)+.094*v*(1-u)**1.30
            y,_ = wing(t,cue)
            reach_y = height*(.42 if cue in ('happy','blink') else 1)
            return inner+width*t, y+1.5+u**1.14*reach_y,2.5
        feature(model,'Lash tip',side,lashes,'#412625',18,2)

    def flick(u,v,cue):
        # Finer strand breaking away just above the outer corner.
        t = .80+.205*u
        y,_ = wing(t,cue)
        slope = .36 if cue in ('happy','blink') else 1
        return inner+width*t,y+slope*(2.35+4.5*u**2)+v*2.6*(1-u)**1.35,2.51
    feature(model,'Lash flick',side,flick,'#593533',18,2)

    def lower(u,v,cue):
        t = .12+.88*u
        lo,_ = lids(t,cue)
        w = (.41+1.21*u**7)*np.sin(np.pi*u)**.44
        return inner+width*t,lo+w*(v-.31),1.97
    feature(model,'Lower lashes',side,lower,lambda u,v:mix([249,197,173],[173,95,71],u),44,2)
    def waterline(u,v,cue):
        t = .24+.42*u
        lo,_ = lids(t,cue)
        depth = 0 if cue in ('blink','happy') else (1.25+v*.56)*np.sin(np.pi*u)
        return inner+width*t,lo-depth,1.13
    feature(model,'Lid light',side,waterline,'#ffe3d6',32,2)
    def tail(u,v,cue):
        t = .73+.27*u
        lo,_ = lids(t,cue)
        hi = lo if cue in ('happy','blink') else wing(t,cue)[0]
        return inner+width*t,lo+(hi-lo)*v*u**1.59,2.38
    feature(model,'Outer corner',side,tail,lambda u,v:mix([237,157,132],[51,28,27],np.minimum(1,.31*u+.90*v)),24,2)
    for start,reach,depth in ((.49,.043,1.55),(.676,.057,1.82),(.77,.041,1.25)):
        def lower_tip(u,v,cue):
            t = start+reach*u
            lo,_ = lids(t,cue)
            drop = .58 if cue in ('blink','happy') else depth
            return inner+width*t,lo-drop*u**.8+.99*v*(1-u),2.1
        feature(model,'Lower lash tip',side,lower_tip,'#c88876',8,1)
    def crease(u,v,cue):
        t = .03+.75*u
        _,base = lids(t,cue)
        if cue in ('happy','blink'):
            base = 122+7*np.sin(np.pi*t)
        return inner+width*t,base+9.5+.52*bell((u-.37)/.23)+(v-.5)*1.10*np.sin(u*np.pi)**.84,1.3
    feature(model,'Eyelid',side,crease,lambda u,v:mix([232,179,154],[172,111,91],np.sin(u*np.pi)))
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
