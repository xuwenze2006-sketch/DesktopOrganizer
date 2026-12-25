"""Silver companion's knit uniform. Dimensions here are millimetres.

All trims are part of the cloth surface or a turned edge of it. The colouring
uses the same seam coordinates as the folds, so the lines follow the fabric.
"""
import numpy as np

from sculpt import bell, grid, mix, shell, spline, tint, unit, xyz


def _ramp(x, start, end):
    t = np.clip((x-start)/(end-start),0,1)
    return t*t*(3-2*t)


def _arm_folds(side, vertices, bones):
    """Local sleeve corrections before skinning. Keep the ribbing seated."""
    sign = 1 if side == "left" else -1
    elbow = bones[side+"LowerArm"]
    fore = unit(bones[side+"Hand"]-elbow)
    upper = unit(bones[side+"UpperArm"]-elbow)
    p = (vertices-elbow)*1000
    h = p @ unit(upper-fore)
    along = np.where(h[:,None]>0,upper,-fore)
    radial = unit(p-along*np.sum(p*along,axis=1,keepdims=True))
    # The inside of the bending arm shortens. Fold cloth on the bias
    # there, keeping the outside and the point of the elbow rounded.
    inner = np.clip(radial @ np.array([.41*sign,0,.91]),-1,1)
    cross = radial[:,0]*sign*.91-radial[:,2]*.41
    edge = h-15*cross+4*inner
    valley = bell((edge+8)/10)+.66*bell((edge-32)/10)
    ridge = bell((edge-12)/13)+.76*bell((edge+32)/12)
    gather = (6.5*ridge-6.2*valley)*(.24+.76*_ramp(inner,-.63,.68))
    volume = (4.3-7.1*inner)*bell(h/47)
    # The hanging cloth slides toward the elbow as the cuff rises.
    excess = 4.3*bell((h+71-11*cross)/16)-3.4*bell((h+91-9*cross)/11)
    excess += 3.9*bell((h-60-18*inner)/16)-2.4*bell((h-77-16*inner)/12)
    bend = radial*(volume+gather+excess)[:,None]
    bend += upper*(7*bell((h+84)/36)-4*bell((h-62)/26))[:,None]
    bend *= (_ramp(h,-140,-108)*(1-_ramp(h,99,130)))[:,None]
    return {"clothBend"+side.title(): bend*.001}


def folds(name, vertices, bones):
    """Pose-space tailoring for the fitted mesh, in bind coordinates."""
    if name in ("left sleeve","right sleeve"):
        return _arm_folds(name.split()[0],vertices,bones)
    x,y,z = vertices.T*1000
    if name == "Knit pullover":
        # Tension runs from the lifting armpit to the opposite waist.
        u = (x-12)/112
        front = _ramp(z,-12,59)
        flank = _ramp(-u,-.15,.99)
        free = _ramp(y,849,908)*(1-_ramp(y,1108,1162))
        bias = y+65*u-970-10*np.sin(3*u)
        pleat = (6*bell((bias-19)/17)-5*bell(bias/14)+
                 4.2*bell((bias+33)/19)-3*bell((bias+53)/15))
        pull = pleat*_ramp(-u,-.7,.45)*free
        drape = xyz(-5.5*flank*free+.67*pull*u,
                    (5+10*free)*flank*(1-_ramp(y,1108,1162))+.36*pull*front,
                    pull*(2*front-1)+7*flank*free)
        # Accumulate cloth above the waistband as the wearer leans forward.
        line = y-937-16*u-12*np.cos(3*u)
        ripple = 6.2*bell((line-19)/16)-5.4*bell(line/13)+4.8*bell((line+21)/17)
        ease = ripple*free*front
        lean = xyz(2.6*u*free*bell(line/52),-8.2*front*free*bell((y-961)/62),
                   ease-1.8*(1-front)*free)
        return {"clothReach": drape*.001, "clothLean": lean*.001}
    if name == "Skirt folds":
        # Move both sides of each tucked pleat together. The inside return
        # and the outer rim share a continuous field, fixed at the waist.
        a = np.arctan2((x-12)/170,(z-5)/124)
        s,c = np.sin(a),np.cos(a)
        slack = (1-_ramp(y,539,829))**1.35
        bias = np.sin(2*a+.36)+.37*np.sin(5*a-.57)
        flare = 4.2*np.cos(3*a-.24)+2.3*np.cos(2*a)
        return {
            "clothSweep": xyz(5*c+3*s*bias, 4.6*bias, -6*s+4*c*bias)*slack[:,None]*.001,
            "clothDrape": xyz(s*flare, 4.6*c-3.4*s*s, c*flare+3*c*c)*slack[:,None]*.001,
        }


