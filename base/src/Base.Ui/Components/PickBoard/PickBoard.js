// <b-pickboard>: the switches of the tiles. What is on adds up into [data-pick-sum], and every link with data-pick-keep carries what is off (off=a,b), so it is still off on the next page. Without script the switches
// are check boxes of the form and nothing here is needed.
function update() {
  let sum = 0;
  const off = [], marked = {};
  for (const tile of document.querySelectorAll('.tboard-tile')) {
    const box = tile.querySelector('.tboard-switch input');
    tile.classList.toggle('off', !!box && !box.checked);
    if (box && !box.checked) { off.push(box.value); continue; }
    const count = Number(tile.dataset.count) || 0;
    sum += count;
    if (tile.dataset.mark) marked[tile.dataset.mark] = (marked[tile.dataset.mark] || 0) + count;
  }
  const format = new Intl.NumberFormat(document.documentElement.lang || undefined);
  for (const el of document.querySelectorAll('[data-pick-sum]')) el.textContent = format.format(el.dataset.pickSum ? marked[el.dataset.pickSum] || 0 : sum);
  for (const el of document.querySelectorAll('[data-pick-need]')) el.disabled = sum === 0;
  for (const link of document.querySelectorAll('a[data-pick-keep], .tboard-tile a.tboard-open')) {
    const url = new URL(link.href, location.href);
    if (off.length) url.searchParams.set('off', off.join(',')); else url.searchParams.delete('off');
    link.href = url.pathname + url.search;
  }
  const here = new URL(location.href);
  if (off.length) here.searchParams.set('off', off.join(',')); else here.searchParams.delete('off');
  history.replaceState(history.state, '', here);
}

class BPickBoard extends HTMLElement {
  #on = (e) => { if (e.target.closest?.('.tboard-switch')) update(); };
  connectedCallback() { this.addEventListener('change', this.#on); }
  disconnectedCallback() { this.removeEventListener('change', this.#on); }
}

customElements.define('b-pickboard', BPickBoard);
