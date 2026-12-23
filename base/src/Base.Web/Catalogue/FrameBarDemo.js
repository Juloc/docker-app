// <b-bardemo>: the content of the catalogue's demo bar. It shows the bar, keeps it alive while the number runs, and counts the seconds; the key stops and starts it. The number lives in this element, which a
// soft page change keeps.
customElements.define('b-bardemo', class extends HTMLElement {
  #seconds = 0;
  #timer = 0;

  connectedCallback() {
    this.addEventListener('click', this.#key);
    const bar = this.closest('.frame-bar');
    if (!bar) return;
    bar.hidden = false;
    bar.dataset.keepOn = '';
    this.#run();
  }

  disconnectedCallback() { this.removeEventListener('click', this.#key); clearInterval(this.#timer); this.#timer = 0; }

  #run() {
    clearInterval(this.#timer);
    this.#timer = setInterval(() => { this.querySelector('.bar-demo-n').textContent = String(++this.#seconds); }, 1000);
  }

  #key = (e) => {
    if (!e.target.closest('button')) return;
    const bar = this.closest('.frame-bar');
    if (this.#timer) { clearInterval(this.#timer); this.#timer = 0; delete bar.dataset.keepOn; } else { bar.dataset.keepOn = ''; this.#run(); }
  };
});
