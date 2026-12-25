"""Mary Janes, authored in millimetres around the ankle (+Z towards the toe)."""
import numpy as np

from sculpt import bell, mix, ring_faces, shell, spline, tint, xyz


def _last(angle):
    """Rounded toe, narrower heel and an inset arch."""
    s,c = np.sin(angle),np.cos(angle)
    z = 46+87*c
    x = s*(39.7+4.8*c+11.6*c*c-3*bell((z-23)/34))
    return x,z


def _sock(y):
    # Horizontal sections through the white stocking. Both the strap and
    # the ankle follow this same profile, even around the instep.
    heights = [29,37,44,52,60,67,74,82,91,108,125]
    width = np.interp(y, heights, [29,31,31.4,30.9,30.6,30.2,29.6,28.8,28.2,28.6,29.6])
    toe = np.interp(y, heights, [98,100,94,82,67,55,44,35.5,30.5,29.7,29.9])
    heel = np.interp(y, heights, [-30,-32,-32,-31.5,-31,-30,-30.5,-30,-30,-31,-32])
    return width,(toe+heel)/2,(toe-heel)/2


def _sole_profile(c, z):
    arch = 7.3*np.clip((z+2)/8,0,1)*np.clip((56-z)/31,0,1)
    # Keep the lower edge flat. The bevel above it rolls away from the ground.
    rim = 13.4+7.4*np.minimum(c,0)**2+1.8*np.maximum(c,0)**8+1.7*arch/7
    return arch,rim


_SOLE = np.array([(0,.914),(.06,.966),(.15,.988),(.34,1),(.78,1),
                  (.84,.998),(.9,.996),(.93,.984),(.96,.972),(1,.958)])


def _turn(sign):
    return .07 if sign>0 else -.11


def toe_contact(sign, ankle):
    # Pivot at the front of the flat tread, below the rounded bevel.
    reach = .001*(46+87*_SOLE[0,1])
    return ankle[0]+reach*np.sin(_turn(sign)), 0, ankle[2]+reach*np.cos(_turn(sign))


def leg(add, side, sign, bones):
    ankle, knee, thigh = (np.array(bones[side+b])*1000 for b in ('Foot','LowerLeg','UpperLeg'))
    turn = _turn(sign)
    ct,st = np.cos(turn),np.sin(turn)

    def world(x,y,z):
        return ankle + xyz(ct*x+st*z, y-78, ct*z-st*x)

    a = np.arange(48)[None,:]*np.pi/24
    s,c = np.sin(a),np.cos(a)
    h = np.array([29,37,44,48,52,56,60,64,67,70,74,78,82,86,91,99,108,125])[:,None]
    w,cz,d = _sock(h)
    foot = world(w*s,h,cz+d*c)
    # Blend the turned opening of the shoe into the shin. Above the instep
    # the stocking sections become horizontal in the plane of the calf.
    start = np.maximum(0,(h-78)/(knee[1]-ankle[1]))
    center = ankle+(knee-ankle)*start
    calf = center[:,None,:]+xyz(w*s,0,d*c-12*np.sin(np.pi*start))
    blend = np.clip((h-89)/36,0,1)
    foot = mix(foot,calf,blend*blend*(3-2*blend))

    shade = .22*bell((h-51)/7)*c**4+.13*bell((h-53)/22)
    shade += .22*bell((h-86)/8)*np.maximum(c,0)**2+.16*(1-c)*bell((h-72)/12)
    shade += .24*bell((h-60-26*c)/8)*bell((c-.45)/.53)
    sock = mix([255,247,245],[160,118,123],shade)

    # Carry the stocking over the calf and the knee in one continuous surface.
    controls = []
    # Section radii from the Blender polish, in mm. Keep the boot opening
    # and joint centres fixed while rounding the calf into the knee.
    for t,r in ((.19,32),(.37,39),(.56,48),(.66,51.5),(.77,50),(.89,44.5),(.96,43),(1,43.5)):
        x,y,z = ankle+(knee-ankle)*t
        controls.append((x+sign*5*bell((t-.69)/.205),y,
                         z-14*np.sin(np.pi*t)-4.6*bell((1-t)/.095),r))
    # Tuck the hidden end ring in under the fitted yoke of the skirt.
    for t,r in ((.06,45.5),(.14,49.5),(.24,55),(.35,59),(.48,60.8),(.75,59.5)):
        x,y,z = (1-t)*knee+t*thigh
        controls.append((x,y,z-6.4*bell(t/.11),r))
    x,y,z,r = np.moveaxis(spline(controls,np.linspace(0,1,42)[:,None]),-1,0)
    # The medial calf reaches lower, with most of its depth behind the
    # shin. The soft inner thigh tapers into a separate kneecap.
    height = y-knee[1]
    calf = bell((height+.332*(knee[1]-ankle[1])-sign*10*s)/80)
    knee_band = bell(height/37)
    inside = bell((height-45)/37)*np.maximum(-sign*s,0)**2
    width = r+1.7*calf+2.1*inside
    depth = r*1.055+3.6*knee_band+5.8*calf
    points = xyz(x+width*s,y,z-4.1*calf+depth*c)
    color = tint(y,(140,[255,247,245]),(300,[255,247,244]),(375,[252,238,236]),
                 (466,[255,247,243]),(534,[235,212,212]),(582,[182,152,156]),(680,[146,113,120]))
    shade = .20*(1-c)+.12*s*s+.08*inside
    shade += .17*bell((height+23)/14)*np.maximum(c,0)**3
    shade += .20*bell((height+6)/24)*np.maximum(-c,0)**3
    rgb = mix(color,[213,182,183],shade)
    shell(add,side+' tights',side+'UpperLeg',np.vstack([foot,points]),np.vstack([sock,rgb]))
    _leather(add,side,world)
    _strap(add,side,sign,world)


