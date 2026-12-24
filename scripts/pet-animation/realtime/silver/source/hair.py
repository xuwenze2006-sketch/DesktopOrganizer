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
    colors = mix([64,49,51],[188,177,176],s**1.14)
    along = x+.04*np.sin(t*6+3*x)
    fibre = .017*np.cos(12*along)+.014*np.sin(19*along)
    colors *= 1+(fibre*s)[...,None]
    colors = mix(colors,[245,218,211],.09*bell((along+.52)/.11)*s)
    colors = mix(colors,[97,72,68],.24*bell((along-.79)/.065)*s)
    colors = mix(colors,[102,83,83],.18*t**8)
    colors = mix(colors,[79,59,56],.86*bell(t/.135))
    y = pos[:,:,1]
    gleam = bell((y-247+7*x+2*np.sin(8*x))/18)
    colors = mix(colors,[253,226,222],.32*gleam*s*(.81+.19*np.cos(13*x)))
    colors = mix(colors,[67,49,50],.54*bell((x+.95)/.034)*s)
    if name.startswith('Back'):
        # The inner face of each lock is visible at the nape. Carry its
        # strand pattern around the back instead of pooling into a solid tint.
        inner = np.clip(.5-.5*z,0,1)
        tones = mix([51,40,46],[92,79,84],inner**2.9)
        tones *= 1+(fibre*1.65-.39*bell((y-34)/122))[...,None]
        colors = mix(colors, tones, inner*.98)
    if name == 'Sidelock':
        colors = mix(colors,[94,72,78],.44*bell((y-78)/47))
    if name in ('Cheek curl','Temple'):
        # Pale reflected light on the exposed surface above the ear.
        colors = mix(colors,[232,209,200],.21*s*bell((y-214)/101))
    if name == 'Parting flick':
        colors = mix(colors,[245,220,208],.24*s)
    if name == 'Crown tuft':
        colors = mix(colors,[255,223,210],.43*bell((x-.2)/.38))
    # UV follows the swept surface from root to tip, including the seam.
    model.surface(name,pos,colors*shade,normals=normals,flip=True,uv=xyz(a,t))


def crown(model):
    a,t = grid(96,32)
    phi = (2*a-1)*np.pi
    h = np.cos(phi)
    length = 2.26 - 1.34*np.clip((h-.18)/.75,0,1)**1.32
    k = .001 + t*length
    n = xyz(np.sin(k)*np.sin(phi),np.cos(k),np.sin(k)*h)
    pos = n*[145,164,149]+[0,174,-10]
    c = mix([173,154,152],[60,43,41],.9*t**2.7)
    model.surface('Hair crown',pos,c,flip=True,normals=n,uv=xyz(a,t))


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
            (s*71,311,-11-c*76,29,14,180-a),
            (s*119+sweep*.22,265,-10-c*130,36,19,180-a),
            (s*144+sweep*.36,177,-12-c*156,35,20,180-a),
            (s*135+sweep*.38,74,-16-c*159,36,24,180-a),
            (s*142,-33,-41-c*132,43,28,180-a),
            (s*177,-163,-52-c*120,36,28,180-a),
            (s*172+sweep,-238,-49-c*110,33,20,180-a+7),
            (s*157+sweep,end+28,-37-c*92,17,13,180-a+16),
            (s*123+sweep,end,-24-c*85,.2,.2,180-a+31)
        ],.88+.069*np.cos(2*i))
    for side in [-1,1]:
        # Each front tail slides outside the sleeve as it passes the shoulder.
        def strand(points, **kw):
            lock(model,'Sidelock',[(side*x,y,z,w,d,side*a) for x,y,z,w,d,a in points],**kw)
        # Bridge the gap above the ear between the short fringe and the
        # first back lock. Start at the parting and tuck behind the side tail.
        strand([(8,328,40,4,4,66),(66,307-2*side,32,24,11,71),
                (121,261,21,31,17,74),(145,182,12,34,19,78),
                (142,94,8,32,17,79),(134,10,4,29,15,80),
                (154,-74,-2,21,13,85),(180,-151,-12,9,7,91),
                (173,-209,-28,.1,.1,92)],shade=.94)
        strand([(111,235,32,12,13,52),(132,153,47,23,18,50),
                (120,65,51,22,18,40),(109,-3,65,20,14,22),
                (107,-64,89,23,14,20),(98,-125,117,19,14,18),
                (95,-182,116,15,10,16),(117,-224+side*11,126,.1,.1,8)])
        strand([(132,227,38,10,8,57),(144,131,31,18,18,60),
                (144,12,21,20,19,57),(174,-93,10,24,19,47),
                (209,-201,14,20,13,39),(193+side*9,-316,43,.2,.2,22)],shade=.94)
        strand([(116,117,60,9,9,41),(103,70,68,11,9,37),(91,14,77,9,7,30),
                (80,-16,86,5,4,26),(68,-26,87,3,2,26),(55,-27,84,.1,.1,24)])
        # A loose inner ribbon tapers alongside the larger sweep.
        strand([(128,95,59,4,3,35),(141,22,65,5,4,36),
                (142,-42,86,4,4,29),(128,-89,113,2.2,2,23),
                (118,-119,125,.1,.1,15)],fine=True)
        strand([(148,112,27,5,5,46),(161,24,20,6,6,53),(195,-94,12,5,4,61),
                (226,-184,24,2,2,50),(217,-244,34,.2,.2,55)],fine=True)


