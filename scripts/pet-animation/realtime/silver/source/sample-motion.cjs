// Offline motion reference for Blender. Use the same rig and cues as the stage.
"use strict";
const {rig,point} = require("./test-rig.cjs");
const {createHash} = require("node:crypto");
const {gunzipSync} = require("node:zlib");
const {bones,motion,values,clothes} = rig();
const fps = 30;
const frames = [];
const raw = gunzipSync(Buffer.from(window.StudyPet3D.avatarGzip,"base64"));
const sha256 = createHash("sha256").update(raw).digest("hex");

// Export the authored cloth shape keys, without the temporary collision
// displacements. Those are recomputed on the actual topology in the viewer.
motion.setCloth(false);
function sample() {
  const keys = {...values};
  for (const mesh of Object.values(clothes))
    for (const [name,i] of Object.entries(mesh.morphTargetDictionary))
      keys[name] = mesh.morphTargetInfluences[i];
  const pose = {};
  for (const [name,b] of Object.entries(bones))
    pose[name] = [point(b).toArray(),b.quaternion.toArray()];
  frames.push({pose, keys});
}

// Frame zero matches the four orthographic views prepared for Tripo.
for (const [side,s] of [["left",1],["right",-1]]) {
  bones[side+"UpperArm"].rotation.set(0,0,s*.49);
  bones[side+"LowerArm"].quaternion.identity();
  bones[side+"Hand"].quaternion.identity();
}
bones.head.quaternion.identity();
bones.neck.quaternion.identity();
sample();
motion.play("wave");
// Include both directions of the idle transfer and the heel settling back.
for (let i=0;i<fps*22;i++) {
  if (i===3*fps) motion.play("listen");
  motion.advance(i===0 ? 0 : 1/fps);
  sample();
}
process.stdout.write(JSON.stringify({fps,sha256,frames}));
