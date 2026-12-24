// The "Check for updates now" button of the updates page (stopgap: belongs in base (CODE-07), a button that shows it is working). The check asks the registries and takes a few seconds; without this the page seems to do nothing.
// The moment its form is sent, every key that names the form says what is going on (the words come from the page, I18N-01), is marked aria-busy and cannot be pressed again.
(() => {
  const word = document.querySelector('.upd-busy')?.textContent;
  document.getElementById('upd-check')?.addEventListener('submit', () => {
    if (!word) return;
    requestAnimationFrame(() => {
      for (const button of document.querySelectorAll('button[form="upd-check"]')) {
        button.setAttribute('aria-busy', 'true');
        button.disabled = true;
        const label = [...button.childNodes].reverse().find((n) => n.nodeType === 3 || (n.nodeType === 1 && !n.matches('.icon')));
        if (label) label.textContent = word;
      }
    });
  });
})();
