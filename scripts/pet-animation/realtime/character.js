(() => {
    "use strict";

    // The prop is in the avatar's metre coordinate system, so the hands and the
    // book keep their relative size when the preview is resized.
    function createNotebook(T) {
        const root = new T.Group();
        const leaves = [];
        const cover = new T.MeshStandardMaterial({ color: 0x87564b, roughness: .9 });
        const paper = new T.MeshStandardMaterial({ color: 0xf5e5bc, roughness: .92 });
        const leafWidth = .157, depth = .202;
        function paintedPage(illustrated) {
            const canvas = document.createElement("canvas");
            canvas.width = 256;
            canvas.height = 320;
            const ctx = canvas.getContext("2d");
            ctx.fillStyle = "#f8ecd5";
            ctx.fillRect(0, 0, canvas.width, canvas.height);
            ctx.fillStyle = "#987b56";
            ctx.fillRect(26, 27, 100, 5);
            if (illustrated) {
                ctx.strokeStyle = "#677a5d";
                ctx.lineWidth = 3;
                ctx.beginPath(); ctx.moveTo(80, 173); ctx.quadraticCurveTo(147, 116, 159, 59); ctx.stroke();
                ctx.fillStyle = "#819476";
                for (const [x, y, tilt] of [[102,147,.38],[117,128,-.65],[137,112,.55],[149,87,-.77]]) {
                    ctx.beginPath(); ctx.ellipse(x,y,17,6,tilt,0,Math.PI*2); ctx.fill();
                }
            }
            ctx.fillStyle = "#b4a07f";
            for (let i = illustrated ? 7 : 0; i < 14; i++) {
                ctx.fillRect(26, 57 + i * 16, 136 + (i * 17) % 58, 3);
            }
            const map = new T.CanvasTexture(canvas);
            map.colorSpace = T.SRGBColorSpace;
            return new T.MeshBasicMaterial({ map, side: T.DoubleSide });
        }
        const print = [paintedPage(true), paintedPage(false)];
        function leaf(parent, side, printed, turning) {
            const group = new T.Group();
            parent.add(group);
            if (!turning) {
                const binding = new T.Mesh(new T.BoxGeometry(leafWidth + .006,.009,depth + .008),cover);
                binding.position.set(side * leafWidth / 2,-.013,0);
                const pages = new T.Mesh(new T.BoxGeometry(leafWidth,.014,depth),paper);
                pages.position.set(side * leafWidth / 2,-.003,0);
                group.add(binding,pages);
            }
            const surface = new T.Mesh(new T.PlaneGeometry(leafWidth,depth),printed);
            surface.rotation.x = -Math.PI / 2;
            surface.position.set(side * leafWidth / 2,turning ? .0055 : .0042,0);
            group.add(surface);
            return group;
        }
        for (const side of [-1, 1]) leaves.push(leaf(root,side,print[side < 0 ? 0 : 1],false));
        const turn = leaf(root,1,print[1],true);
        return {
            root,
            open(amount, progress) {
                root.visible = amount > .012;
                root.scale.setScalar(Math.max(.001,amount));
                const angle = T.MathUtils.lerp(1.42,.135,amount);
                leaves[0].rotation.z = -angle;
                leaves[1].rotation.z = angle;
                turn.rotation.z = angle + (Math.PI - 2 * angle) * progress;
            }
        };
    }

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
        // Leave enough knee flex for the wider stance while both soles stay on the floor.
        const standingY = floorOffset - (restHip.y-restFoot.y)*scale*.004;
        const seatHipY = .67 + (restHip.y - bone("leftUpperLeg").getWorldPosition(vec()).y + .055) * scale;
        bodySpace.scale.setScalar(scale);
        const book = createNotebook(T);
        bodySpace.add(book.root);
        const inverseParent = new T.Quaternion();
        const rotation = new T.Quaternion();
        const from = vec(), direction = vec(), elbow = vec(), axis = vec(), sideVector = vec();
        const target = vec(), hint = vec(), origin = vec(), relativeBook = vec();
        const wristX = vec(), wristY = vec(), wristZ = vec(), palmNormal = vec(), fingerDir = vec();
        const handBasis = new T.Matrix4(), desiredRest = new T.Quaternion();
        const desiredRead = new T.Quaternion(), desiredWave = new T.Quaternion();
        const worldUp = vec(0,1,0);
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
            const shoulder = bodyPoint(arm.upper, vec());
            const armLength = arm.a + arm.b;
            const relaxedWrist = shoulder.clone().addScaledVector(vec(sign*.17,-.966,.14),armLength);
            const footX = sign*Math.max(Math.abs(restFoot.x),Math.abs(shoulder.x)*.88);
            const fingers = [];
            for (const [index,digit] of ["Index","Middle","Ring","Little"].entries()) {
                for (const joint of ["Proximal","Intermediate","Distal"]) {
                    const node = bone(side + digit + joint);
                    if (node) fingers.push({node,relaxedCurl:.22+.085*index});
                }
            }
            return { sign,arm,leg,shoulder,armLength,relaxedWrist,footX,fingers };
        });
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

        function pose(state) {
            const {time,sit,reading,pause,highFive,contact,lookX,lookY,reachX,reachY,page,reducedMotion} = state;
            const study = reading * (1 - pause);
            const breath = reducedMotion ? 0 : Math.sin(time * 1.65);
            bodySpace.position.set(0,mix(standingY,seatHipY - restHip.y*scale,sit),.40*(1-sit));
            hips.position.copy(hipsBase);
            hips.rotation.set(0,0,0);
            spine.rotation.set(.085*study + .008*breath,.055*lookX,-.027*highFive);
            chest.rotation.set(.055*study,.035*lookX,-.046*highFive);
            neck.rotation.set(.13*study-.06*lookY,.14*lookX,0);
            head.rotation.set(.20*study-.10*lookY+.006*breath,.29*lookX,.034*lookX-.035*highFive);
            bodyPoint(chest,relativeBook);
            book.root.position.set(relativeBook.x,relativeBook.y+.023+.019*pause,relativeBook.z+.212);
            book.root.rotation.set(.37-.10*pause,.045*pause,.025*pause);
            book.open(reading,page);
            bodyPoint(head,headCenter);

            for (const {sign,arm,leg,shoulder,armLength,relaxedWrist,footX,fingers} of limbs) {
                const s = sign, wave = s > 0 ? highFive : 0;
                // Ground both soles while drawing the hips towards the seat.
                // The forward pole bends the knees toward the camera.
                target.set(footX*scale,restFoot.y*scale+floorOffset,
                    .40+restFoot.z*scale+.20*sit);
                bodySpace.worldToLocal(target);
                pointChain(leg,target,hint.set(s*.05,0,1));
                setWorldRotation(leg.end,rotation.setFromAxisAngle(worldUp,s*mix(.12,.06,sit)));

                target.set(mix(relaxedWrist.x,s*.166,reading),mix(relaxedWrist.y,book.root.position.y-.033,reading),
                    mix(relaxedWrist.z,book.root.position.z+.021,reading));
                if (s > 0) target.y += Math.sin(Math.PI*page)*.021*reading;
                target.lerp(hint.set(shoulder.x+s*arm.b*(1+.38*reachX),headCenter.y+arm.b*(.13+.42*reachY-.17*contact),
                    headCenter.z+armLength*(.39+.07*highFive-.14*contact)),wave);
                // Hanging sleeves should follow the torso, with room to bend around the book.
                const elbowWidth = mix(.25,.62,Math.max(reading,wave));
                pointChain(arm,target,hint.set(s*elbowWidth,-.91,-.35));
                handOrientation(s,fingerDir.set(-s*.04,-1,.12),palmNormal.set(-s,-.06,-.43),desiredRest);
                // Follow the tilt of the cover so the supporting fingers stay below the pages.
                handOrientation(s,fingerDir.set(-s*.88,-.22,.49),palmNormal.set(0,.96,.25),desiredRead);
                handOrientation(s,fingerDir.set(s*.035,1,-.03),palmNormal.set(.25,.025,1),desiredWave);
                rotation.copy(desiredRest).slerp(desiredRead,reading).slerp(desiredWave,wave);
                setWorldRotation(arm.end,rotation);
                for (const {node,relaxedCurl} of fingers) node.rotation.z = -s*mix(relaxedCurl,.15,reading)*(1-wave);
            }

            if (vrm.lookAt) {
                vrm.lookAt.autoUpdate = false;
                vrm.lookAt.yaw = lookX*12;
                vrm.lookAt.pitch = lookY*8 - study*8;
            }
            const blink = reducedMotion ? 0 : Math.max(0,1-Math.abs((time % 4.61)-3.72)/.125);
            vrm.expressionManager?.setValue("blink",blink);
            vrm.expressionManager?.setValue("happy",contact*.68 + highFive*.15);
            vrm.expressionManager?.setValue("relaxed",pause*.18);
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
        }
        return { root,palm,pose,cap };
    };
})();
