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
  const foot = point(bones.leftFoot), toe = point(bones.rightFoot);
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
    }
    motion.advance(1/rate);
    assert(point(bones.leftFoot).equals(foot) && point(bones.rightFoot).equals(toe));
    const tip = point(bones.rightHand, -.115);
    speed = Math.max(speed, rate*tip.distanceTo(previous));
    previous = tip;
    const {happy, blink, surprised, puzzled, openHand, glanceLeft, glanceRight} = values;
    assert(Object.values(values).every(k => k >= 0 && k <= 1));
    assert(happy+blink+surprised+puzzled+glanceLeft+glanceRight <= 1.000001);
    if (i === rate) assert(openHand > .97 && tip.y > 1.24 && tip.x < -.1);
    if (i % (rate/6) === 0) path.push(tip, point(bones.head), point(bones.leftHand));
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

const {motion, bones} = rig();
motion.play("wave", .62);
motion.advance(.33);
motion.play("listen");
assert.equal(motion.action, "listen");
motion.advance(1.33);
const stopped = point(bones.head);
motion.advance(0);
assert(point(bones.head).equals(stopped));
console.log("PASS: 30–144 Hz joint paths, plant, gesture transitions, expression blend and pause.");