def skirt(add):
    """A pressed knife pleat doubles back under the next face at each ridge."""
    count = 16
    # Fraction of one panel, tuck in millimetres, lift and dye on the fold.
    edge, tuck, lift, dye = np.array([
        (.09, -5, 1.9,.66), (.17,-3,1.5,.88), (.30,-1.9,.8,.96),
        (.54,-.7,.2,.98), (.78,.2,-.5,1), (.95,.65,-.9,1.04),
        (1.025,.76,-1,.99), (1.045,.42,-.98,.76), (1.049,-.7,-.8,.54),
        (1.025,-2.6,-.4,.60), (.966,-6,.6,.57), (.943,-8.8,2.4,.49),
        (.963,-9.8,3,.44), (1.03,-7.9,2.4,.51)
    ]).T
    i = np.arange(count)[:,None]
    # Slight variation in panel width and topstitch tension. Keep the wide
    # faces flat and the returns narrow, even in the desktop-size view.
    u = (i+edge-.10)*2*np.pi/count
    u = (u+.009*np.sin(5*u+.6)+.012*np.cos(3*u)).reshape(1,-1)
    depth, rise, value = (np.tile(v,count)[None,:] for v in (tuck,lift,dye))
    value = value*np.repeat(.982+.029*np.cos(i*2.45),len(edge))[None,:]
    # The first rows run down the inside of the hem, roll under, then turn
    # back up the outside to meet the sweater. No exposed disk at the hem.
    h, inset, edge_tone = np.array([
        (38,0,.36), (13,0,.48), (6,0,.53), (1.8,0,.51),
        (.12,.5,.48), (.12,.5,.59), (.94,.09,.75), (1.8,0,.96),
        (3.1,0,1), (6,0,1), (13,0,1), (38,0,1), (74,0,1),
        (111,0,1), (156,0,1), (195,0,1), (219,0,1), (235,0,1),
        (247,0,1), (253,0,1), (260,0,1), (274,0,1), (282,0,1)
    ]).T[:,:,None]
    v = 1-h/282
    a = u+.009*v+.016*v*np.sin(3*u+.8)
    s,c = np.sin(a),np.cos(a)
    drape = 11*s*s-4.8*s+1.3*np.sin(3*a-.4)+.6*np.cos(5*a)
    y = 548+1.145*h+v*(drape+rise)+2*s*(1-v)
    r = (.55+.45*v)*depth-inset+1.45*v*np.cos(3*a+.4)
    # Carry the pleats over the hips, then let them fall away from
    # the knees. Keep the top rings unchanged under the turned band.
    ease = 1-_ramp(h,92,244)
    w = 115+68*v-9*v*v + ease*(8+4*bell((h-144)/78))
    d = 72+36*v-7*v*v + ease*(22+6*v)
    x = 7-2*v+(w+r)*s
    z = 1+11*v+(d+r)*c-ease*(5+5*bell((h-139)/98))
    # Round the back of the hip without widening the waistband or hem.
    z -= 11*bell((h-159)/67)*np.maximum(-c,0)**2
    # Let the front pleats drape over the slightly advanced knee.
    z += 7*bell((x+53)/62)*bell((h-104)/106)*np.maximum(c,0)
    # Ease out the side seams over the upper thigh as well as the hem.
    # A moving pleat must fit even when cloth simulation is disabled.
    room = 1-_ramp(h,144,216)
    ease_out = room*bell((h-141)/54)
    x += s*(6*room+5*ease_out)
    z += np.maximum(c,0)*(9*room+5*ease_out)
    shade = .19*bell((h-262-2*s)/17)+.10*bell((h-281)/31)
    shade += .075*s**2+.048*bell((h-145)/90)*s**10
    light = .058*bell((h-95)/112)*c**2
    colors = tint(h,(0,[170,71,79]),(80,[175,76,82]),(220,[169,69,76]),(282,[133,45,57]))
    colors = colors*(edge_tone*value*(1-shade+light))[...,None]
    points = xyz(x,y,z)
    # Pair the lining with outer rings 11, 10, 9, 7 and 5. Offset along
    # the inward bisector at each corner: a radial inset pushes the
    # reversed faces of a knife pleat through its outer lip.
    lining = points[:5]
    tangent = np.roll(lining,-1,axis=1)-lining
    inward = unit(xyz(tangent[:,:,2],0,-tangent[:,:,0]))
    lining += .60*unit(inward+np.roll(inward,1,axis=1))
    lining[-1,:,1] -= .45
    shell(add,'Skirt folds','hips',points,colors)


