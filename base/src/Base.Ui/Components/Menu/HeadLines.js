// The lines a page's script puts into the shell's one "⋮" (the head menu of a phone), for state that changes without a reload (a sort or a view of an explorer). The server writes an empty hidden group
// (<b-headlines class="menu-group" data-script-lines hidden>) only when the page asked for it (PageBody.HeadMenuSlot); this file is loaded only then. A page calls
//   window.baseHeadMenu.set([{ icon, label, checked?, danger?, href? }, '-', ...])
// '-' is a separator; set([]) hides the group. A line without href is a button: it closes the menu and fires `base-head-line` on document with { detail: { index } } (the place in the array). Every text is set with
// textContent and every icon is a <use href> of the page's own icon file (SEC-05): nothing here is markup. Without script the group stays hidden and the page has its own lines (PAGE-01).
import { h, icon } from './dom.js';

// an address only of this origin, plain http(s): never a javascript: or data: address
const own = (href) => {
  try { const u = new URL(href, location.href); return (u.protocol === 'https:' || u.protocol === 'http:') && u.origin === location.origin; } catch { return false; }
};

const close = (el) => {
  const menu = el.closest('[popover]');
  try { menu?.hidePopover(); } catch { /* not open */ }
};

function line(host, spec, index) {
  const name = typeof spec.icon === 'string' && /^[a-z0-9-]{1,40}$/.test(spec.icon) ? spec.icon : null;
  const inside = [
    name ? icon(host, name) : null,
    h('span', { class: 'grow', text: String(spec.label ?? '') }),
    spec.checked ? icon(host, 'check') : null,
  ];
  const cls = 'menu-item' + (spec.danger ? ' danger' : '');
  if (typeof spec.href === 'string' && own(spec.href)) return h('a', { class: cls, href: spec.href, role: 'menuitem', 'aria-current': spec.checked ? 'true' : null }, ...inside);
  const button = h('button', { class: cls, type: 'button', role: 'menuitemcheckbox', 'aria-checked': String(!!spec.checked) }, ...inside);
  button.addEventListener('click', () => {
    close(button);
    document.dispatchEvent(new CustomEvent('base-head-line', { detail: { index } }));
  });
  return button;
}

class BHeadLines extends HTMLElement {
  set(lines) {
    const list = Array.isArray(lines) ? lines : [];
    if (list.length === 0) { this.replaceChildren(); this.hidden = true; return; }
    const nodes = list.map((spec, index) => spec === '-' ? h('div', { class: 'menu-sep', role: 'separator' }) : (spec && typeof spec === 'object' ? line(this, spec, index) : null));
    // a line between the lines the server wrote and these
    const prev = this.previousElementSibling;
    if (prev && prev.className !== 'menu-sep') nodes.unshift(h('div', { class: 'menu-sep', role: 'separator' }));
    this.replaceChildren(...nodes.filter(Boolean));
    this.hidden = false;
  }
}
customElements.define('b-headlines', BHeadLines);

window.baseHeadMenu = { set(lines) { document.querySelector('b-headlines')?.set(lines); } };
