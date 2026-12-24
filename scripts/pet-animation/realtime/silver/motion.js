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

  // Hair roots already follow the skull. Offset only the loose ends in
  // bind space, once per shared surface (including the MToon outline).
  function hairTips(scene) {
    const locks = new Map();
    scene.traverse(node => {
      if (!node.isSkinnedMesh || !/^(Sidelock|Back_fall|Silk_wisp|Flyaway)/.test(node.name)) return;
      const attr = node.geometry.attributes.position;
      if (locks.has(attr) || attr.isInterleavedBufferAttribute) return;
      const rest = attr.array.slice();
      const weight = new Float32Array(attr.count);
      const front = node.name.startsWith("Sidelock");
      for (let i = 0; i < attr.count; i++)
        weight[i] = 1 - ease(rest[3*i+1], front ? .997 : .84, 1.237);
      locks.set(attr, {rest, weight, front});
    });
    return (side, depth) => {
      for (const [attr, {rest, weight, front}] of locks) {
        const dx = side * (front ? .46 : 1);
        const dz = depth * (front ? -.35 : 1);
        for (let i = 0; i < weight.length; i++) {
          attr.array[3*i] = rest[3*i] + dx * weight[i];
          attr.array[3*i+2] = rest[3*i+2] + dz * weight[i];
        }
        attr.needsUpdate = true;
      }
    };
  }

  window.StudyPet3D.createSilverMotion = function (T, vrm) {
    const bone = name => vrm.humanoid.getRawBoneNode(name);
    const spine = bone("spine"), chest = bone("chest"), neck = bone("neck"), head = bone("head");
    const upper = bone("rightUpperArm"), lower = bone("rightLowerArm"), wrist = bone("rightHand");
    const other = bone("leftUpperArm"), elbow = bone("leftLowerArm"), hand = bone("leftHand");
    const tips = hairTips(vrm.scene);
    const axis = wrist.position.clone().normalize();
    const twist = new T.Quaternion();
    let time = 0, start = 0, cut = Infinity, action = "", pending = "";
    let change = 0;
    const pose = {}, from = {}, to = {};

    function settle() {
      const k = ease(time - change, 0, .32);
      for (const key in to) pose[key] = from[key] + (to[key] - from[key])*k;
    }

    function select(tilt, face, snap) {
      change = time;
      Object.assign(from, pose);
      to.tilt = Number(tilt);
      for (const key of faces) to[key] = Number(key === face);
      if (snap) Object.assign(from, to);
      settle();
    }

    function play(name, delay = 0) {
      if (!Object.hasOwn(durations, name)) return;
      if (!action || time <= start) {
        action = name;
        start = time + delay;
        return;
      }
      // Coalesce rapid clicks. The new gesture starts after the old arm
      // has come down, while breathing and balance continue uninterrupted.
      pending = name;
      if (!Number.isFinite(cut)) cut = time;
    }

    function sample() {
      settle();
      const t = time - start;
      const active = 1 - ease(time - cut, 0, .78);
      const w = action === "wave" ? active : 0;
      const l = action === "listen" ? active : 0;
      const idle = ease(time, 0, .75);
      const breath = sin(1.63*time + .24*sin(.73*time)) * idle;
      const balance = (.72*sin(.87*time) + .28*sin(1.43*time)) * idle;
      const look = (.072*sin(.71*time) + .029*sin(1.82*time)) * idle;
      const greet = w * arc(t, .09, .98, 2.76, 3.94);
      const lean = l * arc(t, .09, .96, 2.61, 3.67);
      const attention = (w+l) * arc(t, 0, .49, 2.71, 3.63);
      const tip = w * arc(t, .17, 1.13, 2.56, 3.82);
      const glance = .52*arc(time%16.7, 5.04, 5.21, 6.55, 6.77)
        - .68*arc(time%16.7, 10.32, 10.53, 11.17, 11.41);
      const gaze = (glance-.95*look)*(1-attention) + w*.57*arc(t,0,.18,.35,.78)
        - l*.46*arc(t,0,.17,.48,.94) + .18*tip;
      const track = .081*arc(time%16.7,5.21,5.88,6.71,7.3)
        - .092*arc(time%16.7,10.54,10.97,11.4,12.08);
      const nod = l * (.141*arc(t, 1.02, 1.34, 1.36, 1.77)
                       + .065*arc(t, 1.69, 1.97, 1.98, 2.43));
      // Avoid stacking the study pose on a greeting. Recover it on the
      // release, otherwise the hand crosses the nearer eye in front view.
      const tilt = pose.tilt * (1 - .94*greet - .56*lean);
      // The head leads the chest. Keep both planted feet and the hips
      // fixed, with a counterturn below the shoulders.
      spine.rotation.set(.011*breath+.051*lean, .113*tilt-.029*greet, .026*balance-.034*greet, "YXZ");
      chest.rotation.set(-.019*breath+.028*lean, .173*tilt+.023*balance+.106*greet, -.012*balance+.056*greet, "YXZ");
      neck.rotation.set(-.025*tilt+.35*nod, -.016-.112*tilt-.048*lean, .019+.047*tilt+.022*tip+.053*lean, "YXZ");
      head.rotation.set(-.015-.002*tilt+.65*nod-.063*lean-.056*greet+.017*breath,
        -.039-.234*tilt+(look+track)*(1-attention)+.129*lean-.147*tip,
        .037+.071*tilt+.074*tip+.092*lean+.021*balance, "YXZ");

      // Let the shoulder move first, then the elbow, palm and fingertips.
      // Rotate the forearm about its own long axis, never the world axis.
      const lift = w * arc(t, .17, .99, 2.52, 3.56);
      const flex = w * arc(t, .27, 1.07, 2.47, 3.46);
      const open = w * arc(t, .45, 1.03, 2.49, 3.26);
      const roll = w * arc(t, .54, 1.11, 2.42, 3.29);
      const swing = age => w * arc(age, .82, 1.19, 2.17, 2.61)
        * sin(9.12*(age-1.02) - .73*(age-1.16)**2) * (1-.24*ease(age, 1.36, 2.46));
      const lead = swing(t), follow = swing(t-.073);
      const settleArm = w * arc(t, 3.08, 3.46, 3.47, 3.94);
      const sway = .024*balance - .012*breath;
      upper.rotation.set(-.53*lift+.045*settleArm+.031*lean+sway, .09*lift,
        -.26*lift-.023*lead-.025*lean-.017*breath, "YXZ");
      lower.rotation.set(-1.73*flex-.039*lean-.042*settleArm, -.025*flex, -.22*flex+.097*lead, "YXZ");
      lower.quaternion.multiply(twist.setFromAxisAngle(axis, -.38*roll));
      wrist.rotation.set(-.27*roll+.04*follow+.031*breath, .43*roll+.07*follow,
        -.52*roll+.285*follow+.027*balance, "YXZ");
      other.rotation.set(-sway+.067*greet+.035*lean, 0, .021*breath+.053*greet+.032*lean, "YXZ");
      elbow.rotation.x = -.057*greet-.073*lean-.026*breath;
      hand.rotation.z = -.031*balance-.086*greet;
      const lag = l*arc(t,.27,1.13,2.79,3.67) + w*arc(t,.35,1.32,2.75,3.96);
      tips(.005*balance+.026*(lag-lean-tip)-.012*lean-.009*tip,
           .004*breath-.05*nod-.011*lean);

      // A quick close and slower release. Happy already closes the eyelids,
      // so it shares a unit weight budget with the other facial shapes.
      const cycle = time % 14.3;
      const blink = arc(cycle, 4.06, 4.15, 4.18, 4.34) + arc(cycle, 7.38, 7.46, 7.49, 7.65)
        + arc(cycle, 7.81, 7.89, 7.9, 8.06) + arc(cycle, 12.09, 12.17, 12.21, 12.38);
      const smile = w * (.15*arc(t,.49,.99,2.43,3.30) + .85*arc(t,1.42,1.66,1.86,2.16));
      const auto = Math.max(0, 1 - pose.happy - pose.blink - pose.surprised - pose.puzzled);
      const close = Math.max(blink, l*arc(t,1.19,1.29,1.33,1.51));
      const face = vrm.expressionManager;
      face.setValue("blink", pose.blink + auto*close*(1-smile));
      face.setValue("happy", pose.happy + auto*smile);
      face.setValue("puzzled", pose.puzzled + auto*.16*lean*(1-close));
      face.setValue("surprised", pose.surprised);
      const eyes = auto*(1-smile)*(1-close)*(1-.16*lean);
      face.setValue("glanceLeft", eyes*Math.max(0,gaze));
      face.setValue("glanceRight", eyes*Math.max(0,-gaze));
      face.setValue("openHand", open);
      face.update();
    }

    function advance(dt) {
      time += dt;
      const end = action ? Math.min(start + durations[action], cut + .78) : Infinity;
      if (time >= end) {
        start = end;
        action = pending;
        pending = "";
        cut = Infinity;
      }
      sample();
    }

    return {select, play, advance, get action() { return pending || action; }};
  };
})();
