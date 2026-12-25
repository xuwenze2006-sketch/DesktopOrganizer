// Load the real bind pose, including secondary bones, without a WebGL context.
"use strict";
const {gunzipSync} = require("node:zlib");
const T = require("../../vendor/three.min.js");
global.window = {};
require("../avatar.js");
require("../contact-wasm.js");
require("../triangles.js");
require("../cloth.js");
require("../motion.js");

const raw = gunzipSync(Buffer.from(window.StudyPet3D.avatarGzip, "base64"));
const model = JSON.parse(raw.toString("utf8", 20, 20 + raw.readUInt32LE(12)));
const point = (bone, y = 0) => bone.localToWorld(new T.Vector3(0,y,0));

// Read tightly packed attributes straight from the shipped GLB.
function attribute(index) {
  const a = model.accessors[index], view = model.bufferViews[a.bufferView];
  const width = {SCALAR:1,VEC3:3,VEC4:4}[a.type];
  const type = {5121:Uint8Array,5123:Uint16Array,5126:Float32Array}[a.componentType];
  const offset = raw.byteOffset+28+raw.readUInt32LE(12)+view.byteOffset;
  return new T.BufferAttribute(new type(raw.buffer,offset,a.count*width),width,a.normalized);
}

function rig(extraMeshes = []) {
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
  const clothes = {}, extra = {};
  scene.updateMatrixWorld(true);
  const skeleton = new T.Skeleton(model.skins[0].joints.map(node => bones[model.nodes[node].name]));
  for (const mesh of model.meshes) {
    const names = mesh.extras?.targetNames;
    const garment = names?.some(name => name.startsWith("cloth"));
    if (!garment && !extraMeshes.includes(mesh.name)) continue;
    const p = mesh.primitives[0], g = new T.BufferGeometry();
    g.setIndex(attribute(p.indices));
    g.setAttribute("position",attribute(p.attributes.POSITION));
    g.setAttribute("normal",attribute(p.attributes.NORMAL));
    g.setAttribute("skinIndex",attribute(p.attributes.JOINTS_0));
    g.setAttribute("skinWeight",attribute(p.attributes.WEIGHTS_0));
    g.morphTargetsRelative = true;
    if (p.targets) g.morphAttributes.position = p.targets.map((target,i) => {
      const a = attribute(target.POSITION);
      a.name = names[i];
      return a;
    });
    const node = new T.SkinnedMesh(g);
    (garment ? clothes : extra)[mesh.name] = node;
    node.bind(skeleton,new T.Matrix4());
    scene.add(node);
  }
  const values = {};
  const motion = window.StudyPet3D.createSilverMotion(T, {
    scene, humanoid: {getRawBoneNode: name => bones[name]},
    expressionManager: {setValue(name, k) { values[name] = k; }, update() {}}
  });
  motion.select(false, "neutral", true);
  motion.advance(0);
  return {bones, values, motion, clothes, extra};
}

module.exports = {T, rig, point};
