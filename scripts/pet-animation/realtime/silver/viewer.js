(() => {
  "use strict";

  const byId = id => document.getElementById(id);
  const viewport = byId("viewport");
  const portrait = byId("portrait");
  const status = byId("status");
  const buttons = [...document.querySelectorAll("button")];
  const params = new URLSearchParams(location.search);
  const clean = params.get("clean") === "1";
  document.documentElement.classList.toggle("clean", clean);

  // Dimensions in metres. Detail views retain their own centre on zoom.
  const frames = {
    body:  {span: 1.70, y: .77},
    torso: {span: .652, y: .99, detailY: 1.112},
    face:  {span: .534, y: 1.31, detailY: 1.319},
    skirt: {span: .50, y: .703, width: .55},
    hands: {span: .195},
    legs:  {span: .845, y: .374, width: .55},
    shoes: {span: .31, y: .104, width: .37}
  };
  const views = {front: 0, angle: 45, left: 90, right: -90, back: 180};
  const expressions = ["happy", "blink", "puzzled", "surprised"];
  const disabled = value => buttons.forEach(button => { button.disabled = value; });
  const wrap = angle => ((angle + 180) % 360 + 360) % 360 - 180;
  disabled(true);

  function reportError(error) {
    console.error("银发伙伴", error);
    disabled(true);
    viewport.dataset.ready = "false";
    viewport.setAttribute("aria-busy", "false");
    status.hidden = false;
    status.textContent = error.message || "模型未能显示，请重新载入。";
  }

  // Keep the loader's MToon lighting and expression support. Parameterise
  // the fine strokes on each lock, so they turn and bend with the hair.
  function silverFinish(material) {
    const varying = "varying vec3 vLock;\n";
    if (material.vertexShader.includes(varying)) return;
    material.vertexShader = varying + material.vertexShader.replace("void main() {", `
      void main() {
        vLock = vec3(uv, position.y);
    `);
    material.fragmentShader = varying + material.fragmentShader.replace("col += rimMix * rim;", `
      col += rimMix * rim;
      float a = 6.2831853 * vLock.x;
      float t = vLock.y;
      // Phase is periodic around the lock. Stagger the strokes along the
      // arc so a line can merge into a neighbouring patch of soft light.
      float brush = sin(4.0*a+4.2*t) + .54*sin(7.0*a-5.1*t);
      float phase = a + .042*brush;
      float pixel = fwidth(phase);
      float stroke = sin(16.0*phase+1.8*cos(5.0*a+3.0*t));
      float fine = sin(51.0*phase+3.5*sin(11.0*a-2.1*t));
      float tooth = sin(115.0*phase+3.0*sin(14.0*a+3.6*t));
      stroke *= 1.0-smoothstep(1.0,3.0,pixel*16.0);
      fine *= 1.0-smoothstep(1.0,3.0,pixel*51.0);
      tooth *= 1.0-smoothstep(1.0,3.0,pixel*115.0);
      float grain = (.018*stroke+.018*fine+.012*tooth)*(.72+.31*brush);
      // A diffuse wash and a much shorter broken stroke over it. Fewer,
      // brighter tips survive as the light runs across the crown.
      float band = (vLock.z-1.232)/.71-.252 + .004*brush + .0014*fine;
      float wash = exp(-band*band/.00032);
      float glint = 1.0-smoothstep(.001,.012,abs(band+.002*stroke));
      float flecks = smoothstep(.05,1.32,stroke+.49*fine+.28*brush);
      float facing = smoothstep(.1,.84,normal.z);
      col *= 1.0 + grain + .015*brush;
      col += vec3(.129,.115,.108) * facing * (.68*wash + .57*glint*flecks);
      float edge = smoothstep(.50,.99,dot(normal,normalize(vec3(-.92,.54,.07))));
      float edgeLight = edge*edge * (1.0-smoothstep(.48,.96,normal.z));
      col += vec3(.58,.51,.45)*edgeLight*smoothstep(.055,.30,col.r);
      // Thin warm reflected edge on the sunward side, falling off rapidly
      // across each lock. Retain full depth in the gaps between locks.
      float bounce = smoothstep(.33,.88,dot(normal,normalize(vec3(-.85,.62,.22))));
      col += vec3(.111,.096,.082)*bounce*smoothstep(.12,.47,col.r);
      // Roll off near-white values without clipping the individual strokes.
      vec3 peak = max(col-vec3(.78,.70,.65),vec3(0.0));
      col -= peak*peak/(peak+vec3(.285,.225,.205));
    `);
  }

  // Keep yarn coordinates on the original cut, even as the fabric moves.
  // Pass a circular direction so there is no UV seam down the back.
  function fabricFinish(T, node) {
    const keys = node.morphTargetDictionary;
    if (!keys || !node.material?.isMeshStandardMaterial) return;
    const skirt = "clothSweep" in keys;
    const cols = skirt ? 224 : "clothReach" in keys ? 144 :
      ("clothBendRight" in keys || "clothBendLeft" in keys) ? 72 : 0;
    if (!cols) return;
    const geometry = node.geometry, pos = geometry.attributes.position;
    const count = pos.count-2*(cols+1);
    const yarn = new T.BufferAttribute(new Float32Array(pos.count*3),3);
    const centre = new T.Vector3(), previous = new T.Vector3(), p = new T.Vector3();
    let height = 0;
    for (let row=0; row<count; row+=cols) {
      centre.set(0,0,0);
      for (let j=row; j<row+cols; j++) centre.add(p.fromBufferAttribute(pos,j));
      centre.divideScalar(cols);
      if (row) height += centre.distanceTo(previous);
      previous.copy(centre);
      for (let j=row; j<row+cols; j++) {
        p.fromBufferAttribute(pos,j).sub(centre);
        const radius = Math.hypot(p.x,p.z);
        yarn.setXYZ(j,p.x/radius,p.z/radius,height+.38*p.y);
      }
    }
    geometry.setAttribute("yarn",yarn);
    const material = node.material = node.material.clone();
    material.defines = {...material.defines, THREADS: skirt ? 296 : cols===144 ? 164 : 62};
    material.onBeforeCompile = program => {
      const varying = "varying vec3 vYarn;\n";
      program.vertexShader = varying+"attribute vec3 yarn;\n"+program.vertexShader.replace(
        "#include <begin_vertex>", "#include <begin_vertex>\n vYarn = yarn;");
      program.fragmentShader = varying+program.fragmentShader.replace("#include <color_fragment>", `
        #include <color_fragment>
        float scale = float(THREADS) / 6.2831853;
        float u = atan(vYarn.x, vYarn.y + 0.000001) * scale;
        float v = vYarn.z * (THREADS == 296 ? 351.0 : 255.0);
        float pixelWidth = max(length(fwidth(vYarn.xy))*scale, fwidth(v));
        float fade = (1.0-smoothstep(0.23,0.47,pixelWidth))*smoothstep(.90,.99,length(vYarn.xy));
        #if THREADS == 296
          float yarnLight = 0.028*cos(6.2831853*(u+.36*v));
        #else
          float rib = cos(6.2831853*u);
          float loop = cos(6.2831853*(v+.94*abs(fract(u)-.5)));
          float yarnLight = .023*rib+.039*loop-.011*loop*rib;
        #endif
        diffuseColor.rgb *= 1.0 + fade*yarnLight;
      `);
    };
  }

  // Let just a trace of the actual brow show through the near fringe.
  // Share the animated vertices, and draw only fragments behind the hair.
  function softBrows(T, vrm) {
    const brows = [];
    vrm.scene.traverse(node => {
      if (node.isSkinnedMesh && /^Brow(_\d+)?$/.test(node.name)) brows.push(node);
    });
    const head = vrm.humanoid.getRawBoneNode("head");
    const forward = new T.Vector3(), eye = new T.Vector3();
    for (const brow of brows) {
      const trace = brow.clone(false);
      trace.name += "_soft";
      trace.morphTargetInfluences = brow.morphTargetInfluences;
      const ink = trace.material = brow.material.clone();
      ink.transparent = true;
      ink.depthFunc = T.GreaterDepth;
      ink.depthWrite = false;
      ink.side = T.FrontSide;
      trace.onBeforeRender = (_, scene, camera) => {
        forward.set(0,0,1).transformDirection(head.matrixWorld);
        const facing = -forward.dot(camera.getWorldDirection(eye));
        ink.opacity = .41*T.MathUtils.smoothstep(facing,.68,.95);
      };
      brow.parent.add(trace);
    }
  }

  async function start() {
    const T = window.THREE;
    if (!T || !window.StudyPetVRMRuntime || !window.StudyPet3D?.loadAvatar)
      throw new Error("缺少三维运行库，请保留完整的工作室目录。");
    if (!window.StudyPet3D.avatarGzip)
      throw new Error("未找到银发模型，请检查展示台目录中的 avatar.js。");

    let vrm;
    try {
      vrm = await window.StudyPet3D.loadAvatar(T);
      vrm.scene.traverse(node => {
        fabricFinish(T, node);
        // Silver and skin carry hand-authored vertex colour gradients.
        for (const m of [].concat(node.material || [])) {
          if (!m.isMToonMaterial || !node.geometry?.attributes.color) continue;
          m.ignoreVertexColor = false;
          if (m.name === "Silver") silverFinish(m);
          if (m.name === "Silver (Outline)") {
            m.outlineWidthFactor = .00054;
            if (/^(Sidelock|Back_fall|Silk_wisp|Flyaway)/.test(node.name)) {
              m.outlineWidthFactor = .0003;
              m.outlineColorFactor.setHex(0x775d62);
            }
            if (node.name === "Parting_flick" || node.name === "Split_tip") {
              m.outlineColorFactor.setHex(0x9c817c);
              m.outlineWidthFactor = .00042;
            }
          }
        }
      });
      softBrows(T, vrm);
      vrm.update(0);
    } catch (error) {
      throw new Error("银发模型载入失败，请检查模型文件并用新版 Edge 或 Chrome 打开。", {cause: error});
    }
    const scene = new T.Scene();
    const camera = new T.OrthographicCamera(-1, 1, 1, -1, .01, 15);
    const sky = new T.HemisphereLight();
    const key = new T.DirectionalLight();
    const rim = new T.DirectionalLight();
    key.target.position.set(0, 1.1, 0);
    key.castShadow = true;
    Object.assign(key.shadow.camera, {left: -.65, right: .65, top: .65, bottom: -.65, near: 1, far: 10});
    key.shadow.camera.updateProjectionMatrix();
    key.shadow.mapSize.set(1024, 1024);
    key.shadow.normalBias = .002;
    key.shadow.bias = -.00018;
    key.shadow.radius = 3.6;
    // The VRM loader draws each outlined mesh twice. Only the opaque base
    // needs a depth pass. Share the skin and morph weights with the ink.
    const outlines = [];
    vrm.scene.traverse(node => {
      if (!node.isMesh || node.material.isMeshBasicMaterial) return;
      node.castShadow = node.receiveShadow = true;
      if (!Array.isArray(node.material) || node.material.length !== 2) return;
      const [base,ink] = node.material, {groups,index} = node.geometry;
      if (!ink.isOutline || base.side !== T.DoubleSide || groups.length !== 2 ||
          !groups.every((g,i) => g.start === 0 && g.count === index?.count && g.materialIndex === i)) return;
      const line = node.clone(false);
      line.name = "Outline_"+node.name;
      line.material = ink;
      line.morphTargetInfluences = node.morphTargetInfluences;
      line.castShadow = false;
      node.material = base;
      outlines.push([node.parent,line]);
    });
    for (const [parent,line] of outlines) parent.add(line);
    scene.add(vrm.scene, sky, key, key.target, rim);
    let renderer;
    try {
      renderer = new T.WebGLRenderer({canvas: portrait, antialias: true, alpha: true});
    } catch (error) {
      throw new Error("无法启动 3D 渲染，请检查浏览器图形加速设置。", {cause: error});
    }
    portrait.addEventListener("webglcontextlost", event => {
      event.preventDefault();
      reportError(new Error("图形显示已中断，恢复后将重新载入。"));
    });
    portrait.addEventListener("webglcontextrestored", () => location.reload());
    renderer.shadowMap.enabled = true;
    renderer.shadowMap.type = T.PCFShadowMap;
    renderer.shadowMap.autoUpdate = false;

    // Scale the desktop camera into model units rather than rescaling the rig.
    // desktop.js renders a 2.65-unit figure in a 3.02-unit square, then downsamples.
    const scale = 1.54 / 2.65;
    const half = 1.51 * scale;
    const desk = new T.OrthographicCamera(-half, half, half, -half, .1 * scale, 24 * scale);
    desk.position.set(.95, 2.18, 6.9).multiplyScalar(scale);
    desk.lookAt(0, 1.35 * scale, .18 * scale);
    const proof = byId("proof").getContext("2d");
    proof.imageSmoothingQuality = "high";
    proof.globalCompositeOperation = "copy";

    const initialFrame = Object.hasOwn(frames, params.get("frame")) ? params.get("frame") : "body";
    let frame = initialFrame, span = frames[frame].span;
    const view = params.get("view");
    const motion = window.StudyPet3D.createSilverMotion(T, vrm);
    let fabric = params.get("cloth") !== "0";
    motion.setCloth(fabric);
    const fixed = params.has("t") || params.get("motion") === "0";
    let playing = !fixed && !clean && !matchMedia("(prefers-reduced-motion: reduce)").matches;
    let slow = false, lastFrame, lastProof = -Infinity, nextFrame;
    const defaultTilt = params.get("tilt") === "1";
    let tilt = defaultTilt;
    let yaw = Object.hasOwn(views, view) ? views[view] : Number.isFinite(+view) ? wrap(+view) : 0;
    let pitch = T.MathUtils.clamp(Number(params.get("pitch")) || 0, -30, 30);
    const defaultHand = params.get("hand") === "right" || (!params.has("hand") && yaw < 0 && yaw > -180)
      ? "right" : "left";
    let hand = defaultHand;
    // From dead ahead the fingertips overlap. Start a hand study on the
    // outside, and look down slightly to reveal both insteps on the shoes.
    let detailView = false;
    function frameDetail() {
      if (detailView) yaw = pitch = 0;
      detailView = !yaw && !pitch && (frame === "shoes" || frame === "hands");
      if (!detailView) return;
      if (frame === "hands") yaw = views[hand];
      else { yaw = 18; pitch = 13; }
    }
    if (!params.has("view") && !params.has("pitch")) frameDetail();
    const target = new T.Vector3();
    let expression = expressions.includes(params.get("expression")) ? params.get("expression") : "neutral";
    let light = params.get("light") === "shade" ? "shade" : "neutral";
    let bg = params.get("bg") === "dark" ? "dark" : "light";

    function viewAngle(view) {
      return view === "angle" && frame === "hands" && hand === "right" ? -45 : views[view];
    }

    function syncControls() {
      const selected = {frame, expression, light, bg};
      for (const button of buttons) {
        const data = button.dataset;
        if (data.view) {
          button.setAttribute("aria-pressed", pitch === 0 && wrap(yaw - viewAngle(data.view)) === 0);
          if (data.view === "left" || data.view === "right") {
            const side = data.view === "left" ? "左" : "右";
            const label = side + (frame === "hands" ? "手" : "侧");
            if (label !== button.textContent) button.textContent = label;
          }
        } else {
          for (const field of Object.keys(selected)) {
            if (data[field]) button.setAttribute("aria-pressed", data[field] === selected[field]);
          }
        }
      }
      document.documentElement.dataset.backdrop = bg;
      byId("motion").setAttribute("aria-pressed", playing);
      byId("motion-label").textContent = playing ? "暂停" : "播放";
      byId("slow").setAttribute("aria-pressed", slow);
      byId("cloth").setAttribute("aria-pressed", fabric);
      for (const b of buttons) {
        if (b.dataset.action) b.setAttribute("aria-pressed", b.dataset.action === motion.action);
      }
      byId("tilt").setAttribute("aria-pressed", tilt);
      byId("magnification").value = Math.round(frames[frame].span / span * 100) + "%";
    }

    function updateModel() {
      motion.advance(0);
      const shade = light === "shade";
      sky.color.setHex(shade ? 0xdfeaff : 0xffffff);
      sky.groundColor.setHex(shade ? 0xf8e1de : 0xf6ecee);
      sky.intensity = shade ? 2.17 : 1.98;
      key.position.set(shade ? -2 : -3, 5, shade ? 2 : 4);
      key.color.setHex(shade ? 0xffe7d6 : 0xfffaf7);
      key.intensity = shade ? 1.65 : 1.52;
      rim.position.set(-4, 3, -3);
      rim.color.setHex(shade ? 0xffeacc : 0xfff1e8);
      rim.intensity = shade ? 2.05 : 1.32;
      renderer.shadowMap.needsUpdate = true;
      lastProof = -Infinity;
    }

    function draw(now = performance.now()) {
      const width = viewport.clientWidth, height = viewport.clientHeight;
      if (!width || !height) return;
      const ratio = Math.min(Math.max(1.5, devicePixelRatio || 1), 2, 2800 / Math.max(width, height));
      const w = Math.round(width * ratio), h = Math.round(height * ratio);
      if (portrait.width !== w || portrait.height !== h) renderer.setSize(w, h, false);
      if (!clean && now - lastProof >= 30) {
        // Reuse the drawing buffer without reallocating it twice per tick.
        const side = Math.min(w, h, 512);
        renderer.setViewport(0, h-side, side, side);
        renderer.render(scene, desk);
        proof.drawImage(portrait, 0, 0, side, side, 0, 0, 256, 256);
        renderer.setViewport(0, 0, w, h);
        lastProof = now;
      }
      const aspect = w / h;
      // Leave room for the floating controls on narrow displays. The clean
      // view uses the entire viewport for reproducible, uncropped captures.
      const preset = frames[frame];
      const margin = clean || frame === "torso" ? 0 : Math.min(.32, (width < 500 ? 115 : 86) / height);
      const minWidth = preset.width ? span * preset.width / preset.span : span * .83;
      const extent = Math.max(span / (1 - margin), Math.min(.86, minWidth) / aspect);
      camera.top = extent / 2;
      camera.bottom = -camera.top;
      camera.right = camera.top * aspect;
      camera.left = -camera.right;
      camera.updateProjectionMatrix();
      // Use the wrist in world space so a tilted pose keeps the hand centred
      // throughout the orbit. Zooming out returns to the full figure.
      const focus = frame === "body" ? frames.torso : preset;
      if (frame === "hands") {
        vrm.humanoid.getRawBoneNode(hand + "Hand").localToWorld(target.set(0, -.054, 0));
      } else if (frame === "shoes") {
        target.set(-.04, focus.y, .03).applyQuaternion(vrm.scene.quaternion);
      } else {
        target.set(0, T.MathUtils.lerp(focus.detailY ?? focus.y, focus.y, Math.min(1, span / focus.span)), 0);
      }
      const full = T.MathUtils.clamp((span - focus.span) / (frames.body.span - focus.span), 0, 1);
      target.multiplyScalar(1 - full);
      target.y += frames.body.y * full;
      const a = T.MathUtils.degToRad(yaw), p = T.MathUtils.degToRad(pitch);
      camera.position.set(4 * Math.sin(a) * Math.cos(p), 4 * Math.sin(p), 4 * Math.cos(a) * Math.cos(p)).add(target);
      camera.lookAt(target);
      renderer.render(scene, camera);
    }

    function tick(now) {
      const dt = lastFrame === undefined ? 0 : Math.min(.065, (now - lastFrame) / 1000);
      lastFrame = now;
      const action = motion.action;
      motion.advance(dt * (slow ? .35 : 1));
      if (action !== motion.action) syncControls();
      renderer.shadowMap.needsUpdate = true;
      draw(now);
      nextFrame = requestAnimationFrame(tick);
    }

    function playback() {
      cancelAnimationFrame(nextFrame);
      lastFrame = undefined;
      if (playing && !document.hidden) nextFrame = requestAnimationFrame(tick);
    }
    document.addEventListener("visibilitychange", playback);

    function refresh(modelChanged = false) {
      syncControls();
      if (modelChanged) updateModel();
      draw();
    }
    function zoom(factor) {
      span = T.MathUtils.clamp(span * factor, frame === "hands" ? .085 : .15, 2.3);
      // Round-trip zoom can miss an exact preset by one floating-point step.
      if (Math.abs(span - frames[frame].span) < 1e-9) span = frames[frame].span;
      refresh();
    }
    function rotate(x, y) {
      detailView = false;
      yaw = wrap(yaw + x);
      pitch = T.MathUtils.clamp(pitch + y, -30, 30);
      refresh();
    }
    function saveImage() {
      draw();
      const link = document.createElement("a");
      link.href = portrait.toDataURL("image/png");
      link.download = "银发伙伴-" + Math.round(yaw) + "度-" + expression + ".png";
      link.click();
    }
    for (const button of buttons) {
      button.addEventListener("click", () => {
        const data = button.dataset;
        if (data.action) {
          if (frame === "hands" && data.action === "wave" && hand !== "right") {
            hand = "right";
            yaw = views.right;
          } else if (frame === "shoes" || frame === "skirt" ||
                     (frame === "hands" && data.action === "listen")) {
            frame = "body";
            span = frames.body.span;
            frameDetail();
          }
          motion.play(data.action);
          playing = true;
          if (lastFrame === undefined) playback();
        } else if (button.id === "cloth") {
          motion.setCloth(fabric = !fabric);
        } else if (button.id === "gust") {
          motion.setCloth(fabric = true);
          motion.gust();
          playing = true;
          if (lastFrame === undefined) playback();
        } else if (button.id === "motion") {
          playing = !playing;
          lastProof = -Infinity;
          playback();
        } else if (button.id === "slow") slow = !slow;
        else if (data.view) {
          if (data.view === "left" || data.view === "right") hand = data.view;
          detailView = false;
          yaw = viewAngle(data.view);
          pitch = 0;
        } else if (data.frame) {
          frame = data.frame;
          span = frames[frame].span;
          if (frame === "hands" && yaw !== 0 && yaw !== -180) hand = yaw < 0 ? "right" : "left";
          frameDetail();
        } else if (data.light) light = data.light;
        else if (data.expression) expression = data.expression;
        else if (data.bg) bg = data.bg;
        else if (button.id === "tilt") tilt = !tilt;
        else if (button.id === "zoom-in") return zoom(.84);
        else if (button.id === "zoom-out") return zoom(1 / .84);
        else if (button.id === "save") return saveImage();
        else if (button.id === "reset") {
          yaw = pitch = 0;
          tilt = defaultTilt;
          frame = initialFrame;
          span = frames[frame].span;
          hand = defaultHand;
          frameDetail();
          expression = light = "neutral";
          bg = "light";
        }
        const poseChanged = Boolean(data.expression || button.id === "reset" || button.id === "tilt");
        if (poseChanged) motion.select(tilt, expression, !playing);
        refresh(poseChanged || Boolean(data.light) || button.id === "cloth" || button.id === "gust");
      });
    }

    // Project the eyes through the actual inspection camera, including zoom.
    // Only idle, front-facing views follow the pointer. Never track a drag.
    const eye = new T.Vector3();
    function lookAtPointer(e) {
      if (!playing || clean || e.pointerType === "touch" || e.buttons ||
          !["body", "torso", "face"].includes(frame) || Math.abs(yaw) >= 78) return;
      const rect = portrait.getBoundingClientRect();
      vrm.humanoid.getRawBoneNode("head").localToWorld(eye.set(0,.054,.09)).project(camera);
      const x = (e.clientX-rect.left - (1+eye.x)*rect.width*.5);
      const y = (e.clientY-rect.top - (1-eye.y)*rect.height*.5);
      const radius = Math.max(85, Math.min(rect.width,rect.height)*.29);
      motion.follow(Math.tanh(x/radius), Math.tanh(y/radius), Math.cos(T.MathUtils.degToRad(yaw)));
    }
    const releaseGaze = () => motion.follow(0,0,0);
    let drag;
    portrait.addEventListener("pointerleave", releaseGaze);
    portrait.addEventListener("pointerdown", e => {
      if (e.button || drag) return;
      releaseGaze();
      portrait.setPointerCapture(e.pointerId);
      drag = {id: e.pointerId, x: e.clientX, y: e.clientY};
    });
    portrait.addEventListener("pointermove", e => {
      if (!drag) return lookAtPointer(e);
      if (drag.id !== e.pointerId) return;
      const sensitivity = 245 / Math.min(viewport.clientWidth, viewport.clientHeight);
      rotate((drag.x - e.clientX) * sensitivity, (e.clientY - drag.y) * sensitivity * .45);
      drag.x = e.clientX;
      drag.y = e.clientY;
    });
    portrait.addEventListener("lostpointercapture", e => {
      if (drag?.id === e.pointerId) drag = null;
    });
    portrait.addEventListener("wheel", e => {
      if (e.ctrlKey || e.metaKey) return;
      e.preventDefault();
      const amount = e.deltaY * (e.deltaMode ? 20 : 1);
      zoom(Math.exp(T.MathUtils.clamp(amount * .0015, -.35, .35)));
    }, {passive: false});
    portrait.addEventListener("keydown", e => {
      if (e.ctrlKey || e.altKey || e.metaKey) return;
      switch (e.key) {
        case "ArrowLeft": rotate(-15, 0); break;
        case "ArrowRight": rotate(15, 0); break;
        case "ArrowUp": rotate(0, 5); break;
        case "ArrowDown": rotate(0, -5); break;
        case "+": case "=": zoom(.84); break;
        case "-": zoom(1 / .84); break;
        case "Home": detailView = false; yaw = pitch = 0; refresh(); break;
        default: return;
      }
      e.preventDefault();
    });

    new ResizeObserver(() => draw()).observe(viewport);
    motion.select(tilt, expression, true);
    if (params.has("action")) motion.play(params.get("action"));
    else if (playing && frame === "body") motion.play("wave", .62);
    if (params.get("gust") === "1") motion.gust();
    motion.advance(T.MathUtils.clamp(Number(params.get("t")) || 0, 0, 3600));
    refresh(true);
    playback();
    status.hidden = true;
    disabled(false);
    viewport.dataset.ready = "true";
    viewport.setAttribute("aria-busy", "false");
  }
  start().catch(reportError);
})();
