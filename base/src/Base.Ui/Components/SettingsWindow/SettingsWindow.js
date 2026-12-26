// <b-setfind>: the search over the side list of the settings in a window of the desk (decision 928). Typing leaves the areas whose name or line holds every word, a group's title goes with its last area; Enter opens the first one, Escape empties the
// field. The areas are plain links the server wrote (PAGE-01); nothing is asked and no markup is made (SEC-05).
const fold = (s) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim();

class BSetFind extends HTMLElement {
  connectedCallback() {
    this.addEventListener('input', this.#find);
    this.addEventListener('keydown', this.#key);
    this.querySelector('[aria-current="page"]')?.scrollIntoView({ block: 'nearest' });
  }

  disconnectedCallback() {
    this.removeEventListener('input', this.#find);
    this.removeEventListener('keydown', this.#key);
  }

  #find = () => {
    const words = fold(this.querySelector('input').value).split(/\s+/).filter(Boolean);
    let title = null, any = false;
    for (const n of this.querySelector('.nav-settings').children) {
      if (n.matches('.nav-label')) { if (title) title.hidden = !any; title = n; any = false; continue; }
      const text = fold(n.textContent);
      n.hidden = !words.every((w) => text.includes(w));
      if (!n.hidden) any = true;
    }
    if (title) title.hidden = !any;
  };

  #key = (e) => {
    const field = this.querySelector('input');
    if (e.target !== field) return;
    if (e.key === 'Enter') { e.preventDefault(); this.querySelector('.nav-area:not([hidden])')?.click(); }
    else if (e.key === 'Escape' && field.value) { e.preventDefault(); field.value = ''; this.#find(); }
  };
}

customElements.define('b-setfind', BSetFind);
