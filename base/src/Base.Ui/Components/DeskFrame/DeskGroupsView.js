// The remote groups in the taskbar (decision 969): draws what DeskGroups.js says (a group per session, its machine's mark and its programs; pinned machines that are closed as pale marks), folds them when the bar is full, and answers
// what a press, the middle button or a line of a menu on them means. Desk.js owns the windows: everything that touches one goes through <desk>. All words from a session are drawn by textContent, a picture only as the src of an img
// that passed the check (DeskOpenFilter.js), a colour only as a class (SEC-05).
import { Sessions, frontSession, sessionTarget, groupsOf, foldSteps, markOf, machineOf, pinMachine, sameMachine, closedMachines } from './DeskGroups.js';
import { serverMark } from './ServerMark.js';

const keyOf = (m) => m.app + '|' + m.path;
const el = (tag, cls) => { const n = document.createElement(tag); n.className = cls; if (tag === 'button') { n.type = 'button'; n.setAttribute('aria-haspopup', 'menu'); } return n; };
const set = (n, name, value) => { if (n.getAttribute(name) !== value) n.setAttribute(name, value); };
const markNode = (desk, of, kind) => serverMark({ ...of, sign: kind === 'terminal' ? 'terminal' : 'monitor' }, desk);
// puts the nodes into <parent> in this order, moving only what stands elsewhere; what is no longer wanted goes
const place = (parent, nodes) => { for (const n of [...parent.children]) if (!nodes.includes(n)) n.remove(); nodes.forEach((n, i) => { if (parent.children[i] !== n) parent.insertBefore(n, parent.children[i] ?? null); }); };

export class DeskGroupsView {
  sessions = new Sessions();
  said = '';                 // the session a program or host said is in front (activate); '' when a window of this desk was brought forward
  order;                     // raw id of a session -> the order of its programs
  #desk;
  #ports;
  #groups = [];
  #machines = [];

