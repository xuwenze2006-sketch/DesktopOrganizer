"""Silver portrait. All eyelid, lash and iris poses use the same lid boundaries."""
import numpy as np
from sculpt import bell, grid, mix, spline, tint, unit, xyz

# Horizontal sections: height from chin, half-width, front and back profile.
PROFILE = np.array([
    [0,.1,98,97], [1.4,9.6,101,78], [8,26,104,38], [24,54,108,-9],
    [43,79,113,-57], [66,98,118,-103], [88,107,121,-129],
    [108,112,122,-140], [132,118,122,-146], [157,122,124,-150],
    [184,127,126,-149], [210,129,122,-145], [241,125,110,-130],
    [265,118,95,-115], [286,99,75,-96], [305,72,48,-73],
    [317,36,16,-48], [320,.1,-16,-16.1]
])
PROFILE = spline(PROFILE, np.linspace(0,1,650))


def section(y):
    return [np.interp(y, PROFILE[:,0], ref) for ref in PROFILE.T[1:]]


def front(x, y):
    radius, z, back = section(y)
    q = np.minimum(.9999, np.abs(x)/radius)
    # The broad cheek plane softens into the temple beyond the outer eye corner.
    base = (z+back)/2 + (z-back)/2*np.sqrt(1-q**2.85)
    nose = (10*bell((y-80)/11) + 5.3*bell((y-98)/29))*bell(x/10)
    cheeks = 3.2*bell((np.abs(x)-65)/38)*bell((y-87)/22)
    socket = 3.8*bell((np.abs(x)-59)/34)*bell((y-123)/26)
    return base + nose + cheeks - socket + 1.8*bell(x/25)*bell((y-43)/12)


def skin(model):
    u, v = grid(144,100)
    angle = (2*u-1)*np.pi
    y = 320*v**1.45
    rx, z, back = section(y)
    x = rx*np.sin(angle)
    f = np.cos(angle)
    bottom = (1-f)**1.65*.132*np.maximum(0,1-y/100)**2
    z = np.where(f>0,front(x,y),(z+back)/2+(z-back)/2*f)
    p = xyz(x,y+bottom*43,z)
    # A warm, very soft gradient around the nose, cheeks and eye sockets.
    fade = np.clip(f*2,0,1)
    c = mix([214,197,187],[177,142,130],np.clip(1-f,0,1)**1.55)
    c = mix(c,[224,151,133],.25*fade*bell((np.abs(x)-71)/32)*bell((y-87)/18))
    c = mix(c,[170,99,86],.46*fade*bell((np.abs(x)-66)/34)*bell((y-135)/14))
    c = mix(c,[235,154,135],.14*fade*bell(x/11)*bell((y-79)/9))
    c = mix(c,[175,117,106],.35*fade*bell((y-180)/34))
    # Contact shade beneath the sweep of the fringe and at each temple.
    fringe = np.clip((y - (104 + 1.85*np.abs(x-12)))/20 + .48,0,1)
    edge = np.clip((np.abs(x) - 78 - .32*(y-72))/26,0,1)
    c = mix(c,[161,93,80],(.16*fringe+.25*edge)*fade*bell((y-137)/70))
    c = mix(c,[250,230,217],.5*fade*bell((x+3)/5)*bell((y-84)/6))
    c = mix(c,[223,152,134],.32*fade*bell(x/12)*bell((y-38)/3.5))
    n = unit(np.cross(np.gradient(p,axis=1),np.gradient(p,axis=0)))
    n = unit(.25*n+.75*unit(xyz(x*.004,(y-119)*.002, .92*f)))
    model.surface("Porcelain",p,c,normals=n)
    for side in (-1,1):
        model.oval("Ear", [side*114,103,-6],[16,30,13],"#f3bcac")
        model.oval("Ear concha",[side*124,105,1],[6,18,8],"#d78279")


POSES = ('happy','blink','puzzled','surprised')


def feature(model, name, side, surface, color, n=32, m=3, cues=POSES):
    u,v = grid(n,m)
    def coords(cue):
        x,y,h = surface(u,v,cue)
        return xyz(side*x,y,front(x,y)+h)
    p = coords('')
    poses = {cue:coords(cue) for cue in cues}
    if callable(color):
        color = color(u,v)
    model.surface(name,p,color,flip=side<0,poses=poses,ink=True)


