// <b-framebar>: the height of the bar at the bottom of the frame (BaseAppOptions.FrameBar). While the bar is shown the root carries data-frame-bar and --frame-bar its height, so the page keeps that room and the
// other floating bars stand above it (FrameBar.css). Without this script the bar stays hidden (the app shows it by script).
customElements.define('b-framebar', class extends HTMLElement {
  #watch = null;

  connectedCallback() {
    const bar = this.closest('.frame-bar');
    if (!bar || !('ResizeObserver' in window)) return;
    const root = document.documentElement;
    this.#watch = new ResizeObserver(() => {
      const height = bar.hidden ? 0 : bar.offsetHeight;
      root.toggleAttribute('data-frame-bar', height > 0);
      if (height > 0) root.style.setProperty('--frame-bar', height + 'px'); else root.style.removeProperty('--frame-bar');
    });
    this.#watch.observe(bar);
  }

  disconnectedCallback() { this.#watch?.disconnect(); }

  connectedMoveCallback() {}       // moved with the living bar over a soft page change: nothing starts again
});
