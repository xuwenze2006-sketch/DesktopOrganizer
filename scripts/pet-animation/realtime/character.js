/* Original articulated companion. Units are metres in the preview's miniature scene. */
window.StudyPet3D = window.StudyPet3D || {};
window.StudyPet3D.createCharacter = function createCharacter(THREE) {
    const root = new THREE.Group();
    root.name = "黑发同桌";
    const v = (x, y, z) => new THREE.Vector3(x, y, z);
    const tau = Math.PI * 2;
    const down = v(0, -1, 0);
    const palette = {
        skin: 0xffcbb0, ear: 0xd99583, hair: 0x30303d, hairShade: 0x252633,
        lock: 0x373747, sheen: 0x555164, sage: 0x648c78, cuff: 0x527666,
        ivory: 0xffedcf, ribbon: 0xa04b45, gold: 0xd9aa65, navy: 0x424853,
        navyLight: 0x525963, knit: 0x7a9c84, shoe: 0x714d49, sole: 0x4d4141
    };
    // Each rigid bone gets a single coloured mesh, including small seams and accessories.
    const buckets = new Map();
    const finish = new THREE.MeshStandardMaterial({
        vertexColors: true, roughness: 0.88, metalness: 0, side: THREE.DoubleSide
    });
    const sphere = new THREE.SphereGeometry(1, 20, 14);
    const transform = new THREE.Object3D();
    function bone(parent, name, x = 0, y = 0, z = 0) {
        const node = new THREE.Bone();
        node.name = name;
        node.position.set(x, y, z);
        parent.add(node);
        return node;
    }
    function put(parent, shape, color, origin = [0, 0, 0], scale = [1, 1, 1], turn = [0, 0, 0]) {
        transform.position.set(...origin);
        transform.scale.set(...scale);
        transform.rotation.set(...turn);
        transform.updateMatrix();
        const geometry = shape.index ? shape.toNonIndexed() : shape.clone();
        geometry.applyMatrix4(transform.matrix);
        if (!geometry.attributes.normal) geometry.computeVertexNormals();
        if (!buckets.has(parent)) buckets.set(parent, { positions: [], normals: [], colors: [] });
        const batch = buckets.get(parent);
        const tint = new THREE.Color(color);
        const xyz = geometry.attributes.position;
        const normals = geometry.attributes.normal;
        for (let i = 0; i < xyz.count; i++) {
            batch.positions.push(xyz.getX(i), xyz.getY(i), xyz.getZ(i));
            batch.normals.push(normals.getX(i), normals.getY(i), normals.getZ(i));
            batch.colors.push(tint.r, tint.g, tint.b);
        }
        geometry.dispose();
    }
    function ellipsoid(parent, color, x, y, z, sx, sy, sz, turn = [0, 0, 0]) {
        put(parent, sphere, color, [x, y, z], [sx, sy, sz], turn);
    }
    function surface(rows, columns, sample) {
        const positions = [], indices = [];
        for (let row = 0; row <= rows; row++) {
            for (let col = 0; col <= columns; col++) {
                positions.push(...sample(row / rows, col / columns));
                if (row && col) {
                    const d = row * (columns + 1) + col, a = d - columns - 2;
                    indices.push(a, a + 1, d, a, d, d - 1);
                }
            }
        }
        const geo = new THREE.BufferGeometry();
        geo.setAttribute("position", new THREE.Float32BufferAttribute(positions, 3));
        geo.setIndex(indices);
        geo.computeVertexNormals();
        return geo;
    }
    // Ascending horizontal sections let the cheek, sleeve, and garment have distinct silhouettes.
    function section(rows, y) {
        let i = 0;
        while (i + 2 < rows.length && y > rows[i + 1][0]) i++;
        const a = rows[i], b = rows[i + 1];
        const t = Math.max(0, Math.min(1, (y - a[0]) / (b[0] - a[0])));
        return [1, 2, 3].map(k => THREE.MathUtils.lerp(a[k] || 0, b[k] || 0, t));
    }
    function loft(parent, color, rows, pleats = 0) {
        const geo = surface(rows.length - 1, pleats ? 80 : 36, (t, u) => {
            const [y, rx, rz, cz = 0] = rows[Math.round(t * (rows.length - 1))];
            const a = u * tau, fold = pleats ? 1 + pleats * Math.cos(10 * a) : 1;
            return [Math.sin(a) * rx * fold, y, cz + Math.cos(a) * rz * fold];
        });
        put(parent, geo, color);
    }
    function stroke(parent, color, points, radius) {
        const curve = new THREE.CatmullRomCurve3(points.map(p => v(...p)));
        put(parent, new THREE.TubeGeometry(curve, Math.max(5, points.length * 2), radius, 5, false), color);
    }
    function panel(parent, color, points) {
        const geo = new THREE.BufferGeometry().setAttribute("position",
            new THREE.Float32BufferAttribute(points.flat(), 3));
        const triangles = [];
        for (let i = 1; i < points.length - 1; i++) triangles.push(0, i, i + 1);
        geo.setIndex(triangles);
        geo.computeVertexNormals();
        put(parent, geo, color);
    }
    const hips = bone(root, "Hips", 0, 1.01, 0);
    const body = bone(hips, "Spine");
    const skirt = bone(hips, "Skirt");
    const head = bone(body, "Head", 0, 0.608, 0.018);
    loft(body, palette.sage, [
        [-0.031, 0.197, 0.146], [0.024, 0.222, 0.163], [0.12, 0.216, 0.158],
        [0.34, 0.218, 0.156], [0.47, 0.256, 0.150], [0.515, 0.245, 0.140],
        [0.56, 0.171, 0.120], [0.58, 0.110, 0.100]
    ]);
    loft(body, palette.cuff, [[-0.033, 0.198, 0.149], [0.007, 0.222, 0.165], [0.027, 0.222, 0.165]]);
    loft(body, palette.skin, [[0.52, 0.080, 0.070], [0.69, 0.079, 0.067]]);
    loft(body, palette.ivory, [[0.543,0.140,0.113],[0.566,0.113,0.105],[0.584,0.084,0.078]]);
    panel(body, palette.ivory, [[-0.141,0.548,0.123], [0,0.385,0.172], [0.141,0.548,0.123]]);
    for (const side of [-1, 1]) {
        panel(body, palette.ivory, [[side*0.077,0.577,0.107], [side*0.158,0.539,0.123],
            [side*0.092,0.431,0.167], [side*0.016,0.509,0.164]]);
        ellipsoid(body, palette.ribbon, side*0.056,0.478,0.160,0.052,0.028,0.015,[0,0,side*0.24]);
        panel(body, palette.ribbon, [[side*0.015,0.473,0.169],[side*0.057,0.392,0.163],
            [side*0.071,0.411,0.161],[side*0.037,0.480,0.165]]);
    }
    ellipsoid(body, palette.gold, 0,0.478,0.180,0.020,0.019,0.012);
    stroke(body, palette.knit, [[0,0.397,0.157],[0,0.22,0.162],[0,0.04,0.166]],0.009);
    for (const y of [0.32,0.22,0.12]) ellipsoid(body,palette.gold,0.004,y,0.172,0.011,0.011,0.005);
    stroke(body,palette.cuff,[[0.093,0.225,0.143],[0.129,0.219,0.132],[0.162,0.228,0.115]],0.008);
    loft(skirt, palette.navy, [[-0.305,0.285,0.202],[-0.287,0.289,0.207],[-0.15,0.25,0.18],[-0.028,0.202,0.150],[0.02,0.196,0.14]],0.053);
    loft(skirt, palette.navyLight, [[-0.275,0.288,0.207],[-0.263,0.284,0.204]],0.053);
    const faceRows = [
        [0.038,0.058,0.088,0.060],[0.072,0.157,0.172,0.059],[0.137,0.276,0.247,0.053],
        [0.215,0.367,0.301,0.047],[0.327,0.434,0.348,0.033],[0.445,0.463,0.370,0.013],
        [0.560,0.473,0.376,0.000],[0.713,0.448,0.363,-0.014],[0.844,0.343,0.297,-0.021],
        [0.922,0.203,0.188,-0.024],[0.952,0.018,0.019,-0.024]
    ];
    loft(head,palette.skin,faceRows);
    for (const side of [-1,1]) {
        ellipsoid(head,palette.skin,side*0.421,0.32,0.03,0.071,0.098,0.052,[0,0,side*-0.14]);
        ellipsoid(head,palette.ear,side*0.445,0.327,0.073,0.034,0.053,0.012);
    }
    // The painted face follows the curved cheeks. Only redraw when the eye pose visibly changes.
    const faceCanvas=document.createElement("canvas");
    faceCanvas.width=512; faceCanvas.height=256;
    const pen=faceCanvas.getContext("2d");
    const faceTexture=new THREE.CanvasTexture(faceCanvas);
    faceTexture.colorSpace=THREE.SRGBColorSpace;
    faceTexture.generateMipmaps=false;
    faceTexture.minFilter=THREE.LinearFilter;
    const facePatch=surface(22,32,(t,u)=>{
        const y=0.122+t*0.512, [rx,rz,cz]=section(faceRows,y);
        const a=(u-0.5)*2.28;
        return [Math.sin(a)*(rx+0.002), y, cz+Math.cos(a)*(rz+0.0035)];
    });
    const uv=[];
    for(let i=0;i<=22;i++) for(let j=0;j<=32;j++) uv.push(j/32,i/22);
    facePatch.setAttribute("uv",new THREE.Float32BufferAttribute(uv,2));
    const faceArt=new THREE.Mesh(facePatch,new THREE.MeshBasicMaterial({
        map:faceTexture,transparent:true,depthWrite:false,side:THREE.DoubleSide
    }));
    faceArt.renderOrder=1;
    head.add(faceArt);
    // Upper lash, reflected light, and an amber iris remain legible at desktop size.
    function drawEye(side,gx,gy,blink) {
        pen.save();
        pen.translate(256+side*104,110);
        pen.scale(side,1);
        pen.rotate(-0.07);
        pen.scale(1,Math.max(0.065,1-blink));
        pen.beginPath(); pen.moveTo(-41,0);
        pen.bezierCurveTo(-32,-31,10,-43,40,-17);
        pen.bezierCurveTo(46,2,34,26,10,29);
        pen.bezierCurveTo(-13,33,-34,24,-41,0);
        pen.fillStyle="#fff2db"; pen.fill();
        pen.save(); pen.clip();
        const ix=side*gx*11, iy=gy*-7;
        const iris=pen.createLinearGradient(0,-32+iy,0,30+iy);
        iris.addColorStop(0,"#322b32"); iris.addColorStop(0.45,"#61423c"); iris.addColorStop(1,"#be8d59");
        pen.fillStyle=iris; pen.beginPath();pen.ellipse(ix,iy-1,27,31,0,0,tau);pen.fill();
        pen.fillStyle="#30292f";pen.beginPath();pen.ellipse(ix,iy-3,12,18,0,0,tau);pen.fill();
        pen.fillStyle="#fff8e8";pen.beginPath();pen.ellipse(ix-side*9,iy-14,7.3,6.8,0,0,tau);pen.fill();
        pen.fillStyle="#e9c996";pen.beginPath();pen.arc(ix+side*12,iy+14,3.6,0,tau);pen.fill();
        pen.restore();
        pen.fillStyle="#39313b"; pen.beginPath();pen.moveTo(-43,2);
        pen.bezierCurveTo(-36,-31,13,-46,40,-20);pen.lineTo(49,-26);pen.quadraticCurveTo(47,-12,42,-9);
        pen.bezierCurveTo(18,-37,-26,-28,-43,2);pen.fill();
        pen.restore();
    }
    let faceKey="";
    function paintFace(gx,gy,blink,smile) {
        const values=[Math.round(gx*7),Math.round(gy*6),Math.round(blink*8),Math.round(smile*5)];
        const key=values.join(",");
        if(key===faceKey)return;
        faceKey=key;
        pen.clearRect(0,0,512,256);
        for(const side of [-1,1]) {
            const x=256+side*143;
            pen.save();pen.translate(x,161);pen.scale(1,0.39);
            const blush=pen.createRadialGradient(0,0,1,0,0,45);
            blush.addColorStop(0,"rgba(208,105,105,0.32)");blush.addColorStop(1,"rgba(208,105,105,0)");
            pen.fillStyle=blush;pen.fillRect(-45,-45,90,90);pen.restore();
            drawEye(side,values[0]/7,values[1]/6,values[2]/8);
            pen.strokeStyle="#5d4647";pen.lineWidth=4;pen.lineCap="round";pen.beginPath();
            pen.moveTo(256+side*64,69);pen.quadraticCurveTo(256+side*95,54-values[3],256+side*131,62);
            pen.stroke();
        }
        pen.lineCap="round";pen.lineWidth=2.7;pen.strokeStyle="#c28678";pen.beginPath();
        pen.moveTo(252,161);pen.quadraticCurveTo(256,164,261,160);pen.stroke();
        pen.strokeStyle="#914f53";pen.lineWidth=3.4;pen.beginPath();pen.moveTo(239,197);
        pen.quadraticCurveTo(256,202+values[3]*2,274,195-values[3]);pen.stroke();
        faceTexture.needsUpdate=true;
    }
    // An asymmetrical bob. The crown flows into a longer back and two sweeping temples.
    const cap=surface(22,60,(t,u)=>{
        const a=u*tau, ca=Math.cos(a), sa=Math.sin(a);
        const front=Math.max(0,Math.min(1,(ca-0.20)/0.55));
        const bottom=0.103+0.457*front+0.014*Math.sin(5*a)+0.014*Math.sin(9*a);
        const limit=Math.acos((bottom-0.48)/0.521);
        const phi=limit*(1-t);
        const radial=Math.sin(Math.min(phi,Math.PI*0.525))*(1-0.06*Math.max(0,phi-1.70));
        return [sa*0.512*radial,0.48+0.521*Math.cos(phi),-0.019+ca*0.444*radial];
    });
    put(head,cap,palette.hairShade);
    function lock(color,points,width) {
        const curve = new THREE.CatmullRomCurve3(points.map(p=>v(...p)));
        const mesh=surface(20,6,(t,u)=>{
            const center=curve.getPoint(t), tangent=curve.getTangent(t);
            const perp=v(-tangent.y,tangent.x,0).normalize();
            const fullness=(0.06+0.94*Math.pow(Math.sin(Math.PI*t),0.76))*(1-0.24*t);
            const wave=2*u-1;
            center.addScaledVector(perp,width*wave*fullness);
            center.z+=0.019*(1-wave*wave)*fullness;
            return center.toArray();
        });
        put(head,mesh,color);
    }
    const fringe=[
        [[-0.055,0.949,0.145],[-0.196,0.858,0.270],[-0.337,0.682,0.303],[-0.435,0.534,0.212]],
        [[-0.025,0.954,0.149],[-0.086,0.866,0.292],[-0.188,0.705,0.375],[-0.280,0.567,0.327]],
        [[-0.002,0.956,0.151],[0.020,0.839,0.331],[-0.010,0.704,0.389],[-0.095,0.578,0.391]],
        [[0.022,0.956,0.139],[0.126,0.843,0.302],[0.161,0.702,0.369],[0.115,0.570,0.391]],
        [[0.035,0.948,0.151],[0.235,0.845,0.270],[0.304,0.692,0.298],[0.293,0.558,0.314]],
        [[0.073,0.943,0.132],[0.307,0.851,0.210],[0.414,0.680,0.221],[0.438,0.466,0.200]]
    ];
    fringe.forEach((points,i)=>lock(i%2?palette.lock:palette.hair,points,i===2?0.085:0.092));
    for(const side of [-1,1]) {
        lock(palette.hair,[[side*0.31,0.816,0.211],[side*0.452,0.63,0.205],[side*0.466,0.328,0.204],[side*0.408,0.14,0.227]],0.070);
        lock(palette.lock,[[side*0.385,0.743,0.144],[side*0.482,0.56,0.118],[side*0.493,0.320,0.117],[side*0.461,0.071,0.111]],0.045);
    }
    lock(palette.sheen,[[-0.082,0.913,0.213],[-0.126,0.852,0.304],[-0.187,0.769,0.347]],0.012);
    lock(palette.sheen,[[0.123,0.909,0.208],[0.207,0.845,0.283],[0.251,0.766,0.314]],0.013);
    stroke(head,palette.gold,[[0.345,0.627,0.324],[0.381,0.654,0.296],[0.410,0.675,0.261]],0.008);
    stroke(head,palette.gold,[[0.354,0.599,0.318],[0.390,0.623,0.287],[0.418,0.643,0.255]],0.007);
    const legs=[];
    for (const s of [-1,1]) {
        const thigh=bone(hips,s<0?"RightUpperLeg":"LeftUpperLeg",s*0.123,-0.02,0);
        const calf=bone(thigh,"LowerLeg",0,-0.43,0);
        const foot=bone(calf,"Foot",0,-0.427,0);
        loft(thigh,palette.skin,[[-0.447,0.069,0.069],[-0.40,0.074,0.074],[-0.18,0.087,0.082],[0.01,0.09,0.080]]);
        loft(calf,palette.skin,[[-0.43,0.048,0.052],[-0.23,0.062,0.060],[-0.10,0.074,0.073],[0.014,0.069,0.069]]);
        ellipsoid(calf,palette.skin,0,0.007,0,0.072,0.077,0.071);
        loft(calf,palette.ivory,[[-0.43,0.052,0.055],[-0.28,0.060,0.065],[-0.237,0.065,0.066]]);
        loft(calf,palette.sage,[[-0.270,0.062,0.066],[-0.257,0.064,0.067]]);
        ellipsoid(foot,palette.sole,0,-0.105,0.055,0.085,0.032,0.153);
        ellipsoid(foot,palette.shoe,0,-0.076,0.055,0.087,0.055,0.151);
        ellipsoid(foot,palette.shoe,0,-0.035,0.012,0.071,0.064,0.089);
        stroke(foot,0xaa8272,[[-0.069,-0.048,0.089],[0,-0.019,0.104],[0.068,-0.048,0.089]],0.007);
        legs.push({thigh,calf,foot,s});
    }
    const arms=[];
    for(const s of [-1,1]) {
        const arm=bone(body,s<0?"RightUpperArm":"LeftUpperArm",s*0.227,0.482,0);
        const elbow=bone(arm,"LowerArm",0,-0.283,0);
        const wrist=bone(elbow,"Hand",0,-0.258,0);
        loft(arm,palette.sage,[[-0.299,0.066,0.069],[-0.24,0.081,0.083],[-0.071,0.096,0.093],
            [-0.011,0.091,0.088],[0.044,0.071,0.068],[0.072,0.025,0.025]]);
        loft(elbow,palette.sage,[[-0.236,0.049,0.049],[-0.193,0.071,0.072],[-0.132,0.078,0.073],
            [-0.026,0.075,0.073],[0.026,0.060,0.060]]);
        ellipsoid(elbow,palette.sage,0,0.002,0,0.073,0.073,0.070);
        loft(elbow,palette.cuff,[[-0.245,0.049,0.048],[-0.208,0.058,0.058],[-0.193,0.064,0.063]]);
        ellipsoid(wrist,palette.skin,0,0.008,0,0.040,0.046,0.035);
        ellipsoid(wrist,palette.skin,0,0.044,0,0.050,0.064,0.029);
        const lengths=[0.059,0.074,0.068,0.048];
        for(let i=0;i<4;i++) {
            const x=s*(-0.032+i*0.022),h=lengths[i];
            ellipsoid(wrist,palette.skin,x,0.088+h*0.34,0.001,0.0125,h*0.60,0.014,[0,0,s*(1.5-i)*0.085]);
        }
        ellipsoid(wrist,palette.skin,-s*0.048,0.053,0.008,0.018,0.039,0.018,[0,0,s*0.61]);
        const palm=bone(wrist,"PalmTarget",0,0.059,0.031);
        arms.push({arm,elbow,wrist,palm,s});
    }
    const book=bone(body,"Book",0,0.26,0.382);
    const page=bone(book,"TurningPage",0,0.007,0);
    const bookPaper=0xffe7bd, cover=0xb65f4f;
    const covers=[];
    for(const s of [-1,1]) {
        const wing=bone(book,"Cover",0,0,0);
        covers.push({wing,s});
        wing.rotation.z=s*0.17;
        put(wing,new THREE.BoxGeometry(0.196,0.015,0.254),cover,[s*0.100,-0.015,0]);
        put(wing,new THREE.BoxGeometry(0.188,0.020,0.244),bookPaper,[s*0.099,0.001,0]);
        for(let i=0;i<4;i++) {
            const z=-0.067+i*0.035;
            stroke(wing,0xc7a582,[[s*0.026,0.013,z],[s*0.094,0.013,z+0.005],[s*(i===3?0.133:0.161),0.013,z+0.004]],0.0018);
        }
    }
    put(page,new THREE.BoxGeometry(0.18,0.003,0.239),0xffebc7,[0.090,0.008,0]);
    stroke(page,0x829477,[[0.075,0.0106,-0.008],[0.101,0.0106,-0.041],[0.125,0.0106,-0.064]],0.0018);
    for(const [x,z,r] of [[0.086,-0.030,0.62],[0.113,-0.045,-0.68],[0.118,-0.062,0.72]]) {
        ellipsoid(page,0x8a9e78,x,0.011,z,0.014,0.0018,0.006,[0,r,0]);
    }
    for(const [z,end] of [[0.035,0.15],[0.056,0.127]]) {
        stroke(page,0xc7a582,[[0.030,0.011,z],[0.081,0.011,z+0.002],[end,0.011,z]],0.0019);
    }
    panel(book,palette.ribbon,[[0.024,0.016,0.086],[0.040,0.020,0.088],[0.041,-0.005,0.155],[0.032,-0.005,0.145],[0.024,-0.005,0.155]]);
    let skirtMesh;
    for(const [parent, batch] of buckets) {
        const geo=new THREE.BufferGeometry();
        for(const [attribute, array] of [["position",batch.positions],["normal",batch.normals],["color",batch.colors]]) {
            geo.setAttribute(attribute,new THREE.Float32BufferAttribute(array,3));
        }
        if (parent===skirt) {
            // The front pleats settle across the thighs while the back stays behind the seat.
            const sitting=geo.attributes.position.clone();
            for(let i=0;i<sitting.count;i++) {
                const x=sitting.getX(i), y=sitting.getY(i), z=sitting.getZ(i);
                const hem=THREE.MathUtils.clamp((0.018-y)/0.323,0,1);
                const front=THREE.MathUtils.clamp((z/0.205+1)*0.5,0,1);
                const drape=Math.sin(hem*Math.PI);
                sitting.setXYZ(i,x*(1+0.10*hem),y+hem*(0.140+0.041*front)+drape*front*0.078,
                    z+hem*(0.021+0.314*front));
            }
            geo.morphAttributes.position=[sitting];
        }
        geo.computeBoundingSphere();
        const mesh=new THREE.Mesh(geo,finish);
        mesh.castShadow=true;
        mesh.receiveShadow=true;
        parent.add(mesh);
        if(parent===skirt) skirtMesh=mesh;
    }
    buckets.clear();
    paintFace(0,0,0,0);
    const mix=THREE.MathUtils.lerp;
    const goal=v(0,0,0),axis=v(0,0,0),pole=v(0,0,0),joint=v(0,0,0),forearm=v(0,0,0),upper=v(0,0,0);
    const qa=new THREE.Quaternion(),qb=new THREE.Quaternion(),qc=new THREE.Quaternion();
    const rotation=new THREE.Euler();
    function wristAngle(out,x,y,z){return out.setFromEuler(rotation.set(x,y,z,"XYZ"));}
    // Two-link reach in torso space. The wrist's fixed contact node follows the same arm the user sees.
    function placeArm(limb, target, bend, orientation) {
        const {arm,elbow,wrist}=limb;
        axis.copy(target).sub(arm.position);
        const distance=THREE.MathUtils.clamp(axis.length(),0.045,0.539);
        axis.normalize();
        const near=(0.283**2-0.258**2+distance**2)/(2*distance);
        const offset=Math.sqrt(Math.max(0,0.283**2-near**2));
        pole.copy(bend).addScaledVector(axis,-axis.dot(bend)).normalize();
        joint.copy(axis).multiplyScalar(near).addScaledVector(pole,offset);
        arm.quaternion.setFromUnitVectors(down,upper.copy(joint).normalize());
        forearm.copy(axis).multiplyScalar(distance).sub(joint).normalize();
        qa.setFromUnitVectors(down,forearm);
        elbow.quaternion.copy(arm.quaternion).invert().multiply(qa);
        wrist.quaternion.copy(qa).invert().multiply(orientation);
    }
    return {
        root, palm:arms[1].palm,
        pose(state) {
            const {time,sit,reading,pause,highFive,contact,lookX,lookY,reachX,reachY,page:flip,reducedMotion}=state;
            const breath=reducedMotion?0:Math.sin(time*1.7);
            const concentrate=reading*(1-pause);
            hips.position.set(0,1.01-0.233*sit,0.40*(1-sit));
            body.rotation.set(0.042*concentrate-0.04*highFive+0.008*breath,lookX*0.056,-0.025*highFive);
            body.position.y=0.005*breath;
            head.rotation.set(0.23*concentrate-0.14*lookY+0.018*breath,0.35*lookX*(1-0.58*concentrate),0.054*lookX+0.025*highFive);
            skirtMesh.morphTargetInfluences[0]=sit;
            for (const {thigh,calf,foot,s} of legs) {
                thigh.rotation.set(-1.20*sit+0.025*s,0,s*(0.055+0.02*sit));
                calf.rotation.x=1.28*sit-0.043;
                foot.rotation.set(-0.045*sit,s*0.11,0);
            }
            book.visible=reading>0.015;
            const bookScale=Math.max(0.001,reading);
            book.scale.set(bookScale*1.28,bookScale*1.22,bookScale*1.41);
            book.position.set(0,0.281+0.008*breath+0.028*pause,0.386);
            book.rotation.set(0.34-0.11*pause,0.06*pause,0.032*pause);
            const openAngle=mix(1.40,0.17,reading);
            for(const {wing,s} of covers) wing.rotation.z=s*openAngle;
            page.rotation.z=openAngle+(Math.PI-2*openAngle)*flip;
            for (const limb of arms) {
                const s=limb.s, wave=s>0?highFive:0;
                limb.wrist.scale.setScalar(1+0.15*wave);
                goal.set(s*mix(0.295,0.246,reading),mix(0.001,book.position.y-0.035,reading),mix(0.066,0.435,reading));
                if(s>0)goal.y+=0.027*flip*reading;
                goal.set(mix(goal.x,0.59+reachX*0.12,wave),mix(goal.y,0.715+reachY*0.11-0.045*contact,wave),
                    mix(goal.z,0.25-0.10*contact,wave));
                wristAngle(qb,0.04,s*0.48,s*3.01);
                wristAngle(qc,-0.58,-s*0.12,s*1.19);
                qb.slerp(qc,reading);
                wristAngle(qc,-0.14-0.20*contact,-0.05,-0.12+0.12*reachX);
                qb.slerp(qc,wave);
                placeArm(limb,goal,pole.set(s,0.04,-0.50),qb);
            }
            const phase=time%4.63;
            const blink=reducedMotion?0:Math.max(0,1-Math.abs(phase-3.8)/0.115);
            paintFace(lookX,lookY-concentrate*0.66,blink,contact+pause*0.45);
        }
    };
};
