// The bar a program in a frame names (base.desk.bar, DeskOpenFilter.js cleanTools), drawn in the title bar of its window (decision 971): the machine's mark, name and arrow first, then the tools with picture and word, the numbers
// at the right. Text by property, pictures only from the server's template, classes only from fixed lists (SEC-05). A new message changes only what is different (decision 1047): a key is made once per id, so the keyboard's place,
// an open menu and the order stay. It stays one line. A bar with 'tray', 'meter' or 'give' shortens in the order of ladder(); an older one gives its numbers first, then all words together, last the name is cut.
import { serverMark, colourOf } from './ServerMark.js';

const el = (tag, cls) => { const n = document.createElement(tag); if (cls) n.className = cls; return n; };
const pic = (name) => document.getElementById('d-tooltpl')?.content.querySelector(`[data-ic="${name}"] svg`)?.cloneNode(true);
const sizes = new ResizeObserver((list) => { for (const e of list) fitTools(e.target); });
const SLACK = 12;      // a step is only taken back with this much room to spare: a number that changes does not make the bar flicker at the border

const setClass = (n, v) => { if (n.className !== v) n.className = v; };
const setText = (n, v) => { if (n.textContent !== v) n.textContent = v; };
const setAttr = (n, k, v) => { if (v === null) { if (n.hasAttribute(k)) n.removeAttribute(k); } else if (n.getAttribute(k) !== String(v)) n.setAttribute(k, v); };
const part = (p, sel, make) => p.querySelector(':scope > ' + sel) ?? make();
// the children of <parent> are exactly <wanted>, in that order; one that stands right is not touched (it keeps the focus)
function arrange(parent, wanted) {
  for (const c of [...parent.children]) if (!wanted.includes(c)) c.remove();
  wanted.forEach((n, i) => { if (parent.children[i] !== n) parent.insertBefore(n, parent.children[i] ?? null); });
}

const marks = new WeakMap();
function mark(b, t, desk) {
  const of = { key: t.id, name: t.text, colour: t.mark.colour, label: t.mark.label, sign: t.mark.kind === 'terminal' ? 'terminal' : 'monitor' };
  const sig = JSON.stringify(of), had = b.querySelector(':scope > .mk');
  if (had && marks.get(had)?.sig === sig) return had;
  const made = serverMark(of, desk);
  if (!had) { marks.set(made, { sig, sign: of.sign }); return made; }
  had.className = made.className;
  had.dataset.l = made.dataset.l;
  if (marks.get(had)?.sign !== of.sign) had.replaceChildren(...made.childNodes);
  marks.set(had, { sig, sign: of.sign });
  return had;
}

// the inline meter of the kit (Meter.cs, Meter.js): made once, then only data-value and data-text change. Its colour follows data-warn and data-danger, unless the program says a tone
function meter(b, t) {
  const m = part(b, 'b-meter', () => {
    const n = el('b-meter', 'meter-row meter-inline');
    n.setAttribute('aria-hidden', 'true');      // the key says it in its name
    const bar = el('span', 'meter');
    bar.append(el('i', 'mfill'));
    n.append(el('span', 'meter-text'), el('span', 'meter-pct'), bar);
    return n;
  });
  setAttr(m, 'data-warn', t.tone ? null : 75);
  setAttr(m, 'data-danger', t.tone ? null : 90);
  if (t.tone) { m.classList.toggle('warn', t.tone === 'warn'); m.classList.toggle('danger', t.tone === 'bad'); m.dataset.said = '1'; }
  else if (m.dataset.said) { delete m.dataset.said; m.classList.remove('warn', 'danger'); m.removeAttribute('data-value'); }      // the value is written anew below, so the limits colour it again
  setAttr(m, 'data-text', t.text);
  setAttr(m, 'data-value', t.meter);
  return m;
}

