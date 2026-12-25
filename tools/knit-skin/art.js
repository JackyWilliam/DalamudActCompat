// 毛衣皮肤「星芒暖织」的针织图案：全部由代码画成 SVG，再由 atlas.html 打成一张贴图。
// 改图案只改这里，然后运行 build.ps1 重新生成贴图和坐标表。
const f = n => +n.toFixed(2);
function noise(i, s) { let v = (Math.imul(i, 374761393) + Math.imul(s, 668265263)) >>> 0; v = Math.imul(v ^ (v >>> 13), 1274126177) >>> 0; return (v & 0xffff) / 65535; }
const svg = (w, h, body, defs = "") => `<svg width="${f(w)}" height="${f(h)}" viewBox="0 0 ${f(w)} ${f(h)}" fill="none" xmlns="http://www.w3.org/2000/svg">${defs ? `<defs>${defs}</defs>` : ""}${body}</svg>`;
const star4 = (x, y, r, c) => { const k = r * .16; let d = ""; for (let i = 0; i < 8; i++) { const a = -Math.PI / 2 + i * Math.PI / 4, R = i % 2 ? r * .46 : r, b = a + Math.PI / 8; d += `${i ? "L" : "M"}${f(x + Math.cos(a) * R)} ${f(y + Math.sin(a) * R)}L${f(x + Math.cos(b) * k * 1.5)} ${f(y + Math.sin(b) * k * 1.5)}`; } return `<path d="${d}Z" fill="${c}"/>`; };
const CHART = {
  flake: ["......#......", "...#..#..#...", "..##..#..##..", ".####.#.####.", "...###.###...", "....##.##....", "######.######", "....##.##....", "...###.###...", ".####.#.####.", "..##..#..##..", "...#..#..#...", "......#......"],
  tree: [".....o.....", ".....#.....", "....###....", "...##.##...", "....###....", "...#####...", "..##.#.##..", "...#####...", "..#######..", ".##.#.#.##.", "#########..", ".....#.....", ".....#....."].map(r => r.length === 11 ? r : r.padEnd(11, ".")),
  star: ["...#...", "..###..", "#######", ".#####.", "..###..", ".##.##.", "##...##"],
  deer: ["#..#..#........", "##.#.##........", ".#####.........", "...##..........", "..####.........", ".######........", ".##.###........", "....####.....#.", "....##########.", "....##########.", "....#########..", "....#########..", "....##.....##..", "....#.#...#.#..", "....#.#...#.#.."],
};
CHART.tree[10] = "###########";
function stitches(cells, cw, ch) {
  const by = {}; for (const [c, r, col] of cells) (by[col] = by[col] || []).push([c, r]);
  return Object.entries(by).map(([col, list]) => { let d = ""; for (const [c, r] of list) { const x = c * cw, y = r * ch, m = x + cw / 2, t = cw * .3; d += `M${f(x + .25)} ${f(y)}L${f(m - .15)} ${f(y + ch * .62)}V${f(y + ch * .62 + t * 1.5)}L${f(x + .25)} ${f(y + t * 1.5)}ZM${f(x + cw - .25)} ${f(y)}L${f(m + .15)} ${f(y + ch * .62)}V${f(y + ch * .62 + t * 1.5)}L${f(x + cw - .25)} ${f(y + t * 1.5)}Z`; } return `<path d="${d}" fill="${col}"/>`; }).join("");
}
const K = { base: "#3B1620", band: "#531D2A", lice: "#6E2F3D", cream: "#F1E4CE", gold: "#E9BC62", ice: "#A5D6DF", red: "#D9503F", felt: "#532532", feltHi: "#642F3D", well: "#2C0F17", rim: "#A87373" };
const BAND = { cw: 3, ch: 2.65, cols: 306, rows: 18 };
function pom(on = true, s = 18) { const c = s / 2, col = on ? "#FBF2E4" : "#C9A7A2", sh = on ? "#D9C4AC" : "#9C7774"; let d = ""; for (let i = 0; i < 26; i++) { const a = i / 26 * Math.PI * 2, r0 = c * .62, r1 = c * (.84 + noise(i, 9) * .16); d += `M${f(c + Math.cos(a) * r0)} ${f(c + Math.sin(a) * r0)}L${f(c + Math.cos(a + .12) * r1)} ${f(c + Math.sin(a + .12) * r1)}`; } return svg(s, s, `<circle cx="${c}" cy="${f(c + .9)}" r="${f(c * .8)}" fill="#1D070C" fill-opacity=".35"/><path d="${d}" stroke="${col}" stroke-width="1.5" stroke-linecap="round"/><circle cx="${c}" cy="${c}" r="${f(c * .74)}" fill="${col}"/><path d="M${f(c + c * .56)} ${f(c - c * .1)}A${f(c * .58)} ${f(c * .58)} 0 0 1 ${f(c - c * .1)} ${f(c + c * .56)}" stroke="${sh}" stroke-width="1.6" stroke-linecap="round"/>`); }
const Y0 = { ...K, yarn: "#B23A46", yarnHi: "#D9626A", yarnLo: "#7C2431", wood: "#C99258", woodHi: "#EBC592", woodLo: "#8A5A2E", brass: "#E9BC62" };
BAND.ch = 8 / 3;
function stitched(cells, cw, ch) { const by = {}; for (const [c, r, col] of cells) (by[col] = by[col] || []).push([c, r]); return Object.entries(by).map(([col, l]) => `<path d="${l.map(([c, r]) => `M${f(c * cw)} ${f(r * ch + ch * .3)}h${f(cw)}v${f(ch)}h${f(-cw)}Z`).join("")}" fill="${col}" fill-opacity=".62"/>`).join("") + stitches(cells, cw, ch); }
function cable(w = 918, h = 6) { let a = "", b = "", c = ""; for (let x = 0; x < w; x += 12) { a += `M${x} ${h - .8}C${x + 4} ${h - .8} ${x + 4} .8 ${x + 8} .8S${x + 11} 2 ${x + 12} ${f(h / 2)}`; b += `M${x} .8C${x + 4} .8 ${x + 5} ${h - .8} ${x + 9} ${h - .8}`; c += `M${x + 2.4} ${h - 1.6}C${x + 4.6} ${h - 2.6} ${x + 5} 1.6 ${x + 7.6} 1.3`; } return svg(w, h, `<rect width="${w}" height="${h}" fill="#25090F"/><path d="${b}" stroke="#B99F82" stroke-width="2.2" stroke-linecap="round"/><path d="${a}" stroke="#F1E4CE" stroke-width="2.4" stroke-linecap="round"/><path d="${c}" stroke="#FFFFFF" stroke-opacity=".6" stroke-width=".6" stroke-linecap="round"/>`); }
function needle() {
  const y = 13, x0 = 26, x1 = 1022; let back = "", front = "", hi = "", cr = "";
  // 线圈后半段在针后面，前半段压在针前面，看起来才是真的挂着
  for (let i = 0; i < 102; i++) { const x = 64 + i * 9, cream = i % 6 === 3; back += `M${x + 6.6} 23C${x + 8.4} 15 ${x + 7.6} 6.5 ${x + 4.4} 6.2`; const d = `M${x + .8} 24C${x - .6} 16 ${x + .8} 6.4 ${x + 4.6} 6.2`; if (cream) cr += d; else front += d; hi += `M${x + .7} 17C${x + .6} 12 ${x + 1.6} 8.4 ${x + 3.6} 7.2`; }
  return svg(1040, 34, `<path d="M${x0} ${y + 6}H${x1 - 26}" stroke="#000000" stroke-opacity=".32" stroke-width="5" stroke-linecap="round"/><path d="${back}" stroke="#4A1622" stroke-width="3" stroke-linecap="round"/><path d="M${x0} ${y - 3.4}H${x1 - 34}C${x1 - 16} ${y - 3} ${x1 - 6} ${y - 1.4} ${x1} ${y}C${x1 - 6} ${y + 1.4} ${x1 - 16} ${y + 3} ${x1 - 34} ${y + 3.4}H${x0}Z" fill="url(#nw)"/><path d="M${x0 + 6} ${y - 1.8}H${x1 - 34}" stroke="#FFF1D6" stroke-opacity=".6" stroke-width=".9" stroke-linecap="round"/><path d="${front}" stroke="#8A3040" stroke-width="3.4" stroke-linecap="round"/><path d="${cr}" stroke="#F1E4CE" stroke-width="3.4" stroke-linecap="round"/><path d="${hi}" stroke="#FFFFFF" stroke-opacity=".3" stroke-width=".9" stroke-linecap="round"/><circle cx="17" cy="${y + 1.4}" r="13" fill="#000000" fill-opacity=".3"/><circle cx="17" cy="${y}" r="12.6" fill="url(#nk)"/><circle cx="17" cy="${y}" r="11.8" stroke="#FFE7B0" stroke-opacity=".55" stroke-width=".9"/>${star4(17, y, 8.4, "#FFF3D4")}`,
    `<linearGradient id="nw" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#EBC592"/><stop offset=".5" stop-color="#C99258"/><stop offset="1" stop-color="#8A5A2E"/></linearGradient><radialGradient id="nk" cx=".36" cy=".3" r=".8"><stop offset="0" stop-color="#E2666B"/><stop offset=".55" stop-color="#B23A46"/><stop offset="1" stop-color="#6E1E2B"/></radialGradient>`);
}
function hemOut(w = 920) { let a = "", b = "", s = ""; for (let x = 0; x < w; x += 8) { a += `M${x + .6} 0H${x + 6.6}V14A3 4 0 0 1 ${x + .6} 14Z`; b += `M${x + 1.8} 1V14.5`; s += `M${x + 6.6} 1H${x + 8.6}V13H${x + 6.6}Z`; } return svg(w, 20, `<path d="${s}" fill="#25090F"/><path d="${a}" fill="#6E2A39"/><path d="${b}" stroke="#FFFFFF" stroke-opacity=".17" stroke-width="1.1" stroke-linecap="round"/><rect width="${w}" height="3" fill="#000000" fill-opacity=".28"/>`); }
function tabMark(on) { const cells = []; for (let c = 0; c < 16; c++) cells.push([c, 0, on ? [K.cream, K.ice, K.gold, K.ice][c % 4] : "#75424E"]); return svg(64, 6, stitches(cells, 4, 3.4)); }
const woodButton = (s = 16) => svg(s, s, `<g transform="scale(${f(s / 16)})"><circle cx="8" cy="8.9" r="7" fill="#1D070C" fill-opacity=".5"/><circle cx="8" cy="8" r="7" fill="#C99258"/><circle cx="8" cy="8" r="6.4" stroke="#EBC592" stroke-width="1"/><circle cx="8" cy="8" r="4.5" fill="#B27C44"/><path d="M6.1 6.1L9.9 9.9M9.9 6.1L6.1 9.9" stroke="#FBF2E4" stroke-width="1.5" stroke-linecap="round"/></g>`);
const toggleEnd = (main, flip) => svg(12, 30, `<g${flip ? ' transform="translate(12 0) scale(-1 1)"' : ""}><path d="M0 11.5H5.4M0 18.5H5.4" stroke="${main ? "#A8875F" : "#D9C4AC"}" stroke-width="1.5" stroke-linecap="round"/><rect x="3.6" y="6.4" width="4.8" height="18" rx="2.4" fill="#1D070C" fill-opacity=".35"/><rect x="3.6" y="5.6" width="4.8" height="18" rx="2.4" fill="#C99258"/><path d="M5 7.6V21.4" stroke="#F3D6A8" stroke-width="1" stroke-linecap="round"/><path d="M3.8 12.4H8.2M3.8 17.2H8.2" stroke="${main ? "#7C2431" : "#F1E4CE"}" stroke-width="1.1"/></g>`);
function cap(w, h = 7, seed = 1) { const xs = [0]; let i = 0; while (xs[xs.length - 1] < w - 30) xs.push(xs[xs.length - 1] + 20 + noise(i++, seed) * 22); xs[xs.length - 1] = w; const top = xs.map((x, k) => { const e = Math.min(1, Math.min(x, w - x) / 14); return h - e * (h * .3 + noise(k, seed + 3) * h * .66); }), low = xs.map((x, k) => h + (k && k < xs.length - 1 ? .6 + noise(k, seed + 7) * 2.6 : 0)); let d = `M0 ${h}`; for (let k = 1; k < xs.length; k++) { const m = (xs[k - 1] + xs[k]) / 2; d += `C${f(m)} ${f(top[k - 1])} ${f(m)} ${f(top[k])} ${f(xs[k])} ${f(top[k])}`; } let u = ""; for (let k = xs.length - 1; k > 0; k--) { const m = (xs[k - 1] + xs[k]) / 2; u += `C${f(m)} ${f(low[k])} ${f(m)} ${f(low[k - 1])} ${f(xs[k - 1])} ${f(low[k - 1])}`; } return svg(w, h + 4, `<path d="${d}${u}Z" transform="translate(0 1)" fill="#1D070C" fill-opacity=".35"/><path d="${d}${u}Z" fill="#F2F5F4"/><path d="${u.replace(/^C/, `M${w} ${f(low[low.length - 1])}C`)}" stroke="#A9BFC8" stroke-opacity=".8" stroke-width=".9"/>`); }
const V3 = { dot: (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], cross: (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]], mul: (a, k) => a.map(v => v * k), add: (a, b) => a.map((v, i) => v + b[i]), norm: a => { const l = Math.hypot(...a); return a.map(v => v / l); } };
const YARN = { w: 5.4, light: V3.norm([-.42, -.66, .62]), ramp: [[0, [58, 14, 26]], [.3, [112, 28, 44]], [.6, [176, 50, 66]], [.85, [214, 88, 98]], [1, [240, 146, 146]]] };
const rampAt = s => { s = Math.max(0, Math.min(1, s)); const r = YARN.ramp; let i = 1; while (i < r.length - 1 && r[i][0] < s) i++; const [a, ca] = r[i - 1], [b, cb] = r[i], k = (s - a) / (b - a); return "#" + ca.map((v, j) => Math.round(v + (cb[j] - v) * k).toString(16).padStart(2, "0")).join(""); };
const lit = n => .16 + .74 * Math.max(0, V3.dot(n, YARN.light)) + .1 * Math.max(0, n[2]);
let yid = 0;
function ply(pts, w, { shadow = 0, twist = 1, cap = "round" } = {}) {
  const id = "y" + (yid++), a = pts[0].p, b = pts[pts.length - 1].p, L2 = (b[0] - a[0]) ** 2 + (b[1] - a[1]) ** 2 || 1;
  const path = (ox = 0, oy = 0) => { let d = `M${f(a[0] + ox)} ${f(a[1] + oy)}`; for (let i = 1; i < pts.length; i++) { const p = pts[i - 1], q = pts[i], h = q.t - p.t; d += `C${f(p.p[0] + p.d[0] * h / 3 + ox)} ${f(p.p[1] + p.d[1] * h / 3 + oy)} ${f(q.p[0] - q.d[0] * h / 3 + ox)} ${f(q.p[1] - q.d[1] * h / 3 + oy)} ${f(q.p[0] + ox)} ${f(q.p[1] + oy)}`; } return d; };
  const stops = k => { let last = -1; return pts.map(o => { let u = ((o.p[0] - a[0]) * (b[0] - a[0]) + (o.p[1] - a[1]) * (b[1] - a[1])) / L2; u = Math.min(1, Math.max(last + .001, u)); last = u; return `<stop offset="${u.toFixed(3)}" stop-color="${rampAt(o.s + k)}"/>`; }).join(""); };
  const grad = (n, k) => `<linearGradient id="${id}${n}" gradientUnits="userSpaceOnUse" x1="${f(a[0])}" y1="${f(a[1])}" x2="${f(b[0])}" y2="${f(b[1])}">${stops(k)}</linearGradient>`;
  // 捻纹：沿线每隔一小段斜切一笔，粗细随受光略变
  let tw = "", acc = 0; const step = w * .62;
  for (let i = 1; i < pts.length; i++) { const p = pts[i - 1], q = pts[i], h = q.t - p.t; const at = u => { const c0 = p.p, c1 = [p.p[0] + p.d[0] * h / 3, p.p[1] + p.d[1] * h / 3], c2 = [q.p[0] - q.d[0] * h / 3, q.p[1] - q.d[1] * h / 3], c3 = q.p, m = 1 - u; return [0, 1].map(j => m * m * m * c0[j] + 3 * m * m * u * c1[j] + 3 * m * u * u * c2[j] + u * u * u * c3[j]); }; let prev = at(0); for (let k = 1; k <= 24; k++) { const c = at(k / 24), dx = c[0] - prev[0], dy = c[1] - prev[1], l = Math.hypot(dx, dy); acc += l; if (acc >= step && l > 0) { acc = 0; const tx = dx / l, ty = dy / l, nx = -ty, ny = tx, r = w * .4; tw += `M${f(c[0] - tx * r * .75 - nx * r)} ${f(c[1] - ty * r * .75 - ny * r)}Q${f(c[0] - tx * r * .1 + nx * r * .1)} ${f(c[1] - ty * r * .1 + ny * r * .1)} ${f(c[0] + tx * r * .75 + nx * r)} ${f(c[1] + ty * r * .75 + ny * r)}`; } prev = c; } }
  const lx = YARN.light[0] * w * .27, ly = YARN.light[1] * w * .27;
  return { defs: grad("b", 0) + grad("h", .24), body: (shadow ? `<path d="${path(1.2, 2.2)}" stroke="#1C060C" stroke-opacity="${shadow}" stroke-width="${f(w + 3.4)}" stroke-linecap="butt"/>` : "") + `<path d="${path()}" stroke="#36101A" stroke-width="${f(w + 1.1)}" stroke-linecap="${cap}"/><path d="${path()}" stroke="url(#${id}b)" stroke-width="${f(w - .3)}" stroke-linecap="${cap}"/><path d="${path(lx, ly)}" stroke="url(#${id}h)" stroke-width="${f(w * .34)}" stroke-linecap="round" stroke-opacity=".85"/>` + (twist ? `<path d="${tw}" stroke="#2E0B15" stroke-opacity=".5" stroke-width=".85" stroke-linecap="round"/>` : "") };
}
function ring(c, R, axis, lat, bias = 0) {
  const a = V3.norm(axis), z = [0, 0, 1], u = V3.norm(V3.add(z, V3.mul(a, -V3.dot(z, a)))), v = V3.cross(a, u), cl = Math.cos(lat), sl = Math.sin(lat);
  const k = -(a[2] * sl) / (cl * u[2]); if (k >= .96) return null; const half = k <= -1 ? Math.PI : Math.acos(k) - .04 + bias, N = 8, pts = [];
  for (let i = 0; i <= N; i++) { const t = -half + 2 * half * i / N, n = V3.add(V3.mul(a, sl), V3.add(V3.mul(u, cl * Math.cos(t)), V3.mul(v, cl * Math.sin(t)))), d = V3.add(V3.mul(u, -cl * Math.sin(t)), V3.mul(v, cl * Math.cos(t))); pts.push({ t, p: [c[0] + n[0] * R, c[1] + n[1] * R], d: [d[0] * R, d[1] * R], s: lit(n) }); }
  return pts;
}
const BALL = { size: 140, c: [72, 62], R: 47 };
const JOIN = (() => { const g = 25 * Math.PI / 180, R = BALL.R + 1.6; return { n: [Math.cos(g), -Math.sin(g), 0], dir: [Math.sin(g), Math.cos(g)], p: [BALL.c[0] + Math.cos(g) * R, BALL.c[1] - Math.sin(g) * R] }; })();
function yarnBall() {
  const { size, c, R } = BALL, w = YARN.w, gap = w * .96 / R; let defs = "", body = ""; const put = o => { defs += o.defs; body += o.body; };
  body += `<circle cx="${c[0]}" cy="${c[1]}" r="${R - 2}" fill="#2A0A13"/>`;
  // 松出来的一圈和线头
  const free = (arr, s) => { const n = arr.length, pts = arr.map((p, i) => { const q = arr[Math.min(n - 1, i + 1)], o = arr[Math.max(0, i - 1)], h = (i === 0 || i === n - 1) ? 1 : 2; return { t: i, p, d: [(q[0] - o[0]) / h, (q[1] - o[1]) / h], s: s + .1 * Math.sin(i) }; }); return ply(pts, w); };
  put(free([[92, 92], [106, 105], [119, 104], [121, 92], [106, 80]], .4));
  put(free([[70, 92], [60, 112], [44, 120], [32, 114], [21, 117], [14, 128]], .5));
  let fray = ""; for (let i = 0; i < 7; i++) { const o = (i - 3) * .8; fray += `M${f(14.6 + o * .75)} ${f(127 + o * .35)}q${f(-1.4 + o * .2)} ${f(2 + noise(i, 31))} ${f(-2.2 + o * .7)} ${f(4 + noise(i, 32) * 2.6)}`; }
  body += `<path d="${fray}" stroke="#C9545F" stroke-width=".8" stroke-linecap="round"/>`;
  // 从里到外的绕线：每一束方向不同，越靠外的球半径越大一点，压住下面的
  const wraps = [
    { ax: [.94, .3, .1], from: -1.32, n: 26, r: 0 }, { ax: [-.25, .95, .2], from: .16, n: 9, r: 1.1 }, { ax: [.72, -.66, .22], from: -1.2, n: 8, r: 1.4 },
    { ax: [.5, .84, -.22], from: -.98, n: 7, r: 1.9 }, { ax: [.98, -.12, .16], from: .3, n: 7, r: 2.3 }, "join", { ax: [-.62, .74, .26], from: -.26, n: 7, r: 3 } ];
  let seed = 1;
  for (const g of wraps) {
    if (g === "join") { const Q = V3.norm([-.5, .42, .76]), ax = V3.norm(V3.cross(JOIN.n, Q)), v = V3.cross(ax, JOIN.n), end = 1.75, pts = []; for (let i = 0; i <= 8; i++) { const t = end * i / 8, n = V3.add(V3.mul(JOIN.n, Math.cos(t)), V3.mul(v, Math.sin(t))), d = V3.add(V3.mul(JOIN.n, -Math.sin(t)), V3.mul(v, Math.cos(t))), r = R + 1.6, b = Math.max(0, 1 - i / 3); pts.push({ t, p: [c[0] + n[0] * r, c[1] + n[1] * r], d: [d[0] * r, d[1] * r], s: (lit(n) + .04) * (1 - b) + .5 * b }); } pts.unshift(leadIn()); put(ply(pts, w, { cap: "butt" })); continue; }
    const rows = []; for (let i = 0; i < g.n; i++) { const j = (noise(seed++, 4) - .5) * gap * .3, tilt = (noise(seed, 9) - .5) * .07, ax = [g.ax[0] + tilt, g.ax[1] - tilt, g.ax[2]], pts = ring(c, R + g.r + (noise(seed, 6) - .5) * 1.3, ax, g.from + i * gap + j, 0); if (pts) rows.push(pts); }
    // 先铺整束的影子，再画线，否则同一束里相邻的线会互相染黑
    if (g.r) for (const p of rows) { const inner = p.slice(1, -1); const o = ply(inner, w, { shadow: .42, twist: 0 }); body += o.body.split("/>")[0] + "/>"; }
    for (const p of rows) put(ply(p, w));
  }
  // 绒毛：边缘一圈短的，加几根落在受光面
  let fuzz = ""; for (let i = 0; i < 34; i++) { const g = noise(i, 21) * Math.PI * 2, r0 = R + 1 + noise(i, 22) * 3, l = 1.8 + noise(i, 23) * 2, b = (noise(i, 24) < .5 ? -1 : 1) * (.7 + noise(i, 25) * .5), x = c[0] + Math.cos(g) * r0, y = c[1] + Math.sin(g) * r0; fuzz += `M${f(x)} ${f(y)}q${f(Math.cos(g + b) * l * .6)} ${f(Math.sin(g + b) * l * .6)} ${f(Math.cos(g + b * 2) * l)} ${f(Math.sin(g + b * 2) * l)}`; }
  body += `<path d="${fuzz}" stroke="#D9797F" stroke-opacity=".38" stroke-width=".5" stroke-linecap="round"/>`;
  return svg(size, size, body, defs);
}
const BALL_AT = [958, 678];
const HANG = (() => { const e = [BALL_AT[0] + JOIN.p[0], BALL_AT[1] + JOIN.p[1]], P = [[1006, 84], [1046, 128], [1054, 220], [1038, 330], [1028, 430], [1040, 530], [1056, 620], e], n = P.length;
  return P.map((p, i) => { const q = P[Math.min(n - 1, i + 1)], o = P[Math.max(0, i - 1)]; let d = [(q[0] - o[0]) / 2, (q[1] - o[1]) / 2]; if (i === 0) d = [70, -6]; if (i === n - 1) d = [JOIN.dir[0] * 80, JOIN.dir[1] * 80]; return { t: i, p, d, s: i === n - 1 ? .54 : .6 + .08 * Math.sin(i * 1.7) }; }); })();
