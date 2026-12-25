// Probe the actual rendered vertices, independently of the collision proxies.
"use strict";
const assert = require("node:assert/strict");
const {rig,T} = require("./test-rig.cjs");
const {motion,clothes,bones} = rig();
const skirt = clothes["Skirt folds"], knit = clothes["Knit pullover"];
const right = clothes["right sleeve"], left = clothes["left sleeve"];
const vertex = (mesh,i) => mesh.getVertexPosition(i,new T.Vector3());
const at = i => vertex(skirt,i);
const contacts = [];
for (const row of [4,11,12,13]) for (let j=0; j<16; j++) {
  const id = k => row*224+(14*j+k)%224;
  for (const [lip,start] of [[9,5],[13,9],[9,13],[10,13]]) {
    const x=id(lip), y=id(start), z=id(start+1);
    const edge = new T.Line3(at(y),at(z));
    const point = at(x), t = edge.closestPointToPointParameter(point,true);
    const n = point.sub(edge.at(t,new T.Vector3()));
    const rest = n.length();
    contacts.push({x,y,z,n:n.normalize(),rest,t,j});
  }
}

// Check the whole turned hem against the skirt at the same height. Express
// both in the moving hip frame to avoid counting a lean as compression.
function waistClearance() {
  const hip = bones.hips.matrixWorld.clone().invert();
  const hem = Array.from({length:144},(_,j) => vertex(knit,j).applyMatrix4(hip));
  const waist = Array.from({length:224},(_,j) =>
    [at(19*224+j).applyMatrix4(hip),at(21*224+j).applyMatrix4(hip)]);
  let gap = Infinity;
  const v = new T.Vector3(), n = new T.Vector3();
  for (let i=0; i<144; i++) {
    const p = hem[i];
    v.subVectors(hem[(i+7)%144],hem[(i+137)%144]);
    n.set(-v.z,0,v.x).normalize();
    for (const [a,b] of waist) {
      v.lerpVectors(a,b,(p.y-a.y)/(b.y-a.y));
      gap = Math.min(gap,n.dot(v.subVectors(p,v)));
    }
  }
  return gap;
}

// Edge strain in the dynamic buffer, before the authored pose is added.
function strainCheck(mesh,count) {
  const position = mesh.geometry.attributes.position;
  const indices = mesh.geometry.index.array;
  const u = new T.Vector3(), v = new T.Vector3(), w = new T.Vector3();
  const faces = [];
  function read(i) {
    u.fromBufferAttribute(position,indices[i]);
    v.fromBufferAttribute(position,indices[i+1]);
    w.fromBufferAttribute(position,indices[i+2]);
    v.sub(u); w.sub(u);
    u.crossVectors(v,w);
  }
  for (let i=0; i<indices.length; i+=3) {
    if (indices[i]>=count) continue;
    read(i);
    faces.push({i,a:v.length(),b:w.length(),c:v.distanceTo(w),normal:u.clone()});
  }
  const bounded = ratio => ratio>.65 && ratio<1.29;
  return () => {
    for (const {i,a,b,c,normal} of faces) {
      read(i);
      if (u.dot(normal)<=0 || !bounded(v.length()/a) || !bounded(w.length()/b) ||
          !bounded(v.distanceTo(w)/c)) assert.fail("Distorted cloth face "+i);
    }
  };
}

const checkSkirt = strainCheck(skirt,16*224), checkKnit = strainCheck(knit,30*144);
let elbow = Infinity, underarm = Infinity, waist = Infinity, min = Infinity, max = 0;
const compressed = new Set();
motion.play("wave");
motion.gust();
for (let frame=0; frame<235; frame++) {
  if (frame===63) motion.play("listen");
  if (frame===82) motion.gust();
  motion.advance(1/60);
  bones.hips.updateMatrixWorld(true);
  elbow = Math.min(elbow,vertex(right,35*72+4).distanceTo(vertex(right,46*72+4)));
  underarm = Math.min(underarm,vertex(left,29*72+58).distanceTo(vertex(knit,17*144+40)));
  if (!(frame%4)) waist = Math.min(waist,waistClearance());
  checkKnit();
  checkSkirt();
  for (const {x,y,z,n,t,rest,j} of contacts) {
    const dir = n.clone().transformDirection(bones.Hem.matrixWorld);
    const gap = at(x).sub(at(y).lerp(at(z),t)).dot(dir)/rest;
    if (gap<.85) compressed.add(j);
    min = Math.min(min,gap);
    max = Math.max(max,gap);
  }
}
assert(elbow>.022 && elbow<.025,"Elbow fold "+elbow);
assert(underarm>.0095,"Sleeve against pullover "+underarm);
assert(waist>.0005,"Skirt through hem "+waist);
assert(min>.82 && max>1.3 && compressed.size>=6,"Missing pleat contact or response");
console.log("PASS: minimum elbow / sleeve to knit / waistband gaps (mm)",
  ...[elbow,underarm,waist].map(x => (1000*x).toFixed(2)));
console.log("Pleat gap / rest",min.toFixed(3),max.toFixed(3),"compressed folds",compressed.size);
