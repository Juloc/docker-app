// Which pages are open side by side (FrameTabs, decision 962), without a page: tested in node (tests/Base.Tests/js/frame-tabs.test.mjs). A tab is { id, href }; the id counts up in the life of the page. 'start' is the page
// the others are opened from, always there and first. Names are not kept here: they come from the pages.
export const START = 'start';

export class FrameTabsModel {
  /** o: { isPage(href): may this address be a tab; keyOf(href): what it shows, the same is not opened twice; max } */
  constructor({ isPage, keyOf = (href) => href, max = 8 }) { this.isPage = isPage; this.keyOf = keyOf; this.max = max; this.tabs = []; this.front = START; this.last = []; this.seq = 0; }

  has(id) { return id === START || this.tabs.some((x) => x.id === id); }

  /** Opens an address, or brings the tab that already shows the same to the front (another: always a new one). { id, made }, or 'full', or null for an address that may not be a tab. */
  open(href, { another = false } = {}) {
    if (typeof href !== 'string' || !this.isPage(href)) return null;
    const there = another ? null : this.tabs.find((x) => this.keyOf(x.href) === this.keyOf(href));
    if (there) { this.show(there.id); return { id: there.id, made: false }; }
    if (this.tabs.length >= this.max) return 'full';
    const id = 't' + (++this.seq);
    this.tabs.push({ id, href });
    this.show(id);
    return { id, made: true };
  }

  show(id) {
    if (!this.has(id) || id === this.front) return false;
    this.last = [this.front, ...this.last.filter((x) => x !== id && x !== this.front)];
    this.front = id;
    return true;
  }

  /** Closes a tab; when it was in front, the one looked at before it comes, else its neighbour, else the start. */
  close(id) {
    const at = this.tabs.findIndex((x) => x.id === id);
    if (at < 0) return false;
    this.tabs.splice(at, 1);
    this.last = this.last.filter((x) => x !== id);
    if (this.front === id) {
      this.front = this.last.find((x) => x !== START && this.has(x)) ?? this.tabs[Math.min(at, this.tabs.length - 1)]?.id ?? START;
      this.last = this.last.filter((x) => x !== this.front);
    }
    return true;
  }

  /** The next (1) or the one before (-1), round and round, the start included. */
  step(dir) {
    const all = [START, ...this.tabs.map((x) => x.id)];
    return this.show(all[(all.indexOf(this.front) + dir + all.length) % all.length]);
  }

  /** Puts a tab to the place of another one. */
  move(id, to) {
    const from = this.tabs.findIndex((x) => x.id === id), at = this.tabs.findIndex((x) => x.id === to);
    if (from < 0 || at < 0 || from === at) return false;
    this.tabs.splice(at, 0, ...this.tabs.splice(from, 1));
    return true;
  }

  save() { return JSON.stringify({ open: this.tabs.map((x) => x.href), front: this.tabs.findIndex((x) => x.id === this.front) }); }

  /** The tabs of save(); what is no address of a tab is left out, a broken text gives none. */
  restore(text) {
    let o = null;
    try { o = JSON.parse(text); } catch { /* none */ }
    const list = Array.isArray(o?.open) ? o.open : [], ids = [];
    for (const href of list) { const r = this.open(href, { another: true }); ids.push(r?.id ?? null); }
    this.last = [];
    this.front = (Number.isInteger(o?.front) && ids[o.front]) || START;
    return this;
  }
}