def _knit(add, name, bone, controls, stripes, side=0):
    """Rings run from the turned hem to the shoulder. Keep extra samples
    either side of each inlaid rose thread without tessellating the flats."""
    phase = np.array([-.5,-.29,-.12,-.032,-.014,.014,.032,.12,.29])
    theta = (np.arange(stripes)[:,None]+phase).reshape(1,-1)*2*np.pi/stripes
    thread = np.tile([0,0,0,0,.92,.92,0,0,0],stripes)[None,:]
    v = np.linspace(0,1,89 if side else 73)[:,None]
    y, cx, cz, w, d = np.moveaxis(spline(controls,v),-1,0)
    if side:
        # Sleeves turn slightly inwards at the wrist. Let the long folds
        # spiral towards a compressed gathering above the cuff.
        a = theta + side*(.20*v-.13+.043*np.sin(8*v))
        h = y-controls[0][0]
        gather = bell((h-23)/33)
        fold = np.cos(6*a+.024*h+side)+.46*np.sin(9*a-.015*h)
        seam = controls[6][0]-controls[0][0]-17+17*np.sin(a+.7*side)
        pinch = bell((h-seam)/9)*(.5+.5*np.cos(a-1.8*side))
        radius = (2.12*gather+.87*bell((h-105)/102))*fold-2.65*pinch
        # Loose knit gathers into short diagonal ridges above the ribbing.
        crease = h-37+8*np.sin(a*2+.65*side)+4*np.sin(a*4)
        radius += 2.7*bell((crease-11)/10)-3.1*bell(crease/7)
        radius *= np.minimum(1,w/34)
        drape = 2.3*gather*np.sin(5*a)+3.7*np.sin(a*side+.4)*bell((h-39)/65)
        shadow = .22*bell((h-1.5)/6)+.118*pinch+.049*gather*(1-fold)
        # Tapered fabric tension lines run away from the outer elbow.
        seam_h = h-controls[6][0]+controls[0][0]
        tuck = seam_h-21*np.cos(a-.3*side)
        fold_side = np.maximum(0,.56-.44*np.cos(a+side))**2
        radius += fold_side*(2.2*bell((tuck-13)/15)-2.9*bell(tuck/9))
        shadow += .13*bell(crease/7)+.14*fold_side*bell(tuck/9)
        shadow += .11*bell((seam_h-30*np.sin(a-.4*side))/24)*np.maximum(0,np.cos(a))
        shadow += .17*bell((y-1125)/80)*np.maximum(-side*np.sin(a),0)**3
        shadow += .16*bell((y-1171)/35)
    else:
        # Several folds meet the waistband at different heights. The centre
        # stays quiet while the two sides turn under the loose knit.
        h = y-763
        a = theta+.024*np.sin(h/41+theta*3)+.036*bell((h-66)/48)*np.sin(4*theta+.4)
        front = np.maximum(np.cos(a),0)
        flank = np.sin(a)**2
        gather = bell((h-44)/37)
        fold = np.sin(7*a+.007*h)+.48*np.cos(11*a-.018*h)
        tuck = h-39-10*np.sin(3*a+.9)-3*fold
        radius = (1.0+.70*flank)*fold*bell((h-96)/83)+2.48*gather*fold
        radius += (3.2*bell((tuck-14)/13)-3.1*bell(tuck/6))*flank
        drape = gather*(3*fold+3*np.sin(3*a)) - 2*np.cos(2*a)+1.7*np.sin(a)
        shadow = .18*bell((h-38)/5)+.1*bell(tuck/7)*flank+.075*gather*(1-fold)*.5
        shadow += .15*bell((h-2)/3)+.11*flank*bell((h-140)/100)
        x = w*np.sin(a)
        # Contact under the collar, pressed loops and the two loose tails.
        shadow += front*(.20*bell((y-1031-.20*np.abs(x))/16)+
                         .24*bell((y-995)/26)*bell(x/76)+
                         .18*bell((np.abs(x)-34)/22)*bell((y-960)/30))
        shadow += .24*front*bell((np.abs(x)-91)/20)*bell((y-967)/69)
        shadow += .13*flank*bell((h-145)/92)
        # A sewn band at the waist and compressed ribbing at either side.
        band = bell((h-24-1.9*np.sin(4*theta))/2.8)
        shadow += .136*band+.036*(.5+.5*np.cos(32*theta))*bell((h-11)/14)
        radius -= 1.45*band
    x = cx+(w+radius)*np.sin(a)
    z = cz+(d+radius)*np.cos(a)
    colors = mix([251,237,226],[216,142,129],thread)
    colors = mix(colors,[155,95,88],np.clip(shadow,0,.68))
    shell(add,name,bone,xyz(x,y+drape,z),colors)


