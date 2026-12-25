//! Discrete triangle contacts for the four regular garment grids.
//! No allocator, imports or background work. One instance per character.
#![no_std]
use core::arch::wasm32::*;

#[panic_handler]
fn panic(_: &core::panic::PanicInfo) -> ! {
    unreachable()
}

const MAX: usize = 30_000;
const PARTS: usize = 4;
const ZERO: Vec3 = Vec3(0., 0., 0.);

#[derive(Copy, Clone)]
#[repr(C)]
pub struct Vec3(f32, f32, f32);
impl Vec3 {
    fn sub(self, b: Self) -> Self {
        Self(self.0 - b.0, self.1 - b.1, self.2 - b.2)
    }
    fn dot(self, b: Self) -> f32 {
        self.0 * b.0 + self.1 * b.1 + self.2 * b.2
    }
    fn cross(self, b: Self) -> Self {
        Self(
            self.1 * b.2 - self.2 * b.1,
            self.2 * b.0 - self.0 * b.2,
            self.0 * b.1 - self.1 * b.0,
        )
    }
    fn scale(self, k: f32) -> Self {
        Self(self.0 * k, self.1 * k, self.2 * k)
    }
    fn unit(self) -> Self {
        let d = f32x4_extract_lane::<0>(f32x4_sqrt(f32x4_splat(self.dot(self))));
        if d > 1e-12 {
            self.scale(1. / d)
        } else {
            ZERO
        }
    }
    fn lanes(self) -> v128 {
        f32x4(self.0, self.1, self.2, 0.57735 * (self.0 - self.1 + self.2))
    }
}

#[derive(Clone, Copy)]
struct Bounds {
    lo: v128,
    hi: v128,
}
const BLANK: Bounds = Bounds {
    lo: f32x4(0., 0., 0., 0.),
    hi: f32x4(0., 0., 0., 0.),
};
const INF: f32 = f32::INFINITY;
const EMPTY: Bounds = Bounds {
    lo: f32x4(INF, INF, INF, INF),
    hi: f32x4(-INF, -INF, -INF, -INF),
};
impl Bounds {
    fn join(self, r: Self) -> Self {
        Self {
            lo: f32x4_pmin(self.lo, r.lo),
            hi: f32x4_pmax(self.hi, r.hi),
        }
    }
    fn overlaps(self, b: Self, pad: f32) -> bool {
        let sep = f32x4_pmax(f32x4_sub(self.lo, b.hi), f32x4_sub(b.lo, self.hi));
        !v128_any_true(f32x4_gt(sep, f32x4_splat(pad)))
    }
}

#[derive(Clone, Copy)]
struct Cell {
    bb: Bounds,
    // Two visible triangles ABC and BDC in the exported index buffer.
    ids: [usize; 4],
    row: usize,
    col: usize,
    mobile: bool,
}
const CELL: Cell = Cell {
    bb: BLANK,
    ids: [0; 4],
    row: 0,
    col: 0,
    mobile: false,
};
#[derive(Clone, Copy)]
struct Node {
    bb: Bounds,
    start: usize,
    len: usize,
    right: usize,
}
const NODE: Node = Node {
    bb: BLANK,
    start: 0,
    len: 0,
    right: 0,
};
#[derive(Clone, Copy)]
struct Grid {
    root: usize,
    cols: usize,
    sleeve: bool,
    knit: bool,
}
const GRID: Grid = Grid {
    root: 0,
    cols: 0,
    sleeve: false,
    knit: false,
};

struct Solver {
    pos: [Vec3; MAX],
    delta: [Vec3; MAX],
    cells: [Cell; MAX],
    nodes: [Node; MAX * 2],
    grids: [Grid; PARTS],
    vertices: usize,
    count: usize,
    branches: usize,
    parts: usize,
    hits: usize,
    active: usize,
}
static mut STATE: Solver = Solver {
    pos: [ZERO; MAX],
    delta: [ZERO; MAX],
    cells: [CELL; MAX],
    nodes: [NODE; MAX * 2],
    grids: [GRID; PARTS],
    vertices: 0,
    count: 0,
    branches: 0,
    parts: 0,
    hits: 0,
    active: 0,
};

