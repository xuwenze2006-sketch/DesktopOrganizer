"""Layered locks. Each section is an ellipse tapered along an editable centreline."""
import numpy as np
from sculpt import bell, grid, mix, portrait, spline, unit, xyz

# Thin locks sweep across the forehead like arched ribbons. Keep a closed
# cross-section so the edge is visible at grazing angles.
FRINGE = {'Parting','Forelock wisp','Left fringe','Right fringe','Parting flick',
          'Split tip','Temple wisp'}


def rig():
    """Extra joints in model metres. Keep the human skeleton independent."""
    yield "Hair_Tuft", "head", (.012,1.458,.061)
    yield "Hair_Fringe", "head", (0,1.407,.090)
    for side,sign in (("L",1),("R",-1)):
        yield "Hair_Temple"+side, "head", (sign*.090,1.365,.065)
        yield "Hair_Front"+side, "chest", (sign*.094,1.214,.072)
    # The shoulder is the transition from roots on the skull to hanging
    # hair. Two pivots per bundle let the ends settle independently.
    for i in range(-3,4):
        base = "Hair_Back"+str(i+3)
        x = .124*np.sin(.46*i)
        z = -.082-.064*np.cos(.46*i)
        yield base, "chest", (x,1.202,z)
        yield base+"_Tip", base, (1.21*x,.998,z-.013)
    yield "Hem", "hips", (0,.817,0)