def _leather(add,side,world):
    a = np.arange(72)[None,:]*np.pi/36
    s,c = np.sin(a),np.cos(a)
    x,z = _last(a)
    toe,heel = np.maximum(c,0),np.maximum(-c,0)
    rise,rim = _sole_profile(c,z)
    t,scale = _SOLE.T[:,:,None]
    sole = world(x*scale, rise*(1-t)+rim*t, 46+(z-46)*scale)
    rubber = tint(t,(0,[38,29,36]),(.12,[49,38,44]),(.33,[61,49,53]),
                  (.78,[63,51,56]),(.84,[84,64,60]),(.90,[51,35,39]),(1,[29,21,27]))
    # Carry the contact patches under the heel and ball into the sole.
    scale = np.array([.58,.82,.9])[:,None]
    tread = world(x*scale,rise*(scale/.914)**2,46+(z-46)*scale)
    rubber = np.vstack([np.broadcast_to(rubber[0],(len(scale),1,3)),rubber])
    shell(add,side+' shoe',side+'Foot',np.vstack([tread,sole]),rubber)

    # Roll the upper inward to form a low U-shaped throat, turning up at
    # the heel. Keep the opening clear instead of filling it with a cap.
    t = np.array([0,.04,.13,.25,.36,.44,.49,.53,.57,.60,.63,.67,.72,.77,.85,.91,.95,.97,.984,1])[:,None]
    opening_x = s*(29.6+2.8*c+9*c*c)
    opening_z = 24.5+58.5*c
    height = 39.5+10.1*(1-s**6)*toe**.4+31*heel**1.6
    k = t**2.16
    roll = 1.4*np.sin(np.pi*t)-.4*bell(t/.06)
    vx = (1-k)*x*.952+k*opening_x+roll*s
    vz = (1-k)*(46+(z-46)*.952)+k*opening_z+roll*c
    vy = rim-1.6+(height-rim+1.6)*np.sin(t*np.pi*.50)
    vy += 1.45*bell((t-.64)/.19)*toe**2
    # Thin turned leather edge and its dark lining.
    vx = np.vstack([vx,opening_x-.7*s,opening_x-1.3*s,opening_x-2.6*s])
    vz = np.vstack([vz,opening_z-.7*c,opening_z-1.3*c,opening_z-2.6*c])
    vy = np.vstack([vy,height-.4,height-1.4,height-6])
    base = tint(t,(0,[48,31,36]),(.12,[67,49,54]),(.48,[84,67,69]),
                (.8,[86,71,74]),(.95,[72,52,56]),(.97,[58,39,44]),
                (.984,[100,77,72]),(1,[54,37,42]))
    gleam = bell((t-.57+.033*s)/.095)*bell((s+.21)/.45)*toe**3
    gleam += .34*bell((t-.55+.02*s)/.028)*bell((s+.24)/.28)*toe**5
    gleam += .20*bell((t-.54)/.27)*s**8
    leather = mix(base,[199,167,146],.49*gleam)
    leather = np.vstack([leather,np.broadcast_to([50,32,39],(3,s.size,3))])
    v = world(vx,vy,vz)
    # Close the inner wall at the welt, leaving a real foot opening.
    inside = world(x*.91,rim-1,46+(z-46)*.91)
    v = np.vstack([v,inside])
    leather = np.vstack([leather,leather[-1:]])
    faces = ring_faces(*v.shape[:2],loop=True)
    add(side+' vamp',v.reshape(-1,3)*.001,faces,'#524043',
        bone=side+'Foot',colors=leather.reshape(-1,3))