def _collar(add):
    # Each row travels around the neck. The front tapers to a V while
    # the back fans out to a folded sailor flap across the shoulder blades.
    a = np.linspace(-np.pi,np.pi,112,endpoint=False)[None,:]
    s,c = np.sin(a),np.cos(a)
    front,back = np.maximum(c,0),np.maximum(-c,0)
    v = np.array([1.03,1.015,1,.98,.951,.94,.86,.85,.785,.775,.708,.697,.59,.44,.27,.13,.04,0])[:,None]
    f = np.minimum(v,1)
    turn = np.maximum(0,v-1)
    x = (54+79*f)*s*(1+.49*f*back**2)
    tip = (1-np.abs(s)) * front
    y = 1090-31*f-(36-12*f)*tip-(13+64*f)*back**1.5
    y += 3.6*np.sin(np.pi*f)-196*turn+2*s
    z = (52+15*f)*c+(17+2*f)*front**4-(5+22*f)*back
    z += (4.6*np.sin(np.pi*f)-94*turn)*c
    red = tint(v,(0,[114,45,51]),(.13,[158,55,61]),(.48,[167,64,68]),
               (.95,[155,52,61]),(1,[122,42,53]),(1.03,[68,26,37]))
    trim = ((v>=.86)&(v<=.94))|((v>=.708)&(v<=.775))
    colors = mix(red,[255,233,214],trim.astype(float))
    colors = mix(colors,[96,42,48],.24*tip**8+.14*bell((np.abs(x)-96)/19)*front)
    # Sweep the clavicles into the throat, then flare into the underside
    # of the jaw. Move the nape back as the sections climb the neck.
    t = np.linspace(0,1,35)[:,None]
    h,rx,rz,dz = np.moveaxis(spline([
        (1090,54,52,0),(1093,49,48,1),(1098,43,43,1.4),
        (1106,37.4,38,1.1),(1116,34,35,0),(1128,32.9,34,-1.6),
        (1140,33.5,35,-3),(1151,35.5,37,-4.8),
        (1162,39,41,-6),(1176,44,45,-7)],t),-1,0)
    facing = (1-t)**3
    yy = h-facing*(36*tip+13*back-2*s)
    nape = bell((t-.68)/.36)
    tendon = bell((np.abs(s)-.42-.49*t)/.17)*front
    # The jaw hangs lower at the chin than it does behind the ears.
    # Roll the front of the throat forward before the sides broaden.
    under_chin = np.clip((h-1121)/22,0,1)
    under_chin = under_chin*under_chin*(3-2*under_chin)*front**3
    xx = (rx+1.2*nape*back+3.6*bell((t-.87)/.13))*s
    zz = dz+rz*c+facing*(17*front**4-5*back)+tendon*nape+16*under_chin
    # A slanting penumbra beneath the jaw, with reflected warmth under
    # the chin and a much softer hollow between the collarbones.
    edge = .47+.10*s+.065*front
    shade = .08+.20*bell(t/.068)+.13*back+.038*tendon
    shade += .49/(1+np.exp((edge-t)*12))
    shade += .08*bell((yy-1082)/11)*front**8
    throat = mix([255,219,199],[178,97,87],shade)
    joint = np.clip((h-1124+14*front**2-6*back)/19,0,1)
    throat = mix(throat,[253,197,179],joint*joint*(3-2*joint))
    rings = np.concatenate([xyz(x,y,z),xyz(xx,yy,zz)[1:]])
    shell(add,'Sailor collar and neck','chest',rings,np.concatenate([colors,throat[1:]]))