// All calls are synchronous. JS only writes positions between calls.
fn state() -> &'static mut Solver {
    unsafe { &mut *(&raw mut STATE) }
}
#[no_mangle]
pub extern "C" fn positions() -> *mut Vec3 {
    state().pos.as_mut_ptr()
}
#[no_mangle]
pub extern "C" fn offsets() -> *const Vec3 {
    state().delta.as_ptr()
}
#[no_mangle]
pub extern "C" fn register(
    cols: usize,
    rows: usize,
    first: usize,
    last: usize,
    kind: usize,
) -> usize {
    let s = state();
    assert!(s.parts < PARTS && cols >= 3 && cols <= MAX && rows >= 2 && rows <= MAX);
    assert!(s.vertices + cols * rows <= MAX);
    let grid = Grid {
        cols,
        root: s.branches,
        sleeve: kind == 1,
        knit: kind == 2,
    };
    s.grids[s.parts] = grid;
    s.parts += 1;
    s.split(0, 0, cols, rows - 1, grid, first, last);
    let base = s.vertices;
    s.vertices += cols * rows;
    base
}

impl Solver {
    // Preorder layout: the left child immediately follows its parent.
    fn split(
        &mut self,
        x: usize,
        y: usize,
        w: usize,
        h: usize,
        g: Grid,
        first: usize,
        last: usize,
    ) {
        let id = self.branches;
        self.branches += 1;
        let mut node = Node {
            start: self.count,
            len: w * h,
            ..NODE
        };
        if w * h <= 4 {
            for r in y..y + h {
                for c in x..x + w {
                    let a = self.vertices + r * g.cols + c;
                    let b = if c + 1 == g.cols {
                        a + 1 - g.cols
                    } else {
                        a + 1
                    };
                    self.cells[self.count] = Cell {
                        ids: [a, b, a + g.cols, b + g.cols],
                        row: r,
                        col: c,
                        mobile: r >= first && r < last,
                        ..CELL
                    };
                    self.count += 1;
                }
            }
        } else {
            let (u, v) = if w > h { (w / 2, 0) } else { (0, h / 2) };
            self.split(
                x,
                y,
                if u == 0 { w } else { u },
                if v == 0 { h } else { v },
                g,
                first,
                last,
            );
            node.right = self.branches;
            self.split(x + u, y + v, w - u, h - v, g, first, last);
        }
        self.nodes[id] = node;
    }

    fn refit(&mut self) {
        for c in &mut self.cells[..self.count] {
            let [a, b, d, e] = c.ids.map(|i| self.pos[i].lanes());
            c.bb = Bounds {
                lo: f32x4_pmin(f32x4_pmin(a, b), f32x4_pmin(d, e)),
                hi: f32x4_pmax(f32x4_pmax(a, b), f32x4_pmax(d, e)),
            };
        }
        for i in (0..self.branches).rev() {
            let n = self.nodes[i];
            self.nodes[i].bb = if n.right == 0 {
                self.cells[n.start..n.start + n.len]
                    .iter()
                    .fold(EMPTY, |b, c| b.join(c.bb))
            } else {
                self.nodes[i + 1].bb.join(self.nodes[n.right].bb)
            };
        }
    }