function leadIn() {
  const [A, B] = HANG.slice(-2), u = .78, m = 1 - u, c = [A.p, [0, 1].map(j => A.p[j] + A.d[j] / 3), [0, 1].map(j => B.p[j] - B.d[j] / 3), B.p], h = m * 80 / (BALL.R + 1.6);
  const p = [0, 1].map(j => m * m * m * c[0][j] + 3 * m * m * u * c[1][j] + 3 * m * u * u * c[2][j] + u * u * u * c[3][j] - BALL_AT[j]), d = [0, 1].map(j => (3 * m * m * (c[1][j] - c[0][j]) + 6 * m * u * (c[2][j] - c[1][j]) + 3 * u * u * (c[3][j] - c[2][j])) * m / h);
  return { t: -h, p, d, s: .55 };
}
const ballShade = () => { const g = (id, geo, t, o) => `<${t} id="${id}" gradientUnits="userSpaceOnUse" ${geo}><stop stop-color="#0A0408" stop-opacity="${o}"/><stop offset="1" stop-color="#0A0408" stop-opacity="0"/></${t}>`;
  return svg(120, 110, `<g clip-path="url(#c)"><rect x="52" y="0" width="16" height="60" fill="url(#a)"/><rect x="0" y="40" width="52" height="36" fill="url(#b)"/><rect x="52" y="60" width="16" height="16" fill="url(#d)"/></g>`, `<clipPath id="c"><circle cx="${BALL.c[0]}" cy="${BALL.c[1] - 6}" r="${BALL.R - 3}"/></clipPath>` + g("a", 'x1="52" y1="0" x2="68" y2="0"', "linearGradient", .5) + g("b", 'x1="0" y1="60" x2="0" y2="76"', "linearGradient", .5) + g("d", 'cx="52" cy="60" r="16"', "radialGradient", .5)); };