  constructor(desk, ports, order) {
    this.#desk = desk;
    this.#ports = ports;
    this.order = order;
    try { this.#machines = JSON.parse(desk.dataset.machines ?? '[]') ?? []; } catch { this.#machines = []; }
  }

  get machines() { return this.#machines; }
  group(id) { return this.#groups.find((g) => g.id === id); }

  /** the sessions no frame told (a host's, setSession): they are shown by the Remote app's window */
  hosted() { return this.sessions.ids().filter((id) => !this.#ports.frameOf(id)); }

  #front() {
    const win = this.#ports.focused();
    const front = frontSession(this.sessions, { said: this.said, own: win ? this.#ports.sessionsIn(win) : [], remoteFront: !!win && win.dataset.app === this.#ports.remoteApp(), hosted: this.hosted() });
    if (front) this.sessions.use(front);
    return front;
  }

  // ---- drawing ----

  /** the groups and the pale marks of closed machines, in the bar <bar> */
  draw(bar) {
    this.#groups = groupsOf(this.sessions, { front: this.#front(), order: this.order, appName: (app) => this.#ports.appName(app) });
    const have = new Map([...bar.querySelectorAll(':scope > .d-gr')].map((n) => [n.dataset.sid, n]));
    for (const g of this.#groups) {
      let box = have.get(g.id);
      have.delete(g.id);
      if (!box) { box = el('span', 'd-gr'); box.setAttribute('role', 'group'); box.dataset.sid = g.id; bar.append(box); }
      this.#drawGroup(box, g);
    }
    for (const n of have.values()) n.remove();
    const pale = new Map([...bar.querySelectorAll(':scope > .d-gpin')].map((n) => [n.dataset.machine, n]));
    for (const m of closedMachines(this.#machines, this.sessions, (id) => this.#ports.appOf(id))) {
      let b = pale.get(keyOf(m));
      pale.delete(keyOf(m));
      if (!b) { b = el('button', 'd-gk d-gpin'); b.dataset.machine = keyOf(m); b.append(markNode(this.#desk, { key: m.path, name: m.name, colour: m.colour, label: m.label }, m.kind)); }
      b.title = b.dataset.name = m.name;
      set(b, 'aria-label', m.name + ' · ' + this.#ports.word('pinned'));
      bar.append(b);
    }
    for (const n of pale.values()) n.remove();
  }

  #drawGroup(box, g) {
    const cls = 'd-gr cat-' + g.colour + (g.on ? ' on' : '');
    if (box.className.replace(/ d-(folded|sorting)/g, '') !== cls) box.className = cls;
    box.dataset.name = g.key;
    set(box, 'aria-label', g.name);
    let mark = box.querySelector(':scope > .d-gmark'), list = box.querySelector(':scope > .d-gps');
    if (!mark) {
      mark = el('button', 'd-gk d-gmark');
      mark.append(el('span', 'd-gnum'));
      list = el('span', 'd-gps');
      box.append(mark, list);
    }
    mark.dataset.sid = g.id;
    mark.title = mark.dataset.name = g.name;
    set(mark, 'aria-label', [g.name, this.#ports.word(g.on ? 'active' : 'open')].join(' · '));
    const sig = [g.colour, g.label, g.kind].join('|');
    if (mark.dataset.sig !== sig) {
      mark.dataset.sig = sig;
      mark.querySelector('.mk')?.remove();
      mark.prepend(markNode(this.#desk, { key: g.id, name: g.name, colour: g.colour, label: g.label }, g.kind));
    }
    mark.querySelector('.d-gnum').textContent = String(g.programs.length);
    box.dataset.n = String(g.programs.length);
    const have = new Map([...list.children].map((n) => [n.dataset.wid, n]));
    place(list, g.programs.map((p) => {
      let b = have.get(p.id);
      if (!b) { b = el('button', 'd-gk d-gprog'); b.dataset.wid = p.id; }
      b.dataset.sid = g.id;
      b.dataset.name = p.title;
      b.title = p.title + ' · ' + g.name;
      set(b, 'aria-label', [b.title, this.#ports.word(p.min ? 'min' : p.front ? 'active' : 'open')].join(' · '));
      b.classList.toggle('on', p.front);
      const picture = p.app + '|' + p.icon + '|' + g.kind;
      if (b.dataset.sig !== picture) { b.dataset.sig = picture; b.replaceChildren(this.#picture(p, g.kind)); }
      return b;
    }));
    list.hidden = g.programs.length === 0;
  }

  // the picture of a program: the one the session carried (checked), else the same app's on this desk; a terminal's tab has the terminal's sign
  #picture(p, kind = '') {
    if (!p.icon && kind === 'terminal') { const tab = this.#ports.symbol('terminal'); tab?.classList.add('d-gterm'); return tab; }
    if (!p.icon) return this.#ports.appIcon(p.app);
    const img = el('img', 'd-gimg');
    img.alt = '';
    img.width = img.height = 28;
    img.src = p.icon;
    return img;
  }

  /** what does not fit folds, step by step (DeskGroups.foldSteps); not on a phone, whose bar is as it was */
  fold(bar, phone) {
    for (const n of bar.querySelectorAll(':scope > .d-folded')) n.classList.remove('d-folded');
    bar.classList.remove('d-few');
    if (phone) return;
    for (const step of foldSteps(this.#groups)) {
      if (bar.scrollWidth <= bar.clientWidth + 1) return;
      if (step.apps) bar.classList.add('d-few');
      else bar.querySelector(`:scope > .d-gr[data-sid="${CSS.escape(step.fold)}"]`)?.classList.add('d-folded');
    }
  }

  // ---- what a press means ----

  #machine(b) { return this.#machines.find((m) => keyOf(m) === b.dataset.machine); }

  /** a press on a mark, a program or a pale mark */
  press(b) {
    this.#ports.closePop();
    if (b.classList.contains('d-gpin')) { const m = this.#machine(b); if (m) this.#ports.openMachine(m); return; }
    const id = b.dataset.sid;
    const s = this.sessions.get(id), g = this.group(id);
    if (!s || !g) { this.#ports.render(); return; }
    const win = this.#ports.winOf(id), shown = g.on && !(win && this.#ports.minimised(win));
    if (b.classList.contains('d-gmark')) {
      if (shown) {      // once more: minimise
        this.said = '';
        if (win) this.#ports.minimise(win); else { const t = sessionTarget(s); if (t) this.#ports.ask('minimise', { session: id, id: t.id }); }
        return;
      }
      this.#bring(id, win, sessionTarget(s));
      return;
    }
    const w = s.windows.find((x) => x.id === b.dataset.wid);
    if (!w) { this.#ports.render(); return; }      // stale
    if (shown && s.last === w.id && !w.min && g.kind !== 'terminal') this.#ports.ask('minimise', { session: id, id: w.id });
    else this.#bring(id, win, w);
  }

  // the session's window of this desk to the front, then the window of its machine
  #bring(id, win, target) {
    this.sessions.use(id);
    if (win) this.#ports.focus(win);
    if (target) { this.sessions.activate(id, target.id); this.#ports.ask('activate', { session: id, id: target.id }); }
    this.#ports.render();
  }

  /** the middle button closes: a program's window, or the session of a mark */
  middle(b) {
    const id = b.dataset.sid;
    if (!this.sessions.has(id)) return;
    if (b.classList.contains('d-gmark')) this.#ports.ask('end', { session: id, id: '' });
    else if (this.sessions.get(id).windows.some((w) => w.id === b.dataset.wid)) this.#ports.ask('close', { session: id, id: b.dataset.wid });
  }

  // ---- the menus, in the form of the other keys' ----

  menu(b) {
    const { line, sep, word } = this.#ports;
    if (b.classList.contains('d-gpin')) {
      const data = { machine: b.dataset.machine };
      return this.#machine(b) ? [line('g-open', 'square', word('openApp'), data), line('g-unpin', 'pin-off', word('unpin'), data)] : null;
    }
    const id = b.dataset.sid;
    const s = this.sessions.get(id), g = this.group(id);
    if (!s || !g) return null;
    if (b.classList.contains('d-gprog')) {
      const p = g.programs.find((x) => x.id === b.dataset.wid);
      if (!p) return null;
      const data = { sid: id, wid: p.id };
      const min = p.min || g.kind === 'terminal' ? null : line('g-min', 'minus', word('minimise'), data);      // a terminal's tab cannot be minimised
      return [line('g-show', 'restore', word('front'), data), min, sep(), line('g-close', 'x', word('closeWin'), data)].filter(Boolean);
    }
    const rows = g.programs.map((p) => { const l = line('g-show', this.#picture(p, g.kind), p.title, { sid: id, wid: p.id }); l.classList.toggle('cur', p.front); return l; });
    if (s.programs.length) rows.push(line('g-programs', 'plus', word('programs', { name: s.name }), { sid: id }));
    const machine = machineOf(s, this.#ports.appOf(id)), pinned = !!machine && this.#machines.some((m) => sameMachine(m, machine));
    const end = line('g-end', 'x', word('disconnect'), { sid: id });
    end.classList.add('danger');
    return [...rows, rows.length ? sep() : null, line('g-again', 'copy', word('again'), { sid: id }), g.kind === 'desktop' ? line('g-cad', 'keyboard', word('cad'), { sid: id }) : null,
      machine ? line('g-pin', pinned ? 'pin-off' : 'pin', word(pinned ? 'unpin' : 'pin'), { sid: id }) : null, sep(), end].filter(Boolean);
  }

  /** the programs the machine of session <id> can start */
  catalog(id) {
    const s = this.sessions.get(id);
    if (!s?.programs.length) return null;
    return [this.#ports.title(this.#ports.word('programs', { name: s.name })), ...s.programs.map((p) => this.#ports.line('launch', this.#picture(p), p.name || this.#ports.appName(p.app) || p.app, { sid: id, app: p.app }))];
  }

  /** a line of one of those menus was used (its data-act begins with "g-"); what is gone does nothing */
  act(act, data, item) {
    if (act === 'g-programs') { this.#ports.openCatalog(item, data.sid); return; }
    this.#ports.closePop();
    if (act === 'g-open' || act === 'g-unpin') {
      const m = this.#machines.find((x) => keyOf(x) === data.machine);
      if (!m) return;
      if (act === 'g-open') this.#ports.openMachine(m); else this.#keep(pinMachine(this.#machines, m, false));
      return;
    }
    const s = this.sessions.get(data.sid);
    if (!s) { this.#ports.render(); return; }
    const ref = { session: data.sid, id: data.wid ?? '' };
    if (act === 'g-again') this.#ports.ask('again', ref);
    else if (act === 'g-cad') this.#ports.ask('cad', ref);
    else if (act === 'g-end') this.#ports.ask('end', ref);
    else if (act === 'g-pin') {
      const m = machineOf(s, this.#ports.appOf(data.sid));
      if (m) this.#keep(pinMachine(this.#machines, m, !this.#machines.some((x) => sameMachine(x, m))));
    } else {
      const w = s.windows.find((x) => x.id === data.wid);
      if (!w) { this.#ports.render(); return; }
      if (act === 'g-show') this.#bring(data.sid, this.#ports.winOf(data.sid), w);
      else this.#ports.ask(act === 'g-min' ? 'minimise' : 'close', ref);
    }
  }

  #keep(machines) {
    if (machines === this.#machines) return;
    this.#machines = machines;
    this.#desk.dataset.machines = JSON.stringify(machines);
    this.#ports.save(machines);
    this.#ports.render();
  }

  /** the order the person gave the programs of the group of session <id> */
  sorted(id, ids) {
    const s = this.sessions.get(id);
    if (!s) return;
    this.order.set(s.raw, ids);
    const apps = [...new Set(ids.map((w) => s.windows.find((x) => x.id === w)?.app).filter(Boolean))];
    this.#ports.ask('order', { session: id, id: '' }, { apps });
  }
}
