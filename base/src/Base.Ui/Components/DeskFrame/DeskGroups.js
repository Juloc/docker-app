// The remote groups of the taskbar as pure functions (decision 969, no DOM): which sessions live, which is in front, what each group shows, how it is named and marked, and what folds first when the bar is full.
// DeskGroupsView.js draws what these say and Desk.js acts. A session lives until it is ended (end: true, its window closed or reloaded); one without windows is a group of the mark alone.
import { cleanMark, cleanPath, cleanPrograms, cleanTitle } from './DeskOpenFilter.js';
import { mergeOrder } from './DeskModel.js';
import { colourOf, labelOf } from './ServerMark.js';

export const MAX_MACHINES = 20;

/** a program's name made from its id: "thunar.desktop" -> "Thunar", "org.example.text-editor.desktop" -> "Text editor" */
export function nameFromId(app) {
  const last = String(app ?? '').replace(/\.desktop$/i, '').split(/[.:]/).filter(Boolean).pop() ?? '';
  const words = last.replace(/[-_]+/g, ' ').trim();
  return words ? words[0].toUpperCase() + words.slice(1) : String(app ?? '');
}

/** the sessions the desk was told: by the desk's key of each */
export class Sessions {
  #map = new Map();
  #clock = 0;

  get size() { return this.#map.size; }
  has(id) { return this.#map.has(id); }
  get(id) { return this.#map.get(id); }
  ids() { return [...this.#map.keys()]; }

  /**
   * A session told (or told again): <list> are its windows, an empty list is a session without windows; no list at all ends it. <info> is optional: { raw: the program's own id, programs: [{app, name, icon}], path, mark };
   * what a later telling leaves out stays as it was.
   */
  set(id, name, list, info) {
    if (!Array.isArray(list)) { this.#map.delete(id); return; }
    const before = this.#map.get(id);
    const windows = list.filter((w) => w && typeof w.id === 'string' && typeof w.app === 'string').map((w) => ({ id: w.id, app: w.app, title: typeof w.title === 'string' ? w.title.slice(0, 120) : '', min: !!w.min }));
    const s = {
      raw: typeof info?.raw === 'string' ? info.raw : before?.raw ?? id,
      name: typeof name === 'string' ? name.slice(0, 80) : '',
      windows,
      programs: before?.programs ?? [],
      path: cleanPath(info?.path) ?? before?.path ?? null,
      mark: cleanMark(info?.mark) ?? before?.mark ?? null,
      last: before?.last ?? '',
      used: before?.used ?? 0,      // never used yet: of those the first told stands in front
    };
    if (Array.isArray(info?.programs)) s.programs = info.programs.slice(0, 80).flatMap((p) => cleanPrograms([p]) ?? []);
    this.#map.set(id, s);
  }

  /** the session is the one the person is at now (the longest unused group folds first) */
  use(id) { const s = this.#map.get(id); if (s && (!s.used || s.used !== this.#clock)) s.used = ++this.#clock; }

  /** window <win> of session <id> is in front; false: there is no such window */
  activate(id, win) {
    const s = this.#map.get(id);
    if (!s?.windows.some((w) => w.id === win)) return false;
    s.last = win;
    this.use(id);
    return true;
  }
}

/**
 * The session in front, or '': the one a program or host said (<said>), else the one used last among those of the desk window in front (<own>), else, when that window is the Remote app's, among the sessions no frame told (<hosted>).
 */
export function frontSession(sessions, { said = '', own = [], remoteFront = false, hosted = [] } = {}) {
  if (said && sessions.has(said)) return said;
  const pick = (ids) => ids.filter((id) => sessions.has(id)).sort((a, b) => sessions.get(b).used - sessions.get(a).used)[0] ?? '';
  return pick(own) || (remoteFront ? pick(hosted) : '');
}

/** the window a press on the mark brings to the front: the one that was last in front while it exists, else the first that is not minimised, else the first; null without windows */
export const sessionTarget = (s) => s.windows.find((w) => w.id === s.last) ?? s.windows.find((w) => !w.min) ?? s.windows[0] ?? null;

export const markOf = (s) => ({ colour: colourOf(s.raw, s.mark?.colour ?? undefined), label: labelOf(s.name, s.mark?.label), kind: s.mark?.kind ?? 'desktop' });

/**
 * The groups of the taskbar, one per session in the order they were told: [{id, key, name, colour, label, kind, on, used, programs: [{id, app, name, title, icon, min, front}]}]. A program is a window; a terminal shows its tabs
 * from two on. <order> is the person's order of the programs of each session (by <raw>). <key> names the group in the order of the bar (two sessions of one machine stay apart).
 */
export function groupsOf(sessions, { front = '', order = new Map(), appName = () => '' } = {}) {
  const seen = new Map();
  return sessions.ids().map((id) => {
    const s = sessions.get(id);
    const mark = markOf(s);
    const n = (seen.get(s.raw) ?? 0) + 1;
    seen.set(s.raw, n);
    const windows = mark.kind === 'terminal' && s.windows.length < 2 ? [] : s.windows;
    const byId = new Map(windows.map((w) => [w.id, w]));
    const programs = mergeOrder(windows.map((w) => w.id), order.get(s.raw) ?? []).map((wid) => {
      const w = byId.get(wid);
      const told = s.programs.find((p) => p.app === w.app);
      const name = told?.name || appName(w.app) || nameFromId(w.app);
      return { id: w.id, app: w.app, name, title: cleanTitle(w.title) || name, icon: told?.icon ?? '', min: w.min, front: id === front && w.id === s.last && !w.min };
    });
    return { id, key: 'g:' + s.raw + (n > 1 ? '#' + n : ''), name: s.name, ...mark, on: id === front, used: s.used, programs };
  });
}

/**
 * What gives way when the bar is full, step by step: first the groups that are not in front, the longest unused first, fold to their mark with a number; then the app icons go; last the group in front folds too.
 * [{fold: id} ..., {apps: true}, {fold: id}]
 */
export function foldSteps(groups) {
  const full = groups.filter((g) => g.programs.length).sort((a, b) => a.used - b.used);
  return [...full.filter((g) => !g.on).map((g) => ({ fold: g.id })), { apps: true }, ...full.filter((g) => g.on).map((g) => ({ fold: g.id }))];
}

// ---- the pinned machines (the person's setting desk.machines) ----

export const sameMachine = (a, b) => a.app === b.app && a.path === b.path;

/** what pinning session <s>, shown by app <app>, keeps; null when it cannot be opened again (no path or no app) */
export function machineOf(s, app) {
  if (!s?.path || !app) return null;
  const { colour, label, kind } = markOf(s);
  return { app, path: s.path, name: s.name.trim() || label, colour, label, kind };
}

/** the list with <machine> pinned (at most 20) or taken away */
export function pinMachine(machines, machine, on) {
  const rest = machines.filter((m) => !sameMachine(m, machine));
  return on ? (rest.length < MAX_MACHINES ? [...rest, machine] : machines) : rest;
}

/** the pinned machines that have no live session: they stand as pale marks. <appOf> says which app shows a session */
export const closedMachines = (machines, sessions, appOf) => machines.filter((m) => !sessions.ids().some((id) => sameMachine(m, { app: appOf(id), path: sessions.get(id).path })));