def bundle(name, vertices):
    """Group each fine wisp with its parent so the layers stay together."""
    if name.startswith("Back fall"):
        lane = int(name.split()[-1])
        return "Hair_Back"+str((lane+7)//3+1)
    side = "L" if vertices[:,0].mean() > 0 else "R"
    if name == "Sidelock":
        end = vertices[:,1].min()
        if end < .94:
            return "Hair_Back"+("6" if side == "L" else "0")
        if end < 1.15:
            return "Hair_Front"+side
    if name in FRINGE:
        return "Hair_Fringe"
    if name == "Crown tuft":
        return "Hair_Tuft"
    if name in {"Cheek curl","Temple","Framing lock","Flyaway","Silk wisp","Sidelock"}:
        return "Hair_Temple"+side


# A lock control point holds x, y, z, half breadth and depth (millimetres).
# The optional sixth value is its outward azimuth in degrees, measured from +Z.
def lock(model, name, points, shade=1., fine=False):
    long = name == 'Sidelock' or name.startswith('Back')
    n = 12 if fine else 32 if name.startswith('Back') else 54
    a,t = grid(n, 36 if fine and long else 24 if fine else 56 if long else 42)
    p = spline(points,t)
    c = p[:,:,:3]
    if name == "Sidelock" and c[-1,0,2] > 100:
        # Let the three front strands glide over the new collar silhouette.
        lower = np.clip((-c[:,:,1]-30)/136,0,1)
        c[:,:,2] += 28*lower*lower*(3-2*lower)
    tangent = unit(np.gradient(c,axis=0))
    angle = np.deg2rad(p[:,:,5]) if p.shape[2]==6 else 0
    broad = unit(np.cross(xyz(np.sin(angle),0,np.cos(angle)), tangent))
    out = unit(np.cross(tangent,broad))
    theta = a*2*np.pi
    x,z = np.sin(theta),np.cos(theta)
    # Tapered, slightly convex edges keep the surface readable in profile.
    width = np.maximum(.05,p[:,:,3]) * (1-.92*bell(t/.043))
    depth = np.maximum(.05,p[:,:,4]) * (1-.92*bell(t/.043))
    if long:
        depth *= 1-.46*t**2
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
    if long:
        # Flatten the specular ridge on the broad face of a lock.
        normals = unit(mix(normals,base,.32*bell((t-.62)/.28)))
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
        tones = mix([77,61,66],[119,100,105],inner**2.3)
        tones *= 1+(fibre*1.75-.36*bell((y-34)/125))[...,None]
        colors = mix(colors, tones, inner*.98)
    if name == 'Sidelock':
        colors = mix(colors,[94,72,78],.34*bell((y-78)/47))
    if long:
        # Longitudinal brushwork with a softer edge and translucent tips.
        lift = np.clip((-y+50)/430,0,1)
        stroke = along+.07*np.sin(9*t+pos[:,:,0]*.015)
        colors = mix(colors,[174,143,141],.31*lift*(1-s)+.16*t**6)
        colors = mix(colors,[247,227,219],s*(.15*bell((stroke+.41)/.15)+.15*t**3))
        colors = mix(colors,[109,81,81],.21*s*bell((stroke-.38)/.055))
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
    # The nape is continuous. Lower down, alternate between a shorter
    # underlayer and longer outward sweeps with a delayed, finer return.
    for i in range(-6,7):
        a = i*14+3*np.sin(i*1.66)
        s,c = np.sin(np.deg2rad(a)),np.cos(np.deg2rad(a))
        end = -609+37*np.sin(2.32*i)+62*s*s+10*s
        # Tighten the arc of the shorter locks, leaving room to turn.
        turn = min(148,(-end-342)*.61)
        sweep = 12*np.cos(i*1.76)+4
        curl = 36*np.sin(i*1.25+.5)
        lane = 8*np.cos(i*2.65)
        # Keep the underlayer behind the higher shoulder as the head
        # turns. The sleeve leans farther back on the supporting side.
        clearance = (34+10*s)*s**4
        lock(model,'Back fall '+str(i),[
            (s*7,331,-13-c*10,9,8,180-a),
            (s*71,311,-11-c*76,29,14,180-a),
            (s*119+sweep*.22,265,-10-c*130,36,19,180-a),
            (s*144+sweep*.36,177,-12-c*156,35,20,180-a),
            (s*135+sweep*.38,74,-16-c*159,36,24,180-a),
            (s*154,-45,-74-c*105-.81*clearance,38,23,180-a),
            (s*195,-204,-91-c*103-clearance,48,29,180-a),
            (s*238+sweep*.7,-342,-102-c*106+lane-.45*clearance,49,27,179-a),
            (s*264+sweep,end+turn,-107-c*106+lane,41,21,184-a),
            (s*265+sweep+curl*.3,end+.61*turn,-99-c*106+lane,29,14,188-a),
            (s*248+sweep+curl*.81,end+.29*turn,-83-c*109,15,8,191-a),
            (s*218+sweep+curl*1.14,end+.088*turn,-68-c*117,5,3,195-a),
            (s*184+sweep+curl*1.28,end,-64-c*117,.1,.1,198-a)
        ],.925+.041*np.cos(2*i))
        # A few ribbons peel away from the outer surface, following the
        # parent lock before their lighter tips swing free.
        if i in (-4,-1,2,4):
            lock(model,'Back fall wisp '+str(i),[
                (s*134,98,-15-c*145,3,2,180-a),
                (s*179,-153,-90-c*119,6,3,180-a),
                (s*244+sweep,-320,-106-c*128,9,4,180-a),
                (s*269+sweep+12,end+turn,-113-c*130,9,4,180-a),
                (s*273+sweep+curl*.35+17,end+turn*.54,-110-c*132,6,3,186-a),
                (s*254+sweep+curl+21,end+turn*.16,-98-c*123,4,2,191-a),
                (s*204+sweep+curl*1.28+18,end-9,-78-c*117,.1,.1,195-a)
            ],shade=.98,fine=True)
    for side in (-1,1):
        def strand(points, **kw):
            lock(model,'Sidelock',[(side*x,y,z,w,d,side*a) for x,y,z,w,d,a in points],**kw)
        # Bridge the gap above the ear between the short fringe and the
        # first back lock. Turn behind the shoulder before splitting.
        strand([(8,328,40,4,4,66),(66,307-2*side,32,24,11,71),
                (121,261,21,31,17,74),(145,182,12,34,19,78),
                (142,94,8,32,17,79),(138,10,-16,27,15,80),
                (161,-73,-98-3*side,21,16,85),(185,-125,-121-6*side,22,15,88),
                (217,-242,-124,21,14,91),
                (248,-408,-110,19,14,91),(231,-510,-72,.1,.1,92)],shade=.94)
        # A flat cheek ribbon on each side follows the clavicle and
        # lifts off the knit. The two ends overlap at different heights.
        end = -246+side*16
        strand([(111,235,32,12,13,52),(132,153,47,23,18,50),
                (124,65,51,23,16,41),(126,2,70,22,14,31),
                (127,-52,103,22,12,27),(118+5*side,-108,136,21,10,22),
                (105+8*side,-153,151,19,8,15),(99+9*side,end+57,158,14,6,10),
                (103+8*side,end+23,162,7,3.7,2),(119+7*side,end,159,.1,.1,-8)])
        strand([(132,142,41,4,3,51),(124,39,65,8,5,37),
                (131,-44,103,8,5,26),(129,-94,129,7,4,24),
                (127+7*side,-134,145,6,3,17),(123+9*side,end+64,153,4,2,13),
                (127+8*side,end+32,154,2,1,7),(139+7*side,end+13,150,.1,.1,0)],fine=True)
        strand([(120,76,61,3,2,39),(110,9,77,5,3,35),
                (108,-55,114,4,2,28),(99,-99,143,3,1.7,23),
                (83+7*side,-160,150,2.5,1.2,17),(78+8*side,-198,150,.1,.1,12)],fine=True)
        strand([(116,117,60,9,9,41),(112,70,62,10,8,37),(99,14,73,8,6,30),
                (88,-14,86,5,4,26),(73,-24,87,2.5,2,26),(60,-26,84,.1,.1,24)])
        # Leave air between the returning edge and a finer outer strand.
        # Their extrema are offset vertically, so they separate in profile.
        drift = 14*side
        behind = 1 if side > 0 else 0
        strand([(132,227,38,10,8,57),(144,131,31,18,18,60),
                (151,12,4,22,17,57),(166,-49,-81+.5*side,20,16,65),
                (188,-99,-112-.5*side,23,16,64),
                (212,-171,-120-7*side,27,18,67),(260+drift,-340,-114,31,16,55),
                (289+drift,-441,-94,26,12,43),(294+drift,-500,-74,21,9,35),
                (281+drift,-549,-58-4*behind,13,6,27),(252+drift,-577,-49-4*behind,5,3,19),
                (226+drift,-587,-45,.1,.1,15)])
        # Leave space for the gathered sleeve when the left arm swings back.
        strand([(141,129,19,4,3,46),(153,14,9,7,6,53),(187,-92,-97-3*side,8,5,57),
                (230,-185,-109,8,5,61),(281+drift,-332,-107,8,4,57),
                (321+drift,-444,-72-9*behind,7,3,50),(324+drift,-516,-45-23*behind,5,2.5,45),
                (305+drift,-556,-32-26*behind,3,1.5,34),(283+drift,-570,-22-26*behind,.1,.1,25)],fine=True)
        strand([(159,-28,-72,3,2,55),(198,-157,-116,5,3,61),
                (271+drift,-296,-130,4,2,65),(321+drift,-395,-106,3,1.5,56),
                (346+drift,-479+12*side,-83,2,1,49),
                (330+drift,-548+18*side,-66,.1,.1,41)],fine=True)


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
