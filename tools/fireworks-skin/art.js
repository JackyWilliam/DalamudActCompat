// 「零点烟花」的图案，和 Figma「20 元旦皮肤 · 零点烟花」是同一套画法。
// 每个部件返回一段 SVG；会动的部分各自单独成图，插件里再按时间缩放和淡入淡出。
const TAU = Math.PI * 2;
const f = n => +n.toFixed(2);

function svg(w, h, body, defs = "") {
  return `<svg width="${w}" height="${h}" viewBox="0 0 ${w} ${h}" fill="none" xmlns="http://www.w3.org/2000/svg">${defs ? `<defs>${defs}</defs>` : ""}${body}</svg>`;
}

// 固定种子：重新生成时图案不变，改别处也不会跟着变。
function rng(seed) {
  let s = seed;
  return () => {
    s = (s + 0x6D2B79F5) | 0;
    let t = Math.imul(s ^ (s >>> 15), 1 | s);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const stops = list => list.map(([o, c, a = 1]) => `<stop offset="${o}" stop-color="${c}" stop-opacity="${a}"/>`).join("");
const radial = (id, x, y, r, list) => `<radialGradient id="${id}" gradientUnits="userSpaceOnUse" cx="${f(x)}" cy="${f(y)}" r="${f(r)}">${stops(list)}</radialGradient>`;
const linear = (id, x1, y1, x2, y2, list) => `<linearGradient id="${id}" gradientUnits="userSpaceOnUse" x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}">${stops(list)}</linearGradient>`;
const dot = (x, y, r) => `M${f(x - r)} ${f(y)}a${f(r)} ${f(r)} 0 1 0 ${f(2 * r)} 0a${f(r)} ${f(r)} 0 1 0 ${f(-2 * r)} 0`;

function smooth(points) {
  let d = `M${f(points[0][0])} ${f(points[0][1])}`;
  for (let i = 1; i < points.length - 1; i++) {
    const [x, y] = points[i];
    const [nx, ny] = points[i + 1];
    d += `Q${f(x)} ${f(y)} ${f((x + nx) / 2)} ${f((y + ny) / 2)}`;
  }
  const [ex, ey] = points[points.length - 1];
  return d + `L${f(ex)} ${f(ey)}`;
}

const GOLD = ["#D9862F", "#FFC765", "#FFF4D2"];
const ROSE = ["#B93A6B", "#FF86A6", "#FFE6EA"];
const ICE = ["#3A78C9", "#8CCBFF", "#EDF8FF"];

// 七朵烟花。顺序、种子和颜色都和设计稿一致。
const BURSTS = {
  Gold: { R: 132, seed: 4, rays: 190, gravity: .3, colors: GOLD },
  Rose: { R: 78, seed: 9, rays: 120, gravity: .2, colors: ROSE },
  Ice: { R: 104, seed: 15, rays: 150, gravity: .3, colors: ICE },
  Low: { R: 74, seed: 22, rays: 110, gravity: .26, colors: ROSE },
  Small: { R: 46, seed: 41, rays: 70, gravity: .2, colors: ROSE },
  WaterGold: { R: 150, seed: 31, rays: 200, gravity: .22, colors: GOLD },
  WaterIce: { R: 84, seed: 36, rays: 110, gravity: .16, colors: ICE },
};

// 一朵烟花的光丝和火星。中心留空，越到末端越亮；dotScale 给缩略图把光点缩小。
function burst(id, cx, cy, o, dotScale = 1) {
  const { R, gravity: g } = o;
  const [deep, mid, hot] = o.colors;
  const r = rng(o.seed);
  const layers = ["", "", ""];
  let tips = "", halo = "", sparks = "";
  const at = (a, len, k) => [cx + Math.cos(a) * len * k, cy + Math.sin(a) * len * k * .97 + g * R * k * k * (len / R)];
  for (let i = 0; i < o.rays; i++) {
    const a = r() * TAU;
    const len = R * (.5 + Math.pow(r(), .6) * .5);
    const start = .3 + r() * .28;
    const points = [];
    for (let k = start; k <= 1.001; k += (1 - start) / 6) points.push(at(a, len, k));
    layers[i % 3] += smooth(points);
    const [ex, ey] = points[points.length - 1];
    const big = r() < .22;
    tips += dot(ex, ey, (big ? 1.25 + r() * .5 : .5 + r() * .5) * dotScale);
    if (big) halo += dot(ex, ey, (3.4 + r() * 1.6) * dotScale);
    const count = 3 + Math.floor(r() * 5);
    for (let j = 0; j < count; j++) {
      const k = .35 + r() * .75;
      const [x, y] = at(a + (r() - .5) * .05, len, k);
      sparks += dot(x, y + r() * 3, .25 + r() * .45);
    }
  }
  const ink = `url(#${id})`;
  return {
    defs: radial(id, cx, cy + g * R * .3, R * 1.12, [[0, deep, 0], [.34, deep, .12], [.62, deep, .75], [.85, mid], [1, hot]]),
    rays: `<path d="${layers[0]}" stroke="${ink}" stroke-width="1.15" stroke-linecap="round"/>`
      + `<path d="${layers[1]}" stroke="${ink}" stroke-width=".7" stroke-linecap="round" stroke-opacity=".8"/>`
      + `<path d="${layers[2]}" stroke="${ink}" stroke-width=".9" stroke-linecap="round" stroke-dasharray="1.4 2.6"/>`
      + `<path d="${halo}" fill="${mid}" fill-opacity=".28"/><path d="${tips}" fill="${hot}"/>`,
    sparks: `<path d="${sparks}" fill="${mid}" fill-opacity=".75"/>`,
  };
}

// 光丝会垂下来，所以图比圆高。pivot 是烟花中心在图里的位置，插件绕着它缩放。
function burstParts(name, o) {
  const side = Math.ceil(o.R * 1.1 + 6);
  const w = side * 2;
  const h = side + Math.ceil(o.R * (1.07 + 1.21 * o.gravity) + 8);
  const b = burst("g", side, side, o);
  return [
    { name: `${name}Rays`, markup: svg(w, h, b.rays, b.defs), w, h, px: side, py: side },
    { name: `${name}Sparks`, markup: svg(w, h, b.sparks), w, h, px: side, py: side },
  ];
}

// 远处的城：一条贴着水面的矮轮廓和几座细塔。灯火落进水里，拉成一截一截的倒影。
const STRIP = 918, CITY = 34, WATER = 40;
function harbour(seed) {
  const r = rng(seed);
  let city = `M0 ${CITY}`, x = 0;
  const lights = ["", ""], gleams = ["", ""];
  let lightCount = 0, gleamCount = 0;
  const light = (lx, ly, size) => { lights[lightCount++ % 2] += dot(lx, ly, size); };
  while (x < STRIP) {
    const bw = Math.min(7 + r() * 20, STRIP - x);
    const room = 5 + 11 * Math.pow(Math.sin(x / STRIP * Math.PI * 2.3 + .6), 2);
    const h = 2 + r() * room;
    if (r() < .11) {
      const m = x + bw / 2;
      const top = Math.min(CITY - 1, h + 12 + r() * 12);
      city += `V${f(CITY - h)}H${f(m - 1.5)}L${f(m - .9)} ${f(CITY - top + 6)}L${f(m)} ${f(CITY - top)}L${f(m + .9)} ${f(CITY - top + 6)}L${f(m + 1.5)} ${f(CITY - h)}H${f(x + bw)}`;
      light(m, CITY - top + 7, .8);
    } else city += `V${f(CITY - h)}H${f(x + bw)}`;
    for (let i = 0; i < 3; i++) {
      if (r() >= .62) continue;
      const lx = x + r() * bw;
      light(lx, CITY - r() * h * .8 - .6, .45 + r() * .5);
      if (r() >= .6) continue;
      const end = 8 + r() * 30;
      for (let y = 2; y < end; y += 2 + r() * 2.4) {
        const lw = .8 + r() * 3.4;
        gleams[gleamCount++ % 2] += `M${f(lx - lw / 2 + (r() - .5) * 1.6)} ${f(y)}h${f(lw)}`;
      }
    }
    x += bw;
  }
  return { city: city + `V${CITY}Z`, lights, gleams };
}

// 烟花在水里的倒影：中间密、两边疏的短横线。
function reflection(w, spread, count, seed, color, opacity) {
  const r = rng(seed);
  let d = "";
  for (let i = 0; i < count; i++) {
    const y = 2 + Math.pow(r(), 1.2) * 36;
    const len = 3 + r() * 20;
    d += `M${f(w / 2 + (r() + r() + r() - 1.5) * spread - len / 2)} ${f(y)}h${f(len)}`;
  }
  return svg(w, WATER, `<path d="${d}" stroke="${color}" stroke-opacity="${opacity}" stroke-linecap="round"/>`);
}

// 标题下的一排光点，和一条从金到粉到蓝的细线。
function band() {
  const r = rng(6);
  let d = "";
  for (let x = 4; x < STRIP; x += 5 + r() * 5) d += dot(x, 3 + (r() - .5) * 1.4, .5 + r() * .9);
  const colors = linear("b", 0, 0, STRIP, 0, [[0, "#FFC765", .2], [.2, "#FFE9B8"], [.5, "#FFC765", .3], [.72, "#FFB3C4"], [1, "#8CCBFF", .3]]);
  return svg(STRIP, 6, `<path d="M0 3H${STRIP}" stroke="url(#b)" stroke-width=".7"/><path d="${d}" fill="url(#b)"/>`, colors);
}

// 侧栏当前标签下的流光：尾巴、火星分开，好让火星自己闪。
const tail = () => svg(112, 10, `<path d="M0 5L112 4V6Z" fill="url(#n)"/>`, linear("n", 0, 0, 112, 0, [[0, "#FFC765", 0], [.7, "#FFC765"], [1, "#FFF4D2"]]));
function tailSparks() {
  const r = rng(3);
  let d = "";
  for (let i = 0; i < 16; i++) {
    const k = r();
    d += dot(20 + k * 84, 5 + (r() - .5) * 5 * (1 - k) - .5, .3 + r() * .7);
  }
  return svg(112, 10, `<path d="${d}" fill="#FFD98F"/>`);
}

const cardMark = () => svg(18, 18, `<circle cx="9" cy="9" r="9" fill="url(#m)"/><path d="M9 1.5Q9.7 8.3 16.5 9Q9.7 9.7 9 16.5Q8.3 9.7 1.5 9Q8.3 8.3 9 1.5Z" fill="#FFF1CC"/>`,
  radial("m", 9, 9, 9, [[0, "#FFC765", .55], [1, "#FFC765", 0]]));
const rocket = () => svg(4, 76, `<path d="M.9 2.4Q2 0 3.1 2.4L2 76Z" fill="url(#r)"/>`, linear("r", 0, 0, 0, 76, [[0, "#FFF4D2"], [.2, "#FFC765", .8], [1, "#D9862F", 0]]));

// 下面几个是白色的，插件里按需要染色。
const softDot = () => svg(8, 8, `<circle cx="4" cy="4" r="4" fill="url(#d)"/>`, radial("d", 4, 4, 4, [[0, "#fff"], [.55, "#fff"], [1, "#fff", 0]]));
const glow = () => svg(64, 64, `<circle cx="32" cy="32" r="32" fill="url(#w)"/>`, radial("w", 32, 32, 32, [[0, "#fff"], [.25, "#fff", .62], [.55, "#fff", .22], [.8, "#fff", .05], [1, "#fff", 0]]));
const halo = () => svg(128, 128, `<circle cx="64" cy="64" r="64" fill="url(#h)"/>`, radial("h", 64, 64, 64, [[0, "#fff"], [.35, "#fff", .5], [.7, "#fff", .13], [1, "#fff", 0]]));
const sheen = () => svg(44, 8, `<rect width="44" height="8" fill="url(#s)"/>`, linear("s", 0, 0, 44, 0, [[0, "#fff", 0], [.5, "#fff"], [1, "#fff", 0]]));
// 九宫格光晕：四周 20px 是渐隐的边，中间拉伸，任何宽度的按钮都能用。
const GLOW_EDGE = 20;
const glowBox = () => svg(64, 64, `<g filter="url(#x)"><rect x="20" y="20" width="24" height="24" rx="6" fill="#fff"/></g>`, `<filter id="x" x="-1" y="-1" width="3" height="3"><feGaussianBlur stdDeviation="6"/></filter>`);

// 缩略图：窗口缩小版。小号的线更少更粗，免得糊成一团。
function thumb(W, H, big) {
  const k = W / 283;
  const X = n => f(n * k);
  const rays = n => big ? n : Math.max(8, Math.round(n * .3));
  const size = big ? .5 : .36;
  const one = (id, x, y, R, seed, n, gravity, colors) => {
    const b = burst(id, x * k, y * k, { R: R * k, seed, rays: rays(n), gravity, colors }, size);
    const deep = colors[0], mid = colors[1];
    return {
      defs: b.defs + radial(id + "h", x * k, (y + gravity * R * .35) * k, R * 1.5 * k, [[0, mid, .3], [.35, deep, .15], [1, deep, 0]]),
      body: `<circle cx="${X(x)}" cy="${X(y + gravity * R * .35)}" r="${X(R * 1.5)}" fill="url(#${id}h)"/>${b.rays}${b.sparks}`,
    };
  };
  const bursts = [one("a", 96, 27, 40, 4, 84, .26, GOLD), one("b", 196, 24, 24, 9, 56, .2, ROSE), one("c", 262, 74, 30, 15, 60, .26, ICE), one("d", 206, 126, 40, 31, 76, .2, GOLD)];
  const bar = (x, y, w, h, c, o = 1) => `<rect x="${X(x)}" y="${X(y)}" width="${X(w)}" height="${f(Math.max(1, h * k))}" rx="${f(h * k / 2)}" fill="${c}" fill-opacity="${o}"/>`;
  const line = big ? 1 : .7;
  const r = rng(5);
  let city = `M${X(22)} ${X(138)}`;
  for (let x = 22; x < 261;) {
    const bw = Math.min(5 + r() * 9, 261 - x);
    city += `V${X(137 - r() * 5)}H${X(x + bw)}`;
    x += bw;
  }
  let gleam = "";
  for (let i = 0; i < (big ? 46 : 14); i++) gleam += `M${X(130 + (r() + r()) * 62)} ${X(140 + r() * 9)}h${X(2 + r() * 7)}`;
  const defs = linear("s", 0, 27 * k, 0, 138 * k, [[0, "#0D1326"], [.7, "#141B3A"], [1, "#4B3560"]]) + bursts.map(b => b.defs).join("")
    + `<clipPath id="w"><rect x="${X(22)}" y="${X(27)}" width="${X(239)}" height="${X(123)}" rx="${X(4)}"/></clipPath>`
    + `<clipPath id="o"><rect width="${W}" height="${H}" rx="${f(big ? 6 : 4)}"/></clipPath>`;
  return svg(W, H, `<g clip-path="url(#o)"><rect width="${W}" height="${H}" fill="#0A0E1B"/>${bursts[0].body}${bursts[1].body}${bursts[2].body}`
    + `<g clip-path="url(#w)"><rect x="${X(22)}" y="${X(27)}" width="${X(239)}" height="${X(123)}" fill="url(#s)"/>${bursts[3].body}`
    + `<rect x="${X(22)}" y="${X(138)}" width="${X(239)}" height="${X(12)}" fill="#11152C"/><path d="${gleam}" stroke="#FFC765" stroke-opacity=".6" stroke-width="${big ? .9 : .7}"/><path d="${city}V${X(138)}Z" fill="#090D1C"/>`
    + `<rect x="${X(22)}" y="${X(27)}" width="${X(239)}" height="${X(16)}" fill="#1D2145"/><g opacity=".55">${bursts[0].body}${bursts[1].body}</g></g>`
    + `<path d="M${X(22)} ${X(43)}H${X(261)}" stroke="#FFC765" stroke-opacity=".7" stroke-width="${line}"/><rect x="${X(22)}" y="${X(27)}" width="${X(239)}" height="${X(123)}" rx="${X(4)}" stroke="#36426C" stroke-width="${line}"/>`
    + `${bar(40, 33, 30, 4, "#F4F1E8", .9)}<circle cx="${X(32)}" cy="${X(35)}" r="${X(3)}" fill="#8CCBFF"/>${bar(28, 51, 46, 14, "#232D50")}${bar(34, 56, 28, 4, "#F4F1E8")}${bar(34, 72, 26, 4, "#A8B0CA", .8)}${bar(34, 86, 26, 4, "#A8B0CA", .8)}`
    + `<path d="M${X(80)} ${X(43)}V${X(150)}" stroke="#36426C" stroke-width="${line}"/><rect x="${X(92)}" y="${X(52)}" width="${X(157)}" height="${X(44)}" rx="${X(4)}" fill="#161E38" stroke="#36426C" stroke-width="${line}"/>`
    + `${bar(102, 61, 104, 4, "#F2C879")}${bar(102, 72, 74, 4, "#A8B0CA", .8)}${bar(102, 83, 74, 4, "#A8B0CA", .8)}<rect x="${X(92)}" y="${X(104)}" width="${X(56)}" height="${X(15)}" rx="${X(4)}" fill="#F0C06A"/>${bar(104, 109.5, 32, 4, "#1E1608", .85)}</g>`, defs);
}
