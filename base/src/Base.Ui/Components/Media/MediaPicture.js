// <b-picture> stands right after a picture of a media part (a cover, a still, a banner). Until the picture is there the ground under it shows (the calm surface of the box), never white. Without this
// script the picture simply appears. With it a picture that is still loading is kept unseen until it is whole and then fades in; one that is there already, or comes at once from the browser's own store, does not fade, and
// nothing fades for a person who prefers less motion (the stylesheet).
const AT_ONCE_MS = 80;

class BPicture extends HTMLElement {
  #stop = null;

  connectedCallback() {
    const img = this.previousElementSibling;
    if (!(img instanceof HTMLImageElement) || img.complete) return;
    const since = performance.now();
    this.#stop = new AbortController();
    img.classList.add('coming');
    const show = (event) => {
      this.#stop?.abort();
      const took = performance.getEntriesByName(img.currentSrc).at(-1)?.duration ?? performance.now() - since;      // the time of the load itself: a lazy picture waited below the window before it
      if (event.type === 'load' && took > AT_ONCE_MS && !matchMedia('(prefers-reduced-motion: reduce)').matches) {       // without the animation its end would never come to take the class away
        img.classList.add('fading');
        img.addEventListener('animationend', () => img.classList.remove('fading'), { once: true });
      }
      img.classList.remove('coming');
    };
    img.addEventListener('load', show, { signal: this.#stop.signal });
    img.addEventListener('error', show, { signal: this.#stop.signal });
  }

  disconnectedCallback() {
    this.#stop?.abort();
    this.previousElementSibling?.classList.remove('coming', 'fading');
  }
}

customElements.define('b-picture', BPicture);
