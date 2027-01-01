// <b-rowgestures> (RowGestures): swipe, long press and Ctrl/Shift click on the rows of the list data-list. It only ticks the check boxes of the form data-form and sends that form with data-act = the value; the server wrote every ground
// and word (decision 878). Passive listeners only: the list scrolls as the browser does it (the rows say touch-action: pan-y), a touch the browser takes for a scroll ends in touchcancel and the row goes back.
const EDGE = 24, HOLD = 480, SLOP = 9, FAR = 0.35, FAST = 0.6, FAST_MIN = 70;

class BRowGestures extends HTMLElement {
  #list = null;
  #form = null;
  #drag = null;
  #press = 0;
  #eaten = false;
  #touched = false;
  #stop = null;

  connectedCallback() {
    this.#list = document.getElementById(this.dataset.list);
    this.#form = document.getElementById(this.dataset.form);
    if (!this.#list || !this.#form) return;
    this.#stop = new AbortController();
    const on = (target, type, fn, options) => target.addEventListener(type, fn, { signal: this.#stop.signal, ...options });
    on(this.#list, 'touchstart', (e) => this.#start(e), { passive: true });
    on(this.#list, 'touchmove', (e) => this.#move(e), { passive: true });
    on(this.#list, 'touchend', () => this.#end(false), { passive: true });
    on(this.#list, 'touchcancel', () => this.#end(true), { passive: true });
    on(this.#list, 'pointerdown', (e) => { if (e.pointerType === 'mouse' && e.button === 0) { this.#touched = false; this.#eaten = false; this.#hold(this.#row(e.target), e.clientX, e.clientY); } });
    on(this.#list, 'pointermove', (e) => { if (e.pointerType === 'mouse' && this.#press && Math.hypot(e.clientX - this.#x, e.clientY - this.#y) > SLOP) this.#release(); });
    on(this.#list, 'pointerup', (e) => { if (e.pointerType === 'mouse') this.#release(); });
    on(this.#list, 'dragstart', () => this.#release());
    on(this.#list, 'contextmenu', (e) => { if (this.#touched && this.#row(e.target)) e.preventDefault(); });
    on(this.#list, 'click', (e) => this.#click(e), { capture: true });
    // a page that comes back from the browser's memory has no row half swiped
    on(window, 'pageshow', (e) => { if (e.persisted) for (const li of this.#list.querySelectorAll('.rg-swiping')) this.#clear(li); });
  }

  disconnectedCallback() {
    this.#stop?.abort();
    this.#release();
  }

  #x = 0;
  #y = 0;

  #row(target) {
    const row = target instanceof Element ? target.closest('li, tr') : null;
    return row && this.#list.contains(row) && this.#box(row) && !target.closest('.split-acts, .split-code') ? row : null;          // the keys of a row are their own (SplitActions, SplitRow.Copy)
  }

  #box(row) { return [...row.querySelectorAll('input[type="checkbox"]')].find((b) => b.form === this.#form) ?? null; }
  #boxes() { return [...this.#list.querySelectorAll('input[type="checkbox"]')].filter((b) => b.form === this.#form); }
  #surface(row) { return row.querySelector(':scope > .row') ?? row; }

  #tick(box, on) {
    if (box.checked === on) return;
    box.checked = on;
    box.dispatchEvent(new Event('change', { bubbles: true }));      // the selection pill listens
  }

  #hold(row, x, y) {
    this.#release();
    if (!row) return;
    this.#x = x;
    this.#y = y;
    this.#press = setTimeout(() => {
      this.#press = 0;
      this.#eaten = true;
      this.#drag = null;
      navigator.vibrate?.(15);
      const box = this.#box(row);
      this.#tick(box, !box.checked);
    }, HOLD);
  }

  #release() {
    clearTimeout(this.#press);
    this.#press = 0;
  }

  #start(e) {
    this.#touched = true;
    this.#eaten = false;
    const row = this.#row(e.target);
    if (!row || e.touches.length > 1) { this.#release(); return; }
    const t = e.touches[0];
    // at the window's edge the finger is the browser's (its back gesture)
    const edge = t.clientX < EDGE || t.clientX > document.documentElement.clientWidth - EDGE;
    this.#drag = { row, x: t.clientX, y: t.clientY, dx: 0, way: edge ? 'none' : null, at: e.timeStamp, last: e.timeStamp };
    this.#hold(row, t.clientX, t.clientY);
  }

  #move(e) {
    const d = this.#drag;
    if (!d) return;
    const t = e.touches[0];
    const dx = t.clientX - d.x, dy = t.clientY - d.y;
    if (Math.abs(dx) >= SLOP || Math.abs(dy) >= SLOP) this.#release();
    if (d.way === null) {
      if (Math.abs(dx) < SLOP && Math.abs(dy) < SLOP) return;
      this.#eaten = true;
      d.way = !this.#boxes().some((b) => b.checked) && Math.abs(dx) > Math.abs(dy) * 1.6 ? 'side' : 'scroll';
    }
    if (d.way !== 'side') return;
    d.last = e.timeStamp;
    const side = dx > 0 ? 'right' : 'left';
    const ground = this.querySelector(`template[data-side="${side}"]`);
    d.dx = ground ? dx : 0;
    d.value = ground?.dataset.value;
    d.row.classList.add('rg-swiping');
    let under = d.row.querySelector(':scope > .rg-under');
    if (under && !under.classList.contains('rg-' + side)) { under.remove(); under = null; }
    if (!under && ground) { under = ground.content.firstElementChild.cloneNode(true); d.row.prepend(under); }
    under?.classList.toggle('rg-far', Math.abs(dx) > d.row.offsetWidth * FAR);
    this.#surface(d.row).style.translate = d.dx + 'px';
  }

  #clear(row) {
    const surface = this.#surface(row);
    surface.style.translate = '';
    surface.classList.remove('rg-spring');
    row.querySelector(':scope > .rg-under')?.remove();
    row.classList.remove('rg-swiping');
  }

  #end(cancelled) {
    this.#release();
    const d = this.#drag;
    this.#drag = null;
    if (!d || d.way !== 'side') return;
    const surface = this.#surface(d.row), width = d.row.offsetWidth, far = Math.abs(d.dx);
    const fast = far / Math.max(1, d.last - d.at) > FAST && far > FAST_MIN;
    surface.classList.add('rg-spring');
    if (cancelled || !d.value || !(far > width * FAR || fast)) {
      surface.style.translate = '';
      setTimeout(() => this.#clear(d.row), 220);
      return;
    }
    surface.style.translate = (d.dx > 0 ? width : -width) + 'px';
    setTimeout(() => this.#send(d.row, d.value), 180);
  }

  #send(row, value) {
    for (const box of this.#boxes()) this.#tick(box, false);
    this.#tick(this.#box(row), true);
    let field = this.#form.querySelector(`input[type="hidden"][name="${CSS.escape(this.dataset.act)}"]`);
    if (!field) {
      field = document.createElement('input');
      field.type = 'hidden';
      field.name = this.dataset.act;
      this.#form.append(field);
    }
    field.value = value;
    this.#form.requestSubmit();
  }

  #click(e) {
    const row = this.#row(e.target);
    if (!row || e.target === this.#box(row)) return;
    if (this.#eaten) { this.#eaten = false; e.preventDefault(); e.stopPropagation(); return; }
    // while rows are chosen a tap chooses; Ctrl or Shift choose at once. A click by the keyboard (detail 0) opens as ever.
    if (e.ctrlKey || e.metaKey || e.shiftKey || (e.detail > 0 && this.#boxes().some((b) => b.checked))) {
      e.preventDefault();
      e.stopPropagation();
      const box = this.#box(row);
      this.#tick(box, !box.checked);
    }
  }
}

customElements.define('b-rowgestures', BRowGestures);
