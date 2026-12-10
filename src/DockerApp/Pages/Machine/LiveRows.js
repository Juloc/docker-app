// The notice "list changed, reload" of the containers and stacks lists. The base's live table changes the values of cells only; when the number of containers differs from the page's, the stream's event "rows" says so and the notice shows.
// Without script nothing is shown. No text of ours lives here (I18N-01).
import { subscribe } from '../c/stream.js';

for (const notice of document.querySelectorAll('.live-changed[data-rows]')) {
  subscribe(notice.dataset.stream, 'rows', (data) => notice.classList.toggle('on', String(data).trim() !== notice.dataset.rows));
}
