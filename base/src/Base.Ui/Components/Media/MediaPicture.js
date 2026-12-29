// <b-picture> stands right after a picture of a media part (a cover, a still, a banner). Until the picture is there the ground under it shows (the calm surface of the box), never white. Without this
// script the picture simply appears. With it a picture in the window that is still loading is kept unseen until it is whole and then fades in; one that is there already, or comes at once from the browser's own store, does not fade, and
// nothing fades for a person who prefers less motion (the stylesheet). A picture that cannot be loaded goes, and its box is the tile of a title without a picture: the ground and the sign of its kind (data-sign).
import { drawn } from './dom.js';
import { still } from './glide.js';
const AT_ONCE_MS = 80;

function lose(img, address) {
  img.classList.add('lost');
  if (!address) return;
  const sign = drawn(address);
  sign.classList.add('pic-sign');
  img.before(sign);
}

class BPicture extends HTMLElement {
  #stop = null;

  connectedCallback() {
    const img = this.previousElementSibling;
    if (!(img instanceof HTMLImageElement)) return;
    if (img.complete) {
      if (img.currentSrc && !img.naturalWidth) img.decode().catch(() => lose(img, this.dataset.sign));      // no width alone is no fault: a drawing (SVG) may have none
      return;
    }
    const since = performance.now(), box = img.getBoundingClientRect();
    const near = box.bottom > 0 && box.right > 0 && box.top < innerHeight && box.left < innerWidth;      // one below or beside the window is left as it is: a lazy one is not even asked for yet, and nothing goes from a page (decision 878)
    this.#stop = new AbortController();
    if (near) img.classList.add('coming');
    const show = (event) => {
      this.#stop?.abort();
      const took = performance.getEntriesByName(img.currentSrc).at(-1)?.duration ?? performance.now() - since;      // the time of the load itself: a lazy picture waited below the window before it
      if (event.type === 'load' && near && took > AT_ONCE_MS && !still()) {       // without the animation its end would never come to take the class away
        img.classList.add('fading');
        img.addEventListener('animationend', () => img.classList.remove('fading'), { once: true });
      }
      img.classList.remove('coming');
      if (event.type === 'error') lose(img, this.dataset.sign);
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
