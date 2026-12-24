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

  // One unit is a metre. Frame the silhouette, including the tuft above the crown.
  const FACE = .751, BODY = 1.70;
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
      float phase = 6.2831853 * vLock.x;
      float t = vLock.y;
      phase += .034*sin(phase*3.0 + t*5.0) + .018*sin(phase*5.0 - 8.0*t);
      // Fade detail below a pixel rather than aliasing in the desktop inset.
      float pixel = fwidth(phase);
      float broad = sin(phase*19.0 + 1.7*sin(phase*4.0 + 3.0*t));
      float thin = sin(phase*55.0 + 1.9*cos(phase*9.0 - t*4.0));
      float hairline = sin(phase*113.0 + 2.6*sin(phase*13.0 + t*3.0));
      float detail = .031*broad*(1.0-smoothstep(1.0,3.0,pixel*19.0))
                   + .026*thin*(1.0-smoothstep(1.0,3.0,pixel*55.0))
                   + .024*hairline*(1.0-smoothstep(1.0,3.0,pixel*113.0));
      float band = (vLock.z - 1.368 + .006*sin(phase) + .0018*broad) / .011;
      float sheen = exp(-band*band) * max(0.0,normal.z);
      col *= 1.0 + detail*(.8 + .72*sheen);
      col += vec3(.118,.110,.108) * sheen * (.68+.32*broad);
      float edge = smoothstep(.32,.96,dot(normal,normalize(vec3(-.94,.45,.13))));
      col += vec3(.57,.50,.44) * edge * edge * (1.0-smoothstep(.55,.97,normal.z))
             * smoothstep(.035,.26,col.r);
    `);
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
        // Silver and skin carry hand-authored vertex colour gradients.
        for (const m of [].concat(node.material || [])) {
          if (!m.isMToonMaterial || !node.geometry?.attributes.color) continue;
          m.ignoreVertexColor = false;
          if (m.name === "Silver") silverFinish(m);
        }
      });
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
    vrm.scene.traverse(node => {
      if (!node.isMesh || node.material.isMeshBasicMaterial) return;
      node.castShadow = node.receiveShadow = true;
    });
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

    let span = params.get("frame") === "body" ? BODY : FACE;
    const view = params.get("view");
    const head = vrm.humanoid.getRawBoneNode("head");
    const neck = vrm.humanoid.getRawBoneNode("neck");
    const defaultTilt = params.has("tilt") ? params.get("tilt") === "1" : !params.has("view");
    let tilt = defaultTilt;
    let yaw = Object.hasOwn(views, view) ? views[view] : Number.isFinite(+view) ? wrap(+view) : 0;
    let pitch = 0;
    let expression = expressions.includes(params.get("expression")) ? params.get("expression") : "neutral";
    let light = params.get("light") === "shade" ? "shade" : "neutral";
    let bg = params.get("bg") === "dark" ? "dark" : "light";

    function syncControls() {
      const frame = span === FACE ? "face" : span === BODY ? "body" : "";
      const selected = {frame, expression, light, bg};
      for (const button of buttons) {
        const data = button.dataset;
        if (data.view) {
          button.setAttribute("aria-pressed", pitch === 0 && wrap(yaw - views[data.view]) === 0);
        } else {
          for (const field of Object.keys(selected)) {
            if (data[field]) button.setAttribute("aria-pressed", data[field] === selected[field]);
          }
        }
      }
      document.documentElement.dataset.backdrop = bg;
      byId("tilt").setAttribute("aria-pressed", tilt);
      byId("magnification").value = Math.round(FACE / span * 100) + "%";
    }

    function updateModel() {
      // Pose the rig in 3D. The camera stays upright in both viewports.
      vrm.scene.rotation.y = tilt ? .435 : 0;
      neck.rotation.z = tilt ? .055 : 0;
      head.rotation.set(0, tilt ? -.274 : 0, tilt ? .15 : 0, "YXZ");
      for (const name of expressions)
        vrm.expressionManager?.setValue(name, Number(name === expression));
      vrm.expressionManager?.update();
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
      if (clean) return;
      // Only lights and expressions invalidate the fixed desktop proof. Reuse
      // the same WebGL context and restore the main frame before repaint.
      renderer.setSize(512, 512, false);
      renderer.render(scene, desk);
      proof.drawImage(portrait, 0, 0, 256, 256);
    }

    function draw() {
      const width = viewport.clientWidth, height = viewport.clientHeight;
      if (!width || !height) return;
      const ratio = Math.min(Math.max(1.5, devicePixelRatio || 1), 2, 2800 / Math.max(width, height));
      const w = Math.round(width * ratio), h = Math.round(height * ratio);
      if (portrait.width !== w || portrait.height !== h) renderer.setSize(w, h, false);
      const aspect = w / h;
      // Leave room for the floating controls on narrow displays. The clean
      // view uses the entire viewport for reproducible, uncropped captures.
      const margin = clean ? 0 : Math.min(.32, (width < 500 ? 115 : 86) / height);
      const extent = Math.max(span / (1 - margin), Math.min(.86, span * .83) / aspect);
      camera.top = extent / 2;
      camera.bottom = -camera.top;
      camera.right = camera.top * aspect;
      camera.left = -camera.right;
      camera.updateProjectionMatrix();
      const centre = span > FACE
        ? T.MathUtils.lerp(1.23, .77, Math.min(1, (span - FACE) / (BODY - FACE)))
        : T.MathUtils.lerp(1.242, 1.23, span / FACE);
      const a = T.MathUtils.degToRad(yaw), p = T.MathUtils.degToRad(pitch);
      camera.position.set(4 * Math.sin(a) * Math.cos(p), centre + 4 * Math.sin(p), 4 * Math.cos(a) * Math.cos(p));
      camera.lookAt(0, centre, 0);
      renderer.render(scene, camera);
    }

    function refresh(modelChanged = false) {
      syncControls();
      if (modelChanged) updateModel();
      draw();
    }
    function zoom(factor) {
      span = T.MathUtils.clamp(span * factor, .19, 2.3);
      // Round-trip zoom can miss an exact preset by one floating-point step.
      if (Math.abs(span - FACE) < 1e-9) span = FACE;
      else if (Math.abs(span - BODY) < 1e-9) span = BODY;
      refresh();
    }
    function rotate(x, y) {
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
        if (data.view) { yaw = views[data.view]; pitch = 0; }
        else if (data.frame) span = data.frame === "body" ? BODY : FACE;
        else if (data.light) light = data.light;
        else if (data.expression) expression = data.expression;
        else if (data.bg) bg = data.bg;
        else if (button.id === "tilt") tilt = !tilt;
        else if (button.id === "zoom-in") return zoom(.84);
        else if (button.id === "zoom-out") return zoom(1 / .84);
        else if (button.id === "save") return saveImage();
        else if (button.id === "reset") {
          yaw = pitch = 0;
          tilt = defaultTilt;
          span = FACE;
          expression = light = "neutral";
          bg = "light";
        }
        refresh(Boolean(data.light || data.expression || button.id === "reset" || button.id === "tilt"));
      });
    }

    let drag;
    portrait.addEventListener("pointerdown", e => {
      if (e.button || drag) return;
      portrait.setPointerCapture(e.pointerId);
      drag = {id: e.pointerId, x: e.clientX, y: e.clientY};
    });
    portrait.addEventListener("pointermove", e => {
      if (drag?.id !== e.pointerId) return;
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
        case "Home": yaw = pitch = 0; refresh(); break;
        default: return;
      }
      e.preventDefault();
    });

    new ResizeObserver(draw).observe(viewport);
    refresh(true);
    status.hidden = true;
    disabled(false);
    viewport.dataset.ready = "true";
    viewport.setAttribute("aria-busy", "false");
  }
  start().catch(reportError);
})();
