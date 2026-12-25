(() => {
  "use strict";

  // Each cage is a closed strip around a sleeve, the pullover or the skirt.
  // Sample material coordinates, not uniform vertex numbers: the rose threads
  // are very dense, and each knife pleat actually doubles back on itself.
  const patterns = {
    sleeve: {cols:72, rows:89, around:8, rings:[7,16,23,29,35,40,46,52,59,65],
      mobility:[0,.6,1,.88,.52,.20,.50,.76,.47,0], stiffness:27, drag:14, reach:.008},
    knit: {cols:144, rows:73, around:16, rings:[0,11,17,24,30,34,38,42],
      mobility:[.65,.77,.95,1,.85,.54,.19,0], stiffness:21, drag:11, reach:.008},
    skirt: {cols:224, rows:23, around:16, rings:[4,11,12,13,14,15,16],
      mobility:[1,.91,.75,.54,.30,.11,0], stiffness:12, drag:7, reach:.023}
  };
  const clamp = (x, lo, hi) => Math.max(lo,Math.min(hi,x));
  const tau = 2*Math.PI;
  const thread = [-.5,-.29,-.12,-.032,-.014,.014,.032,.12,.29];

  // Only triangles incident on a moving vertex can change its normal.
  // Accumulate area-weighted normals in flat buffers, including the
  // one-ring boundary. Avoid a full Three.js mesh rebuild on every draw.
  function normalUpdater(geometry, moving) {
    const {position,normal} = geometry.attributes;
    const indices = geometry.index.array;
    const active = new Uint8Array(position.count);
    for (const i of moving) active[i/3] = 1;
    const faces = [], vertices = [];
    for (let i=0; i<indices.length; i+=3) {
      const a = indices[i], b = indices[i+1], c = indices[i+2];
      if (active[a] === 1 || active[b] === 1 || active[c] === 1) {
        active[a] ||= 2; active[b] ||= 2; active[c] ||= 2;
      }
    }
    for (let i=0; i<active.length; i++) if (active[i]) vertices.push(3*i);
    for (let i=0; i<indices.length; i+=3) {
      const a = indices[i], b = indices[i+1], c = indices[i+2];
      if (active[a] || active[b] || active[c]) faces.push(3*a,3*b,3*c);
    }
    const f = Uint16Array.from(faces), ids = Uint16Array.from(vertices);
    const p = position.array, n = normal.array, sum = new Float32Array(n.length);
    return () => {
      sum.fill(0);
      for (let i=0; i<f.length; i+=3) {
        const a = f[i], b = f[i+1], c = f[i+2];
        const x = p[b]-p[a], y = p[b+1]-p[a+1], z = p[b+2]-p[a+2];
        const u = p[c]-p[a], v = p[c+1]-p[a+1], w = p[c+2]-p[a+2];
        const nx = y*w-z*v, ny = z*u-x*w, nz = x*v-y*u;
        sum[a] += nx; sum[a+1] += ny; sum[a+2] += nz;
        sum[b] += nx; sum[b+1] += ny; sum[b+2] += nz;
        sum[c] += nx; sum[c+1] += ny; sum[c+2] += nz;
      }
      for (let i=0; i<ids.length; i++) {
        const a = ids[i], x = sum[a], y = sum[a+1], z = sum[a+2];
        const scale = 1/Math.sqrt(x*x+y*y+z*z || 1);
        n[a] = x*scale; n[a+1] = y*scale; n[a+2] = z*scale;
      }
      normal.needsUpdate = true;
    };
  }

  function surface(T, mesh, cut) {
    const {cols,rows,around,rings} = cut;
    const geometry = mesh.geometry;
    const base = geometry.attributes.position, normals = geometry.attributes.normal;
    if (base.count !== (rows+2)*cols+2) throw new Error("银发伙伴的衣料网格与裁片不匹配");
    // Leave the GLB and relative morph targets immutable. The depth pass,
    // the ink and both cameras see the same deformed vertex buffer.
    const position = base.clone().setUsage(T.DynamicDrawUsage);
    geometry.setAttribute("position",position);
    geometry.setAttribute("normal",normals.clone().setUsage(T.DynamicDrawUsage));
    const vertices = position.array, original = base.array;
    const source = [], indices = [], weights = [];
    const stride = cols/around;
    const rowHeight = [];
    for (let row=0; row<rows; row++) {
      let sum = 0;
      for (let j=0; j<cols; j++) sum += base.getY(row*cols+j);
      rowHeight.push(sum/cols);
    }
    for (let row=0; row<=rings.at(-1); row++) {
      if (row < rings[0] && cut !== patterns.skirt) continue;
      const h = rowHeight[row];
      let r = 0;
      while (r < rings.length-2 && h > rowHeight[rings[r+1]]) r++;
      const v = clamp((h-rowHeight[rings[r]])/(rowHeight[rings[r+1]]-rowHeight[rings[r]]),0,1);
      for (let j=0; j<cols; j++) {
        const i = row*cols+j;
        const u = cut === patterns.skirt
          ? around*Math.atan2((base.getX(i)-.012)/.17,(base.getZ(i)-.011)/.10)/tau-.44
          : Math.floor(j/stride)+thread[j%stride];
        const a = (Math.floor(u)+around)%around, b = (a+1)%around;
        const t = u-Math.floor(u);
        source.push(3*i);
        indices.push(3*(r*around+a),3*(r*around+b),3*((r+1)*around+a),3*((r+1)*around+b));
        weights.push((1-v)*(1-t),(1-v)*t,v*(1-t),v*t);
      }
    }

    const ids = Uint16Array.from(indices), mix = Float32Array.from(weights);
    const start = Uint16Array.from(source);
    const moveCap = !rings[0] || cut === patterns.skirt;
    if (moveCap) for (let i=0; i<=cols; i++) source.push(3*(rows*cols+i));
    const updateNormals = normalUpdater(geometry,source);
    function write(offsets) {
      for (let j=0; j<start.length; j++) {
        const i = j*4, dest = start[j];
        const a=ids[i], b=ids[i+1], c=ids[i+2], d=ids[i+3];
        const u=mix[i], v=mix[i+1], w=mix[i+2], x=mix[i+3];
        vertices[dest] = original[dest]+offsets[a]*u+offsets[b]*v+offsets[c]*w+offsets[d]*x;
        vertices[dest+1] = original[dest+1]+offsets[a+1]*u+offsets[b+1]*v+offsets[c+1]*w+offsets[d+1]*x;
        vertices[dest+2] = original[dest+2]+offsets[a+2]*u+offsets[b+2]*v+offsets[c+2]*w+offsets[d+2]*x;
      }
      // shell() duplicates the first loop in reverse order for its own
      // shading. Its centre follows the mean, including the inner skirt.
      if (moveCap) {
        const cap = rows*cols*3;
        for (let k=0; k<3; k++) {
          let total = 0;
          for (let j=0; j<cols; j++) {
            const x = vertices[3*j+k];
            vertices[cap+3*(cols-1-j)+k] = x;
            total += x;
          }
          vertices[cap+3*cols+k] = total/cols;
        }
      }
      position.needsUpdate = true;
      updateNormals();
    }
    function restore() {
      position.copyArray(original);
      geometry.attributes.normal.copyArray(normals.array);
      position.needsUpdate = geometry.attributes.normal.needsUpdate = true;
    }
    return {base, write, restore};
  }

  function cage(T, mesh, cut, dt, legs) {
    const {around,rings,cols,stiffness,drag,reach} = cut;
    const skirt = cut === patterns.skirt, knit = cut === patterns.knit;
    const {base,write,restore} = surface(T,mesh,cut);
    const attr = mesh.geometry.attributes, morph = mesh.geometry.morphAttributes.position;
    const vector = () => new T.Vector3();
    const particles = [], constraints = [];
    const offsets = new Float32Array(3*rings.length*around);
    const temp = vector(), axis = vector(), diff = vector();
    const joints = new Map();
    const at = (r,j) => particles[r*around+(j+around)%around];
    for (const [r,row] of rings.entries()) {
      const centre = vector();
      for (let j=0; j<around; j++) {
        const i = row*cols+j*(cols/around)+(skirt ? 3 : 4);
        const origin = vector().fromBufferAttribute(base,i);
        centre.add(origin);
        const skin = [];
        for (let k=0; k<4; k++) {
          const w = attr.skinWeight.getComponent(i,k);
          if (!w) continue;
          const joint = attr.skinIndex.getComponent(i,k);
          if (!joints.has(joint)) joints.set(joint,new T.Matrix4());
          skin.push({w, matrix:joints.get(joint)});
        }
        particles.push({i, origin, skin, m:cut.mobility[r], normal:vector(),
          goal:vector(), last:vector(), travel:vector(), offset:vector(), velocity:vector(),
          position:vector(), local:vector(), prev:vector(), basis:new T.Matrix3(),
          delay:.11*(1-Math.cos(tau*j/around))+.11*r/rings.length});
      }
      centre.divideScalar(around);
      for (let j=0; j<around; j++) {
        const p = at(r,j);
        p.normal.subVectors(p.origin,centre).normalize();
      }
    }
    function link(a,b,strength) {
      if (a.m+b.m) constraints.push({a,b,k:strength/(a.m+b.m),length:0});
    }
    for (let r=0; r<rings.length; r++) for (let j=0; j<around; j++) {
      const p = at(r,j);
      link(p,at(r,j+1),.38);
      if (r) {
        link(p,at(r-1,j),.46);
        link(p,at(r-1,j-1),.10);
        link(p,at(r-1,j+1),.10);
      }
      if (r>1) link(p,at(r-2,j),.14);
    }

    // Sample the unperturbed skinned surface at each physics tick. Read
    // from the original attributes, never from a previously rendered frame.
    function target(p) {
      temp.copy(p.origin);
      for (let j=0; j<morph.length; j++)
        temp.addScaledVector(diff.fromBufferAttribute(morph[j],p.i),mesh.morphTargetInfluences[j]);
      p.goal.set(0,0,0);
      const b = p.basis.elements;
      b.fill(0);
      for (const {w,matrix} of p.skin) {
        p.goal.addScaledVector(diff.copy(temp).applyMatrix4(matrix),w);
        const e = matrix.elements;
        b[0] += w*e[0]; b[1] += w*e[1]; b[2] += w*e[2];
        b[3] += w*e[4]; b[4] += w*e[5]; b[5] += w*e[6];
        b[6] += w*e[8]; b[7] += w*e[9]; b[8] += w*e[10];
      }
    }

    function step(age, fresh, gravity) {
      const {skeleton} = mesh;
      for (const [i,matrix] of joints)
        matrix.multiplyMatrices(skeleton.bones[i].matrixWorld,skeleton.boneInverses[i]);
      for (const p of particles) {
        target(p);
        if (fresh) {
          p.last.copy(p.goal);
          p.offset.set(0,0,0);
          p.travel.set(0,0,0);
          p.velocity.set(0,0,0);
        }
        p.position.copy(p.goal);
        if (!p.m) continue;

        // Verlet in a frame moving with the animated pattern. Velocity is
        // distance per tick. Remove the acceleration of the attachment once.
        diff.subVectors(p.goal,p.last);
        p.last.copy(p.goal);
        const v = p.velocity.multiplyScalar(1-drag*dt);
        v.addScaledVector(p.travel.sub(diff),p.m*(skirt ? .94 : .69));
        p.travel.copy(diff);
        v.addScaledVector(diff,-dt*p.m*(skirt ? 22 : knit ? 16 : 2.2));
        v.addScaledVector(p.offset,-stiffness*stiffness*dt*dt);
        const load = p.m*dt*dt;
        v.y -= gravity*load*(skirt ? .24 : knit ? .39 : .57);

        // A short user-triggered gust crosses the cloth. Windward and
        // trailing panels catch it at different angles and different times.
        const t = age-p.delay;
        if (t>0 && t<1.24) {
          const wind = Math.sin(Math.PI*t/1.24)**2 * (1+.33*Math.sin(12*t));
          axis.copy(p.normal).applyMatrix3(p.basis).normalize();
          const force = load*wind*(skirt ? 5.6 : knit ? 8 : 10);
          v.x += force*(.62+.5*axis.x);
          v.y += force*(.56+.37*axis.x);
          v.z += force*(.31*axis.z-.12);
        }
        p.position.add(p.offset).add(v);
      }
      // Length constraints are relative to the tailored pose. This lets the
      // elbow compress without pulling the sleeve off the cuff. Closing each
      // ring and adding both diagonals limits stretching and shear.
      for (let pass=0; pass<2; pass++) {
        for (let i=0; i<constraints.length; i++) {
          const edge = constraints[i], {a,b} = edge;
          if (!pass) edge.length = a.goal.distanceTo(b.goal);
          const u=a.position, v=b.position;
          const x=v.x-u.x, y=v.y-u.y, z=v.z-u.z;
          const force = edge.k*(1-edge.length/Math.sqrt(x*x+y*y+z*z || 1));
          const r = force*a.m, s = force*b.m;
          u.x += x*r; u.y += y*r; u.z += z*r;
          v.x -= x*s; v.y -= y*s; v.z -= z*s;
        }
      }
      for (const p of particles) {
        if (!p.m) continue;
        diff.subVectors(p.position,p.goal);
        axis.copy(p.normal).applyMatrix3(p.basis).normalize();
        // A one-sided thickness constraint protects the legs, waist and
        // forearm. More space on the free edge than under the skirt lining.
        const room = skirt ? (p.origin.y<.60 ? .008 : .003) : knit ? .0018 : .003;
        const depth = diff.dot(axis);
        if (depth < -room) diff.addScaledVector(axis,-room-depth);
        if (skirt) {
          // Keep the *inside* of the rolled hem clear. The sampled panels
          // lie outside the deepest tuck by up to 10 mm plus 9 mm lining.
          for (const leg of legs) {
            const t = clamp((p.goal.y-leg.knee.y)/(leg.hip.y-leg.knee.y),0,1);
            axis.lerpVectors(leg.knee,leg.hip,t).sub(p.goal);
            axis.y = 0;
            const distance = axis.length();
            const radius = .044+Math.min(.020,t*.043);
            const padding = p.origin.y < .57 ? .015 : .025;
            const gap = Math.max(0,distance-radius-padding);
            if (distance > 0 && gap < reach) {
              axis.divideScalar(distance);
              diff.addScaledVector(axis,-Math.max(0,diff.dot(axis)-gap));
            }
          }
        }
        diff.clampLength(0,reach*p.m);
        p.velocity.subVectors(diff,p.offset);
        p.offset.copy(diff);
        p.prev.copy(p.local);
        // Return only the residual to bind coordinates; regular GPU
        // skinning and the authored pose corrections still run once.
        p.local.copy(diff).applyMatrix3(p.basis.invert()).clampLength(0,reach*p.m);
        if (fresh) p.prev.copy(p.local);
      }
    }
    function draw(fraction) {
      for (let i=0; i<particles.length; i++) {
        const p = particles[i];
        temp.lerpVectors(p.prev,p.local,fraction).toArray(offsets,3*i);
      }
      write(offsets);
    }
    return {step,draw,restore};
  }

  window.StudyPet3D.createSilverCloth = function (T, scene, hz) {
    const pieces = [], seen = new Set();
    const legs = ["left","right"].map(side => ({
      thigh:scene.getObjectByName(side+"UpperLeg"), shin:scene.getObjectByName(side+"LowerLeg"),
      hip:new T.Vector3(), knee:new T.Vector3()
    }));
    scene.traverse(node => {
      const names = node.morphTargetDictionary;
      if (!node.isSkinnedMesh || !names || seen.has(node.geometry)) return;
      const cut = "clothReach" in names ? patterns.knit : "clothSweep" in names ? patterns.skirt
        : "clothBendLeft" in names || "clothBendRight" in names ? patterns.sleeve : null;
      if (!cut) return;
      seen.add(node.geometry);
      pieces.push(cage(T,node,cut,1/hz,legs));
    });
    const hips = scene.getObjectByName("hips");
    let fresh = true, enabled = true, gustTime = -Infinity, lastDraw = -1, elapsed = 0;
    return {
      enable(value) {
        if (value === enabled) return;
        enabled = value;
        if (!enabled) for (const piece of pieces) piece.restore();
        lastDraw = -1;
      },
      gust(time) { gustTime = time; },
      reset() { fresh = true; },
      step(time) {
        // Preserve the state for paused A/B comparisons, but spend no time
        // on disabled cloth. Never integrate across a gap when re-enabled.
        if (!enabled) {
          fresh = true;
          return;
        }
        if (fresh) elapsed = 0;
        elapsed = Math.min(1,elapsed+1/(.32*hz));
        const gravity = 9.81*elapsed*elapsed*(3-2*elapsed);
        hips.updateWorldMatrix(true,true);
        for (const leg of legs) {
          leg.hip.setFromMatrixPosition(leg.thigh.matrixWorld);
          leg.knee.setFromMatrixPosition(leg.shin.matrixWorld);
        }
        for (const piece of pieces) piece.step(time-gustTime,fresh,gravity);
        fresh = false;
        lastDraw = -1;
      },
      draw(fraction) {
        if (!enabled || fresh || fraction === lastDraw) return;
        for (const piece of pieces) piece.draw(fraction);
        lastDraw = fraction;
      }
    };
  };
})();
