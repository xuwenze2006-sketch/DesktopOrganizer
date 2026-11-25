(() => {
    "use strict";

    window.StudyPet3D.createNotebook = function createNotebook(T) {
        const root = new T.Group();
        const leafWidth = .157, depth = .202;
        const cover = new T.MeshStandardMaterial({ color: 0x87564b, roughness: .9 });
        const paper = new T.MeshStandardMaterial({ color: 0xf5e5bc, roughness: .92 });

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

        const leftPrint = paintedPage(true), rightPrint = paintedPage(false);
        function boundPages(side, printed) {
            const group = new T.Group();
            const binding = new T.Mesh(new T.BoxGeometry(leafWidth+.006, .009, depth+.008), cover);
            binding.position.set(side*leafWidth/2, -.013, 0);
            const pages = new T.Mesh(new T.BoxGeometry(leafWidth, .014, depth), paper);
            pages.position.set(side*leafWidth/2, -.003, 0);
            const page = new T.Mesh(new T.PlaneGeometry(leafWidth, depth), printed);
            page.rotation.x = -Math.PI/2;
            page.position.set(side*leafWidth/2, .0042, 0);
            group.add(binding, pages, page);
            root.add(group);
            return group;
        }
        const left = boundPages(-1, leftPrint), right = boundPages(1, rightPrint);

        // Integrate along the width of the paper so lifting the outer corner bends
        // the sheet without stretching it. Both sides share one moving surface.
        const columns = 16, rows = 8;
        const geometry = new T.PlaneGeometry(1, 1, columns, rows);
        const vertices = geometry.getAttribute("position").setUsage(T.DynamicDrawUsage);
        const colors = new T.Float32BufferAttribute(new Float32Array(vertices.count*3), 3);
        colors.setUsage(T.DynamicDrawUsage);
        geometry.setAttribute("color", colors);
        geometry.boundingSphere = new T.Sphere(new T.Vector3(), Math.hypot(leafWidth+.006, depth/2));

        const frontInk = rightPrint.clone();
        frontInk.side = T.FrontSide;
        frontInk.vertexColors = true;
        const backInk = leftPrint.clone();
        backInk.map = leftPrint.map.clone();
        backInk.map.repeat.x = -1;
        backInk.map.offset.x = 1;
        backInk.side = T.BackSide;
        backInk.vertexColors = true;
        const movingSheet = new T.Group();
        movingSheet.add(new T.Mesh(geometry, frontInk), new T.Mesh(geometry, backInk));
        root.add(movingSheet);

        // Pinch the actual corner so the thumb can reach beneath the top sheet.
        const cornerIndex = vertices.count - 1;
        const corner = new T.Vector3();
        let weight = 0;
        function bendSheet(turn, angle) {
            const lift = Math.sin(Math.PI*turn);
            for (let row = 0; row <= rows; row++) {
                const v = row/rows;
                const z = (v-.5)*depth;
                // The pinched corner lifts and lands slightly before the opposite corner.
                const rowTurn = turn + .15*lift*(2*v-1);
                const curl = .26*Math.sin(Math.PI*rowTurn);
                const cornerLift = .44 * weight * (1-2*turn) * T.MathUtils.smoothstep(v,.5,1);
                let x = 0, y = .0054;
                const start = row*(columns+1);
                vertices.setXYZ(start, x, y, z);
                colors.setXYZ(start, 1, 1, 1);
                for (let column = 1; column <= columns; column++) {
                    const across = (column-.5)/columns;
                    const fraction = rowTurn + curl*(2*across-1);
                    const tangent = angle + (Math.PI-2*angle)*fraction + cornerLift*across**4;
                    x += leafWidth/columns*Math.cos(tangent);
                    y += leafWidth/columns*Math.sin(tangent);
                    vertices.setXYZ(start+column, x, y, z);
                    const shade = 1 - .24*lift*Math.sin(tangent);
                    colors.setXYZ(start+column, shade, shade, shade);
                }
            }
            vertices.needsUpdate = true;
            colors.needsUpdate = true;
            corner.fromBufferAttribute(vertices, cornerIndex);
        }

        return {
            root,
            open(amount, phase) {
                root.visible = amount > .012;
                root.scale.setScalar(Math.max(.001, amount));
                const angle = T.MathUtils.lerp(1.42, .135, amount);
                left.rotation.z = -angle;
                right.rotation.z = angle;
                const turn = T.MathUtils.smootherstep(phase, .21, .68);
                weight = T.MathUtils.smoothstep(phase, 0, .21) *
                    (1-T.MathUtils.smootherstep(phase, .68, .99));
                movingSheet.visible = weight > 0;
                if (movingSheet.visible) {
                    bendSheet(turn, angle);
                } else {
                    corner.set((turn === 1 ? -1 : 1)*leafWidth*Math.cos(angle),
                        .0054+leafWidth*Math.sin(angle), depth/2);
                }
            },
            turnContact(out) {
                out.copy(corner);
                return weight;
            }
        };
    };
})();