function paint(b, t, desk) {
  const metered = t.meter !== undefined, sign = t.icon && t.text && !metered && (t.tray || (!t.go && !t.end && !t.pill));      // a word that may go, its picture stays
  const gone = b.classList.contains('d-gone');
  setClass(b, 'd-wtool' + (t.pill ? ' d-wses' : t.text || metered ? ' d-wtext' : '') + (t.end ? ' d-wend' : '') + (t.go ? ' d-wgo' : '') + (t.on ? ' d-won' : '') + (t.tone ? ' d-w-' + t.tone : '')      // names of the desk's own: a plain 'pill' is the floating pill of the actions (Dock.css) and brings its rules
    + (t.tray ? ' capsule-item' : '') + (metered ? ' d-wmeter' : '') + (sign ? ' d-wsign' : '') + (t.colour !== undefined ? ' d-wcol cat-' + t.colour : '') + (gone ? ' d-gone' : ''));
  setAttr(b, 'title', t.label);
  setAttr(b, 'aria-label', t.label);
  setAttr(b, 'aria-expanded', t.tray || t.open ? String(!!t.open) : null);
  const inside = [];
  if (t.mark) inside.push(mark(b, t, desk));
  if (t.dot && t.dot !== 'rec') { const d = part(b, '.d-wdot', () => el('span')); setClass(d, 'd-wdot d-wdot-' + t.dot); inside.push(d); }
  if (t.icon) {
    const holder = part(b, '.d-wic', () => el('span', 'd-wic'));
    if (holder.dataset.ic !== t.icon) { const svg = pic(t.icon); holder.replaceChildren(...(svg ? [svg] : [])); holder.dataset.ic = t.icon; }
    const svg = holder.querySelector(':scope > svg');
    if (svg) {
      arrange(holder, t.dot === 'rec' ? [svg, part(holder, '.d-wdot', () => el('span', 'd-wdot d-wdot-rec'))] : [svg]);
      inside.push(holder);
    }
  }
  if (metered) inside.push(meter(b, t));
  else if (t.text) { const w = part(b, '.d-wword', () => el(t.pill ? 'b' : 'span', 'd-wword')); setText(w, t.text); inside.push(w); }
  if (t.count !== undefined) { const c = part(b, '.d-wcount', () => el('b', 'd-wcount')); setText(c, String(t.count)); inside.push(c); }
  if (t.chevron) inside.push(part(b, '.d-wdown', () => { const n = el('span', 'd-wdown'); const svg = pic('down'); if (svg) n.append(svg); return n; }));
  if (t.part !== undefined) { const p = part(b, '.d-wpart', () => { const n = el('progress', 'd-wpart'); n.max = 100; return n; }); if (p.value !== t.part) p.value = t.part; inside.push(p); }
  arrange(b, inside);
}

