// <b-marked>: a text field whose recognised words an app's script can mark (CODE-06). Without this script the field is a plain field. The mirror sits BEHIND the field and is
// aria-hidden; its text is transparent, only the marked words are drawn (a soft highlight), so typing, the caret and the placeholder are never hidden. The app answers the event
// "marks" on the field: detail = { text, marks: [] }, a listener pushes { from, length } synchronously. Text goes into the mirror with textContent only (SEC-05).

const COPY = ['fontFamily', 'fontSize', 'fontWeight', 'fontStyle', 'fontVariantNumeric', 'letterSpacing', 'wordSpacing', 'textTransform', 'textIndent', 'tabSize', 'textAlign',
  'paddingTop', 'paddingLeft', 'paddingBottom'];

class BMarked extends HTMLElement {
  #field = null;
  #mirror = null;
  #on = () => this.#paint();
  #scroll = () => this.#sync();
  #reset = () => setTimeout(() => this.#paint(), 0);

  connectedCallback() {
    if (this.#field) return;
    const field = this.querySelector('.mf-input');
    const box = this.querySelector('.mf-box');
    if (!field || !box) return;
    this.#field = field;
    this.#mirror = document.createElement('div');
    this.#mirror.className = 'mf-mirror';
    this.#mirror.setAttribute('aria-hidden', 'true');
    box.prepend(this.#mirror);
    this.classList.add('mf-js');
    field.addEventListener('input', this.#on);
    field.addEventListener('scroll', this.#scroll);
    field.form?.addEventListener('reset', this.#reset);
    this.#paint();
  }

  disconnectedCallback() {
    const field = this.#field;
    if (!field) return;
    field.removeEventListener('input', this.#on);
    field.removeEventListener('scroll', this.#scroll);
    field.form?.removeEventListener('reset', this.#reset);
    this.#mirror.remove();
    this.#field = this.#mirror = null;
    this.classList.remove('mf-js');
  }

  // the mirror takes the field's own type, padding and line height, so a marked word sits exactly under the typed one
  #look() {
    const field = this.#field, m = this.#mirror, cs = getComputedStyle(field);
    const area = field.tagName === 'TEXTAREA';
    for (const k of COPY) m.style[k] = cs[k];
    m.style.paddingRight = (parseFloat(cs.paddingRight) + (field.offsetWidth - field.clientWidth - parseFloat(cs.borderLeftWidth) - parseFloat(cs.borderRightWidth))) + 'px';
    m.style.whiteSpace = area ? 'pre-wrap' : 'pre';
    m.style.overflowWrap = area ? cs.overflowWrap : 'normal';
    m.style.wordBreak = cs.wordBreak;
    // one line: the text is centred in the field by the browser, so the mirror's line is as high as the field's inside
    m.style.lineHeight = area ? cs.lineHeight : (field.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom)) + 'px';
  }

  #paint() {
    const field = this.#field;
    if (!field) return;
    const text = field.value;
    // a line that grows (MarkedField.Grows), in a browser that does not size a field by its content
    if (field.parentElement.classList.contains('grows') && !CSS.supports('field-sizing', 'content')) { field.style.height = 'auto'; if (field.scrollHeight) field.style.height = field.scrollHeight + 'px'; }
    const detail = { text, marks: [] };
    field.dispatchEvent(new CustomEvent('marks', { detail, bubbles: true }));
    const ranges = [];
    for (const m of Array.isArray(detail.marks) ? detail.marks : []) {
      const from = Math.max(0, Math.trunc(Number(m?.from))), to = Math.min(text.length, from + Math.trunc(Number(m?.length)));
      if (Number.isFinite(from) && Number.isFinite(to) && to > from) ranges.push([from, to]);
    }
    ranges.sort((a, b) => a[0] - b[0]);
    const nodes = [];
    let pos = 0;
    for (const [from, to] of ranges) {
      if (from < pos) continue;
      nodes.push(text.slice(pos, from));
      const s = document.createElement('span');
      s.className = 'mf-mark';
      s.textContent = text.slice(from, to);
      nodes.push(s);
      pos = to;
    }
    nodes.push(text.slice(pos) + ' ');
    this.#look();
    this.#mirror.replaceChildren(...nodes);
    this.#sync();
  }

  #sync() {
    this.#mirror.scrollTop = this.#field.scrollTop;
    this.#mirror.scrollLeft = this.#field.scrollLeft;
  }
}

customElements.define('b-marked', BMarked);
