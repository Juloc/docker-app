// <b-runs>: a list with runs (Agenda.Runs) that loads more: the next piece comes as a table of its own into the table that stands. Its rows move into the first body, and a run that goes on keeps its one cell, which grows over the new rows, so one band
// with one name runs on. The pager says b-updated right after it added the rows, before the next frame is drawn.
customElements.define('b-runs', class extends HTMLElement {
  #join = (event) => {
    const table = event.target;
    if (!table.matches?.('table.sa')) return;
    const body = table.tBodies[0];
    for (const piece of table.querySelectorAll(':scope > table.sa')) {
      const joined = [];
      for (const cell of piece.querySelectorAll('td[data-run]')) {
        const here = [...body.querySelectorAll('td[data-run]')].findLast((c) => c.dataset.run === cell.dataset.run);
        // only a band that reaches the end of the rows that stand goes on
        if (here && here.parentElement.sectionRowIndex + here.rowSpan === body.rows.length && cell.parentElement.sectionRowIndex === 0) joined.push([here, cell]);
      }
      body.append(...piece.tBodies[0].rows);
      for (const [here, cell] of joined) {
        here.rowSpan += cell.rowSpan;
        here.firstElementChild.classList.toggle('sa-e', cell.firstElementChild.classList.contains('sa-e'));
        cell.remove();
      }
      piece.remove();
    }
  };

  connectedCallback() { this.addEventListener('b-updated', this.#join); }

  disconnectedCallback() { this.removeEventListener('b-updated', this.#join); }
});
