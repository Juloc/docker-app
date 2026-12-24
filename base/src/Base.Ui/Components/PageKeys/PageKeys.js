// <b-keys>: the page's keyboard shortcuts (decision 950, PageKeys.cs). The server names each key with what it presses; this script presses it. The guards are pure functions, tested without a browser
// (tests/Base.Tests/js/page-keys.test.mjs). Without this script nothing acts.

const ARROWS = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down' };

/** The name the server gave a key ("t", "left", "?"), or null for every other key. */
export function keyName(key) {
  if (key === '?') return '?';
  if (ARROWS[key]) return ARROWS[key];
  return typeof key === 'string' && /^[a-z]$/i.test(key) ? key.toLowerCase() : null;
}

/** Whether the person types there: a field, a dropdown, an editable text. */
export function typing(el) {
  if (!el) return false;
  if (el.isContentEditable) return true;
  if (['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName)) return true;
  return ['textbox', 'combobox', 'searchbox', 'spinbutton'].includes(el.getAttribute?.('role'));
}

/** Where the arrow keys mean something of their own. */
export const ARROW_PLACES = '[role=tablist], [role=menu], [role=menubar], [role=listbox], [role=grid], [role=tree], [role=slider], [role=radiogroup], [role=application], video, audio';

/** What is open over the page and takes the keys itself. A toast region (popover="manual") is not one. */
export const OPEN = ['dialog[open]', 'b-sheet[aria-modal]', 'details.menu-wrap[open]', '[popover]:not([popover=manual]):popover-open'];

/**
 * Whether a key press is left alone. `e` is the event, `state` what the page says: off (the person turned the keys off), open (something is open over the page), typing, arrows (the focus is where arrows mean something),
 * active (false: a window of the desk that is not the active one, or a document without the focus).
 */
export function ignored(e, state) {
  const name = keyName(e.key);
  if (!name) return true;
  if (e.ctrlKey || e.metaKey || e.altKey || e.repeat || e.isComposing || e.defaultPrevented) return true;
  if (e.shiftKey && name.length > 1) return true;          // Shift with an arrow selects text
  if (state.off || state.open || state.typing || !state.active) return true;
  return name.length > 1 && state.arrows;
}

function start() {
  const isOpen = () => OPEN.some((selector) => { try { return !!document.querySelector(selector); } catch { return false; } });          // :popover-open is unknown to an old browser

  class BKeys extends HTMLElement {
    #key = (event) => this.#press(event);

    connectedCallback() { document.addEventListener('keydown', this.#key); }

    disconnectedCallback() { document.removeEventListener('keydown', this.#key); }

    #press(event) {
      const name = keyName(event.key);
      if (!name) return;
      const to = name === '?' ? this.querySelector('[data-help]') : this.querySelector(`[data-key="${name}"]`);
      if (!to) return;
      const target = event.target instanceof Element ? event.target : null;
      const window_ = this.closest('.d-win');
      const state = {
        off: document.querySelector('input[name=page_keys]')?.checked === false,
        open: isOpen(),
        typing: typing(target),
        arrows: !!target?.closest(ARROW_PLACES),
        active: document.hasFocus() && (!window_ || window_.classList.contains('focus')),
      };
      if (ignored(event, state)) return;
      const control = to.dataset.press ? document.getElementById(to.dataset.press) : to;
      if (!control) return;
      event.preventDefault();
      control.click();
    }
  }

  customElements.define('b-keys', BKeys);
}

if (typeof customElements !== 'undefined') start();
