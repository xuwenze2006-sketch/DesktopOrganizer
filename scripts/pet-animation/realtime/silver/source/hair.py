"""Layered locks. Each section is an ellipse tapered along an editable centreline."""
import numpy as np
from sculpt import bell, grid, mix, portrait, spline, unit, xyz

# Thin locks sweep across the forehead like arched ribbons. Keep a closed
# cross-section so the edge is visible at grazing angles.
FRINGE = {'Parting','Forelock wisp','Left fringe','Right fringe','Parting flick',
          'Split tip','Temple wisp'}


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
    if name in FRINGE:
        # Keep the root full, then fan out horizontally and curl the edges
        # back. The last fifth of the lock narrows to a fine flexible tip.
        depth *= 1-.61*np.minimum(1,t*1.6)**2
        curl = (.18*width*x*x)*np.minimum(1,t*2)
        c = c-out*curl[...,None]
    pos = c+broad*(x*width)[...,None]+out*(z*depth)[...,None]
    normals = unit(out*(z*width)[...,None]+broad*(x*depth)[...,None])
    radial = unit((pos-[0,175,-7])/[165,165,175])
    vertical = unit((pos-[0,0,-5])*[1,0,1])
    base = mix(vertical,radial,np.clip((pos[:,:,1]-150)/150,0,1))
    if name in FRINGE:
        normals = unit(.55*normals+.29*base+.16*broad*x[...,None])
    else:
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
        tones = mix([40,33,40],[86,76,83],inner**2.9)
        tones *= 1+(fibre*1.65-.39*bell((y-34)/122))[...,None]
        colors = mix(colors, tones, inner*.98)
    if name == 'Sidelock':
        colors = mix(colors,[94,72,78],.44*bell((y-78)/47))
    if name in ('Cheek curl','Temple'):
        # Pale reflected light on the exposed surface above the ear.
        colors = mix(colors,[232,209,200],.21*s*bell((y-214)/101))
    if name in FRINGE:
        # Keep a broad light plane between the dark valley at the root
        # and a thin, warm reflected edge near the cheek.
        face = np.maximum(0,z)
        colors = mix(colors,[201,186,181],.48*face**.45*bell((t-.63)/.36))
        colors = mix(colors,[239,201,177],.22*face*t**5)
        colors = mix(colors,[105,81,81],.28*bell((along+.81)/.072)*face)
        colors = mix(colors,[251,228,216],.22*bell((along+.67)/.075)*face)
    if name in ('Cheek curl','Temple','Right fringe'):
        # A warm, soft-edged imprint under the two arms of the gold clip.
        px,py,pz = pos.transpose(2,0,1)
        dx = px-122+.15*(py-151)
        dy = py-151
        upright = np.hypot(dx-np.clip(dx,0,12),dy-np.clip(dy,0,86))
        foot = np.hypot(dx-np.clip(dx,0,32),dy-np.clip(dy,0,12))
        cast = bell(np.minimum(upright,foot)/6.5)*np.clip((pz-56)/26,0,1)
        colors = mix(colors,[69,42,43],.5*cast)
    if name == 'Parting flick':
        colors = mix(colors,[238,218,211],.11*s*t)
    if name in ('Parting','Left fringe','Right fringe'):
        # Darken the narrow valleys near the seam. Leave a pale sliver
        # alongside the seam, as on the raised edge of a brush stroke.
        colors = mix(colors,[65,47,50],.41*bell((t-.28)/.18)*bell((np.abs(x)-.88)/.19))
    if name == 'Crown tuft':
        colors = mix(colors,[255,223,210],.25*bell((x-.2)/.38)*t)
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
        end = -615+offset+92*abs(s)**2
        lock(model,'Back fall '+str(i),[
            (s*7,331,-13-c*10,9,8,180-a),
            (s*71,311,-11-c*76,29,14,180-a),
            (s*119+sweep*.22,265,-10-c*130,36,19,180-a),
            (s*144+sweep*.36,177,-12-c*156,35,20,180-a),
            (s*135+sweep*.38,74,-16-c*159,36,24,180-a),
            (s*156,-45,-74-c*105,46,27,180-a),
            (s*212,-212,-103-c*116,60,35,180-a),
            (s*269+sweep,-347,-122-c*102,59,33,180-a+4),
            (s*275+sweep,end+108,-114-c*105,54,27,180-a+8),
            (s*249+sweep,end+42,-99-c*111,31,15,180-a+16),
            (s*197+sweep,end,-89-c*111,.2,.2,180-a+31)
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
                (167,-101,-56,27,18,85),(204,-242,-90,22,14,91),
                (246,-404,-96,.1,.1,92)],shade=.94)
        strand([(111,235,32,12,13,52),(132,153,47,23,18,50),
                (120,65,51,22,18,40),(117,2,68,21,14,22),
                (116,-63,109,23,16,20),(111,-137,137,21,14,18),
                (103,-209,150,16,11,16),(121,-285+side*11,138,.1,.1,8)])
        strand([(132,227,38,10,8,57),(144,131,31,18,18,60),
                (145,12,21,20,19,57),(215,-168,-71,33,19,47),
                (289,-347,-74,32,16,45),(304,-447,-74,31,15,38),
                (291,-519,-62,24,12,32),
                (255+side*6,-571,-46,.2,.2,22)],shade=.94)
        strand([(116,117,60,9,9,41),(112,70,62,10,8,37),(99,14,73,8,6,30),
                (83,-16,86,5,4,26),(68,-26,87,3,2,26),(55,-27,84,.1,.1,24)])
        # A loose inner ribbon tapers alongside the larger sweep.
        strand([(127,102,46,2,2,35),(141,22,65,5,4,36),
                (142,-42,87,4,4,29),(132,-119,125,3,3,23),
                (111,-197,136,.1,.1,15)],fine=True)
        strand([(148,112,27,5,5,46),(161,24,20,6,6,53),(218,-156,-42,6,5,61),
                (320,-379,-61,5,4,50),(319,-500,-52,.2,.2,55)],fine=True)


