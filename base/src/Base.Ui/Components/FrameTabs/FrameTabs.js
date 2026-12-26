// FrameTabs (decision 962): pages of this server side by side, see FrameTabs.cs. The app's page script calls createFrameTabs(root, options); what a page in a tab may ask is window.baseTabs (FrameTabsHost.js).
import { h, icon } from './dom.js';
import { FrameTabsModel, START } from './FrameTabsModel.js';
import { tabKey } from './FrameTabsHost.js';

const PLACE = 'base.frametabs.place';
const stored = (storage, key) => { try { return storage.getItem(key); } catch { return null; } };
const store = (storage, key, value) => { try { storage.setItem(key, value); } catch { /* this page only */ } };

/**
 * @param {HTMLElement} root the element FrameTabs wrote
 * @param {{ start: { href: string, name: string, icon: string }, key: string, isPage: (href: string) => boolean, keyOf?: (href: string) => string, max?: number, allow?: string, bare?: boolean,
 *   describe: (doc: Document, path: string) => { name: string, sign: Node } | null, startLoaded?: (win: Window, path: string) => void, title?: string, open?: string }} o
 * key: where the open tabs are kept in the sessionStorage; bare: no strip (a phone, whose pages switch themselves); describe: the name and the sign of a loaded page, null when it is not one of the tabs any more (the whole
 * window then goes to its address, a sign-in for example); startLoaded: the start page loaded; open: an address to have in front from the start (the start page is then not loaded before it is looked at).
 */
