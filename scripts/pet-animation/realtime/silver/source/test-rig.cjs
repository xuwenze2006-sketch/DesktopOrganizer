// Load the real bind pose, including secondary bones, without a WebGL context.
"use strict";
const {gunzipSync} = require("node:zlib");
const T = require("../../vendor/three.min.js");
global.window = {};
require("../avatar.js");
require("../motion.js");

const raw = gunzipSync(Buffer.from(window.StudyPet3D.avatarGzip, "base64"));
const model = JSON.parse(raw.toString("utf8", 20, 20 + raw.readUInt32LE(12)));
const point = (bone, y = 0) => bone.localToWorld(new T.Vector3(0,y,0));

function rig() {
  const scene = new T.Group();
  const bones = {};
  for (const node of model.skins[0].joints) {
    const joint = model.nodes[node], name = joint.name;
    const parent = model.nodes.find(p => p.children?.includes(node));
    const bone = bones[name] = new T.Bone();
    bone.name = name;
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

module.exports = {T, rig, point};
