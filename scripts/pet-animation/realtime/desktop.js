(() => {
    "use strict";

    const bridge = window.chrome?.webview;
    if (!bridge) return;

    // A small reading stool belongs to the seated pose; desktop scenery is drawn by WPF.
    function createStool(T) {
        const stool = new T.Group();
        const wood = new T.MeshStandardMaterial({color: 0x806349, roughness: .9});
        const top = new T.Mesh(new T.BoxGeometry(.70,.08,.60),wood);
        top.position.y = .623;
        stool.add(top);
        const leg = new T.CylinderGeometry(.036,.029,.60,8);
        for (const x of [-.26,.26]) for (const z of [-.22,.22]) {
            const post = new T.Mesh(leg,wood);
            post.position.set(x,.30,z);
            post.rotation.set(z*.17,0,-x*.17);
            stool.add(post);
        }
        return stool;
    }

    async function start() {
        const T = window.THREE;
        const rig = await window.StudyPet3D.createCharacter(T);
        const renderer = new T.WebGLRenderer({alpha:true, antialias:true, powerPreference:"low-power"});
        renderer.setSize(256,256,false);
        renderer.setClearColor(0,0);
        const canvas = renderer.domElement;
        document.body.appendChild(canvas);
        const scene = new T.Scene();
        const camera = new T.OrthographicCamera(-1.51,1.51,1.51,-1.51,.1,24);
        camera.position.set(.95,2.18,6.9);
        camera.lookAt(0,1.35,.18);
        camera.updateMatrixWorld();
        const key = new T.DirectionalLight(0xffefde,1.65);
        key.position.set(-2,4,4);
        const fill = new T.DirectionalLight(0xe8edff,.45);
        fill.position.set(2,1.9,2);
        const stool = createStool(T);
        scene.add(rig.root,stool,key,fill,new T.HemisphereLight(0xfff3e8,0xcfcbbc,1.44));

        const pose = {
            time:0, sit:0, reading:0, pause:0, highFive:0, contact:0, prepare:0, recoil:0,
            palmOpen:0, lookX:0, lookY:0, reachX:0, reachY:0, page:0, reducedMotion:false,
            resting:0, carried:0, stretch:0, petted:0
        };
        const palm = new T.Vector3();
        const {smoothstep, lerp, damp, clamp} = T.MathUtils;
        let clip = "idle", study = "idle", seconds = 0, began = 0;
        let pointerX = 0, pointerY = 0, entryHand = 0, entryPalm = 0;
        let pageTurning = false, settling = 0;
        let active = false, failed = false, waitingForHost = false;
        let timer = null, lastFrame = null, nextFrame = 0;

        function updatePose(now, dt) {
            const age = Math.max(0,(now-began)/1000);
            const progress = seconds > 0 ? Math.min(1,age/seconds) : 0;
            const aim = (key,value,rate) => {
                pose[key] = damp(pose[key],value,pose.reducedMotion ? Math.max(20,rate) : rate,dt);
            };
            if (settling) {
                pose.page += settling*dt*1.6;
                if (pose.page <= 0 || pose.page >= 1) { pose.page = 0; settling = 0; }
            } else if (pageTurning && clip !== "readPaused") {
                pose.page += dt/2.55;
                if (pose.page >= 1) { pose.page = 0; pageTurning = false; }
            }
            const greeting = clip.startsWith("highFive");
            const holdingBook = (clip.startsWith("read") && clip !== "readClose") ||
                (greeting && study !== "idle") || settling !== 0;
            const sleeping = clip === "sleepStart" || clip === "sleepLoop";
            const lifted = clip === "raisedStart" || clip === "raisedLoop";
            const touched = clip === "touchStart" || clip === "touchLoop";
            aim("sit",holdingBook || sleeping ? 1 : 0,5);
            aim("reading",holdingBook ? 1 : 0,6);
            aim("pause",clip === "readPaused" || greeting ? 1 : 0,7);
            aim("resting",sleeping ? 1 : 0,5);
            aim("carried",lifted ? 1 : 0,9);
            aim("petted",touched ? 1 : 0,8);
            aim("stretch",clip === "stretch" ? Math.sin(Math.PI*progress)**2 : 0,14);

            const playful = clip === "highFivePlayfulRaise";
            const raising = playful || clip === "highFiveRaise";
            const hit = clip === "highFiveHit";
            const wave = clip === "wave";
            const reduced = pose.reducedMotion;
            if (raising) {
                pose.highFive = lerp(entryHand,1,smoothstep(progress,playful ? .29 : .08,.96));
                pose.palmOpen = lerp(entryPalm,1,smoothstep(progress,playful ? .49 : .30,1));
            } else if (clip === "highFiveHold" || hit) {
                pose.highFive = pose.palmOpen = 1;
            } else if (clip === "highFiveLower") {
                pose.highFive = entryHand*(1-smoothstep(progress,0,1));
                pose.palmOpen = entryPalm*(1-smoothstep(progress,0,.86));
            } else {
                const waveLift = wave ? smoothstep(progress,0,.22)*(1-smoothstep(progress,.73,1)) : 0;
                aim("highFive",waveLift,18);
                aim("palmOpen",waveLift,15);
            }
            const tuck = !reduced && raising ? smoothstep(progress,0,.18)*(1-smoothstep(progress,.23,.53)) : 0;
            const bounce = !reduced && hit ? smoothstep(age,0,.075)*(1-smoothstep(age,.105,.32)) : 0;
            aim("prepare",tuck,35);
            aim("recoil",bounce,42);
            aim("contact",hit ? smoothstep(age,0,.10) : 0,hit ? 30 : 7);
            const following = !holdingBook || greeting || clip === "readPaused";
            aim("lookX",following ? pointerX : 0,5);
            aim("lookY",following ? pointerY : 0,5);
            // Freeze the offered target at impact even if the pointer moves away.
            if (!hit) {
                aim("reachX",wave && !reduced ? Math.sin(age*13)*.8 : greeting ? pointerX : 0,9);
                aim("reachY",greeting ? pointerY : 0,8);
            }
            pose.time += dt;
            rig.pose(pose);
            stool.visible = pose.sit > .02;
            stool.scale.setScalar(Math.max(.001,smoothstep(pose.sit,0,.72)));
        }

        function cancelFrame() {
            if (timer !== null) clearTimeout(timer);
            timer = null;
        }
        function fail() {
            if (failed) return;
            failed = true;
            cancelFrame();
            bridge.postMessage({type:"error",message:"无法绘制立体桌宠"});
        }
        function schedule() {
            if (failed || !active || waitingForHost || timer !== null) return;
            timer = setTimeout(render,Math.max(0,nextFrame-performance.now()));
        }
        function render() {
            timer = null;
            if (failed || !active || waitingForHost) return;
            try {
                const now = performance.now();
                const dt = lastFrame === null ? 1/24 : clamp((now-lastFrame)/1000,0,.25);
                lastFrame = now;
                updatePose(now,dt);
                renderer.render(scene,camera);
                rig.palm.getWorldPosition(palm).project(camera);
                const image = canvas.toDataURL("image/png");
                const still = clip === "idle" || clip === "readLoop" || clip === "readPaused" ||
                    clip === "sleepLoop" || clip === "highFiveHold";
                const transitioning = pose.time < .8 || now-began < 850 || pageTurning || settling !== 0;
                nextFrame = now + 1000/(pose.reducedMotion || (still && !transitioning) ? 8 : 24);
                waitingForHost = true;
                bridge.postMessage({type:"frame",clip,image:image.slice("data:image/png;base64,".length),
                    palmX:clamp((1+palm.x)/2,0,1),palmY:clamp((1-palm.y)/2,0,1)});
            } catch { fail(); }
        }
        bridge.addEventListener("message",event => {
            const message = event.data;
            if (!message || failed) return;
            if (message.type === "ack") {
                waitingForHost = false;
                schedule();
                return;
            }
            if (typeof message.reducedMotion === "boolean") pose.reducedMotion = message.reducedMotion;
            if (Number.isFinite(message.lookX)) pointerX = clamp(message.lookX,-1,1);
            if (Number.isFinite(message.lookY)) pointerY = clamp(message.lookY,-1,1);
            if (Number.isFinite(message.durationMs)) seconds = Math.max(.001,message.durationMs/1000);
            if (typeof message.clip === "string" && message.clip !== clip) {
                clip = message.clip;
                began = performance.now();
                entryHand = pose.highFive;
                entryPalm = pose.palmOpen;
                if (clip.startsWith("read")) study = clip === "readPaused" ? "paused" : clip === "readClose" ? "idle" : "reading";
                else if (!clip.startsWith("highFive")) study = "idle";
                if (clip === "readTurn" && !pose.reducedMotion) pageTurning = true;
                nextFrame = 0;
                cancelFrame();
            }
            if (["reading","paused","idle"].includes(message.study)) study = message.study;
            if ((pose.reducedMotion || !["readLoop","readTurn","readPaused"].includes(clip)) && pageTurning) {
                pageTurning = false;
                if (pose.page > 0) settling = pose.page < .5 ? -1 : 1;
            }
            if (typeof message.active === "boolean") active = message.active;
            if (!active) {
                lastFrame = null;
                cancelFrame();
            } else schedule();
        });
        canvas.addEventListener("webglcontextlost",fail);
        bridge.postMessage({type:"ready"});
    }
    start().catch(() => bridge.postMessage({type:"error",message:"无法载入立体桌宠"}));
})();
