// <b-tasksheet>: an opened task whose words are changed where they stand (TaskSheet.Title, Note; decision 1031). Enter in the title leaves it, which saves it (AutoSave.js); a browser that does not size a field by its content gets the
// height from here. The page the task opens over loads this file (TaskRow), because a card brings no scripts of its own. Without it the words are plain fields with a save key.
import './AutoSave.js';

class BTaskSheet extends HTMLElement {
  #key = (e) => { if (e.key === 'Enter' && !e.isComposing && e.target.matches('.ts-title')) { e.preventDefault(); e.target.blur(); } };
  #grow = () => { for (const a of this.querySelectorAll('.ts-edit > textarea')) { a.style.height = 'auto'; if (a.scrollHeight) a.style.height = a.scrollHeight + 'px'; } };

  connectedCallback() {
    this.addEventListener('keydown', this.#key);
    if (CSS.supports('field-sizing', 'content')) return;
    this.addEventListener('input', this.#grow);
    requestAnimationFrame(this.#grow);
  }

  disconnectedCallback() {
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('input', this.#grow);
  }
}
customElements.define('b-tasksheet', BTaskSheet);
