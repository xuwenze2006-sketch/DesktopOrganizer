"""Layered locks. Each section is an ellipse tapered along an editable centreline."""
import numpy as np
from sculpt import bell, grid, mix, spline, unit, xyz

# A lock control point holds x, y, z, half breadth and depth (millimetres).
# The optional sixth value is its outward azimuth in degrees, measured from +Z.
def lock(model, name, points, shade=1., fine=False):
    a,t = grid(12 if fine else 34, 20 if fine else 40)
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
    normals = unit(normals*.3+base*.70)
    light = .5+.5*z
    s = np.clip(1.15*light-.17,0,1)
    colors = mix([88,67,84],[188,184,193],s**1.25)
    colors = mix(colors,[255,242,234],.29*bell((pos[:,:,1]-246+8*x)/18)*s)
    colors = mix(colors,[255,250,245],.23*bell((x+.53)/.085)*s)
    colors = mix(colors,[103,87,107],.24*bell((x-.68)/.056)*s)
    colors = mix(colors,[135,112,122],.18*bell((pos[:,:,1]-99)/65))
    colors = mix(colors,[88,66,74],.48*t**8)
    # Gentle transverse highlights, a few dark separators and a sharper tip.
    gleam = bell((pos[:,:,1]-241+7*x+3*np.sin(12*x))/5)
    colors = mix(colors,[255,249,238],.29*gleam*s)
    colors = mix(colors,[85,62,80],.57*bell((x+.884)/.075)*s)
    colors = mix(colors,[222,208,211],.19*bell((pos[:,:,1]-40)/90)*s)
    if name.startswith('Back'):
        # Inside layers sit in the soft shadow of the face and nape.
        colors = mix(colors, [69,52,64], .68*(1-s)*bell((pos[:,:,1]+8)/165))
    colors *= shade
    model.surface(name,pos,colors,normals=normals,flip=True)
    # Paint fine strands on the moving lock itself. Re-use the exact surface
    # samples to keep them tangent from the crown down to the pointed ends.
    if fine or name in ('Temple','Flyaway'):
        return
    seed = sum(ord(ch) for ch in name)
    u,v = grid(1,40)
    for j,(offset,tone,stroke) in enumerate((
            (-.98,'#75646e',.61),(.87,'#816c79',.61),(-.57,'#f6eae1',.65),
            (.32,'#ab959f',.38),(.39,'#d9c8ca',.43))):
        if name.startswith('Back') and j > 2:
            break
        q = .075+.055*np.cos(seed+j)*np.sin(v*np.pi)
        k = v*(.88+.055*np.sin(seed+j)) + q
        k = np.clip(k,0,.998)
        line = spline(points,k)
        b = spline(broad[:,0],k)
        n = spline(out[:,0],k)
        f = offset+.047*np.sin(6*k+seed+j)
        f = np.clip(f,-.976,.976)
        w = (u-.5)*stroke*np.sin(v*np.pi)**.55
        x0 = np.maximum(.08,line[:,:,3])*(1-.92*bell(k/.043))*f+w
        z0 = np.maximum(.08,line[:,:,4])*(1-.92*bell(k/.043))*np.sqrt(1-f*f)
        ribbon = line[:,:,:3]+b*x0[...,None]+n*(z0+.46)[...,None]
        model.surface('Strand', ribbon, tone, ink=True)


def crown(model):
    a,t = grid(96,32)
    phi = (2*a-1)*np.pi
    h = np.cos(phi)
    length = 2.26 - 1.34*np.clip((h-.18)/.75,0,1)**1.32
    k = .001 + t*length
    n = xyz(np.sin(k)*np.sin(phi),np.cos(k),np.sin(k)*h)
    pos = n*[159,169,157]+[0,173,-10]
    c = mix([190,183,187],[60,39,61],.9*t**2.7)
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
            (s*77,318,-11-c*76,29,15,180-a),
            (s*135+sweep*.22,270,-10-c*138,37,21,180-a),
            (s*162+sweep*.36,177,-12-c*164,38,22,180-a),
            (s*159+sweep*.38,74,-16-c*159,36,26,180-a),
            (s*161,-33,-41-c*132,41,28,180-a),
            (s*177,-163,-52-c*120,36,28,180-a),
            (s*172+sweep,-238,-49-c*110,33,20,180-a+7),
            (s*157+sweep,end+28,-37-c*92,17,13,180-a+16),
            (s*123+sweep,end,-24-c*85,.2,.2,180-a+31)
        ],.895+.062*np.cos(2*i))
    for side in [-1,1]:
        # Each front tail slides outside the sleeve as it passes the shoulder.
        def strand(points, **kw):
            lock(model,'Sidelock',[(side*x,y,z,w,d,side*a) for x,y,z,w,d,a in points],**kw)
        strand([(127,237,29,14,16,58),(153,153,52,28,25,53),
                (151,58,46,26,25,41),(152,-2,55,28,22,24),
                (165,-67,91,24,18,24),(181,-133,104,21,15,21),
                (175,-193,120,14,10,16),(146,-227+side*12,129,.2,.2,8)])
        strand([(147,231,31,12,10,52),(164,133,35,22,22,63),
                (173,18,29,24,20,57),(193,-76,38,21,19,52),
                (209,-186,47,18,12,42),(196+side*7,-265,59,.2,.2,25)],shade=.94)
        strand([(151,124,68,8,7,39),(139,51,76,12,10,37),(134,-12,81,10,9,30),
                (139,-74,94,7,5,26),(115,-119,96,.2,.2,24)])
        strand([(170,117,24,4,4,46),(183,17,22,5,5,53),(215,-83,12,4,4,61),
                (233,-169,11,2,2,50),(223,-224,22,.2,.2,55)],fine=True)


