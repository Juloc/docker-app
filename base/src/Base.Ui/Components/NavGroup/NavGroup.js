// <b-navgroup>: a foldable group of the side menu (decision 876). A click on its head opens or closes it; the group of the current page stays open. Without this script a closed head is a link to the group's first place, so every place can be reached. A head with .ng-link (Place.KeepsPlace, decision 1018) stays a link.
class BNavGroup extends HTMLElement {
  #onClick = (e) => {
    const head = e.target.closest('.ng-head:not(.ng-link)');
    if (!head || head.parentElement !== this) return;
    e.preventDefault();
    this.#toggle(head);
  };

  #onKey = (e) => {
    const head = e.target.closest('a.ng-head:not(.ng-link)');
    if (head && head.parentElement === this && e.key === ' ') { e.preventDefault(); this.#toggle(head); }      // a link has Enter by itself; a button has both
  };

  #toggle(head) {
    const open = !this.classList.contains('open') || !!this.querySelector('[aria-current]');
    this.classList.toggle('open', open);
    head.setAttribute('aria-expanded', String(open));
  }

  connectedCallback() {
    this.querySelector('a.ng-head:not(.ng-link)')?.setAttribute('role', 'button');
    this.addEventListener('click', this.#onClick);
    this.addEventListener('keydown', this.#onKey);
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    this.removeEventListener('keydown', this.#onKey);
  }
}

customElements.define('b-navgroup', BNavGroup);
