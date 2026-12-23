// The value in the head of a FoldRow (decision 946) follows its fields while the person changes them. The words are the fields' own: the label of an option, a switch or a radio, or the typed text.
const SKIP = new Set(['hidden', 'file', 'password', 'submit', 'button', 'reset', 'image']);
const labelOf = (el) => (el.labels && el.labels[0] ? el.labels[0].textContent.trim() : '');

// the words of one control, or '' when it says nothing (off, empty, the empty option)
export function wordsOf(el, lang) {
  if (SKIP.has(el.type)) return '';
  if (el.tagName === 'SELECT') return [...el.selectedOptions].filter((o) => o.value !== '').map((o) => o.textContent.trim()).join(', ');
  if (el.type === 'checkbox' || el.type === 'radio') return el.checked ? labelOf(el) : '';
  const value = el.value.trim();
  if (!value || el.type !== 'date') return value;
  const day = new Date(value + 'T00:00:00Z');
  return Number.isNaN(day.getTime()) ? value : new Intl.DateTimeFormat(lang || undefined, { dateStyle: 'medium', timeZone: 'UTC' }).format(day);
}

// several selects are one list in the reader's language ("A, B und C"); different kinds stand apart with a dot
export function join(parts, lang) {
  if (parts.length < 2) return parts[0]?.words || '';
  if (parts.every((p) => p.select)) return new Intl.ListFormat(lang || undefined, { type: 'conjunction' }).format(parts.map((p) => p.words));
  return parts.map((p) => p.words).join(' · ');
}

if (typeof customElements !== 'undefined') {
  customElements.define('b-foldrow', class extends HTMLElement {
    #stop = null;

    connectedCallback() {
      this.#stop = new AbortController();
      const show = () => this.#show();
      this.addEventListener('input', show, { signal: this.#stop.signal });
      this.addEventListener('change', show, { signal: this.#stop.signal });
    }

    disconnectedCallback() { this.#stop?.abort(); }

    #show() {
      const value = this.querySelector('.fr-v');
      const body = this.querySelector('.fr-b');
      if (!value || !body) return;
      const lang = document.documentElement.lang;
      const parts = [...body.querySelectorAll('select, input, textarea')].filter((el) => !el.disabled).map((el) => ({ words: wordsOf(el, lang), select: el.tagName === 'SELECT' })).filter((p) => p.words);
      const words = join(parts, lang);
      value.classList.toggle('none', !words);
      value.textContent = words || this.dataset.none || '';
    }
  });
}
