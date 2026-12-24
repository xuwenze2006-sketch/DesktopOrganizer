"""Layered locks. Each section is an ellipse tapered along an editable centreline."""
import numpy as np
from sculpt import bell, grid, mix, spline, unit, xyz

# A lock control point holds x, y, z, half breadth and depth (millimetres).
# The optional sixth value is its outward azimuth in degrees, measured from +Z.
def lock(model, name, points, shade=1., fine=False):
    n = 12 if fine else 32 if name.startswith('Back') else 54
    a,t = grid(n, 24 if fine else 42)
    p = spline(points,t)
    c = p[:,:,:3]
    tangent = unit(np.gradient(c,axis=0))
    angle = np.deg2rad(p[:,:,5]) if p.shape[2]==6 else 0
    broad = unit(np.cross(xyz(np.sin(angle),0,np.cos(angle)), tangent))
    out = unit(np.cross(tangent,broad))
    theta = a*2*np.pi
    x,z = np.sin(theta),np.cos(theta)
    # Tapered, slightly convex edges keep the surface readable in profile.
    width = np.maximum(.05,p[:,:,3]) * (1-.92*bell(t/.043))
    depth = np.maximum(.05,p[:,:,4]) * (1-.92*bell(t/.043))
    pos = c+broad*(x*width)[...,None]+out*(z*depth)[...,None]
    normals = unit(out*(z*width)[...,None]+broad*(x*depth)[...,None])
    radial = unit((pos-[0,175,-7])/[165,165,175])
    vertical = unit((pos-[0,0,-5])*[1,0,1])
    base = mix(vertical,radial,np.clip((pos[:,:,1]-150)/150,0,1))
    normals = unit(normals*.45+base*.55)
    # Follow the cross section. The darker roots and inner surfaces remain
    # visible from the back as well as through gaps in the front fringe.
    s = np.clip(.575*(1+z)-.17,0,1)
    colors = mix([71,55,57],[181,170,169],s**1.18)
    along = x+.04*np.sin(t*6+3*x)
    fibre = .013*np.cos(15*along)+.011*np.sin(40*along)+.018*np.sin(68*along)
    colors *= 1+(fibre*s)[...,None]
    colors = mix(colors,[245,218,211],.09*bell((along+.52)/.11)*s)
    colors = mix(colors,[97,72,68],.24*bell((along-.79)/.065)*s)
    colors = mix(colors,[102,83,83],.28*t**7)
    colors = mix(colors,[79,59,56],.77*bell(t/.145))
    y = pos[:,:,1]
    gleam = bell((y-247+11*x+2*np.sin(14*x))/19)
    colors = mix(colors,[253,226,222],.32*gleam*s*(.80+.2*np.cos(41*x)))
    colors = mix(colors,[67,49,50],.54*bell((x+.95)/.034)*s)
    if name.startswith('Back'):
        # The inner face of each lock is visible at the nape. Carry its
        # strand pattern around the back instead of pooling into a solid tint.
        inner = np.clip(.5-.5*z,0,1)
        tones = mix([56,40,44],[118,99,99],inner**2.9)
        tones *= 1+(fibre*1.6-.25*bell((y-34)/122))[...,None]
        colors = mix(colors, tones, inner*.98)
    if name == 'Parting flick':
        colors = mix(colors,[245,220,208],.18*s)
    if name == 'Crown tuft':
        colors = mix(colors,[255,223,210],.36*bell((x-.2)/.38))
    model.surface(name,pos,colors*shade,normals=normals,flip=True)


def crown(model):
    a,t = grid(96,32)
    phi = (2*a-1)*np.pi
    h = np.cos(phi)
    length = 2.26 - 1.34*np.clip((h-.18)/.75,0,1)**1.32
    k = .001 + t*length
    n = xyz(np.sin(k)*np.sin(phi),np.cos(k),np.sin(k)*h)
    pos = n*[145,164,149]+[0,174,-10]
    c = mix([173,154,152],[60,43,41],.9*t**2.7)
    model.surface('Hair crown',pos,c,flip=True,normals=n)


def waterfall(model):
    # The back falls in a broad arc around the shoulders. The individual
    # locks vary in length, sweep and highlight instead of forming a cylinder.
    for i in range(-6,7):
        a = i*14+3*np.sin(i*1.66)
        s = np.sin(np.deg2rad(a))
        c = np.cos(np.deg2rad(a))
        offset = 19*np.sin(2.83*i)
        sweep = 22*np.cos(i*1.76)
        end = -372+offset+94*abs(s)**2
        lock(model,'Back fall '+str(i),[
            (s*7,331,-13-c*10,9,8,180-a),
            (s*71,310,-11-c*76,29,14,180-a),
            (s*119+sweep*.22,265,-10-c*130,36,19,180-a),
            (s*144+sweep*.36,177,-12-c*156,35,20,180-a),
            (s*135+sweep*.38,74,-16-c*159,36,24,180-a),
            (s*142,-33,-41-c*132,41,28,180-a),
            (s*177,-163,-52-c*120,36,28,180-a),
            (s*172+sweep,-238,-49-c*110,33,20,180-a+7),
            (s*157+sweep,end+28,-37-c*92,17,13,180-a+16),
            (s*123+sweep,end,-24-c*85,.2,.2,180-a+31)
        ],.895+.062*np.cos(2*i))
    for side in [-1,1]:
        # Each front tail slides outside the sleeve as it passes the shoulder.
        def strand(points, **kw):
            lock(model,'Sidelock',[(side*x,y,z,w,d,side*a) for x,y,z,w,d,a in points],**kw)
        strand([(111,235,32,12,13,52),(132,153,47,23,18,50),
                (126,65,40,21,18,40),(122,-3,48,19,13,22),
                (124,-64,84,22,14,20),(108,-125,112,19,14,18),
                (95,-182,116,15,10,16),(117,-224+side*11,126,.1,.1,8)])
        strand([(132,227,38,10,8,57),(144,131,31,18,18,60),
                (144,12,21,20,19,57),(174,-93,10,24,19,47),
                (209,-201,14,20,13,39),(193+side*9,-316,43,.2,.2,22)],shade=.94)
        strand([(113,117,60,10,9,41),(101,70,72,14,10,37),(86,14,83,10,9,30),
                (63,-21,88,6,4,26),(37,-33,89,.1,.1,24)])
        strand([(148,112,27,5,5,46),(161,24,20,6,6,53),(195,-94,12,5,4,61),
                (226,-184,24,2,2,50),(217,-244,34,.2,.2,55)],fine=True)


