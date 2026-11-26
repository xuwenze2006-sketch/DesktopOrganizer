(() => {
  "use strict";

  const find = (id) => document.getElementById(id);
  const viewport = find("viewport");
  const status = find("pet-status");
  const palmButton = find("palm-target");
  const inviteButton = find("high-five");
  const studyButton = find("focus-toggle");
  const finishButton = find("finish-focus");
  const sizeButton = find("desk-size");
  const wearCap = find("wear-cap");
  const themeButtons = Array.from(document.querySelectorAll("button[data-theme]"));
  const controls = [...themeButtons, inviteButton, studyButton, finishButton, sizeButton, wearCap];
  const motionPreference = matchMedia("(prefers-reduced-motion: reduce)");
  let stopRendering = () => {};

  function showError(error, message) {
    stopRendering();
    console.error("桌宠预览", error);
    viewport.dataset.ready = "false";
    viewport.setAttribute("aria-busy", "false");
    palmButton.hidden = true;
    if (message) find("render-error").textContent = message;
    find("render-error").hidden = false;
    status.textContent = "预览暂时不可用。";
    for (const control of controls) control.disabled = true;
  }

  async function start() {
    for (const control of controls) control.disabled = true;
    const THREE = window.THREE;
    let character;
    try {
      character = await window.StudyPet3D.createCharacter(THREE);
    } catch (error) {
      showError(error, "人物素材载入失败。请保留工作室的完整文件夹，再用新版 Edge 或 Chrome 打开。");
      return;
    }
    const renderer = new THREE.WebGLRenderer({
      alpha: true, antialias: true, powerPreference: "low-power"
    });
    const canvas = renderer.domElement;
    canvas.setAttribute("aria-hidden", "true");
    viewport.prepend(canvas);
    canvas.addEventListener("webglcontextlost", (event) => {
      event.preventDefault();
      showError("图形上下文已中断", "图形显示暂时中断。恢复后会继续显示，也可以重新载入页面。");
    });
    renderer.setClearColor(0x000000, 0);
    const scene = new THREE.Scene();
    const camera = new THREE.OrthographicCamera(-3.5, 3.5, 2.2, -2.2, 0.1, 50);
    camera.position.set(3.4, 2.65, 8);
    camera.lookAt(0, 1.32, 0);
    camera.updateMatrixWorld();

    const stage = window.StudyPet3D.createStage(THREE, scene);
    scene.add(character.root);
    const palmPoint = new THREE.Vector3();
    const pointer = { x: 0, y: 0, inside: false, movedAt: -Infinity };
    const pose = {
      time: 0, sit: 0, reading: 0, pause: 0, highFive: 0, prepare: 0, palmOpen: 0, recoil: 0, contact: 0,
      lookX: 0, lookY: 0, reachX: 0, reachY: 0, page: 0, reducedMotion: motionPreference.matches
    };

    let study = "idle";
    let greeting = "idle";
    let theme = "day";
    let greetingStarted = 0;
    let initialLift = 0;
    let initialOpening = 0;
    let deadline = 0;
    let moveFocusToPalm = false;
    let readingTime = 0;
    let settlePageDirection = 0;
    const quietReading = 4.8;
    const turnDuration = 2.55;
    const readingCycle = quietReading + turnDuration;
    let frameRequest = 0;
    let delayRequest = 0;
    let previousFrame = null;
    let inView = true;
    let stopped = false;
    let width = 1;
    let height = 1;

    function updateControls(message) {
      viewport.dataset.activity = study;
      viewport.dataset.greeting = greeting;
      studyButton.textContent = { idle: "开始陪读", reading: "暂停陪读", paused: "继续陪读" }[study];
      finishButton.disabled = study === "idle";
      inviteButton.disabled = greeting !== "idle";
      if (message) status.textContent = message;
    }

    function closePalm() {
      if (document.activeElement === palmButton) {
        // The contact button disappears as the hand lowers.
        studyButton.focus({ preventScroll: true });
      }
      palmButton.hidden = true;
      moveFocusToPalm = false;
    }

    function endGreeting() {
      closePalm();
      greeting = "idle";
    }

    function startGreeting(next, durationMs) {
      initialLift = pose.highFive;
      initialOpening = pose.palmOpen;
      greetingStarted = performance.now();
      deadline = greetingStarted + durationMs;
      greeting = next;
    }

    function settlePage() {
      if (pose.page > 0 && !settlePageDirection) settlePageDirection = pose.page < .5 ? -1 : 1;
    }

    function chooseStudy(next) {
      endGreeting();
      if (next === "idle") settlePage();
      if ((study === "idle" || next === "idle") && !settlePageDirection) readingTime = 0;
      study = next;
      updateControls({
        idle: "她合上书，起来活动一下。",
        reading: "她正陪你读书。",
        paused: "她夹住书页，抬头等你。"
      }[next]);
      requestFrame();
    }
    studyButton.addEventListener("click", () => chooseStudy(study === "reading" ? "paused" : "reading"));
    finishButton.addEventListener("click", () => chooseStudy("idle"));

    inviteButton.addEventListener("click", (event) => {
      if (greeting !== "idle") return;
      startGreeting("waiting", 8000);
      // Let go of a lifted page as the turning hand leaves for the greeting.
      settlePage();
      moveFocusToPalm = event.detail === 0;
      updateControls("她举起手了，点一下她的掌心。");
      requestFrame();
    });
    palmButton.addEventListener("click", () => {
      if (greeting !== "waiting" || palmButton.hidden) return;
      if (performance.now() >= deadline) {
        requestFrame();
        return;
      }
      startGreeting("contact", 840);
      closePalm();
      updateControls("啪！击掌成功。");
      requestFrame();
    });
    function movePointer(event) {
      const bounds = viewport.getBoundingClientRect();
      if (!bounds.width || !bounds.height) return;
      pointer.x = THREE.MathUtils.clamp(2 * (event.clientX - bounds.left) / bounds.width - 1, -1, 1);
      pointer.y = THREE.MathUtils.clamp(1 - 2 * (event.clientY - bounds.top) / bounds.height, -1, 1);
      pointer.inside = true;
      pointer.movedAt = performance.now();
    }
    viewport.addEventListener("pointermove", movePointer);
    viewport.addEventListener("pointerdown", movePointer);
    function leavePointer() {
      if (pointer.inside && greeting === "waiting") deadline = Math.min(deadline, performance.now() + 850);
      pointer.inside = false;
    }
    viewport.addEventListener("pointerleave", leavePointer);
    viewport.addEventListener("pointercancel", leavePointer);

    function setTheme(value) {
      theme = value;
      stage.setTheme(theme);
      document.documentElement.dataset.scene = theme;
      for (const button of themeButtons) button.setAttribute("aria-pressed", String(button.dataset.theme === theme));
      resize();
    }
    for (const button of themeButtons) button.addEventListener("click", () => setTheme(button.dataset.theme));
    if (character.cap) {
      wearCap.checked = character.cap.visible;
      wearCap.closest("label").hidden = false;
      wearCap.addEventListener("change", () => {
        character.cap.visible = wearCap.checked;
        requestFrame();
      });
    }
    sizeButton.addEventListener("click", () => {
      const compact = viewport.classList.toggle("desktop-size");
      sizeButton.setAttribute("aria-pressed", String(compact));
      resize();
    });

    function resize() {
      width = viewport.clientWidth;
      height = viewport.clientHeight;
      if (!width || !height) return;
      const aspect = width / height;
      const sceneWidth = theme === "clear" ? 2.6 : 6.5;
      const span = Math.max(theme === "clear" ? 3.25 : 4.05, sceneWidth / aspect);
      camera.left = -span * aspect / 2;
      camera.right = -camera.left;
      camera.top = span / 2;
      camera.bottom = -camera.top;
      camera.updateProjectionMatrix();
      renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 1.5));
      renderer.setSize(width, height, false);
      requestFrame();
    }

    function updatePose(now, delta) {
      if (greeting !== "idle" && now >= deadline) {
        const missed = greeting === "waiting";
        endGreeting();
        const message = { idle: "她轻轻收回了手。", reading: "她继续低头读书。", paused: "她夹着书页等你。" }[study];
        updateControls(missed || study !== "idle" ? message : undefined);
      }
      const wantsHand = greeting !== "idle";
      const isReading = study === "reading" && !wantsHand;
      pose.reducedMotion = motionPreference.matches;
      if (pose.reducedMotion) settlePage();
      if (settlePageDirection) {
        readingTime += settlePageDirection * delta * 3;
        if (readingTime <= quietReading || readingTime >= readingCycle) {
          readingTime = 0;
          settlePageDirection = 0;
        }
      } else if (isReading && !pose.reducedMotion) {
        readingTime = (readingTime + delta) % readingCycle;
      }
      pose.page = Math.max(0, (readingTime - quietReading) / turnDuration);
      pose.time += delta;
      const {smoothstep, lerp} = THREE.MathUtils;
      const follow = (key, target, rate) => {
        pose[key] = THREE.MathUtils.damp(pose[key], target, pose.reducedMotion ? Math.max(20, rate) : rate, delta);
      };
      const holdingBook = study !== "idle" || settlePageDirection !== 0;
      follow("sit", holdingBook ? 1 : 0, 4);
      follow("reading", holdingBook ? 1 : 0, 5);
      follow("pause", study === "paused" || wantsHand ? 1 : 0, 7);
      const age = Math.max(0, (now - greetingStarted) / 1000);
      const waiting = greeting === "waiting";
      const contacted = greeting === "contact";
      if (waiting) {
        pose.highFive = lerp(initialLift, 1, smoothstep(age, .07, .56));
        pose.palmOpen = lerp(initialOpening, 1, smoothstep(age, .22, .64));
      } else if (contacted) {
        pose.highFive = initialLift * (1 - smoothstep(age, .20, .82));
        pose.palmOpen = initialOpening * (1 - smoothstep(age, .16, .66));
      } else {
        follow("highFive", 0, 7);
        follow("palmOpen", 0, 9);
      }
      const tuck = waiting && !pose.reducedMotion
        ? (1 - initialLift) * smoothstep(age, 0, .12) * (1 - smoothstep(age, .12, .36)) : 0;
      const rebound = contacted && !pose.reducedMotion
        ? smoothstep(age, 0, .09) * (1 - smoothstep(age, .11, .35)) : 0;
      follow("prepare", tuck, 35);
      follow("recoil", rebound, 42);
      follow("contact", contacted ? smoothstep(age, 0, .10) * (1 - smoothstep(age, .32, .82)) : 0, 28);
      const track = pointer.inside && !isReading;
      follow("lookX", track ? pointer.x : 0, 5);
      follow("lookY", track ? pointer.y : 0, 5);
      // Keep the contact position through the rebound even if the pointer moves away.
      if (!contacted) {
        follow("reachX", track && waiting ? pointer.x : 0, 7);
        follow("reachY", track && waiting ? pointer.y : 0, 7);
      }
      stage.setSeat(pose.sit);
      stage.update(pose.time, pose.reducedMotion);
      pose.idle = !wantsHand && !holdingBook;
      const shifting = character.pose(pose);
      if (waiting && pose.highFive > .92 && pose.palmOpen > .92) {
        character.palm.getWorldPosition(palmPoint).project(camera);
        palmButton.style.left = ((1 + palmPoint.x) * width / 2).toFixed(1) + "px";
        palmButton.style.top = ((1 - palmPoint.y) * height / 2).toFixed(1) + "px";
        palmButton.hidden = false;
        if (moveFocusToPalm) {
          palmButton.focus({ preventScroll: true });
          moveFocusToPalm = false;
        }
      }
      return shifting;
    }

    function requestFrame() {
      if (stopped || document.hidden || !inView || frameRequest) return;
      window.clearTimeout(delayRequest);
      frameRequest = requestAnimationFrame(renderFrame);
    }
    function cancelFrame() {
      cancelAnimationFrame(frameRequest);
      clearTimeout(delayRequest);
      frameRequest = 0;
      previousFrame = null;
    }
    function renderFrame(now) {
      frameRequest = 0;
      if (stopped || !inView || document.hidden || !width || !height) return;
      const delta = previousFrame === null ? 1 / 30 : Math.min(0.3, (now - previousFrame) / 1000);
      previousFrame = now;
      const shifting = updatePose(now, delta);
      renderer.render(scene, camera);
      viewport.dataset.ready = "true";
      const moving = shifting || greeting !== "idle" || pose.highFive > .01 || settlePageDirection !== 0 || now - pointer.movedAt < 750 ||
        (study === "reading" && pose.page > 0) || Math.abs((study === "idle" ? 0 : 1) - pose.sit) > 0.01;
      const fps = pose.reducedMotion ? 12 : moving ? 30 : 15;
      delayRequest = setTimeout(requestFrame, Math.max(0, 1000 / fps - (performance.now() - now) - 6));
    }
    stopRendering = () => { stopped = true; cancelFrame(); };
    canvas.addEventListener("webglcontextrestored", () => {
      stopped = false;
      find("render-error").hidden = true;
      for (const control of [...themeButtons, sizeButton, studyButton, wearCap]) control.disabled = false;
      endGreeting();
      updateControls("画面已恢复。");
      resize();
    });
    document.addEventListener("visibilitychange", () => document.hidden ? cancelFrame() : requestFrame());
    new IntersectionObserver(([entry]) => {
      inView = entry.isIntersecting;
      if (inView) requestFrame(); else cancelFrame();
    }).observe(viewport);
    new ResizeObserver(resize).observe(viewport);
    for (const control of controls) control.disabled = false;
    viewport.setAttribute("aria-busy", "false");
    updateControls("把鼠标移到她身边，看看她的反应。");
    setTheme("day");
  }

  start().catch(error => showError(error));
})();