def fringe(model):
    # The central sweep reaches below the eyebrows, between the eyes.
    lock(model,'Parting',[
        (16,321,82,3,3),(7,303,111,25,10),(-1,272,135,37,14),
        (-4,225,145,39,12),(-2,167,143,31,11),(4,128,138,18,9),
        (20,97,128,.1,.1)])
    lock(model,'Forelock wisp',[
        (11,317,82,3,2),(-26,264,127,16,8),(-39,204,136,12,7),
        (-34,145,136,7,5),(-14,107,129,.1,.1)],.965)
    lock(model,'Left fringe',[
        (15,317,80,9,6,-15),(-33,301,104,25,12,-18),(-68,260,121,31,14,-23),
        (-88,206,119,21,12,-25),(-96,166,109,10,9,-27),
        (-100,130,94,.1,.1,-24)])
    lock(model,'Right fringe',[
        (16,317,78,5,4,8),(43,300,102,26,13,12),(58,269,116,34,14,18),
        (76,219,123,28,12,22),(89,178,118,18,10,26),
        (96,150,106,10,7,31),(103,129,94,.1,.1,35)])
    lock(model,'Parting flick',[
        (15,321,85,1,1),(7,300,123,8,6),(1,266,153,11,6),
        (7,221,160,7,4),(34,187,148,.1,.1)])
    for s in (-1,1):
        def fan(points, label, **kw):
            lock(model,label,[(s*x,y,z,w,d,s*a) for x,y,z,w,d,a in points],**kw)
        # A single continuous cheek curve with a much thinner inner curl.
        fan([(s*12,324,69,9,6,22),(55,308-4*s,93,23,13,29),
             (101,266,101,32,17,36),(122,209,96,27,16,39),
             (132,155,89,27,17,38),(120,109,93,22,14,38),
             (96,79,107,11,8,32),(69,71,112,.1,.1,26)],'Cheek curl')
        fan([(s*12,325,54,9,5,38),(71,307-5*s,60,26,13,44),
             (122,262,64,28,16,56),(148,185,67,23,14,56),
             (154,123,57,19,14,54),(148,82,67,12,9,49),
             (126,52,83,.1,.1,39)],'Temple',shade=.94)
        fan([(72,289,69,6,5,33),(108,237,93,12,8,33),
             (117,174,92,11,9,32),(108,120,101,7,6,30),
             (82,89,112,.1,.1,27)],'Framing lock')
        fan([(s*13,325,55,3,3,28),(80,305-3*s,58,11,6,38),
             (134,250,37,11,7,54),(161,165,44,8,6,58),
             (166,108,48,6,4,52),(151,76,53,.15,.15,49)],'Flyaway')
        if s < 0:
            fan([(26,324,44,3,2,25),(105,292,65,6,5,40),
                 (165,213,84,7,5,50),(190,147,81,4,3,56),
                 (187,119,83,2,2,52),(172,107,84,.1,.1,49)],'Silk wisp',fine=True)

    lock(model,'Crown tuft',[
        (17,317,87,1,1),(4,342,66,11,6),(7,365,64,11,7),
        (27,380,71,8,6),(51,382,76,4,4),(67,375,78,.12,.12)])


def clip(model):
    # Bevel the L, following the right temple. The corner is shared so the
    # metal reflects light along both legs without a seam on the front.
    # Round the five outer corners and the inside elbow. Concentric rings
    # form a deep amber sidewall, a thin dark lip and a polished bevel.
    corners = [(3,3,180),(33,3,270),(33,11,0),(17,17,270),(11,86,0),(3,86,90)]
    rings = [(-10,0,'#401c12'),(-2,0,'#ab6031'),(0,0,'#482211'),
             (.3,.8,'#5d331d'),(1.8,1.6,'#ffde93'),(2,2,'#df924b')]
    pts,colors,tri = [],[],[]
    count = 6*5
    for layer,(d,inset,col) in enumerate(rings):
        for i,(x,y,angle) in enumerate(corners):
            inside = i==3
            radius = 3+inset if inside else 3-inset
            for arc in np.linspace(0,-90 if inside else 90,5):
                phi = np.deg2rad(angle+arc)
                a,b = x+radius*np.cos(phi),y+radius*np.sin(phi)
                pts.append([119+.97*a-.155*b+.43*d,155-.04*a+1.024*b+.06*d,
                            122-.5*a+.018*b+.89*d])
                if layer==4 and (b>86 or a<3):
                    colors.append('#fff9c6')
                elif layer==5 and b>80:
                    colors.append('#ffbc6b')
                else:
                    colors.append(col)
                if layer:
                    k = len(pts)-1
                    j = layer*count+(k+1)%count
                    tri.extend([(k-count,j-count,k),(k,j-count,j)])
    # The lower left fillet sees both legs of the L. Duplicate the front
    # rim so the flat enamel does not inherit the bevel's sloping normals.
    pts.extend(pts[-count:])
    colors.extend(colors[-count:])
    for i in range(1,count-1):
        tri.append((0,i+1,i))
        tri.append(tuple(len(pts)-count+j for j in (0,i,i+1)))
    model.avatar.add('Amber L', (np.array(pts)+[0,1120,0])*.001,tri,'#ffffff','head',colors)


def build(model):
    crown(model)
    waterfall(model)
    fringe(model)
    clip(model)