def _bow(add):
    # Swept loops. Press each fold into the knot and roll it under at the
    # broad end, with a dark lip visible from the side.
    u,v = grid(40,24)
    a = 2*np.pi*u[:,:-1]
    v = v[:,:-1]
    c,s = np.cos(a),np.sin(a)
    t = v
    for side in (-1,1):
        h = 9+18*t+5.4*np.sin(np.pi*t)
        crease = bell((s-.14*side-.19*t)/.19)*bell((t-.19)/.38)
        depth = 5+10*np.sin(np.pi*(.14+.86*t))
        x = 4+65*t+5.1*s*t-5.4*t**6*s**2
        y = 968+(6+2*side)*t+h*s+2.1*t*np.sin(3*a+.3*side)
        lip = bell((s+.73)/.13)*t
        z = 111-.0028*x*x+c*(depth-3.9*crease-2.4*lip+1.25*np.sin(3*a+side*t))
        z -= 4*bell(t/.18) + 2.8*(1-c)*bell(t/.28)
        colors = tint(t,(0,[103,32,47]),(.21,[159,53,65]),(.62,[185,71,78]),
                         (.92,[166,55,62]),(1,[108,36,51]))
        colors = mix(colors,[85,27,44],.56*crease+.76*lip+.13*(1-c)+.38*np.abs(s)**14)
        shell(add,'Bow loop '+str(side),'chest',xyz(side*x,y,z),colors,reverse=side>0)

        # A flattened section with an oblique cut, falling against the sweater.
        w = 11+12*np.sin(t*1.67)
        x = 12+30*t+3*np.sin(4*t)+w*s
        y = 966-(77+3*side)*t+13*s*t**2
        z = 105-14*t-.0024*x*x+2.8*np.sin(t*np.pi)+2.3*c+2.5*s*s-1.9*np.sin(4*s+t)
        z -= 9*bell(t/.17)
        colors = tint(t,(0,[109,35,53]),(.36,[130,40,54]),(.57,[162,52,62]),
                         (.94,[176,65,70]),(1,[138,44,57]))
        colors = mix(colors,[91,31,42],.22*bell((s-.16)/.32)+.50*np.abs(s)**13+.31*t**20)
        shell(add,'Ribbon '+str(side),'chest',xyz(side*x,y,z),colors,reverse=side>0)

    y,w,d = np.moveaxis(spline([(955,9,7),(957,13,12),(962,13.7,14),(971,12.7,14),
                                (979,13,13),(982,12,11),(983,8,7)],v),-1,0)
    colors = tint(y,(953,[100,29,42]),(960,[151,47,56]),(978,[197,83,83]),(985,[137,45,53]))
    colors = mix(colors,[103,31,39],.24*np.abs(s)**3)
    shell(add,'Ribbon knot','chest',xyz(w*s+.07*(y-967),y,115+d*c-10*np.maximum(-c,0)**2),colors)


