// Exercise the shipped joint offsets with the same Three.js math as the preview.
// No browser, GPU, desktop integration or extra npm dependencies are needed.
"use strict";

const assert = require("node:assert/strict");
const {gunzipSync} = require("node:zlib");
const T = require("../../vendor/three.min.js");
global.window = {};
require("../avatar.js");
require("../motion.js");

const raw = gunzipSync(Buffer.from(window.StudyPet3D.avatarGzip, "base64"));
const model = JSON.parse(raw.toString("utf8", 20, 20 + raw.readUInt32LE(12)));
const {humanBones} = model.extensions.VRMC_vrm.humanoid;
const point = (bone, y = 0) => bone.localToWorld(new T.Vector3(0,y,0));

function rig() {
  const scene = new T.Group();
  const bones = {};
  for (const [name, {node}] of Object.entries(humanBones)) {
    const joint = model.nodes[node];
    const parent = model.nodes.find(p => p.children?.includes(node));
    const bone = bones[name] = new T.Bone();
    bone.position.fromArray(joint.translation);
    (parent ? bones[parent.name] : scene).add(bone);
  }
  const values = {};
  const motion = window.StudyPet3D.createSilverMotion(T, {
    scene, humanoid: {getRawBoneNode: name => bones[name]},
    expressionManager: {setValue(name, k) { values[name] = k; }, update() {}}
  });
  motion.select(false, "neutral", true);
  motion.advance(0);
  return {bones, values, motion};
}

function trace(rate, interrupt) {
  const {motion, bones, values} = rig();
  const check = checkFeet(bones);
  const path = [];
  motion.play("wave");
  let previous = point(bones.rightHand, -.115);
  let speed = 0;
  for (let i = 1; i <= rate*9; i++) {
    if (i === rate*4 + 1) motion.play("listen");
    if (interrupt) {
      if (i === rate*1.5 + 1) motion.play("listen");
      if (i === rate*2 + 1) motion.play("wave");
      if (i === rate*3 + 1) motion.select(true, "puzzled", false);
      if (i === rate*5 + 1) motion.select(false, "neutral", false);
      if (i === rate*7.5 + 1) motion.follow(.8,-.8,1);
      if (i === rate*8 + 1) motion.follow(-.7,.54,1);
    }
    motion.advance(1/rate);
    check();
    const tip = point(bones.rightHand, -.115);
    speed = Math.max(speed, rate*tip.distanceTo(previous));
    previous = tip;
    checkWeights(values);
    if (i === rate) assert(values.openHand > .97 && tip.y > 1.24 && tip.x < -.1);
    if (i % (rate/6) === 0) path.push(tip, point(bones.head), point(bones.leftHand), point(bones.hips));
  }
  assert.equal(motion.action, "");
  assert.equal(values.openHand, 0);
  assert(speed < 3, "Abrupt hand movement: " + speed);
  return path;
}

for (const interrupt of [false,true]) {
  const reference = trace(120, interrupt);
  for (const hz of [30,60,90,144]) {
    const samples = trace(hz, interrupt);
    for (const [i, p] of samples.entries())
      assert(p.distanceTo(reference[i]) < 1e-7, "Motion changed at " + hz + " Hz, point " + i);
  }
}

function checkWeights(values) {
  const {openHand, ...face} = values;
  assert(Object.values(values).every(k => k >= 0 && k <= 1));
  assert(Object.values(face).reduce((a,b) => a+b,0) <= 1.000001);
  assert(openHand <= 1);
}

function checkFeet(bones) {
  const anchors = [bones.leftFoot,bones.rightFoot].map(foot => ({
    foot, ankle: point(foot), toe: foot.localToWorld(new T.Vector3(.032,-.074,.145)),
    rotation: foot.getWorldQuaternion(new T.Quaternion())
  }));
  return () => {
    for (const {foot, ankle, toe, rotation} of anchors) {
      assert(point(foot).distanceTo(ankle) < 1e-8);
      assert(foot.localToWorld(new T.Vector3(.032,-.074,.145)).distanceTo(toe) < 1e-8);
      assert(foot.getWorldQuaternion(new T.Quaternion()).angleTo(rotation) < 1e-7);
    }
  };
}

function checkInterrupts() {
  const {motion,bones,values} = rig();
  const check = checkFeet(bones);
  motion.play("wave");
  motion.advance(1.5);
  const fingertip = () => point(bones.rightHand,-.115);
  const height = fingertip().y;
  let closed = 0;
  // Hold the wave by tapping, not the smile. Neither a second wind-up
  // nor a frozen expression should be needed to continue waving.
  for (let i=0; i<720; i++) {
    if (i%30 === 0) motion.play("wave");
    motion.advance(1/120);
    assert(fingertip().y > height-.065);
    closed = values.happy+values.blink > .90 ? closed+1 : 0;
    assert(closed < 65);
    checkWeights(values);
    check();
  }
  motion.play("listen");
  motion.advance(.19);
  assert(values.puzzled > .01 && values.openHand > .7, "Eye response must overlap arm release");
  motion.advance(3.31); // 11 s, a glance used to overflow the expression budget here.
  motion.play("listen");
  motion.advance(.14);
  checkWeights(values);

  // Retarget a moving pose at a nonzero slope. A position-only fade
  // would stop the fingertip for a frame and spike the acceleration.
  motion.advance(4);
  motion.select(true,"happy",false);
  const dt = 1/480;
  motion.advance(.16-dt);
  const a = fingertip();
  motion.advance(dt);
  const b = fingertip();
  motion.select(false,"surprised",false);
  motion.advance(dt);
  const c = fingertip();
  assert(b.distanceTo(a)/dt > .08);
  assert(c.sub(b).sub(b.sub(a)).length()/(dt*dt) < 5);
}