def fringe(model):
    # The central sweep reaches below the eyebrows, between the eyes.
    lock(model,'Parting',[
        (0,324,67,8,6),(-4,308,100,30,12),(-9,274,133,41,15),
        (-8,225,145,44,12),(-5,167,143,33,11),(5,128,138,17,9),
        (20,97,128,.1,.1)])
    lock(model,'Forelock wisp',[
        (-6,316,89,7,6),(-27,264,125,15,10),(-32,202,139,13,8),
        (-31,145,139,9,6),(-14,109,129,.1,.1)],.965)
    lock(model,'Left fringe',[
        (-4,324,67,9,6,-15),(-36,308,92,29,12,-18),(-65,265,121,36,14,-23),
        (-78,212,124,26,12,-25),(-92,164,112,15,11,-27),
        (-102,123,95,.1,.1,-24)])
    lock(model,'Right fringe',[
        (4,324,67,8,6,8),(38,304,99,30,13,12),(58,269,116,34,14,18),
        (74,219,123,29,12,22),(84,178,118,21,10,26),
        (94,150,106,11,7,31),(100,129,94,.1,.1,35)])
    lock(model,'Parting flick',[
        (3,324,77,3,3),(1,303,116,11,7),(2,266,153,13,6),
        (9,221,159,8,4),(33,186,147,.1,.1)])
    for s in (-1,1):
        def fan(points, label, **kw):
            lock(model,label,[(s*x,y,z,w,d,s*a) for x,y,z,w,d,a in points],**kw)
        # A single continuous cheek curve with a much thinner inner curl.
        fan([(7,323,69,9,6,22),(53,307,84,23,12,29),
             (97,266,94,31,16,36),(118,209,95,28,16,39),
             (129,155,89,27,17,38),(118,109,93,22,14,38),
             (95,80,104,11,8,32),(66,69,112,.1,.1,26)],'Cheek curl')
        fan([(9,324,54,9,5,38),(71,304,60,26,12,44),
             (117,252,64,30,16,56),(141,185,67,24,14,56),
             (143,123,57,21,14,54),(139,82,67,11,9,49),
             (112,54,83,.1,.1,39)],'Temple',shade=.94)
        fan([(72,289,69,6,5,33),(108,237,93,12,8,33),
             (117,174,92,11,9,32),(112,120,92,7,6,30),
             (78,86,104,.1,.1,27)],'Framing lock')
        fan([(18,325,55,3,3,28),(80,305,58,11,6,38),
             (134,250,37,11,7,54),(161,165,44,8,6,58),
             (166,108,48,6,4,52),(151,76,53,.15,.15,49)],'Flyaway')
        if s < 0:
            fan([(46,320,31,3,2,25),(103,288,43,6,5,40),
                 (168,217,81,7,5,50),(196,147,81,4,3,56),
                 (182,105,84,.1,.1,49)],'Silk wisp',fine=True)

    lock(model,'Crown tuft',[
        (5,313,70,5,5),(-8,342,60,11,6),(-5,365,61,11,7),
        (13,382,71,8,6),(38,384,76,4,4),(55,377,78,.12,.12)])


def clip(model):
    # Bevel the L, following the right temple. The corner is shared so the
    # metal reflects light along both legs without a seam on the front.
    border = [(0,0),(36,0),(36,14),(14,14),(14,89),(0,89)]
    inset = [(2,2),(34,2),(34,12),(12,12),(12,87),(2,87)]
    def place(a,b,d):
        return [121+.85*a-.11*b+.43*d,158-.04*a+.982*b+.06*d,115-.5*a+.018*b+.89*d]
    pts,colors,tri = [],[],[]
    # Duplicate side vertices to keep the broad front plane free of side
    # normals. Use warm enamel, a dark edge and a thin chamfer highlight.
    for ring,d,col in [(border,-9,'#4c2e24'),(border,1,'#633c24'),
                       (inset,3,'#ffd190'),(inset,3.15,'#df9c56')]:
        base = len(pts)
        for i,(a,b) in enumerate(ring):
            pts.append(place(a,b,d))
            if base == 12 and i in (0,5):
                colors.append('#fff0b0')
            elif base == 18 and i in (4,5):
                colors.append('#ffc670')
            else:
                colors.append(col)
            if base:
                k = base+i
                j = base+(i+1)%6
                tri.extend([(k-6,j-6,k),(k,j-6,j)])
    pts.extend(pts[-6:])
    colors.extend(colors[-6:])
    for face in [(0,1,2),(0,2,3),(0,3,5),(3,4,5)]:
        tri.extend([tuple(24+i for i in face),face[::-1]])
    model.avatar.add('Amber L', (np.array(pts)+[0,1120,0])*.001,tri,'#ffffff','head',colors)


def build(model):
    crown(model)
    waterfall(model)
    fringe(model)
    clip(model)