export function createFrameTabs(root, o) {
  const words = root.dataset, model = new FrameTabsModel(o).restore(stored(sessionStorage, o.key)), parts = new Map();
  const list = h('div', { class: 'frame-tabs-list', role: 'tablist', 'aria-label': words.tLabel });
  const place = h('button', { class: 'frame-tabs-place', type: 'button' }, icon(root, 'grid'));
  const body = h('div', { class: 'frame-tabs-body' });
  root.replaceChildren(h('div', { class: 'frame-tabs-strip' }, list, place), body);
  root.classList.add('on');

  function layout() {
    const left = stored(localStorage, PLACE) === 'left';
    root.classList.toggle('left', left);
    list.setAttribute('aria-orientation', left ? 'vertical' : 'horizontal');
    place.title = left ? words.tTop : words.tLeft;
    place.setAttribute('aria-label', place.title);
  }
  place.addEventListener('click', () => { store(localStorage, PLACE, root.classList.contains('left') ? 'top' : 'left'); layout(); });
  layout();

  function make(id, href) {
    const name = h('span', { class: 'frame-tab-name', text: id === START ? o.start.name : words.tOpening }), sign = h('span', { class: 'frame-tab-sign' }, icon(root, id === START ? o.start.icon : 'grid'));
    const tab = h('button', { class: 'frame-tab', type: 'button', role: 'tab' }, sign, name);
    const frame = h('iframe', { title: name.textContent, allow: o.allow });
    const part = { id, href, tab, name, sign, frame, handle: null, loaded: false, front: null, lost: null };
    tab.addEventListener('click', () => { model.show(id); render(); });
    if (id !== START) {
      const cross = h('span', { class: 'frame-tab-x', title: words.tClose }, icon(root, 'x'));
      cross.addEventListener('click', (e) => { e.stopPropagation(); shut(id); });
      tab.append(cross);
      tab.addEventListener('auxclick', (e) => { if (e.button === 1) { e.preventDefault(); shut(id); } });
      draggable(part);
    }
    frame.addEventListener('load', () => loaded(part));
    parts.set(id, part);
    body.append(frame);
  }
  const load = (part) => { if (!part.loaded) { part.loaded = true; part.frame.src = part.href; } };

  function loaded(part) {
    if (!part.loaded) return;
    let doc = null, path = '';
    try { doc = part.frame.contentDocument; path = part.frame.contentWindow.location.pathname; } catch { return; }      // the browser's own page of a failure
    if (part.id === START) { o.startLoaded?.(part.frame.contentWindow, path); doc.addEventListener('keydown', (e) => tabKey(e, host), true); return; }
    const said = o.describe(doc, path);
    if (!said) { location.href = path; return; }
    part.name.textContent = part.frame.title = said.name;
    part.sign.replaceChildren(said.sign);
    titles();
  }

  function shut(id) { parts.get(id)?.handle?.end(); gone(id); }
  function gone(id) {
    const part = parts.get(id);
    if (!part || !model.close(id)) return;
    parts.delete(id);
    part.frame.remove(); part.tab.remove();
    render();
  }

  let dragged = null;
  function draggable(part) {
    part.tab.draggable = true;
    part.tab.addEventListener('dragstart', (e) => { dragged = part.id; e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/x-base-tab', part.id); });
    part.tab.addEventListener('dragend', () => { dragged = null; });
    part.tab.addEventListener('dragover', (e) => { if (!dragged) return; e.preventDefault(); if (model.move(dragged, part.id)) render(); });
  }

  function titles() { const part = parts.get(model.front); document.title = part.id === START ? o.title ?? o.start.name : part.name.textContent; }
  function render() {
    const order = [START, ...model.tabs.map((x) => x.id)].map((id) => parts.get(id).tab);
    if (order.some((tab, i) => list.children[i] !== tab)) list.replaceChildren(...order);
    for (const part of parts.values()) {
      const front = part.id === model.front;
      if (front) load(part);
      if (part.front === front) continue;
      part.front = front;
      part.tab.setAttribute('aria-selected', String(front));
      part.tab.tabIndex = front ? 0 : -1;
      part.frame.classList.toggle('front', front);
      part.frame.inert = !front;
      part.handle?.front(front);
    }
    titles();
    store(sessionStorage, o.key, model.save());
    parts.get(model.front).tab.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  }
  list.addEventListener('keydown', (e) => {
    const dir = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key];
    if (dir) { model.step(dir); render(); }
    else if (e.key === 'Delete' && model.front !== START) shut(model.front);
    else return;
    e.preventDefault();
    parts.get(model.front).tab.focus();
  });

  const byWindow = (win) => [...parts.values()].find((part) => part.frame.contentWindow === win);
  function full() { const note = h('p', { class: 'frame-tabs-note', role: 'status', text: words.tFull }); root.append(note); setTimeout(() => note.remove(), 5000); }
  const host = window.baseTabs = {
    open(href, how) {
      const r = model.open(href, how);
      if (r === 'full') full();
      if (!r || r === 'full') return false;
      if (r.made) make(r.id, href);
      render();
      return true;
    },
    start() { model.show(START); render(); },
    close(win) { const part = byWindow(win); if (part) gone(part.id); },
    step(dir) { model.step(dir); render(); },
    attach(win, handle) { const part = byWindow(win); if (!part) return true; part.handle = handle; return part.id === model.front; },
    /** The line of what a tab shows is gone or back: said with a word at its tab. */
    line(win, ok) {
      const part = byWindow(win);
      if (!part || (part.lost !== null) === !ok) return;
      if (ok) { part.lost.remove(); part.lost = null; } else { part.lost = h('span', { class: 'frame-tab-lost', text: words.tLost }); part.name.after(part.lost); }
    },
  };

  document.addEventListener('keydown', (e) => tabKey(e, host), true);
  make(START, o.start.href);
  for (const x of model.tabs) make(x.id, x.href);
  if (!o.open || !host.open(o.open)) render();
  // the others of a reload follow one after the other, so a server that keeps something for them still has it
  [...parts.values()].filter((part) => part.id !== START && !part.loaded).forEach((part, i) => setTimeout(() => { if (parts.has(part.id)) load(part); }, 1500 * (i + 1)));

  return { ...host, bare(on) { root.classList.toggle('bare', on); } };
}