def _strap(add,side,sign,world):
    # The strap, brass frame and tongue all use the same coordinates.
    # Follow a parabola over the sock. Shift the two edges laterally as
    # they turn downwards, keeping a constant width across the sides.
    def band(t,u,h):
        front = np.cos(t*np.pi/2)
        y = 36+52*(1-t*t)+5.55*u*front
        angle = 1.86*t+.174*u*np.sin(t*np.pi/2)
        w,cz,d = _sock(y)
        return world((w+h)*np.sin(angle),y+.55*h*front,cz+(d+.76*h)*np.cos(angle))

    t = np.linspace(-1,1,73)[:,None]
    u,h = np.array([(-1,1.1),(-.97,2.0),(-.89,2.5),(-.75,2.7),
                    (0,2.85),(.75,2.7),(.89,2.5),(.97,2.0),(1,1.1),
                    (.96,.2),(.78,-.5),(-.78,-.5),(-.96,.2)]).T[:,None,:]
    tone = tint(h,(0,[40,29,34]),(1.1,[45,33,38]),(2,[76,62,63]),
                (2.5,[99,82,75]),(2.7,[71,53,56]),(2.85,[84,65,65]))
    colors = mix(tone,[156,129,112],.39*bell((t+.24)/.25)*(h/2.85))
    shell(add,side+' strap',side+'Foot',band(t,u,h),colors,reverse=True)

    # Rounded rectangular clasp inset in the leather at the outer edge.
    a,b = np.meshgrid(np.arange(40)*np.pi/20,np.arange(10)*np.pi/5)
    sa,ca = np.sin(a),np.cos(a)
    tc = .635
    dy = 7.4*sa*(1+.30*ca**2)+.87*sa*np.sin(b)
    dz = 6.35*ca*(1+.30*sa**2)+.87*ca*np.sin(b)
    gold = tint(np.cos(b),(-1,[122,70,42]),(-.1,[199,136,75]),
                (.45,[255,223,158]),(1,[218,152,78]))
    gold = mix(gold,[255,240,184],.48*np.maximum(sa,0))
    v = band(sign*(tc-dy/69), -dz/8.4, 3.30+.99*np.cos(b))
    f = ring_faces(*a.shape,loop=True)
    add(side+' clasp',v.reshape(-1,3)*.001,f if sign>0 else f[:,::-1],
        '#c89154',bone=side+'Foot',colors=gold.reshape(-1,3))
    arc = np.arange(10)[None,:]*np.pi/5
    tongue = np.linspace(-.02,.113,8)[:,None]
    v = band(sign*(tc+tongue),.094*np.sin(arc),3.09+.78*np.cos(arc))
    shell(add,side+' pin',side+'Foot',v,tint(np.cos(arc),(-1,[141,78,38]),
          (0,[203,137,71]),(1,[255,216,152])),reverse=sign>0)
