"""Silver portrait. All eyelid, lash and iris poses use the same lid boundaries."""
import numpy as np
from sculpt import bell, grid, mix, spline, tint, unit, xyz

# Horizontal sections: height from chin, half-width, front and back profile.
PROFILE = np.array([
    [0,.1,99,98], [.48,6.4,101,91], [2.3,13.8,104,71], [8,28.2,106,38], [24,58,109,-9],
    [43,82,113,-57], [66,98,118,-103], [88,107,121,-129],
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
    base = (z+back)/2 + (z-back)/2*np.sqrt(1-q**2.85)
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
    y = np.interp(v,[0,.023,.053,.11,.16,.34,.5,.72,.88,1],[0,.55,4,17,30,54,91,164,252,320])
    rx, z, back = section(y)
    x = rx*np.sin(angle)
    f = np.cos(angle)
    bottom = (1-f)**1.65*.132*np.maximum(0,1-y/100)**2
    neutral = front(x,y)
    z = np.where(f>0,neutral,(z+back)/2+(z-back)/2*f)
    p = xyz(x,y+bottom*43,z)
    # A warm, very soft gradient around the nose, cheeks and eye sockets.
    fade = np.clip(f*2,0,1)
    c = mix([224,208,198],[183,149,142],np.clip(1-f,0,1)**1.6)
    cheek = (np.abs(x)-67)/35
    c = mix(c,[229,153,137],.33*fade*bell(cheek)*bell((y-85-3*cheek)/18))
    c = mix(c,[181,91,86],.085*fade*bell(cheek)*bell((y-101)/6))
    c = mix(c,[171,100,84],.49*fade*bell((np.abs(x)-63)/38)*bell((y-135)/13))
    c = mix(c,[235,160,150],.17*fade*bell(x/14)*bell((y-80)/10))
    c = mix(c,[175,117,106],.12*fade*bell((y-180)/34))
    # The fringe's cast shadow is applied after all the locks are built.
    c = mix(c,[252,235,222],.69*fade*bell((x+3)/5.7)*bell((y-84)/5.8))
    c = mix(c,[209,133,117],.15*fade*bell((x-3)/4.1)*bell((y-77)/3.6))
    c = mix(c,[236,143,137],.22*fade*bell(x/14)*bell((y-40)/4.8))
    c = mix(c,[197,136,115],.075*fade*bell(x/11)*bell((y-33)/3.3))
    n = unit(np.cross(np.gradient(p,axis=1),np.gradient(p,axis=0)))
    n = unit(.26*n+.74*unit(xyz(x*.004,(y-119)*.002,.92*f)))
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
    inner, width, center = 30., 61., 55.5

    def lids(u,cue):
        a = np.clip(u,0,1)
        arc = np.sin(np.pi*a).clip(0)**.66
        high, low, tilt = {
            '':(14.7,17.6,0),'blink':(-6,6,0),'happy':(8,-8,0),
            'puzzled':(14+side*3.6,14.5,1),'surprised':(23,16,1)
        }[cue]
        base = 117.2 + 5*a + tilt
        lo = base-low*arc
        hi = base+high*arc
        if cue not in ('blink','happy'):
            lo -= 11*a**4*arc
            hi += arc*(2.1*a + 3.1*bell((a-.16)/.195) + 2.6*a**4)
        return lo,hi

    def plane(u,v,cue):
        lo,hi = lids(u,cue)
        return inner+width*u,lo+(hi-lo)*v

    def globe(u,v,cue):
        x,y = plane(u,v,cue)
        # Collapse depth too, so closed eyes leave no white fin in profile.
        bulge = 0 if cue in ('blink','happy') else 1.67*np.sin(u*np.pi)*np.sin(v*np.pi)
        return x,y,1.12+bulge

    def white(u,v):
        shadow = .88*v**3 + .33*u**4 + .05*u + .17*(1-u)**6
        return mix([253,241,235],[133,80,78],np.minimum(shadow,1))
    feature(model,'Sclera',side,globe,white,44,12)

    def iris(u,v,cue):
        shrink = .84 if cue=='surprised' else 1
        dx = 2*u-1
        column = (center+dx*18.45*shrink-inner)/width
        lo,hi = lids(column,cue)
        ry = 20.1*np.sqrt(np.maximum(0,1-dx**2))*shrink
        y = np.clip(119.9+(2*v-1)*ry,lo,hi)
        return column, (y-lo)/np.maximum(hi-lo,.001)

    def pigment(u,v):
        dx = 2*u-1
        dy = (2*v-1)*np.sqrt(np.maximum(0,1-dx**2))
        r = np.hypot(dx,dy)
        # Dark tea under the lid, with uneven amber rays and a transmitted
        # crescent at the bottom. Keep the rim darker than the centre.
        gold = tint(dy,(-1,[247,198,134]),(-.57,[218,152,82]),(0,[163,109,61]),
                    (.23,[119,76,43]),(.46,[75,50,37]),(1,[45,24,30]))
        theta = np.arctan2(dx,dy)
        grain = .071*np.cos(17*theta+2*r)+.054*np.cos(35*theta+.8)+.038*np.sin(49*theta)
        gold *= 1+(grain*bell((r-.64)/.31))[...,None]
        arc = bell((r-.72)/.34)*bell((dy+.67)/.46)
        gold = mix(gold,[255,221,166],arc*(.74+.13*np.cos(6*theta+.5)))
        # Translucent amber at the bottom with short, uneven facets.
        rays = np.maximum(0,np.cos(23*theta+.8*np.sin(7*theta)))**3
        gold = mix(gold,[255,238,185],.42*rays*arc*bell((r-.79)/.16))
        gold = mix(gold,[248,172,83],.46*bell((r-.49)/.10)*bell((dy+.48)/.29))
        rim = np.clip((r-.64)*2.8,0,1)*np.clip(.69+dy,0,1)
        gold = mix(gold,[72,40,29],rim)
        gold = mix(gold,[65,38,29],np.clip((r-.885)*8.5,0,1))
        pupil = np.hypot(dx/.207,(dy-.073)/.315)
        tea = tint(dy,(-.32,[150,93,46]),(0,[112,74,46]),(.27,[80,53,38]))
        tea = mix(tea,[61,34,24],.61*bell((pupil-1)/.14))
        gold = mix(gold,tea,np.clip((1.19-pupil)*5.1,0,1))
        # Broken reflection of the sky, curving over the pupil.
        glint = bell((dy-.42+.13*dx**2)/.15)*(.29+.71*bell((np.abs(dx)-.57)/.33))
        return mix(gold,[231,217,224],.36*glint)

    def gem(u,v,cue):
        a,b = iris(u,v,cue)
        x,y,h = globe(a,b,cue)
        return x,y,h+.48
    feature(model,'Honey iris',side,gem,pigment,78,60)

    for x0,y0,w,h,color in [(center-1.6*side,127.3,1.28,1.64,'#fff8f0'),
                             (center+10.1*side,126.5,1.89,1.2,'#d6c7ba'),
                             (center+7.3*side,111.6,.69,.99,'#fff1ca'),
                             (center-5*side,106,.87,.75,'#fff1d0'),
                             (center+10*side,109,.53,.51,'#fff5e0')]:
        def glint(u,v,cue):
            a = (x0-inner+w*(2*u-1))/width
            lo,hi = lids(a,cue)
            y = y0+h*(2*v-1)*np.sqrt(4*u*(1-u))
            b = np.clip((y-lo)/np.maximum(hi-lo,.001),0,1)
            x,y,depth = globe(a,b,cue)
            return x,y,depth+.72
        feature(model,'Catchlight',side,glint,color,14,4)

    def wing(t,cue):
        _,y = lids(t,cue)
        up = np.clip((t-.93)/.33,0,1)
        # Blend the last few millimetres into a swept tip instead of
        # continuing the eyelid's near-vertical tangent past the corner.
        if cue not in ('blink','happy'):
            _,join = lids(.93,cue)
            y = np.where(t>.93, join-11.6*up+12.5*up**2, y)
        return y,up

    def liner(u,v,cue):
        t = u*1.26
        y,up = wing(t,cue)
        weight = (4.25+5.3*t+2.35*bell((t-.83)/.18))*np.minimum(1,5*u)
        if cue in ('happy','blink'):
            weight *= .61
        return inner+width*t, y+(v-.305)*weight*(1-up)**1.18, 2.66
    def graphite(u,v):
        ink = mix([41,25,26],[114,86,78],.08+.72*bell((v-.55)/.25))
        return mix(ink,[146,79,62],.45*(1-u)**6)
    feature(model,'Upper lashes',side,liner,graphite,84,8)
    for start, reach, height in ((.47,.166,10.2),(.76,.24,9.3),(.89,.21,5.8)):
        def lashes(u,v,cue):
            t = start + reach*u + .12*v*(1-u)**1.4
            _,y = lids(np.minimum(t,.92),cue)
            reach_y = height*(.5 if cue in ('happy','blink') else 1)
            return inner+width*t, y+1.35+u**1.14*reach_y,2.5
        feature(model,'Lash tip',side,lashes,'#4b302b',14,2)
    def flick(u,v,cue):
        # A second finer flick breaks the silhouette above the main wing.
        t = .70+.39*u
        _,y = lids(.74,cue)
        slope = .3 if cue in ('happy','blink') else 1
        return inner+width*t,y+slope*(2.4-5*u+6*u**3)+v*4.1*(1-u),2.51
    feature(model,'Lash flick',side,flick,'#593834',18,2)
    def lower(u,v,cue):
        t = .12+.88*u
        lo,_ = lids(t,cue)
        w = (.68+2.1*u**7)*np.sin(np.pi*u)**.34
        return inner+width*t,lo+w*(v-.31),1.97
    feature(model,'Lower lashes',side,lower,lambda u,v:mix([234,168,150],[162,90,65],u),44,2)
    def waterline(u,v,cue):
        t = .24+.42*u
        lo,_ = lids(t,cue)
        depth = 0 if cue in ('blink','happy') else (1.45+v*.76)*np.sin(np.pi*u)
        return inner+width*t,lo-depth,1.13
    feature(model,'Lid light',side,waterline,'#ffe3d6',32,2)
    def tail(u,v,cue):
        t = .775+.225*u
        lo,_ = lids(t,cue)
        hi,_ = wing(t,cue)
        return inner+width*t,lo+(hi-lo)*v*u**2.55,2.38
    feature(model,'Outer corner',side,tail,lambda u,v:mix([201,118,90],[54,30,31],np.minimum(1,(u+v)*.53)),24,2)
    for start in (.47,.64,.775):
        def lower_tip(u,v,cue):
            t = start+.05*u
            lo,_ = lids(t,cue)
            drop = .75 if cue in ('blink','happy') else 2.38
            return inner+width*t,lo-drop*u+1.42*v*(1-u),2.1
        feature(model,'Lower lash tip',side,lower_tip,'#9c5e53',6,1)
    def crease(u,v,cue):
        t = .03+.75*u
        _,base = lids(t,cue)
        if cue in ('happy','blink'):
            base = 122+7*np.sin(np.pi*t)
        return inner+width*t,base+10.15+(v-.5)*1.34*np.sin(u*np.pi)**.62,1.3
    feature(model,'Eyelid',side,crease,lambda u,v:mix([227,172,148],[168,104,85],np.sin(u*np.pi)))
    def brow(u,v,cue):
        tilt = 0 if cue!='puzzled' else 10*side*(1-u)
        y = 167+6.8*np.sin(np.pi*u)-9*u+tilt+{'surprised':8,'happy':3,'blink':-4}.get(cue,0)
        return 20+80*u,y+(v-.5)*3.45*np.sin(np.pi*u)**.68,1.6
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
    def highlight(u,v,cue):
        return -3.8+u*3.7,83.6+4.75*(v-.5)*np.sqrt(4*u*(1-u)),.53
    feature(model,'Nose light',1,highlight,'#fcebdd',14,3,())
