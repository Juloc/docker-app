// <b-dragdemo>: the chip of the catalogue's example of the drag helper (Drag.js). It follows the pointer inside its box; Escape puts it back. Only for the catalogue.
import { dragGesture } from './Drag.js';

class BDragDemo extends HTMLElement {
  connectedCallback() {
    const chip = this.querySelector('.drag-chip');
    if (!chip) return;
    chip.addEventListener('pointerdown', (e) => {
      if (e.pointerType === 'mouse' && e.button !== 0) return;
      if (e.pointerType !== 'touch') e.preventDefault();
      const box = this.getBoundingClientRect(), at = chip.getBoundingClientRect(), base = { x: at.left - box.left, y: at.top - box.top };
      dragGesture(e, {
        onMove: (p) => { chip.style.translate = `${Math.min(Math.max(p.dx, -base.x), box.width - at.width - base.x)}px ${Math.min(Math.max(p.dy, -base.y), box.height - at.height - base.y)}px`; },
        onEnd: (p, cancelled) => { if (cancelled) chip.style.translate = ''; },
      });
    });
  }
}

customElements.define('b-dragdemo', BDragDemo);