    fn scan(&mut self, g: &Grid, h: &Grid, i: usize, j: usize, pad: f32) {
        let a = self.nodes[i];
        let b = self.nodes[j];
        if i != j && !a.bb.overlaps(b.bb, pad) {
            return;
        }
        if i == j && a.right != 0 {
            self.scan(g, h, i + 1, i + 1, pad);
            self.scan(g, h, i + 1, a.right, pad);
            self.scan(g, h, a.right, a.right, pad);
        } else if a.right != 0 && a.len >= b.len {
            self.scan(g, h, i + 1, j, pad);
            self.scan(g, h, a.right, j, pad);
        } else if b.right != 0 {
            self.scan(g, h, i, j + 1, pad);
            self.scan(g, h, i, b.right, pad);
        } else {
            for x in a.start..a.start + a.len {
                let p = self.cells[x];
                for y in (if i == j { x + 1 } else { b.start })..b.start + b.len {
                    let q = self.cells[y];
                    if !(p.mobile || q.mobile) || !p.bb.overlaps(q.bb, pad) {
                        continue;
                    }
                    if g.root == h.root {
                        let dc = p.col.abs_diff(q.col);
                        let dc = dc.min(g.cols - dc);
                        if p.row.abs_diff(q.row) <= 1 && dc <= 1 {
                            continue;
                        }
                    } else if g.sleeve && h.knit && p.row >= 45 && q.row >= 38
                        || h.sleeve && g.knit && q.row >= 45 && p.row >= 38
                    {
                        // The top of the sleeve joins the torso in the armhole.
                        continue;
                    }
                    let [a, b, c, d] = p.ids;
                    let [e, f, k, l] = q.ids;
                    if g.root == h.root {
                        // A tangent perpendicular to a cell edge cheaply
                        // separates densely sampled embroidery and folds.
                        let u = self.pos[b].sub(self.pos[a]);
                        let v = self.pos[c].sub(self.pos[a]);
                        let n = u.cross(v);
                        let axis = if p.row.abs_diff(q.row) > 1 {
                            n.cross(u)
                        } else {
                            n.cross(v)
                        };
                        if self.apart(axis, p.ids, q.ids, pad) || self.apart(n, p.ids, q.ids, pad) {
                            continue;
                        }
                    }
                    let share = if !q.mobile {
                        1.
                    } else if !p.mobile {
                        0.
                    } else if g.sleeve && !h.sleeve {
                        0.94
                    } else if h.sleeve && !g.sleeve {
                        0.06
                    } else {
                        0.5
                    };
                    let outer = if g.knit && !h.sleeve && !h.knit {
                        1
                    } else if h.knit && !g.sleeve && !g.knit {
                        -1
                    } else {
                        0
                    };
                    self.contact([a, b, c], [e, f, k], pad, share, outer);
                    self.contact([b, d, c], [e, f, k], pad, share, outer);
                    self.contact([a, b, c], [f, l, k], pad, share, outer);
                    self.contact([b, d, c], [f, l, k], pad, share, outer);
                }
            }
        }
    }