def sweater(add):
    # Grade the bodice, bow, neckline and their inlaid threads together.
    # The knitted hem sits at 850 mm and the collar at 1208 mm. Keep
    # the neckline snug where the fabric turns into the neck.
    def fitted(name, vertices, *args, **kwargs):
        x,y,z = vertices.T
        neck = np.clip((y-1.058)/.045,0,1)
        if name.startswith(("Ribbon","Bow")):
            # Sit the knot just below the V and taper the tails to mid-chest.
            y = 1.000+(y-.968)*.84
            # Follow the slope of the chest. The back of the knot must
            # touch the knit even though the loops stand proud of it.
            z += .008-.028*np.clip((y-.94)/.08,0,1)
        x = x*(.89-.12*neck)
        y = .850+1.096*(y-.763)
        z = z*(.87-.07*neck)
        # The front falls from the rib cage, the back curves over the
        # shoulder blades. Apply the same offsets to the sailor flap,
        # knot and tails so the trims stay seated on the sweater.
        panel = _ramp(y,.924,1.085)*(1-_ramp(y,1.095,1.208))
        front = _ramp(z,0,.067)
        back = _ramp(-z,0,.065)
        shoulders = bell((y-1.124)/.053)*(1-_ramp(y,1.156,1.202))
        z += panel*(.026*front-.017*back) + shoulders*(.004*front-.010*back)
        z -= .004*bell((y-.966)/.051)*front
        x *= 1+.052*panel-.028*bell((y-.984)/.048)
        add(name, xyz(x,y,z), *args, **kwargs)

    _knit(fitted,'Knit pullover','chest',[
        (763,7,1,131,90),(765,7,1,140,96),(770,7,1,141,96),
        (788,6,1,138,93),(798,6,1,135,91),(801,6,1,135,91),
        (807,5,1,145,96),(819,4,1,145,97),(843,2,1,134,92),
        (884,1,1,122,83),(925,0,3,123,88),(960,0,4,128,92),
        (993,0,3,131,85),(1020,0,1,136,74),(1041,0,0,127,60),
        (1055,0,0,114,51),(1064,0,0,79,44),(1069,0,0,44,33)
    ],16)
    _collar(fitted)
    _bow(fitted)


def sleeve(add,side,s,wrist,elbow,shoulder):
    # Cut the sleeve along the actual arm, not in horizontal slices.
    # Match the cuff to the forearm axis and ease around the elbow.
    fore, upper = elbow-wrist, shoulder-elbow
    length = np.linalg.norm(fore)
    fore, upper = unit(fore), unit(upper)
    cy = wrist[1]*1000

    def wrap(name, vertices, *args, **kwargs):
        x,y,z = vertices.T
        h = y-wrist[1]
        t = np.clip((h-length+.058)/.116,0,1)
        turn = .058*t*t+np.maximum(0,h-length-.058)
        centre = wrist+h[:,None]*fore+turn[:,None]*(upper-fore)
        # Shortest rotation from +Y to the tangent transports every ring.
        axis = unit(mix(fore,upper,t))
        dx,dy,dz = axis.T
        across = x*dx+z*dz
        k = across/(1+dy)
        add(name,centre+xyz(x-k*dx,-across,z-k*dz),*args,**kwargs)

    ey = cy+1000*length
    ay = ey+1000*np.linalg.norm(shoulder-elbow)
    _knit(wrap,side+' sleeve',side+'UpperArm',[
        (cy+33,0,0,30,29),(cy+40,0,0,35,34),
        (cy+50,2*s,-1,43,42),(cy+72,3*s,-2,45,44),
        (cy+99,2*s,-2,42,41),(ey-47,2*s,-1,39,40),
        (ey,0,0,39,40),(ey+41,0,0,40,42),
        (ay-71,0,1,41,44),(ay-31,0,0,43,46),
        (ay,0,0,39,43),(ay+13,0,0,31,34),
        (ay+26,0,0,16,19),(ay+29,0,0,4,5)
    ],8,s)
    a = np.arange(48)[None,:]*np.pi/24
    h = np.array([-5,-3,0,4,23,24,30,31,37,40,42])[:,None]
    w = np.interp(h,[-5,-3,0,22,38,42],[29,34,35,34,36,31])
    y = cy+h+1.4*s*np.sin(a)-1.1*np.cos(a)
    colors = tint(h,(-5,[141,83,77]),(-3,[215,172,154]),(0,[255,238,225]),
                  (23,[255,240,230]),(24,[171,64,69]),(30,[165,53,62]),
                  (31,[255,234,222]),(37,[239,211,202]),(42,[180,121,113]))
    rib = np.cos(a*16)
    colors = colors*(.968+.032*rib)[...,None]
    w = w+.46*rib
    shell(wrap,side+' cuff',side+'LowerArm',xyz(w*np.sin(a),y,1.04*w*np.cos(a)),colors)
