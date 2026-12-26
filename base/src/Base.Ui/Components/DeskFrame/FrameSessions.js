// The sessions that programs told the desk from their frames (base.desk.session, Desk.js #fromProgram): each is bound to the window whose frame told it. Pure, no DOM, tested in node (frame-sessions.test.mjs).
// The desk's key of a session is "f<number of the window>:<id the program gave>", so two windows (two machines) never share a session even with the same id, and an ask for a session goes only to the window
// that told it, with the id that window gave. A window that closed or shows a new page (hello) has its sessions forgotten: an ask from an old row then goes nowhere.
export class FrameSessions {
  #byKey = new Map();          // key -> { win, id }
  #no = new WeakMap();         // window -> its number
  #seq = 0;

  /** the desk's key of session <id> of window <win> */
  key(win, id) {
    let n = this.#no.get(win);
    if (!n) { n = ++this.#seq; this.#no.set(win, n); }
    return `f${n}:${id}`;
  }

  /** window <win> told session <id>: its key */
  tell(win, id) { const key = this.key(win, id); this.#byKey.set(key, { win, id }); return key; }

  /** session <id> of window <win> ended: its key */
  end(win, id) { const key = this.key(win, id); this.#byKey.delete(key); return key; }

  /** the keys of the sessions window <win> told and still has */
  keys(win) { return [...this.#byKey].filter(([, s]) => s.win === win).map(([key]) => key); }

  /** whether <key> is a session that window <win> told and still has */
  owns(win, key) { return this.#byKey.get(key)?.win === win; }

  /** whether <key> is a session of a frame (not one the host told by setSession) */
  has(key) { return this.#byKey.has(key); }

  /** everything window <win> told is forgotten: the keys that went */
  forget(win) {
    const gone = [];
    for (const [key, s] of this.#byKey) if (s.win === win) gone.push(key);
    for (const key of gone) this.#byKey.delete(key);
    return gone;
  }

  /** where an ask for <key> goes: { win, id } while that window is still there (<alive>), else null */
  route(key, alive) {
    const s = this.#byKey.get(key);
    return s && alive(s.win) ? s : null;
  }
}
