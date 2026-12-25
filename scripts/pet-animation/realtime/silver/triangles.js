(() => {
  "use strict";

  // One quad per pair of triangles in sculpt.shell's two indexed strips.
  // Duplicate end fans close the model for shading, not for cloth contact.
  function panel(T,{mesh,base,cut},solver) {
    const {cols,rows,rings,reach} = cut, count = cols*rows;
    const g = mesh.geometry, {skinIndex,skinWeight,position} = g.attributes;
    const names = mesh.morphTargetDictionary;
    const sleeve = "clothBendRight" in names || "clothBendLeft" in names;
    const knit = "clothReach" in names;
    const first = sleeve ? rings[0] : -1, last = rings.at(-1);
    const p = position.array, rest = base.array;
    const start = solver.register(cols,rows,sleeve ? first : 0,last,sleeve ? 1 : knit ? 2 : 0);
    const world = new Float32Array(solver.memory.buffer,solver.positions()+12*start,3*count);
    const corrections = new Float32Array(solver.memory.buffer,solver.offsets()+12*start,3*count);
    const morph = g.morphAttributes.position.map(a => a.array);
    const matrices = [], palette = new Map(), bones = new Map();
    const index = new Uint16Array(count);
    // Each vertex in this uniform has at most two nonzero skin weights.
    // Cache each distinct blend once, including its translation.
    for (let i=0; i<count; i++) {
      const weights = [];
      let key = "";
      for (let k=0; k<4; k++) {
        const w = skinWeight.getComponent(i,k);
        if (!w) continue;
        const joint = skinIndex.getComponent(i,k);
        if (!bones.has(joint)) bones.set(joint,new T.Matrix4());
        weights.push({w,mat:bones.get(joint).elements});
        key += joint+":"+w+"/";
      }
      if (!palette.has(key)) {
        palette.set(key,matrices.length);
        matrices.push({weights,m:new T.Matrix4()});
      }
      index[i] = palette.get(key);
    }
    const quads = count-cols, faces = g.index.array;
    for (let i=0; i<quads; i++) {
      const f=3*i, h=f+3*quads, next = i%cols===cols-1 ? i+1-cols : i+1;
      if (faces[f]!==i || faces[f+1]!==next || faces[f+2]!==i+cols ||
          faces[h]!==next || faces[h+1]!==next+cols || faces[h+2]!==i+cols)
        throw new Error("服装三角面顺序不匹配");
    }

    function pose() {
      const {skeleton} = mesh;
      for (const [i,m] of bones)
        m.multiplyMatrices(skeleton.bones[i].matrixWorld,skeleton.boneInverses[i]);
      for (const {weights,m} of matrices) {
        const e = m.elements;
        e.fill(0);
        for (const {w,mat} of weights) for (let k=0; k<16; k++) e[k] += w*mat[k];
      }
      const a=morph[0], b=morph[1] || a;
      const u=mesh.morphTargetInfluences[0], v=mesh.morphTargetInfluences[1] || 0;
      for (let i=0; i<count; i++) {
        const j=3*i, e=matrices[index[i]].m.elements;
        const x=p[j]+a[j]*u+b[j]*v, y=p[j+1]+a[j+1]*u+b[j+1]*v, z=p[j+2]+a[j+2]*u+b[j+2]*v;
        world[j]   = e[0]*x+e[4]*y+e[8]*z+e[12];
        world[j+1] = e[1]*x+e[5]*y+e[9]*z+e[13];
        world[j+2] = e[2]*x+e[6]*y+e[10]*z+e[14];
      }
    }

    // A contact moves a patch, not just a single embroidery vertex. Spread
    // pressure by physical distance (the thread columns are nonuniform).
    const delta = new Float32Array(3*count), touched = [];
    const peak = new Float32Array(count);
    const mat = new T.Matrix3(), v = new T.Vector3();
    function push(i,n) {
      const row = Math.floor(i/cols), col = i%cols;
      if (row<=first || row>=last) return;
      const scale = n.length()*Math.min(1,(last-row)/3);
      const radius = sleeve ? .039 : knit ? .036 : .006;
      const span = sleeve ? 14 : knit ? 17 : 2;
      const r = sleeve ? 13 : knit ? 21 : 2;
      for (let y=Math.max(first+1,row-r); y<=Math.min(last-1,row+r); y++) {
        for (let j=col-span; j<=col+span; j++) {
          const id = y*cols+(j+cols)%cols, k=3*id;
          const dx=rest[k]-rest[3*i], dy=rest[k+1]-rest[3*i+1], dz=rest[k+2]-rest[3*i+2];
          const w = 1-(dx*dx+dy*dy+dz*dz)/(radius*radius);
          if (w<=0) continue;
          const amount = w*w*Math.min(1,(last-y)/3,sleeve ? (y-first)/4 : 1);
          if (!peak[id]) touched.push(id);
          peak[id]=Math.max(peak[id],amount*scale);
          delta[k]+=n.x*amount; delta[k+1]+=n.y*amount; delta[k+2]+=n.z*amount;
        }
      }
    }
    function apply() {
      for (let i=0; i<count; i++) {
        const j=3*i;
        if (corrections[j] || corrections[j+1] || corrections[j+2])
          push(i,v.fromArray(corrections,j));
      }
      for (const id of touched) {
        const j=3*id;
        mat.setFromMatrix4(matrices[index[id]].m).invert();
        v.fromArray(delta,j).setLength(peak[id]).applyMatrix3(mat);
        if (knit) {
          // Keep the turned knit band outside the pleats. Shed the
          // vertical impulse along the skirt instead of stretching it.
          const t = Math.max(0,Math.min(1,(28-Math.floor(id/cols))/10));
          const lift = .0012*t;
          v.multiplyScalar(1-t);
          const x=rest[j]-.022, z=rest[j+2]*1.6;
          const d = Math.min(lift,t*peak[id])/Math.hypot(x,z);
          v.x+=x*d; v.z+=z*d;
        }
        peak[id]=0;
        v.x += p[j]-rest[j]; v.y += p[j+1]-rest[j+1]; v.z += p[j+2]-rest[j+2];
        v.clampLength(0,reach);
        p[j]=rest[j]+v.x; p[j+1]=rest[j+1]+v.y; p[j+2]=rest[j+2]+v.z;
        delta[j]=delta[j+1]=delta[j+2]=0;
      }
      touched.length = 0;
    }
    return {pose,apply};
  }

  let kernel;
  window.StudyPet3D.createTriangleContacts = (T,pieces) => {
    const data = window.StudyPet3D.contactWasm;
    if (typeof WebAssembly === "undefined" || !data) return () => 0;
    if (!kernel) {
      try {
        kernel = new WebAssembly.Module(Uint8Array.from(atob(data),c=>c.charCodeAt(0)));
      } catch (error) {
        if (!(error instanceof WebAssembly.CompileError)) throw error;
        return () => 0; // Older browsers still have the coarse cloth constraints.
      }
    }
    const solver = new WebAssembly.Instance(kernel).exports;
    const panels = pieces.map(piece => panel(T,piece,solver));
    // Keep offline poses deterministic. During playback, measure the
    // actual cost of a full pass, with hysteresis to ignore brief spikes.
    const clock = window.performance;
    const all = (1 << panels.length)-1;
    let slow = 0, spread = false, next = 0, probe = 0;
    return () => {
      const start = clock?.now();
      let defer = 0;
      if (spread && ++probe < 32) {
        defer = all ^ (1 << next);
        next = (next+1)%panels.length;
      }
      for (const p of panels) p.pose();
      const hits = solver.solve(defer);
      if (hits) for (const p of panels) p.apply();
      if (!defer && clock) {
        probe = 0;
        const ms = clock.now()-start;
        if (ms > 10) slow = Math.min(3,slow+1);
        else if (ms < 8) slow = Math.max(0,slow-1);
        if (slow === 3) spread = true;
        if (!slow) spread = false;
      }
      return hits;
    };
  };
})();
