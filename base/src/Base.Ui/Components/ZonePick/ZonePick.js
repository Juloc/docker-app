// <b-zonepick>: chooses the time zone of the browser in the select inside it, once (CODE-06). Without this script nothing happens: the select keeps the server's start and the line under it asks the person to choose. The line's detected-text comes from the server
// (data-found, with {zone} where the name goes), so no word of a person lives here (I18N-01); nothing is made into markup (SEC-05).
class BZonePick extends HTMLElement {
  connectedCallback() {
    const select = this.querySelector('select');
    const hint = this.querySelector('.field-hint');
    let zone = '';
    try { zone = Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch { return; }
    if (!select || !zone || !/^[A-Za-z0-9_+\/-]{1,60}$/.test(zone)) return;
    let option = [...select.options].find((o) => o.value === zone);
    if (!option) {
      option = document.createElement('option');
      option.value = zone;
      option.textContent = zone.replace(/_/g, ' ');
      select.append(option);
    }
    // a zone that was posted and is chosen already (the person came back to this step) is theirs: it is not overwritten
    if (!this.hasAttribute('data-kept')) {
      select.value = zone;
      select.dispatchEvent(new Event('change', { bubbles: true }));       // the picker over the select shows it
    }
    if (hint && this.dataset.found) hint.textContent = this.dataset.found.replace('{zone}', zone.replace(/_/g, ' '));
  }
}

customElements.define('b-zonepick', BZonePick);
