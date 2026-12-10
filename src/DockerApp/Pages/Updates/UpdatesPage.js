// The "Fetch the newest" button of the updates page (stopgap: belongs in base (CODE-07), a button that shows it is working). The check asks the registries and takes a few seconds; without this the page seems to do nothing.
// The moment the form is sent the button says what is going on (its words come from the page, I18N-01), is marked aria-busy and cannot be pressed again; the answer is the line "N updates found" the page shows afterwards.
(() => {
  const word = document.querySelector('.upd-busy')?.textContent;
  for (const form of document.querySelectorAll('form[action="/updates"]')) {
    form.addEventListener('submit', () => {
      const button = form.querySelector('button[type=submit]');
      if (!button || !word) return;
      requestAnimationFrame(() => {
        button.setAttribute('aria-busy', 'true');
        button.disabled = true;
        const label = [...button.childNodes].reverse().find((n) => n.nodeType === 3 || (n.nodeType === 1 && !n.matches('.icon')));
        if (label) label.textContent = word;
      });
    });
  }
})();