    // Only one separating plane is needed. Try the half-space outside
    // the facing edge, accounting for the fourth (non-planar) corner.
    #[inline(always)]
    fn apart(&self, axis: Vec3, a: [usize; 4], b: [usize; 4], pad: f32) -> bool {
        let h = axis.dot(self.pos[a[0]]);
        let end = axis.dot(self.pos[a[3]]);
        let start = axis.dot(self.pos[a[1]]) + axis.dot(self.pos[a[2]]) - h;
        // axis is perpendicular to AB or AC, so the projection of the
        // first triangle has only two distinct endpoints.
        let hi = h.max(end).max(start);
        let lo = h.min(end).min(start);
        let mut gap = f32::INFINITY;
        let side = axis.dot(self.pos[b[0]]) > hi;
        for j in b {
            let v = axis.dot(self.pos[j]);
            let d = if side { v - hi } else { lo - v };
            if d <= 0. {
                return false;
            }
            gap = gap.min(d);
        }
        gap * gap > pad * pad * axis.dot(axis)
    }
    // SAT: reject on either face normal, then the nine edge-cross-edge
    // axes. Coplanar triangles need additional in-plane axes. Include
    // edge-only crossings even if neither face contains an opposing vertex.
    fn contact(&mut self, ia: [usize; 3], ib: [usize; 3], pad: f32, share: f32, outer: i8) {
        let layered = outer != 0;
        let [a, b, c] = ia.map(|i| self.pos[i]);
        let [d, e, f] = ib.map(|i| self.pos[i]);
        let ab = b.sub(a);
        let ac = c.sub(a);
        let de = e.sub(d);
        let df = f.sub(d);
        let n = ab.cross(ac);
        let m = de.cross(df);
        let ad = d.sub(a);
        let p = if layered || n.dot(m) < 0. { pad } else { 0. };
        let plane = |normal: Vec3, u: Vec3, v: Vec3, o: Vec3| {
            let x = normal.dot(o);
            let y = x + normal.dot(u);
            let z = x + normal.dot(v);
            let dist = x.min(y).min(z).max(-x.max(y).max(z));
            dist > 0. && dist * dist > p * p * normal.dot(normal)
        };
        if plane(n, de, df, ad) || plane(m, ab, ac, a.sub(d)) {
            return;
        }
        let separated = |axis: Vec3| {
            let h = axis.dot(ad);
            let v = axis.dot(ab);
            let w = axis.dot(ac);
            let x = axis.dot(de);
            let y = axis.dot(df);
            let gap = (h + 0f32.min(x).min(y) - 0f32.max(v).max(w))
                .max(0f32.min(v).min(w) - h - 0f32.max(x).max(y));
            gap > 0. && gap * gap > p * p * axis.dot(axis)
        };
        let ae = [ab, ac, c.sub(b)];
        let be = [de, df, f.sub(e)];
        let parallel = n.dot(m) * n.dot(m) > 0.99999 * n.dot(n) * m.dot(m);
        for i in 0..3 {
            if parallel && (separated(n.cross(ae[i])) || separated(m.cross(be[i]))) {
                return;
            }
            for edge in be {
                if separated(ae[i].cross(edge)) {
                    return;
                }
            }
        }
        let na = n.unit();
        let nb = m.unit();
        // The pullover is outside the skirt, so these two normals point
        // the same way. Always lift the knit away from the waistband.
        let mut dir = if layered {
            if outer > 0 {
                na
            } else {
                nb.scale(-1.)
            }
        } else {
            nb.sub(na).unit()
        };
        if dir.dot(dir) < 0.5 {
            dir = nb
        }
        let depth = dir.dot(ad) + 0f32.max(dir.dot(de)).max(dir.dot(df))
            - 0f32.min(dir.dot(ab)).min(dir.dot(ac));
        let amount = if layered {
            (pad + depth).clamp(0., 0.0018)
        } else {
            (pad + depth).clamp(0., 0.005)
        };
        self.hits += 1;
        for (ids, factor) in [(ia, share), (ib, share - 1.)] {
            let shift = dir.scale(factor * amount);
            for i in ids {
                let v = &mut self.delta[i];
                if shift.dot(shift) > v.dot(*v) {
                    *v = shift
                }
            }
        }
    }
}

#[no_mangle]
pub extern "C" fn solve(defer: usize) -> usize {
    let s = state();
    s.delta[..s.vertices].fill(ZERO);
    s.hits = 0;
    s.refit();
    // Only cold, same-piece scans can be spread over several draws.
    // Keep checking an active fold until the two faces part again.
    let skip = defer & !s.active;
    s.active = 0;
    for i in 0..s.parts {
        for j in i..s.parts {
            if i == j && skip & (1 << i) != 0 {
                continue;
            }
            let before = s.hits;
            let g = s.grids[i];
            let h = s.grids[j];
            let pad = if i != j {
                0.00065
            } else if g.sleeve || g.knit {
                0.0003
            } else {
                0.0001
            };
            s.scan(&g, &h, g.root, h.root, pad);
            if i == j && s.hits > before {
                s.active |= 1 << i;
            }
        }
    }
    s.hits
}
