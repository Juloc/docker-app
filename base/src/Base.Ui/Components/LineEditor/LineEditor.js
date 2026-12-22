// <b-lines>: what the line editor of the base does with script (CODE-06). Without it the editor is a plain part of the page's form: every row posts its fields, its position (..._o) and its tick "remove" (..._x), one spare row
// is in view and the next save brings the next one. With it:
//  1. "+ line" shows the next spare row (they are written hidden), and the tick "remove" is an x button that takes the row out of view and ticks the field (the post still carries it, so the server skips the row);
//  2. a row moves up and down among the rows in view; the position fields are renumbered in the order of the page, which is what the server sorts by; a status line says where the row went (data-moved, with {n});
//  3. the sum of the money column (the inputs with data-sum, rows in view only) follows what is typed, in the page language (a decimal comma or point; "1.234,50" and "1,234.50" both read right).
class BLines extends HTMLElement {
  #onClick = (e) => {
    const button = e.target.closest('button[data-add], button[data-remove], button[data-move]');
    if (!button || !this.contains(button)) return;
    const row = button.closest('.ln-row');
    if (button.hasAttribute('data-add')) {
      const next = this.#spares()[0];
      if (next) { next.hidden = false; next.querySelector('input:not([type=hidden]), select')?.focus(); }
      this.#renew(null);
    } else if (button.hasAttribute('data-remove') && row) {
      const tick = row.querySelector('.line-tick input');
      if (tick) tick.checked = true;
      row.classList.add('removed');
      row.hidden = true;
      this.#renew(null);
      this.querySelector('button[data-add]:not([hidden])')?.focus();
    } else if (button.dataset.move && row) {
      const up = button.dataset.move === 'up';
      const rows = this.#rows(false);
      const at = rows.indexOf(row);
      const other = rows[at + (up ? -1 : 1)];
      if (!other) return;
      if (up) other.before(row); else other.after(row);
      this.#renew(row);
      (row.querySelector(`[data-move="${button.dataset.move}"]:not(:disabled)`) ?? row.querySelector('[data-move]:not(:disabled)'))?.focus();
    }
  };
  #onInput = () => this.#sum();

  connectedCallback() {
    this.classList.add('armed');
    this.addEventListener('click', this.#onClick);
    this.addEventListener('input', this.#onInput);
    this.addEventListener('change', this.#onInput);
    for (const el of this.querySelectorAll('.line-x[hidden], .line-move[hidden]')) el.hidden = false;
    for (const tick of this.querySelectorAll('.line-tick input:checked')) tick.closest('.ln-row')?.classList.add('removed');
    // a row that came back ticked from a refused save stays out of view, but the tick is still in the form
    for (const row of this.querySelectorAll('.ln-row.removed')) row.hidden = true;
    this.#renew(null);
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    this.removeEventListener('input', this.#onInput);
    this.removeEventListener('change', this.#onInput);
  }

  #spares() { return [...this.querySelectorAll('.ln-row.spare[hidden]')]; }
  #rows(all) { return [...this.querySelectorAll('.ln-row')].filter((r) => all || !r.hidden); }

  #renew(moved) {
    [...this.querySelectorAll('.ln-row')].forEach((r, i) => {
      const o = r.querySelector('input[data-order]');
      if (o) o.value = String(i + 1);
    });
    const rows = this.#rows(false);
    rows.forEach((r, i) => {
      const up = r.querySelector('[data-move="up"]'), down = r.querySelector('[data-move="down"]');
      if (up) up.disabled = i === 0;
      if (down) down.disabled = i === rows.length - 1;
    });
    const add = this.querySelector('button[data-add]');
    if (add) add.hidden = this.#spares().length === 0;
    if (moved) {
      const status = this.querySelector('[role="status"].sr-only');
      if (status) status.textContent = (this.dataset.moved || '').replace('{n}', String(rows.indexOf(moved) + 1));
    }
    this.#sum();
  }

  // the sum is written the way the server wrote its own (data of the first text): the decimal mark, a group mark when it used one, and the suffix
  #style = null;
  #sum() {
    const out = this.querySelector('.lines-foot-sum');
    if (!out) return;
    const lang = document.documentElement.lang || undefined;
    if (!this.#style) {
      const suffix = out.dataset.suffix || '';
      const first = suffix && out.textContent.endsWith(suffix) ? out.textContent.slice(0, -suffix.length).trim() : out.textContent.trim();
      const m = /[.,](\d{1,2})$/.exec(first);
      const own = new Intl.NumberFormat(lang).formatToParts(1000.5);
      const dec = m ? first[m.index] : own.find((p) => p.type === 'decimal')?.value ?? '.';
      const other = dec === ',' ? '.' : ',';
      this.#style = { dec, group: first.includes(other) ? other : '', suffix };
    }
    const { dec, group, suffix } = this.#style;
    let total = 0;
    for (const input of this.querySelectorAll('.ln-row:not([hidden]) input[data-sum]')) total += BLines.parse(input.value, lang);
    let [whole, frac] = (Math.round(total * 100) / 100).toFixed(2).split('.');
    if (group) whole = whole.replace(/\B(?=(\d{3})+(?!\d))/g, group);
    out.textContent = whole + dec + frac + (suffix ? ` ${suffix}` : '');
  }

  // "1.234,50", "1,234.50", "12,5", "12.5", "1,234" (a thousand in English, a decimal in German), "2 €": the number, or 0
  static parse(value, lang) {
    const s = String(value).trim().replace(/[^\d.,+-]/g, '');
    if (!s) return 0;
    const lastComma = s.lastIndexOf(','), lastPoint = s.lastIndexOf('.');
    let dec = '';
    if (lastComma >= 0 && lastPoint >= 0) dec = lastComma > lastPoint ? ',' : '.';
    else if (lastComma >= 0 || lastPoint >= 0) {
      const ch = lastComma >= 0 ? ',' : '.';
      const parts = s.split(ch);
      if (parts.length === 2) {
        const own = new Intl.NumberFormat(lang).formatToParts(1.1).find((p) => p.type === 'decimal')?.value;
        dec = parts[1].length === 3 && ch !== own ? '' : ch;
      }
    }
    let clean = dec ? s.split(dec === ',' ? '.' : ',').join('') : s.replace(/[.,]/g, '');
    if (dec) clean = clean.replace(dec, '.');
    const n = parseFloat(clean);
    return Number.isFinite(n) ? n : 0;
  }
}

customElements.define('b-lines', BLines);
