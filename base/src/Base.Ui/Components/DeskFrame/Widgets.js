// <b-widgets class="d-widgets" data-save="/api/desk">: the widget tiles of the desk (SHELL-04, decision 402). The server writes every tile at its fixed size with its context menu (the sizes, earlier, later, remove: forms without script),
// so nothing here is needed; this adds the grip: a tile is picked up by its grip and dropped before or after the tile under the pointer (the tile it would go beside is marked while it is held), and the new order is sent to POST /api/desk (kind "widgets", header X-Base, this origin, debounced).
// Only the grip drags, because the frame of another app's widget takes every press inside it. Keyboard: the menu's "earlier" and "later" do the same. No markup is made, and none from text (SEC-05).
const SAVE_AFTER = 500;       // ms after the last drop

class BWidgets extends HTMLElement {
  #drag = null;               // { tile, grip, id }
  #timer = 0;

  connectedCallback() {
    this.addEventListener('pointerdown', this.#down);
    this.addEventListener('pointermove', this.#move);
    this.addEventListener('pointerup', this.#up);
    this.addEventListener('pointercancel', this.#cancel);
    addEventListener('pagehide', this.#leave);
  }

  disconnectedCallback() {
    removeEventListener('pagehide', this.#leave);
  }

  #tiles() { return [...this.querySelectorAll(':scope > .wg[data-widget]')]; }

  #down = (e) => {
    const grip = e.target.closest?.('.wg-grip');
    if (!grip || e.button !== 0) return;
    const tile = grip.closest('.wg');
    this.#drag = { tile, grip, id: e.pointerId };
    grip.setPointerCapture(e.pointerId);
    tile.classList.add('dragging');
    e.preventDefault();
  };

  #move = (e) => {
    if (!this.#drag || e.pointerId !== this.#drag.id) return;
    const { tile } = this.#drag;
    // the tile under the pointer: the grip has the capture, so the others are asked by their boxes. Nothing moves in the DOM while the grip is held (a tile that is moved loses the capture, and a frame that is moved loads again): the tile the drop
    // would go beside is only marked, and the order changes once, at the drop
    const over = this.#tiles().find((t) => {
      if (t === tile) return false;
      const r = t.getBoundingClientRect();
      return e.clientX >= r.left && e.clientX <= r.right && e.clientY >= r.top && e.clientY <= r.bottom;
    });
    this.#mark(over ?? null);
    if (!over) { this.#drag.over = null; return; }
    const r = over.getBoundingClientRect();
    // before it in the first half (of its width, or of its height for a tile as wide as the grid), after it in the second
    const first = over.offsetWidth >= this.clientWidth - 2 ? e.clientY < r.top + r.height / 2 : e.clientX < r.left + r.width / 2;
    this.#drag.over = over;
    this.#drag.first = first;
    over.classList.toggle('drop-before', first);
    over.classList.toggle('drop-after', !first);
  };

  #mark(except) {
    for (const t of this.querySelectorAll('.drop-before, .drop-after')) if (t !== except) t.classList.remove('drop-before', 'drop-after');
  }

  #up = (e) => {
    if (!this.#drag || e.pointerId !== this.#drag.id) return;
    const { tile, over, first } = this.#drag;
    this.#finish();
    if (!over) return;
    if (first) over.before(tile); else over.after(tile);
    this.#save();
  };

  #cancel = (e) => {
    if (this.#drag && e.pointerId === this.#drag.id) this.#finish();
  };

  #finish() {
    const { tile, grip, id } = this.#drag;
    tile.classList.remove('dragging');
    this.#mark(null);
    if (grip.hasPointerCapture(id)) grip.releasePointerCapture(id);
    this.#drag = null;
  }

  #save() {
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => this.#send(false), SAVE_AFTER);
  }

  #leave = () => { if (this.#timer) { clearTimeout(this.#timer); this.#send(true); } };

  async #send(leaving) {
    this.#timer = 0;
    const url = this.dataset.save;
    if (!url) return;                                           // the catalogue's demo keeps no desk
    const apps = this.#tiles().map((t) => t.dataset.widget);
    try {
      const r = await fetch(url, { method: 'POST', credentials: 'same-origin', keepalive: leaving, headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify({ kind: 'widgets', apps }) });
      if (!r.ok && !leaving) location.reload();                 // the server's picture is the true one
    } catch { /* offline: the next drop tries again */ }
  }
}

customElements.define('b-widgets', BWidgets);
