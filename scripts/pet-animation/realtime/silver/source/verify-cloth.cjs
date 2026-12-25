// Actual dynamic vertex buffers from the silver VRM, without WebGL.
"use strict";
const assert = require("node:assert/strict");
const {rig,T} = require("./test-rig.cjs");

const layout = {
  "Knit pullover":[73,144,0,42],
  "Skirt folds":[23,224,0,16],
  "right sleeve":[89,72,7,65],
  "left sleeve":[89,72,7,65]
};
function snapshot(clothes) {
  return Object.fromEntries(Object.entries(clothes).map(([key,m]) =>
    [key,m.geometry.attributes.position.array.slice()]));
}
function distance(a,b) {
  let peak = 0;
  for (let i=0; i<a.length; i+=3) {
    const x=a[i]-b[i], y=a[i+1]-b[i+1], z=a[i+2]-b[i+2];
    peak = Math.max(peak,x*x+y*y+z*z);
  }
  return 1000*Math.sqrt(peak);
}

function inspect(clothes,base) {
  for (const [name,[rows,cols,first,last]] of Object.entries(layout)) {
    const g = clothes[name].geometry;
    const p = g.attributes.position.array, n = g.attributes.normal.array;
    const pin = i => assert.equal(p[i],base[name][i],name+" pin "+i);
    for (let i=0; i<3*first*cols; i++) pin(i);
    for (let i=3*last*cols; i<3*rows*cols; i++) pin(i);
    for (let j=0; j<cols; j++) for (let k=0; k<3; k++) {
      assert.equal(p[3*(rows*cols+cols-1-j)+k],p[j*3+k],name+" split edge");
    }
    assert(distance(p,base[name])<(name==="Skirt folds"?23.01:8.01),name+" outside envelope");
    const reference = g.clone();
    reference.computeVertexNormals();
    // Untouched rings retain authored normals computed before float32 export.
    // Compare the active region and its boundary to a full recomputation.
    const expected = reference.attributes.normal.array;
    const begin = Math.max(0,first-1)*cols*3, end = (last+2)*cols*3;
    assert(distance(expected.subarray(begin,end),n.subarray(begin,end))<.002,name+" stale shading");
    if (!first) {
      const cap = rows*cols*3, stop = cap+3*(cols+1);
      assert(distance(expected.subarray(cap,stop),n.subarray(cap,stop))<.002,name+" cap shading");
    }
  }
}

// Compare independent simulations at shared instants, including a reversal.
function trace(hz) {
  const {motion,clothes} = rig(), frames = [];
  motion.play("wave");
  for (let i=0; i<hz*2; i++) {
    if (i===hz/2) motion.gust();
    if (i===hz) motion.play("listen");
    motion.advance(1/hz);
    if ((i+1)%(hz/6)===0) frames.push(snapshot(clothes));
  }
  return frames;
}
const reference = trace(120);
for (const hz of [30,60,90,144]) {
  for (const [i,frame] of trace(hz).entries()) for (const key in frame)
    assert(distance(frame[key],reference[i][key])<.002,key+" frame drift at "+hz+" Hz");
}

const {motion,clothes,bones} = rig();
const base = snapshot(clothes);
motion.play("wave");
motion.advance(.55);
const wave = snapshot(clothes);
assert(distance(wave["right sleeve"],base["right sleeve"])>4);
inspect(clothes,base);
motion.setCloth(false);
motion.advance(0);
assert.deepEqual(snapshot(clothes),base);
motion.setCloth(true);
motion.advance(0);
assert.deepEqual(snapshot(clothes),wave);
motion.advance(0);
assert.deepEqual(snapshot(clothes),wave);

// Separate a gust from the motion of the wearer, down to the last pleat.
const calm = rig();
calm.motion.play("wave");
calm.motion.advance(.55);
motion.gust();
for (let i=0; i<4; i++) {
  motion.advance(.75);
  calm.motion.advance(.75);
  const positions = snapshot(clothes), still = snapshot(calm.clothes);
  inspect(clothes,base);
  for (const key in layout) {
    const mm = distance(positions[key],still[key]);
    if (!i) assert(mm>(key==="Skirt folds"?10:2),key+" does not respond to wind");
    if (i===3) assert(mm<.1,key+" oscillating after release "+mm);
  }
}
assert.deepEqual(snapshot(rig().clothes),base,"Contaminated bind pose");

// Sample both thighs against the deepest returns of the inner lining and
// outside pleats during overlapping gusts and gesture interruptions.
const skirt = clothes["Skirt folds"], pt = new T.Vector3();
const legs = ["left","right"].map(side => ({
  hip:bones[side+"UpperLeg"], knee:bones[side+"LowerLeg"],
  a:new T.Vector3(), b:new T.Vector3()
}));
let closest = Infinity;
for (let i=0; i<540; i++) {
  if (i%96===0) motion.gust();
  if (i%147===0) motion.play("wave");
  if (i%167===47) motion.play("listen");
  motion.advance(1/60);
  bones.hips.updateMatrixWorld(true);
  for (const {hip,knee,a,b} of legs) {
    a.setFromMatrixPosition(hip.matrixWorld);
    b.setFromMatrixPosition(knee.matrixWorld);
  }
  for (const row of [0,1,4,11,12,13,14]) for (let j=0; j<224; j+=14) {
    skirt.getVertexPosition(row*224+j+12,pt);
    const {a,b} = legs[pt.x>0?0:1];
    const t = (pt.y-b.y)/(a.y-b.y);
    if (t>.75) continue;
    const x = pt.x-b.x-(a.x-b.x)*t, z = pt.z-b.z-(a.z-b.z)*t;
    // Approximate the stocking profile in shoes.py with a tapered ellipse.
    const radius = Math.min(.060,.038+.047*t,.049+.0147*t);
    closest = Math.min(closest,Math.hypot(x,z/1.055)-radius);
  }
}
assert(closest>.0005,"Skirt too close to thigh: "+closest);
motion.advance(3600);
inspect(clothes,base);
console.log("PASS: cloth inertia, gust, reset, pause, normals, pins, cap continuity, 30–144 Hz, sampled thigh clearance (mm)",(closest*1000).toFixed(2));
