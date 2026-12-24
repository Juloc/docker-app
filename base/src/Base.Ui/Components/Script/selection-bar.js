// The bar of chosen rows (Table.js, DayList.js): the count, a copy of every bulk button (they keep their form, name and value) and a cross, in one line. What does not fit goes into its "⋮" one key at a time, the plain keys
// first and the red ones last, so nothing lies over anything; the count and the cross never move. The words come from the host's data- attributes.
import { h, icon, word } from './dom.js';

let made = 0;

export function selectionBar(host, buttons, clear) {
  const red = (k) => k.matches('.dgo, .solid, .danger-ink');
  const keys = [...buttons].map((b) => b.cloneNode(true));
  const looks = keys.map((k) => k.className);
  const id = 'b-selection-more-' + ++made;
  const text = h('span', { class: 'selection-bar-text', 'aria-live': 'polite' });
  const more = h('button', { class: 'btn ghost icon-only page-more-btn', type: 'button', popovertarget: id, 'aria-haspopup': 'menu', 'aria-label': word(host, 'more'), title: word(host, 'more') }, icon(host, 'more'));
  const menu = h('div', { class: 'menu act-menu', id, popover: true });
  const cross = h('button', { class: 'btn icon-only', type: 'button', 'aria-label': word(host, 'clear'), title: word(host, 'clear') }, icon(host, 'x'));
  cross.addEventListener('click', clear);
  const bar = h('div', { class: 'selection-bar', role: 'region' }, text, more, menu, cross);
  document.body.append(bar);

  const fit = () => {
    keys.forEach((k, i) => { k.className = looks[i]; bar.insertBefore(k, red(k) ? cross : more); });
    more.hidden = true;
    const movable = [...keys.filter(red), ...keys.filter((k) => !red(k))];
    while (movable.length && bar.scrollWidth > bar.clientWidth + 1) {
      const k = movable.pop();
      k.className = red(k) ? 'menu-item danger' : 'menu-item';
      menu.prepend(k);
      more.hidden = false;
    }
  };
  let frame = 0;
  const again = () => { cancelAnimationFrame(frame); frame = requestAnimationFrame(fit); };      // after the browser has laid the new size out
  addEventListener('resize', again);

  return {
    say(words) { text.textContent = words; fit(); },
    remove() { removeEventListener('resize', again); cancelAnimationFrame(frame); bar.remove(); },
  };
}
