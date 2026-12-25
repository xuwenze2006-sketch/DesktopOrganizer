"use strict";
const assert = require("node:assert/strict");
global.window = {StudyPet3D:{}};
require("../contact-wasm.js");
const kernel = new WebAssembly.Module(Buffer.from(window.StudyPet3D.contactWasm,"base64"));

// Extrude a closed XZ profile along Y. Each segment is a pair of triangles,
// with the closing segment adjacent to both the last and the first column.
function fixture() {
  const {register, positions, offsets, memory, solve} = new WebAssembly.Instance(kernel).exports;
  function strip(profile,mobile=true) {
    const first = register(profile.length,2,0,mobile ? 1 : 0,0);
    const view = ptr => new Float32Array(memory.buffer,ptr+12*first,6*profile.length);
    const p = view(positions()), delta = view(offsets());
    p.set([0,.03].flatMap(y => profile.flatMap(([x,z]) => [x,y,z])));
    return {p,delta};
  }
  return {strip,solve};
}
const rectangle = (front,back) => [[0,front],[.04,front],[.04,back],[0,back]];
const zero = v => v.every(x => x===0);

{
  const {strip,solve} = fixture();
  const {p,delta} = strip(rectangle(0,.02));
  assert.equal(solve(),0,"Shared edges and wraparound seam");
  const open = p.slice();
  // Approach the opposing wall to within 50 microns. The two banks of
  // this fold have opposite normals, so they should open about the centre.
  for (let i=2; i<p.length; i+=3) if (p[i]>0) p[i]=.00005;
  assert.equal(solve(1),0,"Cold fold can wait for its scheduled scan");
  const hits = solve(0);
  assert(hits>0);
  const shift = delta.slice();
  assert(shift[2]<0 && shift[8]>0 && Math.abs(shift[2]+shift[8])<1e-8);
  assert.equal(solve(1),hits,"Active folds must be checked every draw");
  assert.deepEqual(delta,shift,"Repeated solve changed the response");
  p.set(open);
  assert.equal(solve(1),0);
  assert(zero(delta),"Stale correction after separation");
}

{
  const {strip,solve} = fixture();
  // Two non-neighbouring panels cross at their centres. The corner
  // vertices are all well outside the contact margin of the opposite face.
  const {delta} = strip([[0,0],[.04,.02],[.04,0],[0,.02]]);
  assert(solve()>0 && !zero(delta),"Missed edge crossing");
  assert(delta.every(Number.isFinite));
}

{
  const {strip,solve} = fixture();
  const fixed = strip(rectangle(0,-.02),false);
  const free = strip([[.03,.0002],[.01,.0002],[.01,.02],[.03,.02]]);
  assert(solve(3)>0 && zero(fixed.delta) && free.delta[2]>0,"Cross-panel contacts must never be deferred");
  for (let i=2; i<free.p.length; i+=3) if (free.p[i]<.001) free.p[i]=0;
  assert(solve()>0 && zero(fixed.delta) && !zero(free.delta),"Coplanar overlap");
}
console.log("PASS: triangle folding, crossing, sewn seam, fixed panel, coplanar contact and release");
