// Node-only, 60 Hz motion audit. The limits follow Animama's public motion checks
// https://github.com/raymond-van/animama/blob/main/src/frontend/web/src/lib/avatar/motion-authoring/checks.ts#L119-L174
// We measure Silver's local joints (including hair), not Animama's canonical rig.
// Oscillation uses local rotation-vector components. No GPU or display timing here.
"use strict";
const assert = require("node:assert/strict");
const {T,rig} = require("./test-rig.cjs");
const hz = 60;

// Shortest rotation with its signed axis, measured in degrees.
function vector(q) {
  const v = new T.Vector3(q.x,q.y,q.z);
  const angle = 2*Math.atan2(v.length(),Math.abs(q.w));
  return v.setLength(T.MathUtils.radToDeg(q.w < 0 ? -angle : angle));
}

// Count a turn once the joint has travelled 1.5 degrees back from an
// extreme. Two overlapping spans of two cycles give one frequency estimate.
function rhythm(samples) {
  const turns = [];
  let peak = 0, low = 0, high = 0, direction = 0, fastest = 0;
  for (let i=1; i<samples.length; i++) {
    if (!direction) {
      if (samples[i] < samples[low]) low = i;
      if (samples[i] > samples[high]) high = i;
      if (samples[high]-samples[low] >= 1.5) {
        peak = i;
        direction = i===high ? 1 : -1;
      }
      continue;
    }
    const delta = samples[i]-samples[peak];
    if (direction*delta > 0) peak = i;
    else if (Math.abs(delta) >= 1.5) {
      turns.push(peak);
      direction = Math.sign(delta);
      peak = i;
      if (turns.length >= 6) {
        const span = turns.at(-1)-turns.at(-5)+turns.at(-2)-turns.at(-6);
        fastest = Math.max(fastest,4*hz/span);
      }
    }
  }
  return fastest;
}

function measure(name, seconds, drive) {
  const {motion,bones} = rig();
  const tracks = Object.values(bones).map(joint => ({
    joint, prev: joint.quaternion.clone(), velocities: [], angles: []
  }));
  // Only the right toe and left sole are planted during a heel raise.
  const feet = [bones.leftFoot,bones.rightToes].map(foot => [foot,foot.getWorldPosition(new T.Vector3())]);
  let slide = 0, lift = 0, speed = 0, accel = 0, pops = 0, stalls = 0, oscillation = 0;
  for (let i=0; i<seconds*hz; i++) {
    drive(motion,i);
    motion.advance(1/hz);
    for (const {joint,prev,velocities,angles} of tracks) {
      const q = joint.quaternion;
      assert(Math.abs(q.lengthSq()-1) < 1e-6, joint.name);
      const v = vector(prev.invert().multiply(q)).multiplyScalar(hz);
      prev.copy(q);
      if (i) accel = Math.max(accel,v.distanceTo(velocities[i-1])*hz);
      speed = Math.max(speed,v.length());
      velocities.push(v);
      angles.push(vector(q));
    }
    for (const [foot,origin] of feet) {
      const d = foot.getWorldPosition(new T.Vector3()).sub(origin);
      slide = Math.max(slide,1000*Math.hypot(d.x,d.z));
      lift = Math.max(lift,1000*Math.abs(d.y));
    }
  }
  const hair = tracks.filter(t => t.joint.name.startsWith("Hair_"));
  const activeHair = hair.filter(t => t.velocities.some(v => v.length()>.01)).length;
  assert.equal(activeHair,20, name+" missing hair response");
  for (const {velocities:v,angles} of tracks) {
    const s = v.map(step => step.length());
    for (let i=0; i<s.length; i++) {
      if (s[i] > 3*hz && s[i] > 4*Math.max(s[i-1]||0,s[i+1]||0)) pops++;
    }
    // Deliberate reversals do not count as pauses in a continuing move.
    const peak = window => window.reduce((a,b) => a.lengthSq() >= b.lengthSq() ? a : b);
    for (let i=1; i<s.length; i++) {
      if (s[i-1] < 8 || s[i] >= 8) continue;
      const start = i;
      while (i<s.length && s[i]<8) i++;
      if (i === s.length || i-start < .08*hz) continue;
      const a = peak(v.slice(Math.max(0,start-12),start)), b = peak(v.slice(i,i+12));
      if (a.length()>60 && b.length()>60 && a.dot(b) > .7*a.length()*b.length()) stalls++;
    }
    for (const axis of ["x","y","z"])
      oscillation = Math.max(oscillation,rhythm(angles.map(a => a[axis])));
  }
  const round = x => +x.toFixed(3);
  console.log(name, {joints:tracks.length, activeHair, speedDegSec:round(speed), accelDegSec2:round(accel),
    pops, stalls, fastestHz:round(oscillation), slideMm:round(slide), verticalMm:round(lift)});
  assert(speed>0 && speed<=360 && accel<=9000 && !pops && !stalls &&
    oscillation<=4 && slide<=20 && lift<=15, name+" outside motion limits");
}

measure("wave",5,(m,i) => { if (!i) m.play("wave"); });
measure("listen",5,(m,i) => { if (!i) m.play("listen"); });
measure("retarget",14,(m,i) => {
  if ([0,90,114,146,218,342,420,447,471].includes(i)) m.play("wave");
  if ([169,250,310,390,504].includes(i)) m.play("listen");
  if (i===200 || i===388) m.select(i===200,i===200?"puzzled":"neutral",false);
});
measure("pointer",14,(m,i) => {
  if (i<600) m.follow(Math.cos(i*.093),Math.sin(i*.079),1);
  if (i===600 || i===660) m.follow(i===600?1:-1,i===600?-1:1,1);
});
measure("idle",75,() => {});
console.log("PASS 60 Hz motion audit");