const NAV = { w: 156, h: 34, cols: 20, rows: 5, knit: .75, dye: .5, ravel: .35 };
NAV.cw = NAV.w / NAV.cols; NAV.ch = NAV.h / NAV.rows; NAV.total = NAV.cols * NAV.rows;
const WOOL = { hover: { gap: "#35121D", leg: "#6B2F3E", hi: "#7C3B4B" }, on: { gap: "#4A111E", leg: "#8A2F40", hi: "#A04253", foot: [["#F1E4CE", "#FFF8EA"], ["#A5D6DF", "#D3EEF3"]] } };
const cellOf = i => { const r = Math.floor(i / NAV.cols), k = i % NAV.cols; return [r % 2 ? NAV.cols - 1 - k : k, r]; };
const cellXY = i => { const [c, r] = cellOf(i); return [c * NAV.cw, NAV.h - (r + 1) * NAV.ch]; };
function vee(x, y, k = 1) {
  const { cw, ch } = NAV, leg = s => { const a = s * 24 * Math.PI / 180, L = ch * .66, W = cw * .2 * k, cx = x + cw * (.5 - s * .245), cy = y + ch * .5 + (1 - k) * -2.4, dx = Math.sin(a) * L, dy = -Math.cos(a) * L; return [[cx - -dx * s * s, cy + dy], [cx - dx, cy - dy], W, L, a * 180 / Math.PI]; };
  return [1, -1].map(s => { const [p, q, W, L, r] = leg(-s); return `M${f(p[0])} ${f(p[1])}A${f(W)} ${f(L)} ${f(r)} 1 1 ${f(q[0])} ${f(q[1])}A${f(W)} ${f(L)} ${f(r)} 1 1 ${f(p[0])} ${f(p[1])}Z`; });
}
function knitShapes(n, wool, { live = true } = {}) {
  const { cw, ch, w, h, cols, total } = NAV, whole = Math.floor(Math.min(n, total)), part = Math.min(n, total) - whole, out = []; if (n <= 0) return out;
  // 布底：线与线之间的暗缝。整行一块，正在织的那行只铺到最后一针
  const r = Math.floor(whole / cols), k = whole % cols; if (r) out.push([`M0 ${f(h - r * ch)}H${w}V${h}H0Z`, wool.gap, 1]);
  if (k) { const x0 = r % 2 ? w - k * cw : 0; out.push([`M${f(x0)} ${f(h - (r + 1) * ch)}h${f(k * cw)}v${f(ch + .3)}h${f(-k * cw)}Z`, wool.gap, 1]); }
  const body = ["", ""], foot = [["", ""], ["", ""]];
  for (let i = 0; i < whole; i++) { const [c, row] = cellOf(i), [x, y] = cellXY(i), v = vee(x, y); if (row === 0 && wool.foot) { foot[c % 4 < 2 ? 0 : 1][0] += v[0]; foot[c % 4 < 2 ? 0 : 1][1] += v[1]; } else { body[0] += v[0]; body[1] += v[1]; } }
  if (body[0]) out.push([body[1], wool.leg, 1], [body[0], wool.hi, 1]);
  foot.forEach((q, j) => { if (q[0]) out.push([q[0], wool.foot[j][1], 1], [q[1], wool.foot[j][0], 1]); });
  if (live === "ravel" && whole < total) {
    const [x, y] = cellXY(whole), d = cellOf(whole)[1] % 2 ? -1 : 1; let p = `M${f(x + cw / 2)} ${f(y + ch * .6)}`; for (let j = 0; j < 5; j++) p += `q${f(d * 2.4)} ${j % 2 ? 4.4 : -4.4} ${f(d * 4.8)} 0`;
    out.push([p, wool.foot ? "#E88B93" : "#C9707C", .95, 1.5]);
  } else if (live && whole < total) {
    // 正在织的这一针：线圈套上来，后面拖着还没织进去的线，针尖跟着一下一下地挑
    const [x, y] = cellXY(whole), [, row] = cellOf(whole), d = row % 2 ? -1 : 1, bright = wool.foot ? "#E88B93" : "#C9707C", bob = Math.sin(part * Math.PI) * 2.2, cx = x + cw / 2, cy = y + ch * .5;
    out.push([vee(x, y, .55 + .45 * part).join(""), bright, .95]);
    out.push([`M${f(cx)} ${f(cy)}q${f(d * 7)} ${f(5 + bob)} ${f(d * 15)} ${f(1 + bob * .6)}`, bright, .9, 1.5]);
    out.push([`M${f(cx - d * 1.5)} ${f(cy + 2 - bob)}l${f(d * 17)} ${f(-10.5 - bob * .4)}`, "#5C3616", 1, 3.1], [`M${f(cx - d * 1.5)} ${f(cy + 1.7 - bob)}l${f(d * 17)} ${f(-10.5 - bob * .4)}`, "#E2AE62", 1, 1.9]);
  }
  return out;
}
const bindOff = wool => { let d = ""; for (let c = 0; c < NAV.cols; c++) d += `M${f(c * NAV.cw + .9)} .6q${f(NAV.cw / 2 - .9)} -2.2 ${f(NAV.cw - 1.8)} 0`; return [d, wool.hi, .9, 1.3]; };
const shapeSvg = s => s.map(([d, c, o, sw]) => sw ? `<path d="${d}" stroke="${c}" stroke-opacity="${o}" stroke-width="${sw}" stroke-linecap="round" fill="none"/>` : `<path d="${d}" fill="${c}" fill-opacity="${o}"/>`).join("");
const veeAt = (x, y, cw, ch) => { const o = [NAV.cw, NAV.ch]; NAV.cw = cw; NAV.ch = ch; const r = vee(x, y); [NAV.cw, NAV.ch] = o; return r; };
function cloth(w, h, cols, rows, wool, foot = wool.foot) {
  const cw = w / cols, ch = h / rows, hi = {}, lo = {}, add = (o, k, d) => o[k] = (o[k] || "") + d;
  for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) { const v = veeAt(c * cw, r * ch, cw, ch), q = foot && r === rows - 1 ? foot[c % 4 < 2 ? 0 : 1] : [wool.leg, wool.hi]; add(hi, q[1], v[0]); add(lo, q[0], v[1]); }
  return `<path d="M0 0H${f(w)}V${f(h)}H0Z" fill="${wool.gap}"/>` + Object.entries(lo).concat(Object.entries(hi)).map(([c, d]) => `<path d="${d}" fill="${c}"/>`).join("");
}
const ICE = { gap: "#3C6873", leg: "#8FC6D2", hi: "#C6E8EE" }, MUTE = { gap: "#4A2430", leg: "#8A5C66", hi: "#A87A82" };
const cord = (w = 48, wool = ICE) => { const n = Math.round(w / 6); return svg(w, 10, `<g clip-path="url(#cd)"><g transform="translate(${w} 0) rotate(90)">${cloth(10, w, 1, n, wool)}</g></g>`, `<clipPath id="cd"><rect width="${w}" height="10" rx="4"/></clipPath>`); };
// 开关打开后的底：和滑块的绳同一种毛线，横着织 6 列、每列 3 针，KnitSkin 按格子一针针露出来
const switchCloth = (wool = ICE) => svg(34, 20, `<g clip-path="url(#sw)"><g transform="translate(34 0) rotate(90)">${cloth(20, 34, 3, 6, wool)}</g></g>`, `<clipPath id="sw"><rect width="34" height="20" rx="10"/></clipPath>`);
const scrollThumb = (h = 190) => svg(8, h, `<g clip-path="url(#sc)">${cloth(8, h, 1, Math.round(h / 6), MUTE)}</g>`, `<clipPath id="sc"><rect width="8" height="${h}" rx="4"/></clipPath>`);
function miniBall(cx, cy, R, w) {
  let s = `<circle cx="${cx}" cy="${cy}" r="${R}" fill="#4A111E"/>`; const defs = [];
  for (const [axis, lats] of [[[.25, .9, .3], [-1.1, -.82, -.54, -.26, .02, .3, .58, .86, 1.1]], [[.82, -.5, .35], [-.56, -.3, -.04, .22, .48]]]) for (const l of lats) { const pts = ring([cx, cy], R, axis, l); if (!pts) continue; const k = ply(pts, w, { twist: 0 }); s += k.body; defs.push(k.defs); }
  return [s, defs.join("")];
}
const charm = (chart, x, y, c, col, dot) => { const by = {}; chart.forEach((l, r) => [...l].forEach((k, i) => { if (k !== ".") { const q = k === "o" ? dot || col : col; by[q] = (by[q] || "") + `M${f(x + i * c)} ${f(y + r * c)}h${f(c)}v${f(c)}h${f(-c)}Z`; } })); return Object.entries(by).map(([q, d]) => `<path d="${d}" fill="${q}"/>`).join(""); };
const zig = (x0, x1, y, a, p) => { let d = `M${f(x0)} ${f(y)}`; for (let x = x0, i = 0; x < x1 - .01; x += p, i++) d += `l${f(p)} ${i % 2 ? -a : a}`; return d; };
function thumb(big = true) {
  if (!big) {
    const [b, bd] = miniBall(89.5, 51, 4.6, 1.5); let lp = "", cr = ""; for (let i = 0; i < 25; i++) { const d = `M${f(10 + i * 3.1)} 8.6v-3`; if (i % 6 === 3) cr += d; else lp += d; }
    return svg(98, 58, `<g clip-path="url(#ts)"><rect width="98" height="58" fill="#161D26"/><path d="M90 6C95 14 92 30 93.4 47" stroke="#B23A46" stroke-width="1"/>${b}<rect x="9" y="8" width="78" height="45" fill="#3B1620"/><path d="${[21, 25, 29, 33, 37, 41, 45, 49].map(y => zig(9, 87, y, 1.3, 2)).join("")}" stroke="#4C1F2B" stroke-width=".8"/><rect x="9" y="8" width="78" height="9.6" fill="#5A2130"/>${charm(CHART.deer, 31, 8.9, .52, "#F1E4CE")}${charm(CHART.tree, 22, 9.4, .56, "#A5D6DF", "#E9BC62")}${charm(CHART.tree, 41.5, 9.4, .56, "#A5D6DF", "#E9BC62")}<path d="M12.5 12.8h6" stroke="#FBF2E4" stroke-width="1.4"/><path d="M9 18.2H87" stroke="#F1E4CE" stroke-width="1.2" stroke-dasharray="2.2 1"/><rect x="11.5" y="22" width="15" height="6" fill="#8A2F40"/><path d="M11.5 27.6h15" stroke="#F1E4CE" stroke-width="1.1" stroke-dasharray="2 1.4"/><path d="M13.6 24.6h8" stroke="#FBF2E4" stroke-width="1.3"/><path d="M13.6 33h7M13.6 39h9" stroke="#D8B9B0" stroke-opacity=".7" stroke-width="1.3"/><rect x="31" y="23" width="52" height="16" rx="2" fill="#5B2937"/><rect x="32.2" y="24.2" width="49.6" height="13.6" rx="1.4" stroke="#F1E4CE" stroke-opacity=".45" stroke-width=".6" stroke-dasharray="1.8 1.3"/><path d="M33 23.4C38 21 44 22.2 49 21.8S60 20.8 66 22S76 21.6 81 23.4Z" fill="#F2F5F4"/><path d="M36 28.6h30M36 33h20" stroke="#FBF2E4" stroke-opacity=".8" stroke-width="1.3"/><rect x="31" y="42.4" width="22" height="7" rx="1.6" fill="#F1E4CE"/><path d="M33.4 43.8v4.2M50.6 43.8v4.2" stroke="#B27C44" stroke-width="1.5" stroke-linecap="round"/><path d="M38 45.9h8" stroke="#3B1620" stroke-width="1.2"/><path d="M9.8 53.2H87" stroke="#7A3141" stroke-width="2" stroke-dasharray="1.5 .7"/><path d="M5 5.4H91L94.5 5.9L91 6.6H5Z" fill="#D9A566"/><path d="${lp}" stroke="#9A3646" stroke-width="1.5" stroke-linecap="round"/><path d="${cr}" stroke="#F1E4CE" stroke-width="1.5" stroke-linecap="round"/><circle cx="4.6" cy="6" r="2.4" fill="#C8434E"/></g>`, `<clipPath id="ts"><rect width="98" height="58" rx="4"/></clipPath>${bd}`);
  }
  const [b, bd] = miniBall(259, 141, 13, 3); let lp = "", cr = "", bk = ""; for (let i = 0; i < 46; i++) { const x = 25 + i * 5, d = `M${x} 25C${f(x - .6)} 20 ${x} 15.4 ${f(x + 2)} 15.4`; bk += `M${f(x + 3)} 24C${x + 4} 20 ${x + 4} 16 ${x + 2} 15.4`; if (i % 6 === 3) cr += d; else lp += d; }
  let chev = ""; for (let y = 52; y < 148; y += 5) chev += zig(22, 252, y, 1.7, 2.5); let ribs = ""; for (let x = 22; x < 251; x += 4) ribs += `M${f(x + .3)} 149H${f(x + 3.4)}V153.4A1.55 1.8 0 0 1 ${f(x + .3)} 153.4Z`;
  const tab = (y, w) => `<path d="M32 ${y}h${w}" stroke="#D8B9B0" stroke-opacity=".8" stroke-width="2.4" stroke-linecap="round"/><path d="${zig(32, 48, y + 4.4, 1.2, 1.6)}" stroke="#75424E" stroke-width=".8"/>`;
  const end = (x, main) => `<rect x="${x}" y="122" width="2.6" height="9" rx="1.3" fill="#C99258"/><path d="M${x - 1.6} 124.6h4M${x - 1.6} 128.4h4" stroke="${main ? "#A8875F" : "#D9C4AC"}" stroke-width=".8"/>`;
  let snow = ""; for (let i = 0; i < 26; i++) { const x = 80 + noise(i, 61) * 166, y = 52 + noise(i, 62) * 92; snow += `<circle cx="${f(x)}" cy="${f(y)}" r="${f(.6 + noise(i, 63) * .8)}" fill="#FAF6F0" fill-opacity="${f(.3 + noise(i, 64) * .4)}"/>`; }
  return svg(283, 164, `<g clip-path="url(#tb)"><rect width="283" height="164" fill="url(#tg)"/><path d="M256 18.6C268 20 270 42 266 66S262 104 270 126C271 131 272 134 271.4 138" stroke="#36101A" stroke-width="2.8"/><path d="M256 18.6C268 20 270 42 266 66S262 104 270 126C271 131 272 134 271.4 138" stroke="#C24B56" stroke-width="1.8"/>${b}<path d="${ribs}" fill="#7A3141"/><rect x="22" y="22" width="230" height="127" fill="#3B1620"/><path d="${chev}" stroke="#4C1F2B" stroke-width="1.1"/>${snow}<rect x="22" y="22" width="230" height="22" fill="#5A2130"/><rect x="30" y="31" width="20" height="3" rx="1.5" fill="#FBF2E4"/>${charm(CHART.tree, 62, 27.6, 1.14, "#A5D6DF", "#E9BC62")}${charm(CHART.deer, 78, 26.4, 1.12, "#F1E4CE")}${charm(CHART.flake, 99, 27.6, 1.14, "#F1E4CE")}${charm(CHART.deer.map(l => [...l].reverse().join("")), 118, 26.4, 1.12, "#F1E4CE")}${charm(CHART.tree, 139, 27.6, 1.14, "#A5D6DF", "#E9BC62")}<rect x="196" y="29" width="46" height="8" rx="4" fill="#2C0F17"/><circle cx="202" cy="33" r="1.5" fill="#E9BC62"/><path d="M207 33h28" stroke="#E9BC62" stroke-width="1.8" stroke-linecap="round"/><rect x="22" y="43.4" width="230" height="4" fill="#25090F"/><path d="${zig(22, 252, 44.2, 2.4, 2.5)}" stroke="#F1E4CE" stroke-width="1.3" stroke-linejoin="round"/><path d="M69.5 48V149" stroke="#8A5358" stroke-opacity=".6" stroke-width=".8"/><g transform="translate(26 54)">${cloth(40, 12, 10, 3, WOOL.on)}</g><path d="M32 60h18" stroke="#FBF2E4" stroke-width="2.4" stroke-linecap="round"/>${tab(77, 14)}${tab(92, 20)}${tab(107, 16)}
<rect x="80" y="59" width="160" height="50" rx="5" fill="#25090F" transform="translate(0 1.4)"/><rect x="80" y="59" width="160" height="50" rx="5" fill="#5B2937"/><rect x="82.6" y="61.6" width="154.8" height="44.8" rx="3.4" stroke="#F1E4CE" stroke-opacity=".34" stroke-width=".9" stroke-dasharray="3.4 2.4"/><path d="M83 59.8C92 55.6 101 56.8 112 57.4S132 54.4 146 56.2S172 57.6 186 55.4S214 56.6 222 57S234 57.6 237 59.8Q160 62 83 59.8Z" fill="#F2F5F4"/><circle cx="80" cy="72" r="4" fill="#C99258"/><circle cx="80" cy="72" r="3.4" stroke="#EBC592" stroke-width=".6"/><path d="M79 71l2 2m0-2l-2 2" stroke="#FBF2E4" stroke-width=".9"/><path d="M92 72h88" stroke="#E9BC62" stroke-width="2.6" stroke-linecap="round"/><path d="M92 84h110M92 95h74" stroke="#FBF2E4" stroke-opacity=".7" stroke-width="2.4" stroke-linecap="round"/><rect x="218" y="80.6" width="13" height="7" rx="3.5" fill="#A5D6DF"/><circle cx="227.4" cy="84.1" r="3.9" fill="#FBF2E4"/>
<rect x="80" y="119" width="56" height="15" rx="3.4" fill="#F1E4CE"/>${end(83.6, 1)}${end(129.8, 1)}<path d="M94 126.5h28" stroke="#3B1620" stroke-width="2.4" stroke-linecap="round"/><rect x="142" y="119" width="50" height="15" rx="3.4" fill="#6B3441"/>${end(145.6)}${end(185.8)}<path d="M155 126.5h24" stroke="#FBF2E4" stroke-width="2.4" stroke-linecap="round"/>
<path d="${bk}" stroke="#4A1622" stroke-width="1.6"/><path d="M14 16.8H258C264 17 268 18 271 18.8C268 19.6 264 20.4 258 20.6H14Z" fill="url(#tn)"/><path d="${lp}" stroke="#9A3646" stroke-width="2" stroke-linecap="round"/><path d="${cr}" stroke="#F1E4CE" stroke-width="2" stroke-linecap="round"/><circle cx="12" cy="18.7" r="6" fill="url(#tk)"/>${star4(12, 18.7, 4, "#FFF3D4")}</g>`,
    `<clipPath id="tb"><rect width="283" height="164" rx="6"/></clipPath><linearGradient id="tg" x1="0" y1="0" x2="0" y2="1"><stop stop-color="#1E2731"/><stop offset="1" stop-color="#10151C"/></linearGradient><linearGradient id="tn" x1="0" y1="0" x2="0" y2="1"><stop stop-color="#EBC592"/><stop offset=".5" stop-color="#C99258"/><stop offset="1" stop-color="#8A5A2E"/></linearGradient><radialGradient id="tk" cx=".36" cy=".3" r=".8"><stop stop-color="#E2666B"/><stop offset=".55" stop-color="#B23A46"/><stop offset="1" stop-color="#6E1E2B"/></radialGradient>${bd}`);
}
const TILE_WOOL = {
  strong: ICE, mid: { gap: "#33545E", leg: "#5F95A2", hi: "#82B7C3" }, soft: { gap: "#3A3F4A", leg: "#5B6B78", hi: "#748794" },
  dim: { gap: "#3E1C27", leg: "#5E3240", hi: "#6F3F4E" },
  // 治疗的绿色是职能色，不跟皮肤走，只换成毛线的明暗
  heal: { gap: "#234A36", leg: "#4F9F77", hi: "#7CC79F" }, healSoft: { gap: "#1D3A2B", leg: "#37694D", hi: "#4E8566" },
};
function motif() {
  const cw = 4, ch = 3.55, cells = [], put = (chart, cx, cy, col, dot, flip) => chart.forEach((l, r) => [...(flip ? [...l].reverse() : l)].forEach((k, i) => { if (k !== ".") cells.push([cx + i, cy + r, k === "o" ? dot : col]); }));
  put(CHART.flake, 13, 0, "#8A5560", ""); put(CHART.star, 2, 4, "#75424E", ""); put(CHART.star, 30, 4, "#75424E", "");
  put(CHART.tree, 0, 19, "#6B8A92", "#D9AE5B"); put(CHART.deer, 12, 17, "#C2A098", ""); put(CHART.tree, 28, 19, "#6B8A92", "#D9AE5B");
  for (let c = 0; c < 39; c++) { cells.push([c, 33, c % 2 ? "#8A5560" : "#C2A098"]); if (c % 4 === 2) cells.push([c, 35, "#D9AE5B"]); if (c % 4 !== 2) cells.push([c, 36, c % 4 === 0 ? "#8A5560" : "#6A3542"]); }
  return svg(156, 134, stitches(cells, cw, ch));
}
