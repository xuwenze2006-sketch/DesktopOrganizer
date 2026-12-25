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

    function createDesktopLighting(T,scene,rig) {
        const key = new T.DirectionalLight();
        const fill = new T.DirectionalLight();
        const sky = new T.HemisphereLight();
        scene.add(key,fill,sky);
        const cloth = new Map();
        rig.root.traverse(node => {
            for (const m of [].concat(node.material || [])) {
                if (m.isMToonMaterial && (/CLOTH|cap cloth/.test(m.name)) && !cloth.has(m))
                    cloth.set(m,{shade:m.shadeColorFactor.clone(), sky:m.giEqualizationFactor});
            }
        });
        let warm;
        function setScene(id) {
            // The sun catches the plaza roof from the upper left. The two neutral
            // softboxes remain the default for transparent and user-supplied scenes.
            const plaza = id === "tiananmen";
            if (plaza === warm) return;
            warm = plaza;
            key.position.set(...(plaza ? [-4.15,3.65,2] : [-2,4,4]));
            key.color.setHex(plaza ? 0xffdfbc : 0xffefde);
            key.intensity = plaza ? 2.9 : 1.65;
            fill.position.set(3,1.9,2.4);
            fill.color.setHex(plaza ? 0xc0cedd : 0xe8edff);
            fill.intensity = plaza ? .15 : .45;
            sky.color.setHex(plaza ? 0xf9eddb : 0xfff3e8);
            sky.groundColor.setHex(plaza ? 0x927b73 : 0xcfcbbc);
            sky.intensity = plaza ? .65 : 1.44;
            for (const [m,base] of cloth) {
                m.shadeColorFactor.copy(base.shade).multiplyScalar(plaza ? .42 : 1);
                m.giEqualizationFactor = plaza ? .25 : base.sky;
            }
        }
        setScene("none");
        return {setScene, key};
    }

    // Measure the actual shoe meshes once. The markers then travel with each
    // foot bone, so pickup, seated and standing poses share the same projection.
    function createFrameAnchors(T,rig,stool,camera) {
        const p = new T.Vector3();
        rig.root.updateMatrixWorld(true);
        const bounds = [new T.Box3(),new T.Box3()];
        const crownPoints = [];
        const crownDirections = Array.from({length:9},(_,i) => new T.Vector3(
            i === 8 ? 0 : .58*Math.cos(i*Math.PI/4),1,i === 8 ? 0 : .58*Math.sin(i*Math.PI/4)));
        const scores = Array(9).fill(-Infinity);
        rig.cap.traverse(mesh => {
            if (!mesh.isMesh || ![].concat(mesh.material).some(m=>m.name==="Archive cap cloth")) return;
            const vertices = mesh.geometry.getAttribute("position");
            for (let i=0; i<vertices.count; i++) {
                mesh.localToWorld(p.fromBufferAttribute(vertices,i));
                crownDirections.forEach((axis,j) => {
                    const score = p.dot(axis);
                    if (score > scores[j]) { scores[j]=score; crownPoints[j]=p.clone(); }
                });
            }
        });
        for (const point of crownPoints) rig.cap.worldToLocal(point);
        rig.root.traverse(mesh => {
            if (!mesh.isSkinnedMesh || ![].concat(mesh.material).some(m=>m.name==="Shoes_01_CLOTH")) return;
            const vertices = mesh.geometry.getAttribute("position");
            for (let i=0; i<vertices.count; i++) {
                mesh.localToWorld(mesh.getVertexPosition(i,p));
                bounds[Number(p.x>0)].expandByPoint(p);
            }
        });
        const feet = ["R","L"].map((side,i) => {
            const foot = rig.root.getObjectByName("J_Bip_"+side+"_Foot");
            const sole = bounds[i].getCenter(new T.Vector3());
            sole.y = bounds[i].min.y;
            return {foot,sole:foot.worldToLocal(sole)};
        });
        const torso = rig.root.getObjectByName("J_Bip_C_Spine");
        const legs = stool.children.slice(1);
        const bone = name => rig.root.getObjectByName("J_Bip_"+name);
        // The widths describe the uniform around each joint chain, in fractions
        // of the frame. Only these ground-plane lobes travel across the bridge.
        const castChains = [
            {nodes:["C_Hips","C_Neck","C_Head_end"], widths:[.116,.080]},
            ...["R","L"].flatMap(side => [
                {nodes:[side+"_Foot",side+"_LowerLeg",side+"_UpperLeg"], widths:[.046,.065]},
                {nodes:[side+"_UpperArm",side+"_LowerArm",side+"_Hand"], widths:[.048,.039]}
            ])
        ].map(({nodes,widths}) => ({nodes:nodes.map(bone),widths}))
            .filter(chain => chain.nodes.every(Boolean));
        function projectFloor() {
            p.y=0;
            p.project(camera);
            return [(1+p.x)/2,(1-p.y)/2];
        }
        function castUniform(lightDirection) {
            const parts = [];
            for (const {nodes,widths} of castChains) {
                let start;
                for (let i=0; i<nodes.length; i++) {
                    p.setFromMatrixPosition(nodes[i].matrixWorld);
                    // Foreshorten the cast consistently, so the head still lands
                    // on the small stage. The sun's ground-plane bearing is unchanged.
                    p.addScaledVector(lightDirection,-.45*p.y/lightDirection.y);
                    const end = projectFloor().map(v => Math.round(v*10000)/10000);
                    if (start) parts.push([start,end,widths[i-1]]);
                    start=end;
                }
            }
            return parts;
        }
        return function anchors(lightDirection, showCast) {
            let minY=1, minX=1, maxX=0;
            for (const point of crownPoints) {
                rig.cap.localToWorld(p.copy(point)).project(camera);
                minY=Math.min(minY,(1-p.y)/2);
                minX=Math.min(minX,(1+p.x)/2);
                maxX=Math.max(maxX,(1+p.x)/2);
            }
            const footPoints = feet.map(({foot,sole}) => {
                foot.localToWorld(p.copy(sole));
                const lift=Math.max(0,p.y);
                return [...projectFloor(),lift];
            });
            const stoolPoints = stool.visible && stool.scale.y>.98 ? legs.map(leg => {
                leg.localToWorld(p.set(0,-.3,0));
                return projectFloor();
            }) : [];
            torso.getWorldPosition(p);
            p.addScaledVector(lightDirection,-p.y/lightDirection.y);
            return {crownX:(minX+maxX)/2,crownY:minY,ground:{feet:footPoints,stool:stoolPoints,
                cast:projectFloor(),castParts:showCast ? castUniform(lightDirection) : undefined}};
        };
    }

    async function start() {
        const T = window.THREE;
        const rig = await window.StudyPet3D.createCharacter(T);
        const renderer = new T.WebGLRenderer({alpha:true, antialias:true, powerPreference:"low-power"});
        // Resolve subpixel eyes, seams and hat edges before sending the compact
        // 256px frame. The WPF bitmap, hit mask and bridge traffic stay at 256px.
        renderer.setSize(512,512,false);
        renderer.setClearColor(0,0);
        const canvas = renderer.domElement;
        document.body.appendChild(canvas);
        const frameCanvas = document.createElement("canvas");
        frameCanvas.width = frameCanvas.height = 256;
        const frameContext = frameCanvas.getContext("2d");
        frameContext.imageSmoothingQuality = "high";
        frameContext.globalCompositeOperation = "copy";
        const scene = new T.Scene();
        const camera = new T.OrthographicCamera(-1.51,1.51,1.51,-1.51,.1,24);
        camera.position.set(.95,2.18,6.9);
        camera.lookAt(0,1.35,.18);
        camera.updateMatrixWorld();
        const stool = createStool(T);
        scene.add(rig.root,stool);
        const lighting = createDesktopLighting(T,scene,rig);
        const anchors = createFrameAnchors(T,rig,stool,camera);

        const cueSeconds = new Map([["listen",1.9],["think",2.2],["encourage",2.25],["celebrate",2.05]]);
        const pose = {
            time:0, sit:0, reading:0, pause:0, highFive:0, contact:0, prepare:0, recoil:0,
            palmOpen:0, lookX:0, lookY:0, reachX:0, reachY:0, page:0, reducedMotion:false,
            resting:0, carried:0, stretch:0, petted:0,
            listen:0, think:0, encourage:0, celebrate:0, nod:0, speaking:0
        };
        const palm = new T.Vector3();
        const {smoothstep, lerp, damp, clamp} = T.MathUtils;
        let clip = "idle", study = "idle", seconds = 0, began = 0;
        let pointerX = 0, pointerY = 0, entryHand = 0, entryPalm = 0;
        let pageTurning = false, settling = 0;
        let active = false, failed = false, waitingForHost = false;
        let showCast = false;
        let timer = null, lastFrame = null, nextFrame = 0;
        let cue = null, cueSequence = 0, cueBegan = 0;
        let speaking = false;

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
            aim("speaking",speaking && !sleeping && !pose.reducedMotion ? 1 : 0,20);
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
            // A single reply may span many host poses. Shape one attack and release
            // from the cue timestamp, independent of reading loops and head tracking.
            const cueAge = Math.max(0,(now-cueBegan)/1000);
            const duration = cueSeconds.get(cue) || 0;
            if (cueAge >= duration) cue = null;
            const envelope = smoothstep(cueAge,0,.3)*(1-smoothstep(cueAge,duration-.55,duration));
            for (const key of cueSeconds.keys()) aim(key,key === cue ? envelope : 0,12);
            const nod = cue === "listen" || cue === "encourage";
            aim("nod",!reduced && nod ? smoothstep(cueAge,.30,.58)*(1-smoothstep(cueAge,.58,.97)) : 0,20);
            // Freeze the offered target at impact even if the pointer moves away.
            if (!hit) {
                aim("reachX",wave && !reduced ? Math.sin(age*13)*.8 : greeting ? pointerX : 0,9);
                aim("reachY",greeting ? pointerY : 0,8);
            }
            pose.time += dt;
            pose.idle = clip === "idle" && study === "idle";
            const shifting = rig.pose(pose);
            stool.visible = pose.sit > .02;
            stool.scale.setScalar(Math.max(.001,smoothstep(pose.sit,0,.72)));
            return shifting;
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
                const shifting = updatePose(now,dt);
                renderer.render(scene,camera);
                rig.palm.getWorldPosition(palm).project(camera);
                frameContext.drawImage(canvas,0,0,256,256);
                const image = frameCanvas.toDataURL("image/png");
                const still = clip === "idle" || clip === "readLoop" || clip === "readPaused" ||
                    clip === "sleepLoop" || clip === "highFiveHold";
                const transitioning = cue !== null || pose.speaking > .01 || pose.time < .8 || now-began < 850 || pageTurning || settling !== 0 || shifting;
                nextFrame = now + 1000/(pose.reducedMotion || (still && !transitioning) ? 8 : 24);
                waitingForHost = true;
                bridge.postMessage({type:"frame",clip,...anchors(lighting.key.position,showCast),image:image.slice("data:image/png;base64,".length),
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
            speaking = message.speaking === true && message.active !== false;
            if (typeof message.scene === "string") {
                lighting.setScene(message.scene);
                showCast = ["tiananmen","sunset","tree-grass"].includes(message.scene);
            }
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
            // A new explicit gesture owns the body, even if the host sends another
            // pointer update carrying the same chat cue a frame later.
            const allowsCue = clip === "idle" || clip === "stretch" || clip.startsWith("read");
            if (!allowsCue || message.active === false) cue = null;
            if (Number.isSafeInteger(message.cueSequence) && message.cueSequence > cueSequence) {
                cueSequence = message.cueSequence;
                cue = allowsCue && message.active !== false && cueSeconds.has(message.cue) ? message.cue : null;
                cueBegan = performance.now();
                nextFrame = 0;
                cancelFrame();
            }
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
