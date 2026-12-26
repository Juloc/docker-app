// The stacking of a stacked area chart, drawn again in the browser when a layer is hidden or shown (decision 534): the same geometry as ChartMath.LayerPath on the server
// (monotone cubic curve through the tops, straight to the end of the bottom, back along it), under the same scale (top) the server drew, so the layers that stay sit on 0 with no gap.
// A pure function: no page, no DOM (tested in node).

// two decimals at most, halves to the even digit as C# Math.Round does, so the script writes the very numbers the server wrote
const num = (v) => {
  const x = v * 100, f = Math.floor(x), d = x - f;
  const r = (d < 0.5 ? f : d > 0.5 ? f + 1 : f % 2 === 0 ? f : f + 1) / 100;
  return String(r === 0 ? 0 : r);
};

// the smooth curve through points (x ascending) as cubic segments [c1x, c1y, c2x, c2y, x, y]: monotone, Fritsch-Carlson (as Curve of ChartMath)
export function curve(pts) {
  const n = pts.length;
  if (n < 2) return [];
  const dx = [], slope = [], m = new Array(n).fill(0);
  for (let i = 0; i < n - 1; i++) { dx[i] = pts[i + 1][0] - pts[i][0]; slope[i] = (pts[i + 1][1] - pts[i][1]) / dx[i]; }
  m[0] = slope[0];
  m[n - 1] = slope[n - 2];
  for (let i = 1; i < n - 1; i++) m[i] = slope[i - 1] * slope[i] <= 0 ? 0 : (slope[i - 1] + slope[i]) / 2;
  for (let i = 0; i < n - 1; i++) {
    if (slope[i] === 0) { m[i] = 0; m[i + 1] = 0; continue; }
    const a = m[i] / slope[i], b = m[i + 1] / slope[i], s = a * a + b * b;
    if (s > 9) { const k = 3 / Math.sqrt(s); m[i] = k * a * slope[i]; m[i + 1] = k * b * slope[i]; }
  }
  return dx.map((d, i) => [pts[i][0] + d / 3, pts[i][1] + m[i] * d / 3, pts[i + 1][0] - d / 3, pts[i + 1][1] - m[i + 1] * d / 3, pts[i + 1][0], pts[i + 1][1]]);
}

// the closed path of one layer: along its top, back along its bottom
export function layerPath(top, bottom) {
  let d = 'M' + num(top[0][0]) + ' ' + num(top[0][1]);
  for (const s of curve(top)) d += 'C' + s.map(num).join(' ');
  const last = bottom[bottom.length - 1];
  d += 'L' + num(last[0]) + ' ' + num(last[1]);
  const back = curve(bottom);
  for (let i = back.length - 1; i >= 0; i--) {
    const s = back[i], from = bottom[i];
    d += 'C' + [s[2], s[3], s[0], s[1], from[0], from[1]].map(num).join(' ');
  }
  return d + 'Z';
}

// one half of a cubic cut at t (de Casteljau), as ChartMath.Cut
const mid = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t];
const cut = (p, t, keepRight) => {
  const q0 = mid(p[0], p[1], t), q1 = mid(p[1], p[2], t), q2 = mid(p[2], p[3], t), r0 = mid(q0, q1, t), r1 = mid(q1, q2, t), s = mid(r0, r1, t);
  return keepRight ? [s, r1, q2, p[3]] : [p[0], q0, r0, s];
};

// a plate of an area chart: the top curve with a rounded shoulder at both ends, down to the floor (100) with rounded corners (ChartMath.PlatePath)
export function platePath(top, ry) {
  const rx = 2.5, low = 1.2, first = top[0], last = top[top.length - 1];
  let from = top[0];
  const segs = curve(top).map((c) => { const g = [from, [c[0], c[1]], [c[2], c[3]], [c[4], c[5]]]; from = [c[4], c[5]]; return g; });
  segs[0] = cut(segs[0], Math.min(0.5, rx / (segs[0][3][0] - segs[0][0][0])), true);
  const end = segs.length - 1;
  segs[end] = cut(segs[end], 1 - Math.min(0.5, rx / (segs[end][3][0] - segs[end][0][0])), false);
  const down = Math.max(0, Math.min(ry, 100 - first[1])), downEnd = Math.max(0, Math.min(ry, 100 - last[1]));
  const round = Math.max(0, Math.min(ry / 2, 100 - first[1] - down)), roundEnd = Math.max(0, Math.min(ry / 2, 100 - last[1] - downEnd));
  let d = 'M' + num(first[0]) + ' ' + num(first[1] + down) + 'Q' + [first[0], first[1], segs[0][0][0], segs[0][0][1]].map(num).join(' ');
  for (const g of segs) d += 'C' + [...g[1], ...g[2], ...g[3]].map(num).join(' ');
  d += 'Q' + [last[0], last[1], last[0], last[1] + downEnd].map(num).join(' ');
  d += 'L' + num(last[0]) + ' ' + num(100 - roundEnd) + 'Q' + num(last[0]) + ' 100 ' + num(last[0] - low) + ' 100';
  return d + 'L' + num(first[0] + low) + ' 100Q' + num(first[0]) + ' 100 ' + num(first[0]) + ' ' + num(100 - round) + 'Z';
}

// values: one array per series (bottom first), one number per point; top: the highest value of the scale; visible: a series that is not hidden.
// Returns the path of every visible series (null for a hidden one), stacked from 0 in the order of the series.
// With ry (the plates of an area) every path goes down to the floor, with rounded shoulders.
export function stackPaths(values, top, visible, ry = null) {
  const n = values[0]?.length ?? 0;
  if (!n) return values.map(() => null);
  const baseline = new Array(n).fill(0);
  return values.map((series, s) => {
    if (!visible(s)) return null;
    const lower = [], upper = [];
    for (let i = 0; i < n; i++) {
      const low = baseline[i];
      baseline[i] += series[i];
      const x = n === 1 ? 0 : i / (n - 1) * 100, y0 = 100 - low / top * 100, y1 = 100 - baseline[i] / top * 100;
      if (n === 1) { lower.push([0, y0], [100, y0]); upper.push([0, y1], [100, y1]); }
      else { lower.push([x, y0]); upper.push([x, y1]); }
    }
    return ry === null ? layerPath(upper, lower) : platePath(upper, ry);
  });
}
