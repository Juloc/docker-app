// All keys for a program in a window (decision 967, a remote computer): the program says from its frame that it wants them (base.desk.keys, Desk.js #fromProgram), and the desk, the outermost page, holds them for it, because a
// frame may not (navigator.keyboard.lock). Only for the window in front, only when the desk names the app for it (data-asks "keys", decision 966) and only in full screen, where alone a browser does it. Holding Esc always leaves
// full screen, and the keys go back with it. No DOM, tested in node (frame-keys.test.mjs).
import { wantsKeys } from './DeskOpenFilter.js';

export class FrameKeys {
  #wanted = new WeakSet();     // the windows whose program wants all keys
  #for = null;                 // the window the desk holds the keys for now, or null
  #keyboard; #tell;

  /** @param {{ keyboard?: { lock?: () => Promise<void>, unlock?: () => void }, tell: (win: object, message: object) => void }} o  tell: a message to the frame of that window */
  constructor({ keyboard, tell }) { this.#keyboard = keyboard; this.#tell = tell; }

  /** what the program of <win> said */
  want(win, all) { if (all) this.#wanted.add(win); else this.#wanted.delete(win); }

  /** whether the program of <win> wants all keys */
  wants(win) { return this.#wanted.has(win); }

  /** the window closed or shows a new page: what the old one said counts no more */
  forget(win) { this.#wanted.delete(win); }

  /**
   * Holds the keys or gives them back; to be asked whenever one of these changes. Tells the program when it changed (locked).
   * @param front the window in front, or null; @param frame its iframe; @param named the words the desk gives its app; @param full what is in full screen (an iframe: only the program in it; the desk itself: the window in front)
   */
  check({ front, frame, named, full }) {
    const win = front && frame && full && (full.tagName !== 'IFRAME' || full === frame) && wantsKeys(named) && this.#wanted.has(front) ? front : null;
    if (win === this.#for) return;
    const before = this.#for;
    this.#for = win;
    if (before) this.#say(before, false);
    if (!win) { this.#keyboard?.unlock?.(); return; }
    if (!this.#keyboard?.lock) { this.#say(win, false); return; }
    this.#keyboard.lock().then(() => { if (this.#for === win) this.#say(win, true); }, () => { if (this.#for === win) this.#say(win, false); });
  }

  /** the desk goes */
  end() { if (this.#for) { this.#for = null; this.#keyboard?.unlock?.(); } }

  #say(win, locked) { this.#tell(win, { t: 'base.desk.keys', locked }); }
}