def fringe(model):
    # Asymmetric arcs leave the eyebrows visible through the two openings.
    lock(model,'Parting',[
        (16,319,83,3,3),(8,302,114,24,11),(-1,274,137,35,14),
        (-5,229,149,40,13),(0,181,149,36,11),(4,143,144,26,8),
        (7,116,138,13,4),(18,99,131,.08,.08)])
    lock(model,'Forelock wisp',[
        (10,317,82,4,4),(-26,267,130,15,9),(-38,212,141,12,8),
        (-36,169,141,11,6),(-28,130,139,7,3),(-12,106,131,.08,.07)],.99)
    lock(model,'Split tip',[
        (-23,174,141,3,3),(-16,144,141,6,3),(-9,122,136,6,2),
        (0,103,132,.06,.06)],fine=True)
    lock(model,'Left fringe',[
        (15,317,80,8,6,-15),(-34,299,108,22,11,-18),(-66,261,123,27,14,-23),
        (-84,215,125,23,11,-25),(-90,174,114,15,8,-27),
        (-95,147,102,7,5,-24),(-100,128,95,.08,.05,-24)])
    lock(model,'Right fringe',[
        (16,317,78,5,4,8),(40,298,104,23,13,12),(57,267,121,30,14,18),
        (72,229,131,29,13,22),(85,183,126,20,9,26),
        (97,152,114,11,6,31),(106,124,97,.06,.06,35)])
    lock(model,'Temple wisp',[
        (56,223,128,4,4,21),(64,189,129,6,4,23),
        (79,158,119,4,3,25),(94,133,106,.07,.06,29)],fine=True)
    lock(model,'Parting flick',[
        (14,318,88,1,1),(4,303,128,6,5),(-7,266,155,10,6),
        (-4,230,161,8,5),(10,201,157,5,3),(28,187,152,.08,.05)])
    for s in (-1,1):
        def fan(points, label, **kw):
            lock(model,label,[(s*x,y,z,w,d,s*a) for x,y,z,w,d,a in points],**kw)
        # A single continuous cheek curve with a much thinner inner curl.
        fan([(s*12,324,69,9,6,22),(54,307-3*s,94,23,13,29),
             (99,266,98,29,16,36),(120,209,100,27,15,39),
             (131,155,93,26,15,38),(121,111,98,21,13,38),
             (97,84,108,13,8,32),(82,74,114,6,4,28),(66,73,114,.1,.1,26)],'Cheek curl')
        fan([(s*12,325,54,9,5,38),(70,304-4*s,65,27,14,44),
             (122,262,64,28,16,56),(148,185,67,23,14,56),
             (154,123,57,19,14,54),(149,82,67,12,9,49),
             (140,63,76,6,4,44),(123,55,83,.1,.1,39)],'Temple',shade=.94)
        fan([(72,289,69,6,5,33),(108,237,93,12,8,33),
             (117,174,92,11,9,32),(109,120,99,7,6,30),
             (82,89,111,.1,.1,27)],'Framing lock')
        fan([(s*13,324,55,3,3,28),(80,300-3*s,58,11,6,38),
             (134,250,37,11,7,54),(158,165,44,8,6,58),
             (163,108,48,6,4,52),(148,76,53,.15,.15,49)],'Flyaway')
        if s < 0:
            fan([(-11,322,63,1,1,21),(34,326,62,8,5,28),(92,301,78,10,6,36),
                 (151,250,88,8,5,46),(190,184,89,6,4,53),
                 (199,145,94,4,3,54),(194,121,91,2.6,2,52),(179,107,90,.1,.1,49)],'Silk wisp')

    lock(model,'Crown tuft',[
        (16,318,86,1,1),(3,342,66,10,6),(7,365,64,11,7),
        (27,381,71,8,6),(51,383,76,4,4),(67,376,78,.12,.12)])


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
                            123-.5*a+.042*b+.89*d])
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
    model.avatar.add('Amber L', portrait(np.array(pts)),tri,'#ffffff','head',colors)


def build(model):
    crown(model)
    waterfall(model)
    fringe(model)
    clip(model)
