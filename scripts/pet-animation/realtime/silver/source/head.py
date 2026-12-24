"""Silver portrait. All eyelid, lash and iris poses use the same lid boundaries."""
import numpy as np
from sculpt import bell, grid, mix, spline, tint, unit, xyz

# Horizontal sections: height from chin, half-width, front and back profile.
PROFILE = np.array([
    [0,.1,95,94], [1.2,14,100,71], [8,37,105,29], [24,71,110,-9],
    [43,94,114,-57], [66,113,118,-103], [88,126,121,-129],
    [108,132,122,-142], [132,135,122,-150], [157,138,124,-154],
    [184,140,126,-152], [210,137,122,-146], [241,130,110,-131],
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
    cheeks = 3.2*bell((np.abs(x)-73)/38)*bell((y-87)/22)
    socket = 3.8*bell((np.abs(x)-67)/40)*bell((y-123)/26)
    return base + nose + cheeks - socket + 1.8*bell(x/25)*bell((y-43)/12)


def skin(model):
    u, v = grid(144,100)
    angle = (2*u-1)*np.pi
    y = 320*v**1.45
    rx, z, back = section(y)
    x = rx*np.sin(angle)
    f = np.cos(angle)
    bottom = (1-f)**1.75*.235*np.maximum(0,1-y/100)**2
    z = np.where(f>0,front(x,y),(z+back)/2+(z-back)/2*f)
    p = xyz(x,y+bottom*43,z)
    # A warm, very soft gradient around the nose, cheeks and eye sockets.
    fade = np.clip(f*2,0,1)
    c = mix([235,210,203],[204,144,142],np.clip(1-f,0,1)**1.9)
    c = mix(c,[239,128,139],.36*fade*bell((np.abs(x)-83)/34)*bell((y-86)/17))
    c = mix(c,[186,107,108],.42*fade*bell((np.abs(x)-71)/39)*bell((y-135)/16))
    c = mix(c,[238,135,125],.24*fade*bell(x/10)*bell((y-78)/8))
    c = mix(c,[184,122,125],.42*fade*bell((y-174)/35))
    c = mix(c,[219,133,115],.115*fade*bell((y-25)/14)*bell(x/22))
    n = unit(np.cross(np.gradient(p,axis=1),np.gradient(p,axis=0)))
    n = unit(.25*n+.75*unit(xyz(x*.004,(y-119)*.002, .92*f)))
    model.surface("Porcelain",p,c,normals=n)
    for side in (-1,1):
        model.oval("Ear", [side*130,103,-6],[16,30,13],"#f3bcac")
        model.oval("Ear concha",[side*140,105,1],[6,18,8],"#d78279")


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
    def lids(u,cue):
        a = np.clip(u,0,1)
        arc = np.sin(np.pi*a).clip(0)**.61
        high, low, tilt = {
            '':(20,19,0),'blink':(-7,7,0),'happy':(9,-9,0),
            'puzzled':(18+side*4,16,1),'surprised':(27,19,1)
        }[cue]
        base = 118 + 5*u + tilt
        return base-low*arc, base+high*arc

    def plane(u,v,cue):
        lo,hi = lids(u,cue)
        return 31+76*u,lo+(hi-lo)*v

    def globe(u,v,cue):
        x,y = plane(u,v,cue)
        return x,y,1.12+1.67*np.sin(u*np.pi)*np.sin(v*np.pi)

    def white(u,v):
        return mix([255,249,245],[151,97,97],.72*v**4+.21*np.abs(u*2-1)**3)
    feature(model,'Sclera',side,globe,white,44,12)

    def iris(u,v,cue):
        shrink = .84 if cue=='surprised' else 1
        dx = 2*u-1
        column = (65+dx*21*shrink-30)/76
        lo,hi = lids(column,cue)
        ry = 22.8*np.sqrt(np.maximum(0,1-dx**2))*shrink
        y = np.clip(124+(2*v-1)*ry,lo,hi)
        return column, (y-lo)/np.maximum(hi-lo,.001)

    def pigment(u,v):
        dx = 2*u-1
        dy = (2*v-1)*np.sqrt(np.maximum(0,1-dx**2))
        r = np.hypot(dx,dy)
        # Fine radial fibres, dark limbus and refracted gold on the lower arc.
        gold = tint(dy,(-1,[255,217,139]),(-.48,[231,163,77]),(.2,[169,97,43]),
                    (.54,[97,62,46]),(1,[44,26,32]))
        theta = np.arctan2(dx,dy)
        grain = .06*np.cos(27*theta)+.04*np.cos(38*theta+2)
        gold *= 1+(grain*bell((r-.7)/.29))[...,None]
        gold = mix(gold,[255,236,141],.78*bell((r-.76)/.21)*bell((dy+.71)/.41))
        gold = mix(gold,[60,31,29],np.clip((r-.897)*9,0,1))
        pupil = np.hypot(dx/.218,(dy-.102)/.373)
        return mix(gold,[75,44,31],np.clip((1.15-pupil)*5,0,1))

    def gem(u,v,cue):
        a,b = iris(u,v,cue)
        x,y,h = globe(a,b,cue)
        return x,y,h+.48
    feature(model,'Honey iris',side,gem,pigment,54,46)

    for x0,y0,w,h,color in [(65-9*side,131,2.8,3.15,'#fffcf0'),
                             (65+9*side,128,1.54,1.5,'#fff4cf'),
                             (65+6*side,111,1.45,2.15,'#ffefb7'),
                             (65-5*side,109,.8,1.25,'#fff0a4')]:
        def glint(u,v,cue):
            a = (x0-30+w*(2*u-1))/76
            lo,hi = lids(a,cue)
            y = y0+h*(2*v-1)*np.sqrt(4*u*(1-u))
            b = np.clip((y-lo)/np.maximum(hi-lo,.001),0,1)
            x,y,depth = globe(a,b,cue)
            return x,y,depth+.82
        feature(model,'Catchlight',side,glint,color,14,4)

    def liner(u,v,cue):
        t = u*1.16
        _,y = lids(t,cue)
        up = np.clip((t-1)*6.25,0,1)
        width = (1+7.3*np.sin(u*np.pi)**.68+1.5*u)*np.minimum(1,5*u)
        if cue in ('happy','blink'):
            width *= .68
        return 31+76*t, y+(v-.24)*width*(1-up)+11*up**1.25, 2.97
    feature(model,'Upper lashes',side,liner,lambda u,v:mix([40,23,27],[83,46,41],v**2),62,4)
    for start in (.74,.875,.952):
        def lashes(u,v,cue):
            t = start + .094*u + .073*v*(1-u)
            _,y = lids(t,cue)
            return 31+76*t, y+1+u*11,2.65
        feature(model,'Lash tip',side,lashes,'#382022',10,2)
    def lower(u,v,cue):
        t = .08+.92*u
        lo,_ = lids(t,cue)
        w = (.68+1.6*u**5)*np.sin(np.pi*u)**.33
        return 31+76*t,lo+w*(v-.65),1.97
    feature(model,'Lower lashes',side,lower,'#844b44',44,2)
    def crease(u,v,cue):
        x = 34+60*u
        _,base = lids((x-30)/76,cue)
        if cue in ('happy','blink'):
            base = 125+8*np.sin(u*np.pi)
        return x,base+9+(v-.5)*1.05*np.sin(u*np.pi),1.3
    feature(model,'Eyelid',side,crease,'#c98478')
    def brow(u,v,cue):
        tilt = 0 if cue!='puzzled' else 10*side*(1-u)
        y = 162+6*np.sin(np.pi*u)+3*u+tilt+{'surprised':8,'happy':3,'blink':-4}.get(cue,0)
        return 30+66*u,y+(v-.5)*4.1*np.sin(np.pi*u)**.52,1.6
    feature(model,'Brow',side,brow,'#81676a')
    for i in range(4):
        def blush(u,v,cue):
            return 72+i*5+u*3.4,81+6*u+(v-.5)*1.05,1.2
        feature(model,'Blush',side,blush,'#efacab',5,1,())


def build(model):
    skin(model)
    for side in (-1,1):
        eye(model,side)
    def lips(u,v,cue):
        a = 2*u-1
        w,lower,upper,smile = {
            '':(17,.9,.55,3.6),'blink':(14,.9,.55,2.5),'happy':(19,6,3,4),
            'puzzled':(10,2,1.4,-1.9),'surprised':(8,7,7,0)
        }[cue]
        base = 41+smile*a*a
        if cue=='puzzled':
            base += 1.5*a
        return a*w,base+((lower+upper)*v-lower)*np.sqrt(1-a*a),1.8
    feature(model,'Smile',1,lips,lambda u,v:mix([255,152,139],[112,50,47],.28+.72*v),40,6)
    def lip(u,v,cue):
        x,y,_ = lips(u,1,cue)
        return x,y+1.35*(v-.47)*np.sin(np.pi*u)**.28,2
    feature(model,'Lip line',1,lip,'#873e38')
    def nose(u,v,cue):
        return 2.8+1*u+.62*v,80-3.1*u,.84
    feature(model,'Nose tip',1,nose,'#c98372',6,2,())
    def highlight(u,v,cue):
        return -2.5+u*3.6,84+3.4*(v-.5)*np.sqrt(4*u*(1-u)),.85
    feature(model,'Nose light',1,highlight,'#fff5e2',10,3,())
