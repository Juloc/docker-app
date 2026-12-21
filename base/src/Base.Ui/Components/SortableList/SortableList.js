// <b-sortable>: what the sortable list of the base does with script (CODE-06). Without it the list is a plain form: every row posts its key in the order it stands, and the buttons "up" and "down" are
// submit buttons the page answers. With it:
//  1. a row is dragged by its grip (pointer: mouse, touch, pen) and put where it is let go; the arrow keys on the grip move it too;
//  2. the buttons move the row in place (no post, no scroll lost), keeping the focus on the button that was pressed;
//  3. the numbers and the end buttons are renewed, and a status line says where the row went (data-moved, with {n}).
// The order the form posts is always the order of the rows in the page, so saving needs no more than the normal submit.
class BSortable extends HTMLElement {
  #drag = null;
  #onClick = (e) => {
    const button = e.target.closest('button[name][value]');
    if (!button || !this.contains(button) || button.disabled) return;
    const [, move] = /:(up|down)$/.exec(button.value) ?? [];
    if (!move) return;
    e.preventDefault();
    const row = button.closest('.sort-row');
    this.#step(row, move === 'up' ? -1 : 1);
    (row.querySelector(`button[value$=":${move}"]:not(:disabled)`) ?? row.querySelector('.sort-grip'))?.focus();
  };
  #onKey = (e) => {
    const grip = e.target.closest?.('.sort-grip');
    if (!grip || (e.key !== 'ArrowUp' && e.key !== 'ArrowDown')) return;
    e.preventDefault();
    this.#step(grip.closest('.sort-row'), e.key === 'ArrowUp' ? -1 : 1);
    grip.focus();
  };
  #onDown = (e) => {
    const grip = e.target.closest?.('.sort-grip');
    if (!grip || e.button) return;
    const row = grip.closest('.sort-row');
    this.#drag = { row, id: e.pointerId };
    grip.setPointerCapture(e.pointerId);
    row.classList.add('dragging');
    e.preventDefault();
  };
  #onMove = (e) => {
    if (!this.#drag || e.pointerId !== this.#drag.id) return;
    const { row } = this.#drag;
    const rows = [...this.querySelectorAll('.sort-row')].filter((r) => r !== row);
    const before = rows.find((r) => { const b = r.getBoundingClientRect(); return e.clientY < b.top + b.height / 2; });
    if (before) { if (row.nextElementSibling !== before) before.before(row); }
    else if (rows.length && row !== row.parentElement.lastElementChild) row.parentElement.append(row);
    this.#renew(row, false);
  };
  #onUp = (e) => {
    if (!this.#drag || e.pointerId !== this.#drag.id) return;
    const { row } = this.#drag;
    this.#drag = null;
    row.classList.remove('dragging');
    this.#renew(row, true);
  };

  connectedCallback() {
    this.classList.add('armed');
    this.addEventListener('click', this.#onClick);
    this.addEventListener('keydown', this.#onKey);
    this.addEventListener('pointerdown', this.#onDown);
    this.addEventListener('pointermove', this.#onMove);
    this.addEventListener('pointerup', this.#onUp);
    this.addEventListener('pointercancel', this.#onUp);
    for (const grip of this.querySelectorAll('.sort-grip')) {
      grip.setAttribute('tabindex', '0');
      grip.setAttribute('role', 'button');
      grip.setAttribute('aria-roledescription', 'sortable');
    }
    this.#renew(null, false);
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    this.removeEventListener('keydown', this.#onKey);
    this.removeEventListener('pointerdown', this.#onDown);
    this.removeEventListener('pointermove', this.#onMove);
    this.removeEventListener('pointerup', this.#onUp);
    this.removeEventListener('pointercancel', this.#onUp);
  }

  #step(row, by) {
    const other = by < 0 ? row.previousElementSibling : row.nextElementSibling;
    if (!other) return;
    if (by < 0) other.before(row); else other.after(row);
    this.#renew(row, true);
  }

  // the numbers, the ends and, after a move, the words for a screen reader
  #renew(row, say) {
    const rows = [...this.querySelectorAll('.sort-row')];
    rows.forEach((r, i) => {
      r.querySelector('.sort-n').textContent = String(i + 1);
      const up = r.querySelector('button[value$=":up"]'), down = r.querySelector('button[value$=":down"]');
      if (up) up.disabled = i === 0;
      if (down) down.disabled = i === rows.length - 1;
    });
    if (say && row) {
      const status = this.querySelector('[role="status"]');
      if (status) status.textContent = (this.dataset.moved || '').replace('{n}', String(rows.indexOf(row) + 1));
    }
  }
}

customElements.define('b-sortable', BSortable);
