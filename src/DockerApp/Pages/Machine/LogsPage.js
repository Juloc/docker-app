// The chooser of /logs sends its form when the container is changed (CODE-06). Without this file the "Show" button does the same.
for (const pick of document.querySelectorAll('[data-logs-pick]')) pick.addEventListener('change', () => pick.form.requestSubmit());
