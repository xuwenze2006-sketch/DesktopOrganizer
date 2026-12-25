// Exercise the shipped joint offsets with the same Three.js math as the preview.
// No browser, GPU, desktop integration or extra npm dependencies are needed.
"use strict";

const assert = require("node:assert/strict");
const {T,rig,point} = require("./test-rig.cjs");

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
    if (i % (rate/6) === 0) path.push(tip, point(bones.head), point(bones.leftHand), point(bones.hips),
      point(bones.leftLowerLeg),point(bones.rightLowerLeg),point(bones.rightFoot),
      point(bones.Hair_Back3_Tip,-.16),point(bones.Hair_Tuft,.05),point(bones.Hem,-.2));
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
  const foot = bones.leftFoot, ankle = point(foot), toe = point(bones.rightToes);
  const rotation = foot.getWorldQuaternion(new T.Quaternion());
  return () => {
    assert(point(foot).distanceTo(ankle) < 1e-8);
    assert(foot.getWorldQuaternion(new T.Quaternion()).angleTo(rotation) < 1e-7);
    assert(point(bones.rightToes).distanceTo(toe) < 1e-8);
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
  assert(left < -.040 && right > .013 && right-left < .074);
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
  const resting = point(forearm).sub(point(shoulder)).angleTo(point(hand).sub(point(forearm)));
  assert(T.MathUtils.radToDeg(resting) < 26, "Arm is already folded at rest");
  let previous = point(hand,-.115), velocity = new T.Vector3();
  const turns = [], extremes = [];
  for (let i=1; i<=480; i++) {
    motion.advance(1/120);
    const tip = point(hand,-.115), v = tip.clone().sub(previous).multiplyScalar(120);
    assert(v.distanceTo(velocity)*120 < 14, "Fingertip acceleration spike");
    const palm = new T.Vector3(0,-1,0).applyEuler(new T.Euler(-.16,0,0));
    palm.applyQuaternion(hand.getWorldQuaternion(new T.Quaternion()));
    assert(T.MathUtils.radToDeg(palm.angleTo(point(hand).sub(point(forearm)))) < 25, "Bent wrist");
    assert(point(hand).z+.115*palm.z < .33, "Wave reaches too far forward");
    if (i === 180) assert(point(bones.hips).x-start.x > .007);
    if (i >= 134 && i <= 288) {
      const arm = point(forearm).sub(point(shoulder));
      const bend = T.MathUtils.radToDeg(arm.angleTo(point(hand).sub(point(forearm))));
      assert(bend > 90 && bend < 111);
      assert(arm.x < -.08 && arm.z < .12, "Elbow lifted straight ahead");
      // Inverse of the back-of-hand direction in hands.py, right wrist.
      const normal = new T.Vector3(1,0,0).applyEuler(new T.Euler(-.16,.51,0));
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

function checkClothing() {
  const {bones, motion, clothes} = rig();
  const sleeve = clothes["right sleeve"], knit = clothes["Knit pullover"], skirt = clothes["Skirt folds"];
  function amount(item, key) {
    return item.morphTargetInfluences[item.morphTargetDictionary[key]];
  }
  // The knit has eight stripes, with nine samples per repeat. Check both
  // triangles on each panel through the bend, after morphing and skinning.
  const cols = 8*9, rings = Array.from({length:16*cols},() => new T.Vector3());
  const x = new T.Vector3(), y = new T.Vector3(), a = new T.Vector3(), b = new T.Vector3();
  motion.play("wave");
  for (let frame=1; frame<=240; frame++) {
    motion.advance(1/60);
    bones.hips.updateMatrixWorld(true);
    rings.forEach((v,i) => sleeve.getVertexPosition(33*cols+i,v));
    for (let i=0; i<rings.length-cols; i++) {
      const j = i%cols===cols-1 ? i-cols+1 : i+1;
      const p = rings[i], q = rings[j], r = rings[i+cols], s = rings[j+cols];
      a.crossVectors(x.subVectors(q,p),y.subVectors(r,p));
      b.crossVectors(x.subVectors(r,s),y.subVectors(q,s));
      assert(a.dot(b)>0, "Inverted elbow fold at frame "+frame);
    }
    if (frame===90) {
      assert(amount(sleeve,"clothBendRight")>.95 && amount(knit,"clothReach")>.95);
      assert(amount(skirt,"clothSweep")>.4);
    }
  }
  assert.equal(amount(knit,"clothReach"),0);
  assert.equal(amount(sleeve,"clothBendRight"),0);
  motion.play("listen");
  motion.advance(1.47);
  assert(amount(knit,"clothLean")>.8 && amount(skirt,"clothDrape")>.18);
  const pose = Object.values(clothes).flatMap(node => node.morphTargetInfluences);
  motion.advance(0);
  assert.deepEqual(Object.values(clothes).flatMap(node => node.morphTargetInfluences),pose);
}

// Compare to an idle control to remove the ongoing breathing and sway.
function checkSettling() {
  const a = rig(), b = rig();
  a.motion.follow(1,1,1);
  const delta = key => T.MathUtils.radToDeg(a.bones[key].quaternion.angleTo(b.bones[key].quaternion));
  for (let i=1; i<=138; i++) {
    if (i === 39) a.motion.follow(0,0,0);
    a.motion.advance(1/60);
    b.motion.advance(1/60);
    if (i === 27) assert(delta("Hair_Back3") > 1 && delta("Hair_TempleL") > .5);
    if (i === 88) {
      assert(delta("head") < .001 && delta("Hair_Fringe") < .01);
      assert(delta("Hair_Back3_Tip") > .15, "Long hair stopped with the head");
      const tip = point(a.bones.Hair_Back3_Tip,-.16);
      a.motion.advance(0);
      assert(tip.equals(point(a.bones.Hair_Back3_Tip,-.16)), "Paused solver drifted");
    }
  }
  for (const key of Object.keys(a.bones)) {
    if (key.startsWith("Hair_")) assert(delta(key) < .01, key+" continued ringing");
  }
}

// Check the skinned stockings and sole as well as the IK targets. A knee
// can move correctly while its stocking is still bound to the ankle.
function checkLegs() {
  const {motion,bones,extra} = rig(["right shoe","left tights","right tights"]);
  motion.setCloth(false);
  const check = checkFeet(bones);
  const shoe = extra["right shoe"], p = new T.Vector3();
  const left = extra["left tights"], right = extra["right tights"];
  const knee = point(bones.rightLowerLeg), support = point(bones.leftLowerLeg);
  let heelLow=Infinity, heelHigh=-Infinity, gap=Infinity;
  let wave=0, listen=0, idle=0;
  const centre = point(bones.hips).x;
  let planted=0, raised=0;
  for (let frame=0;frame<60*41;frame++) {
    if (frame===0) motion.play("wave");
    if (frame===240) motion.play("listen");
    motion.advance(1/60);
    check();
    if (frame%4) continue;
    bones.hips.updateMatrixWorld(true);
    let floor=Infinity;
    for (let i=0;i<shoe.geometry.attributes.position.count;i++)
      floor=Math.min(floor,shoe.getVertexPosition(i,p).y);
    assert(Math.abs(floor)<1e-6,"Rolling sole lost the ground: "+floor);
    const heel=shoe.getVertexPosition(3*72+36,p).y;
    heelLow=Math.min(heelLow,heel);
    heelHigh=Math.max(heelHigh,heel);
    const shift = point(bones.hips).x-centre;
    if (frame>480 && shift<-.04) {
      // The right heel must land before that leg accepts the weight.
      assert(Math.abs(heel)<1e-6 && point(bones.leftLowerLeg).z-support.z>.020);
      planted++;
    }
    if (frame>480 && shift>.014 && heel>.015) {
      assert(point(bones.rightLowerLeg).z-knee.z>.025);
      raised++;
    }
    for (let row=34;row<60;row++) {
      let l=Infinity, r=-Infinity;
      for (let i=row*48;i<(row+1)*48;i++) {
        l=Math.min(l,left.getVertexPosition(i,p).x);
        r=Math.max(r,right.getVertexPosition(i,p).x);
      }
      gap=Math.min(gap,l-r);
    }
    const outward=knee.x-point(bones.rightLowerLeg).x;
    if (frame<240) wave=Math.max(wave,outward);
    else if (frame<480) listen=Math.max(listen,point(bones.leftLowerLeg).z-support.z);
    else idle=Math.max(idle,outward);
  }
  assert(planted>15 && raised>15,"Both legs should carry the weight in turn");
  assert(gap>.010,"Knee clearance: "+gap);
  assert(Math.abs(heelLow)<1e-6 && heelHigh<.030,"Heel must settle between lifts");
  assert(heelHigh-heelLow>.015 && wave>.015 && listen>.024 && idle>.010,
    "Leg travel (heel, wave, listen, idle): "+[heelHigh-heelLow,wave,listen,idle]);
}

checkLegs();
checkClothing();
checkSettling();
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
console.log("PASS: 30–144 Hz joint paths, elbow folds, wrist alignment, knit and pleat response, hair settling, knee travel and foot contact, wrist rhythm, palm orientation, gaze response, interrupted and repeated gestures, 75 s idle, expression blend and pause.");
