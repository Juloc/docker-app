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

// values: one array per series (bottom first), one number per point; top: the highest value of the scale; visible: a series that is not hidden.
// Returns the path of every visible series (null for a hidden one), stacked from 0 in the order of the series.
export function stackPaths(values, top, visible) {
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
    return layerPath(upper, lower);
  });
}
