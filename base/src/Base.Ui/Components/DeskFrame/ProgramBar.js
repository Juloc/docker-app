// The bar a program in a frame names (base.desk.bar, DeskOpenFilter.js cleanTools), drawn in the title bar of its window (decision 971): the machine's mark, name and arrow first, then the tools with picture and word, the numbers
// at the right. Text by property, pictures only from the server's template (SEC-05). It stays one line: first the numbers go, then all words together, last the name is cut.
import { serverMark, colourOf } from './ServerMark.js';

const el = (tag, cls, text) => { const n = document.createElement(tag); n.className = cls; if (text !== undefined) n.textContent = text; return n; };
const pic = (name) => document.getElementById('d-tooltpl')?.content.querySelector(`[data-ic="${name}"] svg`)?.cloneNode(true);
const sizes = new ResizeObserver((list) => { for (const e of list) fitTools(e.target); });

function tool(t, desk) {
  const b = el('button', 'd-wtool' + (t.pill ? ' d-wses' : t.text ? ' d-wtext' : '') + (t.end ? ' d-wend' : '') + (t.go ? ' d-wgo' : '') + (t.on ? ' d-won' : '') + (t.tone ? ' d-w-' + t.tone : ''));      // names of the desk's own: a plain 'pill' is the floating pill of the actions (Dock.css) and brings its rules
  b.type = 'button';
  b.dataset.tool = t.id;
  b.title = t.label;
  b.setAttribute('aria-label', t.label);
  if (t.mark) b.append(serverMark({ key: t.id, name: t.text, colour: t.mark.colour, label: t.mark.label, sign: t.mark.kind === 'terminal' ? 'terminal' : 'monitor' }, desk));
  if (t.dot && t.dot !== 'rec') b.append(el('span', 'd-wdot d-wdot-' + t.dot));
  const icon = t.icon && pic(t.icon);
  if (icon) { const holder = el('span', 'd-wic'); holder.append(icon); if (t.dot === 'rec') holder.append(el('span', 'd-wdot d-wdot-rec')); b.append(holder); }
  if (t.text) b.append(el(t.pill ? 'b' : 'span', 'd-wword', t.text));
  if (t.count !== undefined) b.append(el('b', 'd-wcount', String(t.count)));
  if (t.chevron) { const down = el('span', 'd-wdown'); const svg = pic('down'); if (svg) down.append(svg); b.append(down); }
  if (t.part !== undefined) { const p = el('progress', 'd-wpart'); p.max = 100; p.value = t.part; b.append(p); }
  return b;
}

/** draws <tools> in the title bar of <win>; none: the plain title again. <press>: a press on a tool */
export function programBar(win, tools, desk, press) {
  const bar = win.querySelector(':scope > .d-wbar');
  if (!bar) return;
  const title = bar.querySelector(':scope > b'), grow = bar.querySelector(':scope > .d-grow');
  let box = bar.querySelector(':scope > .d-wtools[data-program]');
  for (const c of [...bar.classList]) if (c === 'd-wmc' || /^cat-\d$/.test(c)) bar.classList.remove(c);
  if (!tools.length) { if (box) { sizes.unobserve(box); box.remove(); } title?.classList.remove('sr-only'); grow?.removeAttribute('hidden'); return; }
  if (!box) {
    box = el('span', 'd-wtools');
    box.dataset.program = '';
    box.setAttribute('role', 'toolbar');
    box.setAttribute('aria-label', title?.textContent ?? '');
    (grow ?? bar.querySelector(':scope > .d-wctl'))?.before(box);
    box.addEventListener('click', press);
    sizes.observe(box);
  }
  title?.classList.add('sr-only');
  grow?.setAttribute('hidden', '');
  const mark = tools.find((t) => t.mark);
  if (mark) bar.classList.add('d-wmc', 'cat-' + colourOf(mark.id, mark.mark.colour));      // the line under the bar is the machine's colour
  const of = (want) => tools.filter(want).map((t) => tool(t, desk));
  const pills = of((t) => t.pill), rest = of((t) => !t.pill && !t.end), end = of((t) => !t.pill && t.end), space = el('span', 'd-grow');
  // a program that names no numbers for the end keeps the older order: its tools stand at the right
  const next = end.length || mark ? [...pills, ...rest, space, ...end] : [...pills, space, ...rest];
  const held = box.contains(document.activeElement) ? document.activeElement.dataset.tool : null;      // the bar is told again while a transfer runs: the key in hand keeps the focus
  box.replaceChildren(...next);
  if (held) next.find((b) => b.dataset?.tool === held)?.focus();
  fitTools(box);
}

/** one line whatever the width: numbers, then the words, then the name give way */
export function fitTools(box) {
  box.classList.remove('d-few', 'd-fewer');
  box.classList.add('d-measure');      // the name keeps its width while we look, else it would be cut before a word goes
  const over = () => box.scrollWidth > box.clientWidth + 1;
  if (over()) box.classList.add('d-few');
  if (over()) { box.classList.replace('d-few', 'd-fewer'); if (over()) box.classList.add('d-few'); }      // without the words there may be room for the numbers again
  box.classList.remove('d-measure');
}