// a set-in bar that had to swipe: the arrows go from key to key and bring the hidden one into view, and a mouse wheel moves it (a finger swipes it, the Tab key scrolls it by itself)
function arrows(e) {
  if ((e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') || e.altKey || e.ctrlKey || e.metaKey || !e.target.classList?.contains('capsule-item')) return;
  const keys = [...e.target.parentElement.querySelectorAll(':scope > .capsule-item:not(.d-gone)')];
  const next = keys[keys.indexOf(e.target) + (e.key === 'ArrowRight' ? 1 : -1)];
  e.preventDefault();
  e.stopPropagation();
  next?.focus();
  next?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
}
function wheel(e) {
  const row = e.target.closest?.('.capsule.swipe');
  if (!row || Math.abs(e.deltaY) <= Math.abs(e.deltaX)) return;
  e.preventDefault();
  row.scrollLeft += e.deltaY;
}

const told = new WeakMap();      // box -> what fitting needs: the tools of the last message by their key
/** draws <tools> in the title bar of <win>; none: the plain title again. <press>: a press on a tool */
export function programBar(win, tools, desk, press) {
  const bar = win.querySelector(':scope > .d-wbar');
  if (!bar) return;
  const title = bar.querySelector(':scope > b'), grow = bar.querySelector(':scope > .d-grow');
  let box = bar.querySelector(':scope > .d-wtools[data-program]');
  const of = tools.find((t) => t.mark), mc = of ? 'cat-' + colourOf(of.id, of.mark.colour) : '';      // the line under the bar is the machine's colour
  for (const c of [...bar.classList]) if (/^cat-\d$/.test(c) && c !== mc) bar.classList.remove(c);
  bar.classList.toggle('d-wmc', !!of);
  if (mc) bar.classList.add(mc);
  if (!tools.length) {
    if (box) { sizes.unobserve(box); box.remove(); }
    bar.classList.remove('d-wfit');
    title?.classList.remove('sr-only');
    grow?.removeAttribute('hidden');
    return;
  }
  if (!box) {
    box = el('span', 'd-wtools');
    box.dataset.program = '';
    box.setAttribute('role', 'toolbar');
    (grow ?? bar.querySelector(':scope > .d-wctl'))?.before(box);
    box.addEventListener('click', press);
    box.addEventListener('keydown', arrows);
    box.addEventListener('wheel', wheel, { passive: false });
    sizes.observe(box);
  }
  setAttr(box, 'aria-label', title?.textContent ?? '');
  grow?.setAttribute('hidden', '');
  const named = tools.some((t) => t.mark || t.pill);      // no mark and no name of its own: the window's title stays beside the tools
  if (named) title?.classList.add('sr-only');
  const ladder = tools.some((t) => t.tray || t.meter !== undefined || t.give !== undefined);
  bar.classList.toggle('d-wfit', ladder);

  const pills = tools.filter((t) => t.pill), rest = tools.filter((t) => !t.pill && !t.end), end = tools.filter((t) => !t.pill && t.end);
  // beside the window's title all tools stand at the right; a program that names no numbers for the end keeps the older order, its tools at the right too
  const order = !named ? [null, ...rest, ...end] : end.length || of ? [...pills, ...rest, null, ...end] : [...pills, null, ...rest];

  const keys = new Map([...box.querySelectorAll('button.d-wtool')].map((b) => [b.dataset.tool, b]));
  const groups = [...box.querySelectorAll(':scope > .capsule')];
  const focused = box.contains(document.activeElement) ? document.activeElement : null;
  const held = focused?.dataset.tool;      // the bar is told again while a transfer runs: the key in hand keeps the focus
  const top = [], runs = [], byKey = new Map();
  for (const t of order) {
    if (!t) { top.push(part(box, '.d-grow', () => el('span', 'd-grow'))); continue; }
    let b = keys.get(t.id);
    if (!b) { b = el('button'); b.type = 'button'; b.dataset.tool = t.id; }
    paint(b, t, desk);
    byKey.set(b, t);
    if (!t.tray) { top.push(b); continue; }
    let run = runs.at(-1);
    if (!run || run.tray !== t.tray || top.at(-1) !== run.node) {
      let node = groups.find((g) => g.dataset.tray === t.tray && !runs.some((r) => r.node === g));
      if (!node) { node = el('span', 'capsule'); node.dataset.tray = t.tray; node.setAttribute('role', 'group'); }
      run = { tray: t.tray, node, buttons: [] };
      runs.push(run);
      top.push(node);
    }
    run.buttons.push(b);
  }
  for (const r of runs) arrange(r.node, [...r.buttons, ...r.node.querySelectorAll(':scope > b-swipe')]);
  arrange(box, top);
  if (held && document.activeElement !== focused) [...byKey.keys()].find((b) => b.dataset.tool === held)?.focus();
  const state = told.get(box);
  told.set(box, { byKey, ladder, named, title, level: ladder && state ? state.level : 0, under: ladder && state ? state.under : false });
  fitTools(box);
}

/** one line whatever the width */
export function fitTools(box) {
  const state = told.get(box), bar = box.parentElement;
  if (!state || !bar || !box.getClientRects().length) return;      // a window that is not shown keeps what it had
  if (state.ladder) { ladder(box, state, bar); return; }
  box.classList.remove('d-few', 'd-fewer', 'd-under', 'd-nowords', 'd-nobars');
  box.classList.remove('d-scroll');
  for (const n of box.querySelectorAll('.d-gone, .swipe')) n.classList.remove('d-gone', 'swipe');
  bar.classList.remove('d-noname');
  if (!state.named) state.title?.classList.remove('sr-only');
  box.classList.add('d-measure');      // the name keeps its width while we look, else it would be cut before a word goes
  bar.classList.add('d-measure');
  const over = () => box.scrollWidth > box.clientWidth + 1;
  if (over()) box.classList.add('d-few');
  if (over()) { box.classList.replace('d-few', 'd-fewer'); if (over()) box.classList.add('d-few'); }      // without the words there may be room for the numbers again
  box.classList.remove('d-measure');
  bar.classList.remove('d-measure');
}

// The one order of a bar with tray, meter or give (decision 1047, agreed with the program): the meters' bars go under their numbers, then the tools with give 1, give 2 ... leave, then all words of the set-in bar at once (the
// pictures stay), then the bars of the meters, then the name, whole or gone (the mark stays), last every value at the end that is left. A set-in bar that still does not fit swipes inside its shape (the kit's Swipe.js, a soft
// edge where more follows): no menu is ever cut without a way to it. With more room the same way back.
function ladder(box, state, bar) {
  const all = [...state.byKey];
  const gives = [...new Set(all.map(([, t]) => t.give).filter((g) => g !== undefined))].sort((a, b) => a - b);
  const meters = all.some(([, t]) => t.meter !== undefined);
  const named = !state.named ? !!state.title : all.some(([, t]) => t.mark && t.pill && t.text);
  const value = (t) => t.end && !t.tray && !t.go && (t.meter !== undefined || !!t.text);
  const steps = [...(meters ? ['under'] : []), ...gives, ...(all.some(([b]) => b.classList.contains('d-wsign')) ? ['words'] : []), ...(meters ? ['bars'] : []), ...(named ? ['name'] : []), ...(all.some(([, t]) => value(t)) ? ['values'] : [])];
  const rows = [...box.querySelectorAll(':scope > .capsule')], at = rows.map((r) => r.scrollLeft);      // where a swiped bar stood: it is set back after the measuring
  box.classList.remove('d-few', 'd-fewer');
  const apply = (on) => {
    box.classList.remove('d-scroll');
    for (const r of rows) r.classList.remove('swipe');
    for (const [b, t] of all) b.classList.toggle('d-gone', (t.give !== undefined && on.has(t.give)) || (on.has('values') && value(t)));
    for (const r of rows) r.classList.toggle('d-gone', !r.querySelector(':scope > .capsule-item:not(.d-gone)'));
    box.classList.toggle('d-under', on.has('under'));
    box.classList.toggle('d-nowords', on.has('words'));
    box.classList.toggle('d-nobars', on.has('bars'));
    bar.classList.toggle('d-noname', on.has('name'));
    if (!state.named) state.title?.classList.toggle('sr-only', on.has('name'));
  };
  const space = box.querySelector(':scope > .d-grow');
  const fits = (slack) => box.scrollWidth <= box.clientWidth + 1 && (!slack || (space?.offsetWidth ?? 0) >= slack);
  const need = (slack) => { let n = 0; for (; n < steps.length; n++) { apply(new Set(steps.slice(0, n))); if (fits(slack)) break; } return n; };
  const had = state.level;
  let level = need(0);
  if (level < had) level = Math.min(had, need(SLACK));
  const on = new Set(steps.slice(0, level));
  // what left may have made room for the bars beside their numbers again
  let under = on.has('under');
  if (under && level > 2) {
    const beside = new Set(on);
    beside.delete('under');
    apply(beside);
    if (fits(had && state.under ? SLACK : 0)) { on.delete('under'); under = false; }
  }
  apply(on);
  if (!fits(0)) {
    box.classList.add('d-scroll');
    rows.forEach((r, i) => {
      r.classList.add('swipe');
      if (!r.querySelector(':scope > b-swipe')) r.append(el('b-swipe'));
      r.scrollLeft = at[i];
    });
  }
  state.level = level;
  state.under = under;
}
