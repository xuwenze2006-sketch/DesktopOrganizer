(() => {
    "use strict";

    // The window is printed scenery behind an actual opening in the wall.
    function paintLandscape(T, night) {
        const canvas = document.createElement("canvas");
        canvas.width = 384;
        canvas.height = 480;
        const c = canvas.getContext("2d");
        const sky = c.createLinearGradient(0, 0, 0, 480);
        sky.addColorStop(0, night ? "#283650" : "#85bbca");
        sky.addColorStop(1, night ? "#9398aa" : "#ffe6b2");
        c.fillStyle = sky;
        c.fillRect(0, 0, 384, 480);
        const orb = (x, y, r, color) => {
            c.fillStyle = color;
            c.beginPath();
            c.arc(x, y, r, 0, Math.PI * 2);
            c.fill();
        };
        orb(night ? 238 : 102, 124, night ? 27 : 41, night ? "#ffedbb" : "#ffebb3");
        if (night) {
            for (let i = 0; i < 32; i++) {
                orb((i * 137 + 11) % 384, 15 + ((i * 83 + 19) % 232), 0.8 + i % 3 * 0.5, "#f8ead3");
            }
        } else {
            for (const [x, y, s] of [[268, 120, 1], [87, 192, .64], [369, 80, .42]]) {
                c.save();
                c.translate(x, y);
                c.scale(s, s);
                c.fillStyle = "#f3e5cb";
                c.beginPath();
                c.moveTo(-64, 3);
                c.bezierCurveTo(-52, 2, -53, -7, -38, -7);
                c.bezierCurveTo(-20, -29, 6, -25, 20, -12);
                c.bezierCurveTo(43, -18, 43, -2, 68, 1);
                c.bezierCurveTo(52, 8, -39, 10, -64, 3);
                c.fill();
                c.restore();
            }
        }
        const ridge = (level, amplitude, phase, color) => {
            c.fillStyle = color;
            c.beginPath();
            c.moveTo(0, 480);
            for (let x = 0; x <= 392; x += 8) {
                const y = level + amplitude * Math.sin(x / 77 + phase) + amplitude * .4 * Math.cos(x / 36 - phase);
                c.lineTo(x, y);
            }
            c.lineTo(392, 480);
            c.closePath();
            c.fill();
        };
        ridge(262, 29, .8, night ? "#67758c" : "#a0b6a4");
        ridge(314, 28, 3.6, night ? "#4b5f78" : "#729b90");
        ridge(389, 28, 2.1, night ? "#37485f" : "#537e75");
        for (let i = 0; i < 25; i++) {
            const x = (i * 113) % 393;
            const h = 18 + (i * 17) % 42;
            const y = 432 + 15 * Math.sin(x / 53);
            c.fillStyle = night ? "#344458" : "#486c63";
            c.beginPath();
            c.moveTo(x, y - h);
            c.lineTo(x + h * .21, y);
            c.lineTo(x - h * .21, y);
            c.fill();
        }
        const texture = new T.CanvasTexture(canvas);
        texture.colorSpace = T.SRGBColorSpace;
        return texture;
    }

    function archPath(path, x, y, width, height) {
        const r = width / 2;
        path.moveTo(x - r, y);
        path.lineTo(x + r, y);
        path.lineTo(x + r, y + height - r);
        path.absarc(x, y + height - r, r, 0, Math.PI, false);
        path.closePath();
        return path;
    }

    function roundedRectangle(T, x, y, width, height, r) {
        const s = new T.Shape();
        const right = x + width;
        const top = y + height;
        s.moveTo(x + r, y);
        s.lineTo(right - r, y);
        s.quadraticCurveTo(right, y, right, y + r);
        s.lineTo(right, top - r);
        s.quadraticCurveTo(right, top, right - r, top);
        s.lineTo(x + r, top);
        s.quadraticCurveTo(x, top, x, top - r);
        s.lineTo(x, y + r);
        s.quadraticCurveTo(x, y, x + r, y);
        return s;
    }

    function createStage(T, scene) {
        const room = new T.Group();
        const chair = new T.Group();
        const sunbeams = new T.Group();
        room.add(chair, sunbeams);
        scene.add(room);
        const finishes = [];
        function finish(day, night = day, roughness = .8) {
            const material = new T.MeshStandardMaterial({ color: day, roughness });
            finishes.push({ material, day, night });
            return material;
        }
        const plaster = finish("#ddd8bf", "#9aabb8");
        const wood = finish("#ae7654", "#946949");
        const honey = finish("#d59c68", "#ba8b69");
        const walnut = finish("#704937", "#725345");
        const evergreen = finish("#3e6b5c", "#436962");
        const cushion = finish("#708976", "#687e79");
        const cream = finish("#f4e2b9", "#dfcfb8");
        const brass = finish("#ca9c5f", "#ddad70", .45);
        const clay = finish("#bc7055", "#ae7466");
        const leafLight = finish("#86a36b", "#769786");
        const leafDark = finish("#527651", "#547d70");
        const ink = finish("#435a63", "#4c5a70");
        const glass = new T.MeshBasicMaterial({ toneMapped: false });
        const warmGlass = new T.MeshBasicMaterial({ color: "#ffdfa5" });
        const landscapes = { day: paintLandscape(T, false), night: paintLandscape(T, true) };
        glass.map = landscapes.day;

        function mesh(parent, geometry, material, x = 0, y = 0, z = 0) {
            const item = new T.Mesh(geometry, material);
            item.position.set(x, y, z);
            parent.add(item);
            return item;
        }
        function box(parent, material, x, y, z, w, h, d) {
            return mesh(parent, new T.BoxGeometry(w, h, d), material, x, y, z);
        }
        function cylinder(parent, material, x, y, z, top, bottom, height, sides = 16) {
            return mesh(parent, new T.CylinderGeometry(top, bottom, height, sides), material, x, y, z);
        }
        function rod(parent, material, a, b, r) {
            const start = new T.Vector3(...a);
            const end = new T.Vector3(...b);
            const dir = end.clone().sub(start);
            const result = cylinder(parent, material, (a[0] + b[0]) / 2, (a[1] + b[1]) / 2,
                (a[2] + b[2]) / 2, r, r, dir.length(), 8);
            result.quaternion.setFromUnitVectors(new T.Vector3(0, 1, 0), dir.normalize());
        }
        function slab(parent, material, x, y, z, w, d, h, r) {
            const geom = new T.ExtrudeGeometry(roundedRectangle(T, -w / 2, -d / 2, w, d, r),
                { depth: h, bevelEnabled: false, curveSegments: 5 });
            const piece = mesh(parent, geom, material, x, y, z);
            piece.rotation.x = -Math.PI / 2;
        }

        // Open-front miniature with a rounded wooden plinth.
        slab(room, walnut, 0, -.19, -.04, 4.66, 2.88, .13, .25);
        slab(room, honey, 0, -.07, -.04, 4.63, 2.86, .07, .24);
        for (const z of [-.8, -.33, .15, .62, 1.09]) {
            box(room, wood, 0, .002, z, 4.47, .005, .009);
        }
        const shadowCanvas = document.createElement("canvas");
        shadowCanvas.width = shadowCanvas.height = 64;
        const shadowContext = shadowCanvas.getContext("2d");
        const shade = shadowContext.createRadialGradient(32, 32, 0, 32, 32, 32);
        shade.addColorStop(0, "rgba(67,41,30,0.34)");
        shade.addColorStop(.52, "rgba(67,41,30,0.18)");
        shade.addColorStop(1, "rgba(67,41,30,0)");
        shadowContext.fillStyle = shade;
        shadowContext.fillRect(0, 0, 64, 64);
        const shadowMap = new T.CanvasTexture(shadowCanvas);
        shadowMap.colorSpace = T.SRGBColorSpace;
        const shadow = new T.MeshBasicMaterial({ map: shadowMap, transparent: true, depthWrite: false });
        for (const [x, z, w, d] of [[0, .09, 1.24, 1.04], [1.39, -.52, 1.93, 1.27]]) {
            const contact = mesh(room, new T.PlaneGeometry(w, d), shadow, x, .013, z);
            contact.rotation.x = -Math.PI / 2;
        }

        const windowX = -1.14;
        const sill = .89;
        const windowWidth = 1.46;
        const windowHeight = 1.93;
        const wallDepth = -1.32;
        const wall = roundedRectangle(T, -2.23, .01, 4.39, 3.05, .13);
        wall.holes.push(archPath(new T.Path(), windowX, sill, windowWidth, windowHeight));
        mesh(room, new T.ExtrudeGeometry(wall, { depth: .1, bevelEnabled: false, curveSegments: 20 }), plaster, 0, 0, wallDepth);
        const arch = archPath(new T.Shape(), 0, 0, windowWidth, windowHeight);
        const windowGeometry = new T.ShapeGeometry(arch, 24);
        const positions = windowGeometry.attributes.position;
        const uv = windowGeometry.attributes.uv;
        for (let i = 0; i < positions.count; i++) {
            uv.setXY(i, positions.getX(i) / windowWidth + .5, positions.getY(i) / windowHeight);
        }
        mesh(room, windowGeometry, glass, windowX, sill, wallDepth - .009);
        const frame = archPath(new T.Shape(), windowX, sill - .047, windowWidth + .13, windowHeight + .11);
        frame.holes.push(archPath(new T.Path(), windowX, sill + .016, windowWidth - .025, windowHeight - .033));
        mesh(room, new T.ExtrudeGeometry(frame, { depth: .039, bevelEnabled: false, curveSegments: 20 }),
            honey, 0, 0, wallDepth + .1);
        box(room, cream, windowX, sill + windowHeight * .5, wallDepth + .11, .047, windowHeight, .05);
        box(room, cream, windowX, sill + 1.08, wallDepth + .11, windowWidth, .042, .05);
        slab(room, walnut, windowX, sill - .09, wallDepth + .14, windowWidth + .31, .30, .075, .05);
        box(room, wood, -.04, .11, wallDepth + .14, 4.33, .185, .07);

        function printSun(x, z, length, width) {
            const shape = new T.Shape();
            shape.moveTo(0, 0);
            shape.lineTo(width, 0);
            shape.lineTo(width + .54, length);
            shape.lineTo(.54, length);
            shape.closePath();
            // Positive shape Y points back from the near end over the floor.
            const patch = mesh(sunbeams, new T.ShapeGeometry(shape), sunMaterial, x, .009, z);
            patch.rotation.x = -Math.PI / 2;
        }
        const sunMaterial = new T.MeshBasicMaterial({ color: "#ffe4a3", transparent: true, opacity: .23,
            depthWrite: false, polygonOffset: true, polygonOffsetFactor: -1 });
        printSun(-2.05, 1.04, 1.42, .29);
        printSun(-1.63, 1.04, 1.42, .29);

        // The desktop sits beside the character. Its near corner stays clear of the reading pose.
        slab(room, walnut, 1.36, 1.016, -.51, 1.63, .91, .072, .08);
        slab(room, honey, 1.36, 1.083, -.51, 1.68, .96, .045, .085);
        for (const x of [.67, 2.03]) for (const z of [-.86, -.18]) {
            const out = x < 1 ? -.065 : .065;
            rod(room, walnut, [x + out, .02, z + (z < -.5 ? -.04 : .045)], [x, 1.035, z], .052);
        }
        box(room, wood, 1.36, .917, -.75, 1.36, .19, .12);
        box(room, wood, 1.70, .935, -.25, .62, .135, .23);
        box(room, brass, 1.70, .94, -.121, .13, .021, .026);

        // A lower, continuous backrest leaves the seated head and lifted hand in silhouette.
        for (const x of [-.24, .24]) for (const z of [-.23, .22]) {
            rod(chair, walnut, [x * 1.22, .015, z * 1.24], [x, .63, z], .039);
        }
        slab(chair, walnut, 0, .555, -.015, .69, .64, .075, .105);
        slab(chair, cushion, 0, .622, -.015, .67, .62, .048, .102);
        for (const x of [-.263, .263]) rod(chair, walnut, [x, .60, -.248], [x, 1.26, -.33], .031);
        const back = box(chair, wood, 0, 1.147, -.337, .67, .22, .057);
        back.rotation.x = -.11;

        function book(x, y, z, w, h, d, material) {
            box(room, material, x, y + h / 2, z, w, h, d);
            box(room, cream, x, y + h - .012, z + .008, w * .77, .012, d - .027);
            box(room, brass, x, y + h * .74, z + d / 2 + .002, w * .68, .016, .004);
        }
        slab(room, walnut, 1.15, 1.976, -1.07, 1.33, .33, .064, .04);
        for (const x of [.74, 1.57]) rod(room, brass, [x, 1.82, -1.19], [x, 1.98, -.995], .019);
        book(.74, 2.04, -1.1, .115, .37, .18, clay);
        book(.864, 2.04, -1.1, .106, .43, .19, evergreen);
        book(.986, 2.04, -1.1, .122, .335, .18, cream);
        book(1.12, 2.04, -1.1, .104, .40, .18, ink);
        const notebook = box(room, evergreen, .87, 1.154, -.47, .44, .052, .29);
        notebook.rotation.y = -.19;
        const pageBlock = box(room, cream, .87, 1.154, -.46, .415, .029, .28);
        pageBlock.rotation.y = -.19;
        cylinder(room, cream, 1.16, 1.226, -.70, .09, .071, .19);
        cylinder(room, walnut, 1.16, 1.322, -.70, .073, .073, .006);
        const handle = mesh(room, new T.TorusGeometry(.057, .012, 6, 14), cream, 1.248, 1.232, -.70);
        handle.scale.x = .78;

        // Desk lamp pools light on the books and across the right side of the character.
        cylinder(room, evergreen, 1.86, 1.154, -.67, .151, .183, .055);
        cylinder(room, brass, 1.86, 1.195, -.67, .043, .063, .04);
        rod(room, brass, [1.86, 1.203, -.67], [1.91, 1.67, -.69], .025);
        rod(room, brass, [1.91, 1.67, -.69], [1.65, 1.80, -.62], .024);
        const lampShade = cylinder(room, evergreen, 1.62, 1.707, -.59, .067, .221, .203, 28);
        lampShade.rotation.z = -.2;
        const aperture = cylinder(room, warmGlass, 1.599, 1.604, -.59, .211, .210, .009, 28);
        aperture.rotation.z = -.2;

        // A small broadleaf plant softens the left sill and adds a recognizable silhouette.
        cylinder(room, clay, -1.79, 1.025, -1.118, .133, .095, .234);
        cylinder(room, walnut, -1.79, 1.146, -1.118, .114, .112, .008);
        for (const [dx, dy, dz] of [[-.21, .35, .06], [.05, .49, .01], [.19, .26, .08], [-.08, .26, .16], [.14, .38, -.035]]) {
            const a = [-1.79, 1.143, -1.118];
            const b = [a[0] + dx, a[1] + dy, a[2] + dz];
            rod(room, leafDark, a, b, .009);
            const leaf = mesh(room, new T.SphereGeometry(1, 9, 6), dx < 0 ? leafLight : leafDark, b[0], b[1], b[2]);
            leaf.scale.set(.075, .144, .032);
            leaf.rotation.set(.2, dx * 3, -dx * 3.2);
        }

        // Bake fixed props by finish to keep the diorama inexpensive to redraw on a laptop.
        function bake(parent) {
            const batches = new Map();
            for (const item of [...parent.children]) {
                if (!item.isMesh || item.material.map || item.material.transparent) continue;
                item.updateMatrix();
                const geometry = item.geometry.index ? item.geometry.toNonIndexed() : item.geometry.clone();
                geometry.applyMatrix4(item.matrix);
                if (!batches.has(item.material)) batches.set(item.material, { positions: [], normals: [] });
                const batch = batches.get(item.material);
                for (const n of geometry.attributes.position.array) batch.positions.push(n);
                for (const n of geometry.attributes.normal.array) batch.normals.push(n);
                parent.remove(item);
                geometry.dispose();
                item.geometry.dispose();
            }
            for (const [material, data] of batches) {
                const geometry = new T.BufferGeometry();
                geometry.setAttribute("position", new T.Float32BufferAttribute(data.positions, 3));
                geometry.setAttribute("normal", new T.Float32BufferAttribute(data.normals, 3));
                mesh(parent, geometry, material);
            }
        }
        bake(chair);
        bake(room);

        const skyLight = new T.HemisphereLight("#fff2dd", "#d4c2ad", 1.6);
        const key = new T.DirectionalLight("#ffebe0", 2.1);
        const rim = new T.DirectionalLight("#ffdcac", .75);
        const lamp = new T.PointLight("#ffc381", 0, 4.8, 1.3);
        lamp.position.set(1.54, 1.61, -.53);
        key.position.set(-2.5, 4.6, 3.7);
        rim.position.set(1.8, 3, -1.9);
        scene.add(skyLight, key, rim, lamp);
        let currentTheme;
        function setTheme(theme) {
            if (theme === currentTheme) return;
            currentTheme = theme;
            const night = theme === "night";
            room.visible = theme !== "clear";
            sunbeams.visible = !night;
            for (const { material, day, night: dark } of finishes) material.color.set(night ? dark : day);
            glass.map = night ? landscapes.night : landscapes.day;
            warmGlass.color.set(night ? "#fff1ca" : "#e4bb89");
            skyLight.color.set(night ? "#c9d9f1" : "#fff2dd");
            skyLight.groundColor.set(night ? "#a78c81" : "#d4c2ad");
            skyLight.intensity = night ? 1.08 : 1.48;
            key.color.set(night ? "#e6e7ff" : "#ffedcd");
            key.intensity = night ? 1.24 : 2.05;
            rim.color.set(night ? "#9badd7" : "#ffdcac");
            rim.intensity = night ? .88 : .76;
            lamp.intensity = night ? 3.2 : 0;
        }
        setTheme("day");
        return {
            setTheme,
            setSeat(amount) { chair.position.z = -.08 * (1 - amount); },
            update() { /* Daylight and a steady reading light are deliberately still. */ }
        };
    }
    const api = window.StudyPet3D || (window.StudyPet3D = {});
    api.createStage = createStage;
})();
