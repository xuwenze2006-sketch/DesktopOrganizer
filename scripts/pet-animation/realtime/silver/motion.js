(() => {
  "use strict";

  // Times are in seconds. The first two derivatives vanish at either end,
  // including when a gesture is released early to make room for another.
  function ease(t, start, end) {
    const x = Math.min(1, Math.max(0, (t - start) / (end - start)));
    return Math.min(1, x*x*x*(10 + x*(6*x - 15)));
  }
  const arc = (t, a, b, c, d) => ease(t, a, b) * (1 - ease(t, c, d));
  const faces = ["happy", "blink", "puzzled", "surprised"];
  const durations = {wave: 3.96, listen: 3.68};
  const sin = Math.sin;

  // A channel is a series of target changes, convolved with the same
  // smooth step. Retargeting keeps the unfinished part of the previous
  // step, so both velocity and acceleration survive a reversal. Since
  // the kernel is nonnegative the output stays within the input range.
  function channel(duration, initial = 0) {
    const keys = [];
    let base = initial;
    function set(time, value) {
      while (keys.length && keys.at(-1).time >= time) keys.pop();
      if (value !== (keys.at(-1)?.value ?? base)) keys.push({time, value});
    }
    function read(time) {
      // Keep a short history for the follow-through of the hair and fabric.
      while (keys.length && keys[0].time + duration < time - .4) base = keys.shift().value;
      let value = base, last = base;
      for (const key of keys) {
        if (key.time > time) break;
        value += (key.value - last)*ease(time-key.time, 0, duration);
        last = key.value;
      }
      return value;
    }
    return {read, set, reset(value) { keys.length = 0; base = value; }};
  }

  // Targets for one two-beat phrase. Times are in seconds from the
  // start of the forearm sweep. The wrist turns around the palm normal
  // rather than tipping the fingers towards and away from the viewer.
  const greeting = [
    // Angles in radians. Fingers is the fraction of curl restored.
    {time:0,    arm: .115, wrist: .26, shoulder:-.046, fingers:.03, chin:-.028},
    {time:.34,  arm:-.131, wrist:-.28, shoulder: .038, fingers:.00, chin: .048},
    {time:.74,  arm: .088, wrist: .21, shoulder:-.021, fingers:.12, chin: .031},
    {time:1.12, arm:-.082, wrist:-.18, shoulder: .016, fingers:.05, chin: .004},
  ];
  function sweep(at, column) {
    // Overlap neighbouring transitions to carry momentum through each
    // turn. Sample the previous beat across the seam on a repeated wave.
    const cycle = 1.54, blend = .51;
    const t = (at%cycle+cycle)%cycle;
    let value = greeting.at(-2)[column], last = value;
    for (let i=-1; i<greeting.length; i++) {
      const target = greeting.at(i);
      const start = target.time - (i < 0 ? cycle : 0);
      value += (target[column]-last)*ease(t,start,start+blend);
      last = target[column];
    }
    return value;
  }

  // Solve the two links in the hips' parent space. The left sole is
  // planted; the right shoe rolls around its authored toe contact.
  function plantedStance(T,bone) {
    const hips = bone("hips"), origin = hips.position.clone();
    const legs = ["left","right"].map(side => {
      const thigh = bone(side+"UpperLeg"), shin = bone(side+"LowerLeg"), foot = bone(side+"Foot");
      const u = shin.position, v = foot.position;
      const span = u.clone().add(v);
      const ankle = origin.clone().add(thigh.position).add(span);
      const toe = bone(side+"Toes").position;
      const pole = u.clone().projectOnPlane(span);
      const radius = pole.length();
      return {thigh,shin,foot,ankle,toe,radius,pole:pole.normalize(),
        a:u.lengthSq(),b:v.lengthSq(),upper:u.clone().normalize(),lower:v.clone().normalize()};
    });
    const [support,free] = legs;
    const up = new T.Vector3(0,1,0);
    const across = new T.Vector3(free.toe.z,0,-free.toe.x).normalize();
    const span = new T.Vector3(), knee = new T.Vector3(), ankle = new T.Vector3();
    const inverse = new T.Quaternion(), shoe = new T.Quaternion(), calf = new T.Quaternion();
    // Height limit for a given bend. Radius is the knee's distance
    // from the line between the hip and the planted ankle.
    function height(leg, radius) {
      const length = Math.sqrt(leg.a-radius**2)+Math.sqrt(leg.b-radius**2);
      span.copy(leg.thigh.position).applyQuaternion(hips.quaternion).add(hips.position).sub(leg.ankle);
      return Math.sqrt(length*length-span.x*span.x-span.z*span.z)-span.y;
    }
    return (shift, tilt, sink, forward, heel, swing) => {
      hips.rotation.set(0,-.76*shift,tilt,"YXZ");
      inverse.copy(hips.quaternion).invert();
      hips.position.copy(origin);
      hips.position.x -= shift;
      hips.position.z += forward;
      // Limit reach before either knee locks. Blend the two height
      // limits over the last 3 mm to avoid a snap during handover.
      const l = height(support,support.radius+sink), r = height(free,.019);
      hips.position.y += Math.min(l,r)-Math.max(0,.003-Math.abs(l-r))**2/.012;
      for (const leg of legs) {
        const {thigh,shin,foot,upper,lower,toe,pole,a,b} = leg;
        ankle.copy(leg.ankle);
        shoe.identity();
        if (leg === free) {
          shoe.setFromAxisAngle(across,heel);
          ankle.add(toe).sub(span.copy(toe).applyQuaternion(shoe));
        }
        span.copy(thigh.position).applyQuaternion(hips.quaternion).add(hips.position);
        span.subVectors(ankle,span);
        const d = span.length(), h = (d*d+a-b)/(2*d);
        span.divideScalar(d);
        knee.copy(pole);
        // Guide the knee independently of the shoe. Even with the heel
        // lifted the toe stays planted and does not swivel on the ground.
        knee.applyAxisAngle(up,leg === free ? swing : 7*sink);
        knee.projectOnPlane(span).setLength(Math.sqrt(Math.max(0,a-h*h))).addScaledVector(span,h);
        calf.setFromUnitVectors(lower,span.multiplyScalar(d).sub(knee).normalize());
        thigh.quaternion.setFromUnitVectors(upper,knee.normalize());
        shin.quaternion.copy(thigh.quaternion).invert().multiply(calf);
        thigh.quaternion.premultiply(inverse);
        foot.quaternion.copy(calf).invert().multiply(shoe);
      }
    };
  }

  // A fixed clock keeps the bend and overshoot independent of display Hz.
  // A change in the attachment's motion gives the lock a short impulse.
  // Gravity (rest), stiffness and damping then bring it back to the body.
  const physicsHz = 120;
  function spring(omega, damping, gain, limit) {
    let position = 0, previous = 0, velocity = 0, lastDrive = 0;
    return {
      step(rest, drive) {
        const acceleration = omega*omega*(rest-position)-2*damping*omega*velocity;
        velocity += acceleration/physicsHz + gain*(drive-lastDrive);
        lastDrive = drive;
        previous = position;
        position += velocity/physicsHz;
        return position;
      },
      read(fraction) {
        return limit*Math.tanh((previous+(position-previous)*fraction)/limit);
      }
    };
  }

  // Shape keys carry cloth volume and matching normal changes. Cache
  // their slots once, independently of the VRM facial expression mixer.
  function clothControls(scene) {
    const slots = {};
    scene.traverse(node => {
      if (!node.isSkinnedMesh) return;
      for (const [key,index] of Object.entries(node.morphTargetDictionary || {}))
        if (key.startsWith("cloth")) slots[key] = value => { node.morphTargetInfluences[index] = value; };
    });
    return slots;
  }

  function secondaryMotion(scene) {
    const joints = [];
    function pair(name, omega, damping, gain, limit) {
      const bone = scene.getObjectByName(name);
      const x = spring(omega, damping, gain, limit), z = spring(omega, damping, gain, limit);
      joints.push({bone, x, z});
      return {x,z};
    }
    const falls = Array.from({length:7}, (_, i) => {
      const lane = (i-3)/3, speed = 1.6*lane*lane + .35*lane;
      return {lane, upper: pair("Hair_Back"+i, 13+speed,.64,7,.095),
        tip: pair("Hair_Back"+i+"_Tip", 9+speed,.54,5,.105)};
    });
    const sides = ["L","R"].map((side,i) => ({
      sign: i ? -1 : 1,
      lock: pair("Hair_Front"+side, 18+i,.69,6,.05),
      temple: pair("Hair_Temple"+side, 22+i,.66,11,.062)
    }));
    const tuft = pair("Hair_Tuft",19,.48,26,.18);
    const bang = pair("Hair_Fringe",27,.74,10,.045);
    const hem = pair("Hem",13,.67,12,.043);
    return {
      step(spine, chest, neck, head, shift) {
        const roll = spine.z+chest.z, lean = spine.x+chest.x;
        const yaw = head.y+neck.y+.055, nod = head.x+neck.x+.015;
        const tilt = head.z+neck.z-.056;
        // The back follows the shoulders. A turn carries the two edges
        // in opposite depth directions. The ends lag behind the midpoints.
        for (const {lane, upper, tip} of falls) {
          // The outer locks rest on the sleeves. Only the centre hangs
          // freely forward when leaning towards the viewer.
          const support = Math.min(1,1.8*Math.abs(lane));
          const depth = (-.66*lean+.12*nod)*(1-support)+.15*Math.abs(lane)*lean;
          const x = upper.x.step(depth, nod+lean-.48*lane*yaw);
          const z = upper.z.step(-.74*roll-.11*tilt, .69*yaw-.61*tilt-2.8*shift);
          tip.x.step(-.55*(x+lean), -x);
          tip.z.step(-.54*(z+roll), -z);
        }
        for (const {sign,lock,temple} of sides) {
          lock.x.step(-.32*lean, -.59*nod-.35*sign*yaw);
          lock.z.step(-.38*roll-.064*tilt, -.54*yaw-.55*tilt-1.7*shift);
          temple.x.step(-.08*nod, -nod-.35*sign*yaw);
          temple.z.step(-.09*tilt, -.65*yaw-tilt);
        }
        bang.x.step(-.04*nod, -.75*nod);
        bang.z.step(-.06*tilt, -.7*yaw-tilt);
        tuft.x.step(0, -nod-lean);
        tuft.z.step(0, .55*yaw-tilt-roll);
        hem.x.step(-.18*lean,-1.38*lean);
        hem.z.step(-.29*roll,-7.1*shift-.86*roll);
      },
      draw(fraction) {
        for (const {bone,x,z} of joints) bone.rotation.set(x.read(fraction),0,z.read(fraction));
      }
    };
  }

  window.StudyPet3D.createSilverMotion = function (T, vrm) {
    const bone = name => vrm.humanoid.getRawBoneNode(name);
    const spine = bone("spine"), chest = bone("chest"), neck = bone("neck"), head = bone("head");
    const upper = bone("rightUpperArm"), lower = bone("rightLowerArm"), wrist = bone("rightHand");
    const other = bone("leftUpperArm"), elbow = bone("leftLowerArm"), hand = bone("leftHand");
    const stance = plantedStance(T,bone);
    const secondary = secondaryMotion(vrm.scene);
    const cloth = clothControls(vrm.scene);
    const fabric = window.StudyPet3D.createSilverCloth(T, vrm.scene, physicsHz);
    const hem = vrm.scene.getObjectByName("Hem");
    const axis = wrist.position.clone().normalize();
    const twist = new T.Quaternion();
    // Bind-space right palm direction from the wrist in source/hands.py.
    const palmAxis = new T.Vector3(1,0,0).applyEuler(new T.Euler(-.16,.51,0));
    const chinDelay = .106;
    const tilt = channel(.43);
    const poses = Object.fromEntries(faces.map(key => [key,channel(.29)]));
    const eyes = channel(.18), vertical = channel(.19), turn = channel(.51), pitch = channel(.55);
    const focus = channel(.32), track = channel(.76);
    let time = 0, tick = 0, action = "", end = 0, waveStart = 0;

    function select(tilted, face, snap) {
      function change(control, value) {
        if (snap) control.reset(+value);
        else control.set(time, +value);
      }
      change(tilt, tilted);
      for (const key of faces) change(poses[key], key === face);
    }

    function follow(x, y, strength) {
      // A short hold after the pointer stops. Eyes lead the neck and
      // shoulders. Filter pointer events in animation time, including slow motion.
      for (const [control,value] of [[eyes,x],[vertical,y],[turn,x],[pitch,y],[focus,1],[track,1]]) {
        control.set(time, strength*value);
        control.set(time+1.76, 0);
      }
    }

    // Entries are duration of a smooth transition, onset and release time.
    // Overlapping joints have different timing. On interruption, release
    // the old gesture from its current velocity while starting the new one.
    const timings = {
      wave: {greet:[.93,.06,2.98], tip:[.96,.16,2.78], lift:[.85,.17,2.66],
        bend:[.92,.07,2.68], palm:[.66,.40,2.54], roll:[.64,.48,2.56],
        swing:[.43,.73,2.16], smile:[.29,1.38,1.87]},
      listen: {lean:[.91,.05,2.76], curious:[.43,.02,2.75],
        nod:[.35,1.01,1.39], echo:[.32,1.72,2.07], lids:[.135,1.15,1.33]}
    };
    const cues = {};
    for (const group of Object.values(timings))
      for (const [key,[duration]] of Object.entries(group)) cues[key] = channel(duration);
    const attention = channel(.34), glance = channel(.20);

    function play(name, delay = 0) {
      if (!Object.hasOwn(timings, name)) return;
      const start = time+delay;
      // The chin finishes the phrase after the arm.
      if (name === "wave" && !cues.swing.read(time) && !cues.swing.read(time-chinDelay))
        waveStart = start;
      end = start+durations[name];
      action = name;
      for (const [group, entries] of Object.entries(timings)) {
        for (const [key,[,on,off]] of Object.entries(entries)) {
          const cue = cues[key];
          // Preserve the current phase when a second wave arrives. Do
          // not insert a neutral target between two raised-hand beats.
          if (name !== group) {
            cue.set(time, 0);
            continue;
          }
          // A brief smile, blink or nod is a pulse, not a held pose.
          // Retire its old keys before placing another pair, even on replay.
          if (key === "smile" || key === "nod" || key === "echo" || key === "lids")
            cue.set(time, 0);
          const resume = group === "wave" && key !== "smile" && cue.read(time) > 0;
          cue.set(resume ? start : start+on, 1);
          cue.set(start+off, 0);
        }
      }
      attention.set(start,1);
      attention.set(end-.65,0);
      glance.set(start,name === "listen" ? -.46 : .57);
      glance.set(start+.33,0);
    }

    // Delay the pelvis and let the shoulders counterbalance it. Quiet
    // spans alternate with longer weight transfers and a small look aside.
    function weight(t) {
      const a = t%32.7;
      return .019*arc(a,4.52,6.24,8.23,10.34) - .016*arc(a,14.1,16.34,19.62,21.52)
        + .013*arc(a,25.41,26.78,27.34,29.48)
        - .015*cues.greet.read(t) + .007*cues.lean.read(t);
    }

    function sample(time, step) {
      const idle = ease(time,0,.75);
      const breath = sin(1.61*time + .24*sin(.73*time))*idle;
      const balance = (.69*sin(.87*time) + .31*sin(1.43*time))*idle;
      const look = (.072*sin(.71*time) + .029*sin(1.82*time))*idle;
      const greet = cues.greet.read(time), lean = cues.lean.read(time), tip = cues.tip.read(time);
      const present = attention.read(time);
      const gazeTime = time%16.7;
      const wander = .52*arc(gazeTime,5.04,5.21,6.55,6.77) - .68*arc(gazeTime,10.32,10.53,11.17,11.41);
      const lookAside = .081*arc(gazeTime,5.21,5.88,6.71,7.3) - .092*arc(gazeTime,10.54,10.97,11.4,12.08);
      const gaze = ((wander-.95*look)*(1-focus.read(time)) + .74*eyes.read(time))*(1-present)
        + glance.read(time) + .18*tip;
      const followX = turn.read(time)*(1-present), followY = pitch.read(time)*(1-present);
      const shoulderLead = 1-attention.read(time-.11);
      const shoulderX = turn.read(time-.11)*shoulderLead;
      const shoulderY = pitch.read(time-.11)*shoulderLead;
      const neckX = turn.read(time-.05)*(1-attention.read(time-.05));
      const beatAt = (delay, column) => {
        const amount = cues.swing.read(time-delay);
        return amount && amount*sweep(time-waveStart-timings.wave.swing[1]-delay, column);
      };
      const nod = .141*cues.nod.read(time)+.065*cues.echo.read(time)+beatAt(chinDelay,"chin");
      const study = tilt.read(time)*(1-.94*greet)*(1-.56*lean);
      const transfer = weight(time);
      // A relaxed arm follows each change of support. The fingers open
      // last, and the active gesture takes the arm back without a cut.
      const rest = (1-greet)*(1-lean), beat = time%32.7;
      const right = rest*arc(beat,5.08,6.27,7.09,8.78);
      const left = rest*arc(beat,14.65,16.66,17.48,19.14);
      spine.rotation.set(.011*breath+.051*lean+.005*shoulderY, .113*study-.017*greet+.015*shoulderX,
        .023*balance+.006*greet+1.42*weight(time-.12), "YXZ");
      chest.rotation.set(-.019*breath+.028*lean+.009*shoulderY, .173*study+.023*balance-.044*greet+.021*shoulderX,
        -.012*balance-.04*greet+.69*weight(time-.21), "YXZ");
      neck.rotation.set(-.025*study+.35*nod+.051*followY, -.016-.112*study-.048*lean+.07*neckX,
        .019+.047*study+.036*tip+.053*lean, "YXZ");
      head.rotation.set(-.015-.002*study+.65*nod-.063*lean-.056*greet+.017*breath+.096*followY,
        -.039-.234*study+(look+lookAside)*(1-present)*(1-track.read(time))+.129*lean-.034*tip+.126*followX,
        .037+.071*study+.114*tip+.092*lean+.021*balance-.048*followX+.58*weight(time-.19)+.046*right-.057*left, "YXZ");

      if (step) secondary.step(spine.rotation, chest.rotation, neck.rotation, head.rotation, transfer);
      // Load the planted knee before the wrist rises, release into the
      // greeting, then absorb the returning arm. A listening lean stays low.
      const settle = cues.greet.read(time-.23);
      const load = arc(beat,4.41,5.74,7.88,10.12);
      const rock = arc(beat,14.72,16.25,18.05,20.39);
      const reset = arc(beat,25.18,26.48,27.05,28.88);
      const dip = .017*(greet-settle)**2+.011*(1-greet)*settle;
      // On the first shift both heels settle and the left knee softens.
      // Later the weight returns to the left before the right heel rises.
      const shift = transfer+rest*(.026*load+.012*reset);
      const hipTilt = -.94*transfer-rest*(.052*load+.026*reset);
      const sink = .029*lean+.005*greet+dip+rest*(.033*load+.007*rock+.022*reset);
      const heel = .148*settle+rest*(.128*rock+.038*reset);
      stance(shift, hipTilt, sink, .010*lean-.004*greet+rest*(.003*load-.004*rock),
        heel, -.47*settle-.065*lean-rest*(.08*load+.42*rock+.14*reset));
      const fraction = step ? 0 : Math.max(0,time*physicsHz-tick);
      secondary.draw(fraction);
      const lift = cues.lift.read(time), bend = cues.bend.read(time);
      const open = cues.palm.read(time), roll = cues.roll.read(time);
      const lead = beatAt(0,"arm"), follow = beatAt(.073,"wrist");
      // Let the falling hand travel out past the elbow. Keep the
      // returning wrist loose as the shoulder settles into its rest pose.
      const settleArm = cues.lift.read(time-.17)-lift;
      const release = settleArm*settleArm*ease(settleArm,0,.10)*.52;
      const sway = .024*balance-.012*breath+.58*weight(time-.18);
      // Fold before the shoulder opens so the hand travels in a close arc.
      // Extend after lowering, rather than reaching straight out on release.
      const arcLift = 4*lift*(1-lift);
      // Give the knit room at the elbow. Counter-rotate the forearm so
      // the relaxed hand still hangs beside the skirt. Fade out on lift.
      const easeOut = .094*(1-lift);
      upper.rotation.set(-.851*lift+.11*arcLift+beatAt(0,"shoulder")+.084*settleArm+.031*lean+sway+.053*right, .166*lift-.22*arcLift,
        -.597*lift+.14*arcLift-.418*lead-.83*release-.025*lean-.017*breath-.046*right-easeOut, "YXZ");
      lower.rotation.set(-1.542*bend-.039*lean-.042*settleArm-.34*release-.163*right, .366*bend, -.523*bend+.982*lead+easeOut, "YXZ");
      lower.quaternion.multiply(twist.setFromAxisAngle(axis,-.299*roll));
      wrist.rotation.set(-.299*roll+.52*release+.031*breath+.074*right, .228*roll,
        -.517*roll+.027*balance+.063*right, "YXZ");
      wrist.quaternion.multiply(twist.setFromAxisAngle(palmAxis,-.868*follow));
      // Keep the resting fingertips just outside the pleats as the elbow relaxes.
      other.rotation.set(-sway+.067*greet+.035*lean+.048*left, 0,
        .112+.016*idle+.021*breath+.053*greet+.032*lean+.044*left, "YXZ");
      elbow.rotation.z = -.119;
      elbow.rotation.x = -.057*greet-.073*lean-.026*breath-.16*left;
      hand.rotation.z = -.031*balance-.086*greet+.067*left;

      // Shorten the inner elbow while the underarm pulls the side seam.
      // On release the torso and loose pleats settle after the hand.
      const lag = cues.lift.read(time-.12);
      cloth.clothBendRight?.(.77*bend+.23*cues.bend.read(time-.075)+.09*right+.025*lean*(1-bend));
      cloth.clothBendLeft?.(.12*left+.06*lean+.055*greet);
      cloth.clothReach?.(.69*lift+.31*lag);
      cloth.clothLean?.(.73*lean+.19*cues.lean.read(time-.10)+.08*nod+.28*study+.05*breath);
      cloth.clothSweep?.(Math.tanh(21*hem.rotation.z+.47*lag-13*transfer+.16*balance));
      cloth.clothDrape?.(Math.tanh(19*hem.rotation.x+.81*lean+.39*study+.43*lag+.13*breath));

      if (step) {
        fabric.step(time);
        return;
      }
      fabric.draw(fraction);

      // The blink and smile shapes already include the eyelids. Spend
      // only the open fraction on gaze, and honour manual expressions.
      const cycle = time%14.3;
      const blink = arc(cycle,4.06,4.15,4.18,4.34) + arc(cycle,7.38,7.46,7.49,7.65)
        + arc(cycle,7.81,7.89,7.9,8.06) + arc(cycle,12.09,12.17,12.21,12.38);
      const smile = .15*open+.85*cues.smile.read(time);
      const close = 1-(1-blink)*(1-cues.lids.read(time));
      const face = vrm.expressionManager;
      const happy = poses.happy.read(time), shut = poses.blink.read(time);
      const puzzled = poses.puzzled.read(time), surprise = poses.surprised.read(time);
      const auto = Math.max(0,1-happy-shut-puzzled-surprise);
      const awake = auto*(1-smile)*(1-close);
      const curious = .16*cues.curious.read(time);
      face.setValue("happy", happy+auto*smile);
      face.setValue("blink", shut+auto*(1-smile)*close);
      face.setValue("puzzled", puzzled+awake*curious);
      face.setValue("surprised", surprise);
      // Looking diagonally must not spend the same iris weight twice.
      const down = .64*vertical.read(time)*(1-present) + .43*nod;
      const eyesOpen = awake*(1-curious)/Math.max(1,Math.abs(gaze)+Math.abs(down));
      face.setValue("glanceLeft", eyesOpen*Math.max(0,gaze));
      face.setValue("glanceRight", eyesOpen*Math.max(0,-gaze));
      face.setValue("glanceDown", eyesOpen*Math.max(0,down));
      face.setValue("glanceUp", eyesOpen*Math.max(0,-down));
      face.setValue("openHand", open*(1-beatAt(.093,"fingers"))+.21*rest*arc(beat,5.43,6.54,7.41,8.82)*(1-open));
      face.update();
    }

    function advance(dt) {
      time += dt;
      if (time >= end) action = "";
      // A long seek only needs the last few damping periods. No catch-up
      // loop on the live preview after a suspended tab.
      const target = Math.floor(time*physicsHz+1e-8);
      if (tick < target-2*physicsHz) {
        tick = target-2*physicsHz;
        fabric.reset();
      }
      while (tick < target) sample(++tick/physicsHz, true);
      sample(time, false);
    }

    return {select, play, follow, advance, setCloth:fabric.enable, gust:() => fabric.gust(time),
      get action() { return action; }};
  };
})();