def eye(model, side):
    # u runs from the inner corner to the outer corner. Use the same map for
    # all shapes, so there is no gap between the eyeliner and a closing eyelid.
    inner, width, center = 30., 61., 56.

    def lids(u,cue):
        a = np.clip(u,0,1)
        arc = np.sin(np.pi*a).clip(0)**.66
        high, low, tilt = {
            '':(14.8,15.6,0),'blink':(-6,6,0),'happy':(8,-8,0),
            'puzzled':(14+side*3.6,14.5,1),'surprised':(23,16,1)
        }[cue]
        base = 117.2 + 5*a + tilt
        lo = base-low*arc
        hi = base+high*arc
        if cue not in ('blink','happy'):
            lo -= 11*a**4*arc
            hi += 1.9*a*arc
        return lo,hi

    def plane(u,v,cue):
        lo,hi = lids(u,cue)
        return inner+width*u,lo+(hi-lo)*v

    def globe(u,v,cue):
        x,y = plane(u,v,cue)
        return x,y,1.12+1.67*np.sin(u*np.pi)*np.sin(v*np.pi)

    def white(u,v):
        shadow = .63*v**1.82 + .39*u**4 + .08*u
        return mix([249,236,224],[125,72,66],shadow)
    feature(model,'Sclera',side,globe,white,44,12)

    def iris(u,v,cue):
        shrink = .84 if cue=='surprised' else 1
        dx = 2*u-1
        column = (center+dx*17.6*shrink-inner)/width
        lo,hi = lids(column,cue)
        ry = 19.2*np.sqrt(np.maximum(0,1-dx**2))*shrink
        y = np.clip(122+(2*v-1)*ry,lo,hi)
        return column, (y-lo)/np.maximum(hi-lo,.001)

    def pigment(u,v):
        dx = 2*u-1
        dy = (2*v-1)*np.sqrt(np.maximum(0,1-dx**2))
        r = np.hypot(dx,dy)
        # Fine radial fibres, dark limbus and refracted gold on the lower arc.
        gold = tint(dy,(-1,[248,202,134]),(-.58,[227,167,99]),(.1,[171,123,74]),
                    (.38,[94,65,48]),(.65,[65,42,36]),(1,[39,24,29]))
        theta = np.arctan2(dx,dy)
        grain = .078*np.cos(27*theta)+.049*np.cos(38*theta+2)
        gold *= 1+(grain*bell((r-.67)/.29))[...,None]
        gold = mix(gold,[255,213,160],.78*bell((r-.72)/.35)*bell((dy+.68)/.43))
        gold = mix(gold,[87,54,39],np.clip((r-.878)*8,0,1))
        # The corneal reflection crosses the upper shadow in a broken arc.
        glint = bell((dy-.38-.10*dx)/.12)*(.3+.7*bell((np.abs(dx)-.58)/.34))
        gold = mix(gold,[255,235,214],.36*glint)
        pupil = np.hypot(dx/.206,(dy-.09)/.335)
        return mix(gold,[76,49,32],np.clip((1.18-pupil)*4.9,0,1))

    def gem(u,v,cue):
        a,b = iris(u,v,cue)
        x,y,h = globe(a,b,cue)
        return x,y,h+.48
    feature(model,'Honey iris',side,gem,pigment,54,46)

    for x0,y0,w,h,color in [(center-3*side,128,1.12,1.35,'#fff6ed'),
                             (center+10*side,126,1.55,1.04,'#dec6ab'),
                             (center+7*side,112,.93,1.15,'#ffe9bd'),
                             (center-4*side,108,.7,.78,'#ffeacc')]:
        def glint(u,v,cue):
            a = (x0-inner+w*(2*u-1))/width
            lo,hi = lids(a,cue)
            y = y0+h*(2*v-1)*np.sqrt(4*u*(1-u))
            b = np.clip((y-lo)/np.maximum(hi-lo,.001),0,1)
            x,y,depth = globe(a,b,cue)
            return x,y,depth+.82
        feature(model,'Catchlight',side,glint,color,14,4)

    def liner(u,v,cue):
        t = u*1.22
        _,y = lids(t,cue)
        up = np.clip((t-1)/.22,0,1)
        weight = (5.5+3.7*t+2.2*bell((t-.88)/.15))*np.minimum(1,4*u)
        if cue in ('happy','blink'):
            weight *= .61
        return inner+width*t, y+(v-.26)*weight*(1-up)**1.3+2.7*up**3, 3.1
    def graphite(u,v):
        return mix([38,24,24],[102,76,73],.1+.84*bell((v-.58)/.21))
    feature(model,'Upper lashes',side,liner,graphite,72,6)
    for start in (.55,.87):
        def lashes(u,v,cue):
            t = start + .124*u + .073*v*(1-u)
            _,y = lids(t,cue)
            return inner+width*t, y+3+u*8.9,2.70
        feature(model,'Lash tip',side,lashes,'#48302a',10,2)
    def lower(u,v,cue):
        t = .12+.88*u
        lo,_ = lids(t,cue)
        w = (.38+4.1*u**7)*np.sin(np.pi*u)**.33
        return inner+width*t,lo+w*(v-.35),1.97
    feature(model,'Lower lashes',side,lower,'#c08972',44,2)
    def tail(u,v,cue):
        t = .73+.27*u
        lo,hi = lids(t,cue)
        return inner+width*t,lo+(hi-lo)*v*np.clip(u**2.5,0,1),2.52
    feature(model,'Outer corner',side,tail,lambda u,v:mix([175,97,81],[47,27,29],(u+v)*.56),24,2)
    def crease(u,v,cue):
        t = .03+.74*u
        _,base = lids(t,cue)
        if cue in ('happy','blink'):
            base = 122+7*np.sin(np.pi*t)
        return inner+width*t,base+11.8+(v-.5)*1.16*np.sin(u*np.pi),1.3
    feature(model,'Eyelid',side,crease,'#ab7866')
    def brow(u,v,cue):
        tilt = 0 if cue!='puzzled' else 10*side*(1-u)
        y = 168+4.5*np.sin(np.pi*u)-1.5*u+tilt+{'surprised':8,'happy':3,'blink':-4}.get(cue,0)
        return 24+68*u,y+(v-.5)*3.8*np.sin(np.pi*u)**.68,1.6
    feature(model,'Brow',side,brow,lambda u,v:mix([103,67,60],[154,125,121],v))
    for i in range(5):
        def blush(u,v,cue):
            return 63+i*4+u*3.2,83+5*u+(v-.5)*.64,1.2
        feature(model,'Blush',side,blush,'#ecb3a1',5,1,())