function checkLongIdle() {
  const {motion,bones,values} = rig();
  const check = checkFeet(bones);
  const rest = bones.hips.position.clone();
  let left = 0, right = 0;
  for (let i=0; i<60*75; i++) {
    if (i%480 === 0) motion.follow(1,-1,1);
    if (i%480 === 61) motion.follow(-1,1,1);
    motion.advance(1/60);
    const dx = bones.hips.position.x-rest.x;
    left = Math.min(left,dx);
    right = Math.max(right,dx);
    if (i===12) assert(values.glanceUp > .35 && values.glanceLeft > .35);
    if (i===74) assert(values.glanceDown > .35 && values.glanceRight > .35);
    check();
    checkWeights(values);
  }
  assert(left < -.01 && right > .009 && right-left < .035);
}

// Measure opposite target steps in parallel to remove the independent
// breathing and idle gaze. Eyes should lead, then head, neck and torso.
function checkTracking() {
  const a = rig(), b = rig();
  a.motion.follow(1,1,1);
  b.motion.follow(-1,-1,1);
  const degrees = (bone, axis) =>
    T.MathUtils.radToDeg(a.bones[bone].rotation[axis]-b.bones[bone].rotation[axis])/2;
  const total = axis => ["head","neck","spine","chest"].reduce((sum,key) => sum+degrees(key,axis),0);
  let yaw = 0, pitch = 0;
  for (let i=1; i<=60; i++) {
    a.motion.advance(1/60);
    b.motion.advance(1/60);
    const y = total("y"), p = total("x");
    assert(y >= yaw-1e-8 && p >= pitch-1e-8);
    assert(y-yaw < 1 && p-pitch < .7);
    yaw = y;
    pitch = p;
    if (i === 6) assert(a.values.glanceLeft > .35 && b.values.glanceUp > .30 && yaw < 1);
    if (i === 12) assert(degrees("head","y") > degrees("neck","y") && degrees("neck","y") > degrees("chest","y"));
    if (i === 21) assert(yaw < 11 && pitch < 8);
    if (i === 29) assert(yaw > 12 && pitch > 8.3);
  }
  assert(Math.abs(yaw-13) < .5 && Math.abs(pitch-9.2) < .5);
}

function checkWave() {
  const {motion,bones} = rig();
  motion.play("wave");
  const {rightHand: hand, rightLowerArm: forearm, rightUpperArm: shoulder} = bones;
  const start = point(bones.hips);
  let previous = point(hand,-.115), velocity = new T.Vector3();
  const turns = [], extremes = [];
  for (let i=1; i<=480; i++) {
    motion.advance(1/120);
    const tip = point(hand,-.115), v = tip.clone().sub(previous).multiplyScalar(120);
    assert(v.distanceTo(velocity)*120 < 14, "Fingertip acceleration spike");
    if (i === 180) assert(point(bones.hips).x-start.x > .007);
    if (i >= 134 && i <= 288) {
      const arm = point(forearm).sub(point(shoulder));
      const bend = T.MathUtils.radToDeg(arm.angleTo(point(hand).sub(point(forearm))));
      assert(bend > 90 && bend < 111);
      // Inverse of the back-of-hand direction in hands.py, right wrist.
      const normal = new T.Vector3(1,0,0).applyEuler(new T.Euler(-.055,.51,0));
      normal.applyQuaternion(hand.getWorldQuaternion(new T.Quaternion()));
      assert(normal.z > .98 && tip.y > 1.27, "Palm turned away or hand dropped");
      if (v.x*velocity.x < 0) {
        turns.push(i);
        extremes.push(previous.clone());
      }
    }
    previous = tip;
    velocity = v;
  }
  assert.equal(turns.length,4);
  const wide = extremes[0].x-extremes[1].x, small = extremes[2].x-extremes[3].x;
  assert(wide > .075 && small > .045 && small < wide*.85);
  assert(extremes[0].y-extremes[1].y > .025, "Hand should trace a shallow arc");
  assert(Math.abs(extremes[0].z-extremes[1].z) < .025, "Fingers should sweep across, not into the screen");
  for (let i=2; i<turns.length; i++) {
    const frequency = 120/(turns[i]-turns[i-2]);
    assert(frequency > 1 && frequency < 2, "Uneven waving rhythm");
  }
}

checkTracking();
checkWave();
checkInterrupts();
checkLongIdle();

const {motion, bones} = rig();
motion.play("wave", .62);
motion.advance(.33);
motion.play("listen");
assert.equal(motion.action, "listen");
motion.advance(1.33);
const stopped = point(bones.head);
motion.advance(0);
assert(point(bones.head).equals(stopped));
console.log("PASS: 30–144 Hz joint paths, planted shoes, wrist rhythm, palm orientation, gaze response, interrupted and repeated gestures, 75 s idle, expression blend and pause.");