def fringe(model):
    lock(model,'Parting',[
        (-7,336,6,11,8),(-17,323,79,39,14),(-18,285,130,46,17),
        (-11,231,156,44,16),(-7,175,157,34,14),(5,135,149,20,11),
        (26,106,129,.1,.1)])
    lock(model,'Forelock wisp',[
        (-17,300,98,9,7),(-34,256,145,15,10),(-34,196,154,14,11),
        (-21,145,154,11,8),(-3,104,143,.2,.2)],.98)
    lock(model,'Left fringe',[
        (-19,338,12,13,8,-23),(-49,317,75,33,12,-21),(-74,277,112,38,14,-22),
        (-76,224,133,33,16,-24),(-85,179,129,22,13,-27),
        (-108,140,104,.2,.2,-24)])
    lock(model,'Inner fringe',[
        (-19,335,7,7,6,-12),(-35,311,94,21,12,-14),(-48,263,137,21,13,-16),
        (-51,208,156,18,12,-16),(-41,167,154,13,8,-12),(-23,133,147,.2,.2,-6)])
    lock(model,'Right fringe',[
        (0,335,8,11,9,8),(32,323,81,33,16,12),(53,289,125,42,17,18),
        (72,248,143,35,16,23),(84,207,138,24,14,27),
        (97,165,107,11,9,32),(114,144,97,.2,.2,36)])
    lock(model,'Parting flick',[
        (-3,338,9,8,6),(12,319,99,18,10),(18,289,143,21,13),
        (29,255,164,15,10),(57,222,153,.2,.2)])
    for s in [-1,1]:
        def fan(points, label, **kw):
            lock(model,label,[(s*x,y,z,w,d,s*a) for x,y,z,w,d,a in points],**kw)
        fan([(20,332,5,12,7,29),(72,320,60,30,14,34),
             (115,277,84,36,19,40),(142,211,86,36,21,45),
             (148,145,76,31,22,47),(134,94,81,25,17,43),
             (93,67+4*s,104,.2,.2,40)],'Cheek curl')
        fan([(33,332,-1,11,7,45),(97,310,37,30,14,51),
             (144,253,47,36,17,61),(163,180,43,30,15,65),
             (161,102,57,29,14,61),(134,54,79,19,14,44),
             (94,40+s*7,94,.1,.1,31)],'Temple')
        fan([(25,330,17,5,5,34),(77,315,83,15,10,36),
             (104,259,127,19,12,32),(114,190,117,17,12,30),
             (109,148,106,.2,.2,32)],'Framing lock')
        fan([(46,330,1,6,5,52),(111,305,29,7,7,59),
             (166,234,29,6,6,62),(183,159,19,5,5,58),
             (188,100,24,3.4,3,49),(173,77,27,.15,.15,51)],'Flyaway',fine=True)

    for side in [-1,1]:
        lock(model,'Inner temple',[
            (side*139,225,38,9,10,side*61),(side*151,141,29,31,20,side*66),
            (side*141,79,19,30,18,side*70),(side*127,39,24,22,15,side*53),
            (side*106,19,31,.2,.2,side*48)],.8)
        lock(model,'Cheek wisp',[
            (side*130,199,93,2,2),(side*139,146,100,4,4),
            (side*126,93,102,3,3),(side*102,79,111,.1,.1)],fine=True)
        lock(model,'Loose strand',[
            (side*125,256,70,2,2),(side*164,202,70,2,1.6),
            (side*180,120,60,2,1.5),(side*191,61,53,1,1),
            (side*187,34,59,.1,.1)],fine=True)
    lock(model,'Loose forelock',[
        (6,309,112,1,1),(8,278,145,2,2),(18,240,160,2,2),
        (31,217,162,.1,.1)],fine=True)
    lock(model,'Crown tuft',[
        (-6,331,8,6,5),(-14,362,7,9,7),(-4,392,10,12,8),
        (21,411,15,10,7),(50,416,18,5,4),(69,407,14,.12,.12)])


def clip(model):
    # Bevel the L, following the right temple. The corner is shared so the
    # metal reflects light along both legs without a seam on the front.
    border = [(0,0),(39,0),(39,15),(15,15),(15,86),(0,86)]
    inset = [(2,2),(37,2),(37,13),(13,13),(13,84),(2,84)]
    def place(a,b,d):
        return [127+.798*a-.226*b+.51*d,177+.205*a+.953*b+.11*d,126-.57*a+.185*b+.84*d]
    pts,colors,tri = [],[],[]
    for ring,d,col in [(border,-12,'#492929'),(border,3,'#9e5828'),(inset,6,'#ffdb84'),
                       (inset,6.15,'#ef9b32')]:
        base = len(pts)
        for i,(a,b) in enumerate(ring):
            pts.append(place(a,b,d))
            colors.append(col if i not in (0,5) or d<6 else '#ffe6a2')
            if base:
                k = base+i
                j = base+(i+1)%6
                tri.extend([(k-6,j-6,k),(k,j-6,j)])
    for face in [(0,1,2),(0,2,3),(0,3,5),(3,4,5)]:
        tri.extend([tuple(18+i for i in face),face[::-1]])
    model.avatar.add('Amber L', (np.array(pts)+[0,1120,0])*.001,tri,'#ffffff','head',colors)


def build(model):
    crown(model)
    waterfall(model)
    fringe(model)
    clip(model)
