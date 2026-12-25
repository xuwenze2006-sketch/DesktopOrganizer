(() => {
    "use strict";

    window.StudyPet3D.createCharacter = async function createCharacter(T) {
        const vrm = await window.StudyPet3D.loadAvatar(T);
        const root = new T.Group();
        const bodySpace = new T.Group();
        root.add(bodySpace);
        bodySpace.add(vrm.scene);
        // A rest-pose bounding sphere can leave seated shoes outside the draw list.
        vrm.scene.traverse(part => {
            if (part.isSkinnedMesh) part.frustumCulled = false;
        });
        const bone = name => vrm.humanoid.getNormalizedBoneNode(name);
        const vec = (x=0,y=0,z=0) => new T.Vector3(x,y,z);
        const mix = T.MathUtils.lerp;
        // VRM 1.0 normalized bones have the same axes and a T-pose regardless
        // of the rotations in the artist's raw skinning rig.
        vrm.scene.updateWorldMatrix(true,true);
        const hips = bone("hips"), spine = bone("spine"), chest = bone("chest");
        const neck = bone("neck"), head = bone("head");
        const restHip = hips.getWorldPosition(vec());
        const restFoot = bone("leftFoot").getWorldPosition(vec());
        // Fit the body to the chair and floor independently of the removable headwear.
        const cap = vrm.scene.getObjectByName("ArchiveFieldCap1981");
        const capParent = cap?.parent;
        cap?.removeFromParent();
        const bounds = new T.Box3().setFromObject(vrm.scene);
        capParent?.add(cap);
        const scale = 2.65 / (bounds.max.y - bounds.min.y);
        const floorOffset = -bounds.min.y * scale;
        const seatHipY = .67 + (restHip.y - bone("leftUpperLeg").getWorldPosition(vec()).y + .055) * scale;
        bodySpace.scale.setScalar(scale);
        const book = window.StudyPet3D.createNotebook(T);
        bodySpace.add(book.root);
        const inverseParent = new T.Quaternion();
        const rotation = new T.Quaternion();
        const from = vec(), direction = vec(), elbow = vec(), axis = vec(), sideVector = vec();
        const target = vec(), hint = vec(), origin = vec(), relativeBook = vec();
        const wristX = vec(), wristY = vec(), wristZ = vec(), palmNormal = vec(), fingerDir = vec();
        const handBasis = new T.Matrix4(), desiredRest = new T.Quaternion();
        const desiredRead = new T.Quaternion(), desiredWave = new T.Quaternion();
        const desiredTurn = new T.Quaternion(), desiredCarry = new T.Quaternion(), desiredCue = new T.Quaternion();
        const pageEdge = vec(), grip = vec(), padOffset = vec(), outsideCover = vec();
        const identity = new T.Quaternion();
        const up = vec(0,1,0), shoeRotation = new T.Quaternion();
        function bodyPoint(node, out) {
            return bodySpace.worldToLocal(node.getWorldPosition(out));
        }
        function chain(side, prefix, middle, last) {
            const upper = bone(side + prefix), lower = bone(side + middle), end = bone(side + last);
            return { upper,lower,end, a:lower.position.length(), b:end.position.length() };
        }
        function aim(node, child, desiredDirection) {
            node.parent.getWorldQuaternion(inverseParent).invert();
            // The wrapper has only translation and uniform scale.
            direction.copy(desiredDirection).applyQuaternion(inverseParent).normalize();
            node.quaternion.setFromUnitVectors(from.copy(child.position).normalize(),direction);
        }
        function pointChain(limb, goal, preferredBend) {
            const {upper,lower,end,a,b} = limb;
            bodyPoint(upper,origin);
            axis.copy(goal).sub(origin);
            const length = T.MathUtils.clamp(axis.length(),Math.abs(a-b)+.001,a+b-.0001);
            axis.normalize();
            sideVector.copy(preferredBend).addScaledVector(axis,-preferredBend.dot(axis)).normalize();
            const near = (a*a - b*b + length*length) / (2*length);
            elbow.copy(axis).multiplyScalar(near).addScaledVector(sideVector,Math.sqrt(Math.max(0,a*a-near*near)));
            aim(upper,lower,elbow);
            elbow.multiplyScalar(-1).addScaledVector(axis,length);
            aim(lower,end,elbow);
        }
        function setWorldRotation(node, desired) {
            node.parent.getWorldQuaternion(inverseParent).invert();
            node.quaternion.multiplyQuaternions(inverseParent,desired);
        }
        // In the supplied T-pose the fingers extend laterally and both palms
        // face down. Build the target wrist orientation from those two axes.
        function handOrientation(sign, fingers, normal, out) {
            wristX.copy(fingers).normalize().multiplyScalar(sign);
            wristY.copy(normal).negate();
            wristZ.crossVectors(wristX,wristY).normalize();
            wristY.crossVectors(wristZ,wristX);
            return out.setFromRotationMatrix(handBasis.makeBasis(wristX,wristY,wristZ));
        }
        const limbs = ["right","left"].map((side,index) => {
            const sign = index ? 1 : -1;
            const arm = chain(side,"UpperArm","LowerArm","Hand");
            const leg = chain(side,"UpperLeg","LowerLeg","Foot");
            const digits = ["Index","Middle","Ring","Little"].map(digit =>
                ["Proximal","Intermediate","Distal"].map(joint => bone(side + digit + joint))
            );
            const thumb = ["Metacarpal","Proximal","Distal"].map(joint => bone(side + "Thumb" + joint));
            // Aim the pad, not the wrist, at the moving paper. The raw fingertip marker
            // gives the last phalanx's length; normalized bones drive the signed pose.
            const distal = digits[0][2], rawDistal = vrm.humanoid.getRawBoneNode(side + "IndexDistal");
            let indexPad = null;
            if (distal && rawDistal) {
                const tip = rawDistal.children.find(child => child.name.endsWith("_end"));
                indexPad = new T.Object3D();
                indexPad.position.copy(distal.position).setLength((tip?.position.length() ?? .018) * .82);
                distal.add(indexPad);
            }
            return { sign,arm,leg,digits,thumb,indexPad };
        });
        // Keep the outer knuckles off the sheet while the index and thumb meet.
        // Finger spread for an offered palm comes from the base joints only.
        const spread = [.11, .025, -.055, -.15];
        const jointCurl = [.72, 1, .64];
        const pageCurl = [[.531,.951,.750],[0,.80,.35],[0,.80,.50],[.06,.77,.50]];
        const pageSpread = [-.043,-.15,-.15,.15];
        const thumbPinch = [[.112,.500,-.402],[.063,.355,-.035],[.014,.125,-.080]];
        function poseFingers(limb, reading, pinch, opened, recoil, brush) {
            const {sign,digits,thumb} = limb;
            for (let i = 0; i < digits.length; i++) {
                const extension = T.MathUtils.smoothstep(opened, .035 * i, 1);
                for (let j = 0; j < digits[i].length; j++) {
                    const node = digits[i][j];
                    if (!node) continue;
                    const curl = mix(mix(.24 + brush*(.045 + .04*i)*jointCurl[j], .15, reading), pageCurl[i][j], pinch);
                    node.rotation.z = -sign * (curl * (1 - extension) + recoil * (.07 + i * .025) * jointCurl[j]);
                    node.rotation.y = j === 0 ? sign * (pageSpread[i]*pinch - spread[i]*extension) : 0;
                }
            }
            for (let j = 0; j < thumb.length; j++) {
                if (!thumb[j]) continue;
                const [x,y,z] = thumbPinch[j];
                thumb[j].rotation.set(x*pinch,sign*(y*pinch - (j === 1 ? .30*opened : 0)),
                    sign*(z*pinch + (j === 1 ? .045*opened : 0)));
            }
        }
        // Attach to the rendered hand rather than the normalized driver. The
        // projected hit target follows the mesh after twist constraints run.
        const hand = vrm.humanoid.getRawBoneNode("leftHand");
        const knuckle = vrm.humanoid.getRawBoneNode("leftMiddleProximal");
        const palm = new T.Object3D();
        hand.add(palm);
        palm.position.copy(hand.worldToLocal(knuckle.getWorldPosition(vec()))).multiplyScalar(.62);
        const headCenter = vec();
        const hipsBase = hips.position.clone();
        let previousTime = null;
        // Count visible idle time; each side settles before the next transfer.
        const holds = [22,31,26,34];
        const transferSeconds = 3.2;
        let holdIndex = 0, standTime = 0;

        function pose(state) {
            const {time,sit,reading,pause,highFive,contact,lookX,lookY,reachX,reachY,page,reducedMotion} = state;
            const {prepare = 0, palmOpen = highFive, recoil = contact} = state;
            const {resting = 0, carried = 0, stretch = 0, petted = 0} = state;
            const {listen = 0, think = 0, encourage = 0, celebrate = 0, nod = 0} = state;
            const study = reading * (1 - pause);
            const breath = reducedMotion ? 0 : Math.sin(time * 1.65);
            const stance = 1 - Math.max(sit,carried,stretch);
            const atEase = stance * (1 - highFive);
            const standingIdle = state.idle && !reducedMotion && stance > .98 && highFive < .02;
            if (sit > .998 || carried > .998) {
                // Start a fresh wait after getting up or being set down.
                holdIndex = 0;
                standTime = 0;
            } else if (standingIdle && previousTime !== null) {
                standTime += T.MathUtils.clamp(time - previousTime,0,.25);
                if (standTime >= holds[holdIndex] + transferSeconds) {
                    standTime -= holds[holdIndex] + transferSeconds;
                    holdIndex = (holdIndex + 1) % holds.length;
                }
            }
            const ease = T.MathUtils.smootherstep;
            const phase = T.MathUtils.clamp((standTime-holds[holdIndex]) / transferSeconds,0,1);
            const startingRight = holdIndex % 2 === 0;
            const across = ease(phase,.07,.91);
            const leftLoad = startingRight ? across : 1-across;
            const side = 1-2*leftLoad;
            const release = 1-ease(phase,0,.57), settle = ease(phase,.42,1);
            const cuffTime = standTime - holds[holdIndex]*.54;
            const brush = ease(cuffTime,0,.85) * (1-ease(cuffTime,1.25,2.60));
            const shift = reducedMotion ? 0 : Math.sin(.69*time) * (.7 + .3*Math.cos(.33*time));
            const hipX = mix(-.044,.034,leftLoad)*stance - .009*shift*atEase*side;
            const hipZ = .052*leftLoad*stance;
            book.open(reading,page);
            const gripWeight = book.turnContact(pageEdge) * reading;
            // She sees the corner before reaching, then follows it across the spine.
            // Finish tracking a page under the fingertips. A reply can lift her
            // eyes and free one hand only once the book is steady.
            const cueMotion = (reducedMotion ? .24 : 1) * (1-gripWeight) *
                (1-Math.max(highFive,resting,carried,petted));
            const attention = Math.min(1,listen+think+encourage+celebrate)*cueMotion;
            const readingGaze = study*(1-attention);
            const gazeAtPage = reducedMotion ? 0 : readingGaze * T.MathUtils.smoothstep(page, 0, .10)
                * (1 - T.MathUtils.smoothstep(page, .80, 1));
            const pageSide = pageEdge.x / .157;
            const crossBody = gripWeight * T.MathUtils.smoothstep(-pageSide, 0, .8);
            const glanceAtHand = reducedMotion ? 0 : prepare * (1-palmOpen);
            bodySpace.position.set(0,mix(floorOffset,seatHipY - restHip.y*scale,sit),.40*(1-sit));
            hips.position.copy(hipsBase);
            hips.position.x += hipX;
            hips.position.z += hipZ;
            hips.position.y -= (.014+.008*4*leftLoad*(1-leftLoad))*stance;
            hips.rotation.set(0,-.085*atEase*side,(-.085-.040*leftLoad-.012*shift)*atEase*side);
            spine.rotation.set(.085*study+.008*breath-.030*recoil+.09*resting-.055*stretch+cueMotion*(.042*listen-.06*celebrate),
                .055*lookX+.067*atEase*side, -.027*highFive+.032*prepare+.083*atEase*side);
            chest.rotation.set(.055*study+.04*gripWeight+.013*atEase*breath,.035*lookX-.075*gripWeight-.055*crossBody+.075*atEase*side,
                -.046*highFive+.045*prepare+.038*recoil+.045*atEase*side);
            neck.rotation.set(.13*readingGaze-.06*lookY+.105*resting,.14*lookX+.06*think*cueMotion,0);
            head.rotation.set(.20*readingGaze-.10*lookY+.006*breath-.034*recoil+.15*resting-.09*petted-.07*stretch+.023*atEase+
                cueMotion*(.11*nod-.065*think-.055*celebrate),
                .29*lookX+.085*pageSide*gazeAtPage+.065*glanceAtHand+(-.076+.023*shift)*atEase*side+.135*think*cueMotion,
                .034*lookX-.035*highFive+.115*resting-.10*petted-.020*atEase*side+cueMotion*(.10*listen-.08*think-.06*encourage));
            bodyPoint(chest,relativeBook);
            // Bring the far corner within reach as the index crosses the spine.
            book.root.position.set(relativeBook.x,relativeBook.y+.023+.019*pause,relativeBook.z+.212-.026*crossBody);
            book.root.rotation.set(.37-.10*pause,.045*pause,.025*pause);
            bodyPoint(head,headCenter);

            for (const limb of limbs) {
                const {sign,arm,leg,indexPad} = limb;
                const s = sign, wave = s > 0 ? highFive : 0;
                const opened = s > 0 ? palmOpen : 0;
                const pinch = s > 0 ? gripWeight : 0;
                // The forward shoe stays where it was set. Change the pelvis
                // and knee bend over the feet rather than mirroring the feet.
                const forwardFoot = s > 0 ? stance : 0;
                const freeLeg = (s > 0 ? 1-leftLoad : leftLoad)*stance;
                const leavingPocket = (s > 0) === startingRight;
                const pocket = (leavingPocket ? release : settle)*atEase;
                const adjust = leavingPocket ? brush*atEase : 0;
                // Ground both soles while drawing the hips towards the seat.
                // The forward pole bends the knees toward the camera.
                target.set(s*restFoot.x*scale-.068*stance+.096*forwardFoot,restFoot.y*scale+floorOffset,
                    .40+restFoot.z*scale+.20*sit+.168*forwardFoot);
                bodySpace.worldToLocal(target);
                target.y += (.085+s*.025)*carried;
                target.z -= .06*carried;
                pointChain(leg,target,hint.set(s*.05-.30*freeLeg,0,1));
                setWorldRotation(leg.end,stance > 0
                    ? shoeRotation.setFromAxisAngle(up,(s > 0 ? .19 : -.045)*stance) : identity);

                const handY = restHip.y-.052;
                // The free-side thumb rests near the lower jacket pocket. Let the
                // opposite sleeve hang and follow the torso's quieter movement.
                target.set(s*(mix(.19,.166,reading)-.032*pocket-.021*adjust)+hipX,
                    mix(handY,book.root.position.y-.033,reading)+.088*pocket+.043*adjust,
                    mix(.039,book.root.position.z+.021,reading)+hipZ+.082*pocket-.015*atEase+.016*adjust);
                handOrientation(s,fingerDir.set(-s*(.08+.26*pocket+.19*adjust),-1,.16+.13*pocket),
                    palmNormal.set(-s,-.08,.13+.18*pocket+.29*adjust),desiredRest);
                handOrientation(s,fingerDir.set(-s*.88,-.22,.49),palmNormal.set(0,.96,.25),desiredRead);
                poseFingers(limb,reading,pinch*(1-wave),opened,s > 0 ? recoil : 0,adjust);
                // The right hand keeps supporting the book. Offer the left palm
                // beside its rim, or draw the fingers into a small victory fist.
                const offer = s > 0 ? encourage*cueMotion*(1-stretch) : 0;
                const cheer = s > 0 ? celebrate*cueMotion*(1-stretch) : 0;
                if (offer+cheer > .001) {
                    for (const digit of limb.digits) {
                        for (const joint of digit) {
                            if (joint) joint.rotation.z = mix(joint.rotation.z,-s*.09,offer) - s*.76*cheer;
                        }
                    }
                }
                if (pinch > 0 && indexPad) {
                    // Take the hand out from underneath before turning it palm-down.
                    // The same three waypoints in reverse clear the cover on the return.
                    const withdraw = T.MathUtils.smoothstep(pinch, 0, .32);
                    const roll = T.MathUtils.smoothstep(pinch, .29, .62);
                    const reachPage = T.MathUtils.smoothstep(pinch, .53, 1);
                    outsideCover.set(.25 + .018*roll, -.020 + .132*roll, .135);
                    bodySpace.worldToLocal(book.root.localToWorld(outsideCover));
                    target.lerp(outsideCover,withdraw);
                    handOrientation(s,fingerDir.set(-.93,-.33,-.17),palmNormal.set(.12,-.69,-.62),desiredTurn);
                    desiredRead.slerp(desiredTurn,roll);
                    arm.end.worldToLocal(indexPad.getWorldPosition(padOffset));
                    padOffset.applyQuaternion(desiredRead);
                    bodySpace.worldToLocal(book.root.localToWorld(grip.copy(pageEdge)));
                    grip.y += .003;
                    target.lerp(grip.sub(padOffset),reachPage);
                }
                if (s > 0) {
                    target.x += .030*prepare;
                    target.y -= .021*prepare;
                    target.z += .045*prepare;
                }
                target.lerp(hint.set(s*(.328+.083*reachX+.024*recoil),headCenter.y+.029+.091*reachY+.014*recoil,
                    .148+.029*highFive-.069*recoil),wave);
                target.z += .066*Math.sin(Math.PI*wave);
                // A napping companion rests both hands on her lap. While carried
                // she balances herself, then brings both arms overhead to stretch.
                target.lerp(hint.set(s*.085,restHip.y+.011,.155),resting);
                // A lifted partner draws her elbows in and steadies herself with
                // one forearm. Keep the wrists in line with the lifted forearms.
                target.lerp(hint.set(s*(s>0 ? .24 : .215),restHip.y+(s>0 ? .115 : .048),
                    s>0 ? .164 : .108),carried);
                target.lerp(hint.set(.263,relativeBook.y+.018,relativeBook.z+.252),offer);
                target.lerp(hint.set(.217,relativeBook.y+.122,relativeBook.z+.142),cheer);
                target.lerp(hint.set(s*.235,headCenter.y+.093,.091),stretch);
                const elbowWidth = mix(.25,.62,Math.max(reading,wave)) + (s > 0 ? .52*prepare+.30*recoil : 0);
                pointChain(arm,target,hint.set(s*elbowWidth,-.91,-.35));
                handOrientation(s,fingerDir.set(s*(.035+.22*recoil),1,-.03-.35*recoil),
                    palmNormal.set(.25-.28*recoil,.025+.26*recoil,1),desiredWave);
                rotation.copy(desiredRest).slerp(desiredRead,reading).slerp(desiredWave,wave);
                if (offer > .001) {
                    handOrientation(s,fingerDir.set(-.24,.17,.96),palmNormal.set(.14,.93,-.18),desiredCue);
                    rotation.slerp(desiredCue,offer);
                }
                if (cheer > .001) {
                    handOrientation(s,fingerDir.set(-.32,.89,.20),palmNormal.set(-.42,.12,-.84),desiredCue);
                    rotation.slerp(desiredCue,cheer);
                }
                if (carried > 0) {
                    handOrientation(s,fingerDir.set(s*.06,-.76,.65),palmNormal.set(-s,-.16,.22),desiredCarry);
                    rotation.slerp(desiredCarry,carried);
                }
                if (stretch > 0) rotation.slerp(desiredWave,stretch);
                setWorldRotation(arm.end,rotation);
            }

            if (vrm.lookAt) {
                vrm.lookAt.autoUpdate = false;
                vrm.lookAt.yaw = lookX*12 + pageSide*gazeAtPage*8 + glanceAtHand*7 + 8*think*cueMotion;
                vrm.lookAt.pitch = lookY*8 - readingGaze*8 + 4*think*cueMotion;
            }
            const blink = reducedMotion ? 0 : Math.max(0,1-Math.abs((time % 4.61)-3.72)/.125);
            vrm.expressionManager?.setValue("blink",Math.max(blink,resting));
            vrm.expressionManager?.setValue("happy",Math.max(contact*.68 + highFive*.15 + petted*.55,encourage*.37,celebrate*.75));
            vrm.expressionManager?.setValue("relaxed",Math.max(pause*.18,listen*.34,encourage*.14));
            vrm.expressionManager?.setValue("surprised",think*.19);
            // The host sends only the playback state. Vary the two mouth shapes
            // during speech without transmitting the text to the renderer.
            const speech = reducedMotion ? 0 : (state.speaking || 0) * (1-resting);
            const vowel = .5 + .5*Math.sin(time*11.1);
            const open = speech * (.5 + .5*Math.sin(time*28 + .8*Math.sin(time*7))) *
                (.39 + .17*Math.sin(time*4.3));
            vrm.expressionManager?.setValue("aa",open*(1-.7*vowel));
            vrm.expressionManager?.setValue("oh",open*vowel);
            // Clamp the first frame and the first tick after returning from a
            // background tab, so the hair simulation resumes without a jump.
            if (previousTime === null) {
                // Loading establishes spring tails in the file's metre-sized
                // T-pose. Re-seat them at our scene scale and first pose.
                vrm.humanoid.update();
                vrm.nodeConstraintManager?.update();
                root.updateMatrixWorld(true);
                vrm.springBoneManager?.reset();
            }
            vrm.update(previousTime === null ? 0 : Math.min(.045, Math.max(0,time - previousTime)));
            previousTime = time;
            return standingIdle && (phase > 0 || brush > 0);
        }
        return { root,palm,pose,cap };
    };
})();