def build(model):
    skin(model)
    for side in (-1,1):
        eye(model,side)
    def lips(u,v,cue):
        a = 2*u-1
        w,lower,upper,smile = {
            '':(13.5,.48,.29,1.8),'blink':(13,.5,.35,2),'happy':(19,6,3,4),
            'puzzled':(10,2,1.4,-1.9),'surprised':(8,7,7,0)
        }[cue]
        base = 41+smile*a*a
        if cue=='puzzled':
            base += 1.5*a
        return a*w,base+((lower+upper)*v-lower)*np.sqrt(1-a*a),1.8
    feature(model,'Smile',1,lips,lambda u,v:mix([255,152,139],[112,50,47],.28+.72*v),40,6)
    def lip(u,v,cue):
        x,y,_ = lips(u,1,cue)
        return x,y+.84*(v-.47)*np.sin(np.pi*u)**.28,2
    feature(model,'Lip line',1,lip,'#873e38')
    def sheen(u,v,cue):
        return -5+6*u,37.9+(v-.5)*.87*np.sin(np.pi*u),1.55
    feature(model,'Lower lip',1,sheen,'#fff1df',10,2,())
    def nose(u,v,cue):
        return 2.8+1*u+.62*v,80-3.1*u,.84
    feature(model,'Nose tip',1,nose,'#c98372',6,2,())
    def highlight(u,v,cue):
        return -2.5+u*3.6,84+3.4*(v-.5)*np.sqrt(4*u*(1-u)),.85
    feature(model,'Nose light',1,highlight,'#f9e6d8',10,3,())
