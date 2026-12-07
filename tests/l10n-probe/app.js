// Probe for page translations: one marked heading, one placeholder, one line written by script with t(),
// and a counter for languagechange events. tests/l10n-probe/check.py reads them back.
var changes = 0;

function render() {
  document.getElementById('cost').textContent = t('Repair costs ${0}', 250);
  document.getElementById('state').textContent = navigator.language + ' / ' + changes;
}

window.addEventListener('languagechange', function () {
  changes++;
  render();
});

render();
