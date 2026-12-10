// The Calls app: the incoming-call screen, this save's call history and the ringtone settings. Everything it shows
// comes from s1.call('calls.state') and the 'calls.changed' event; it keeps no state of its own beyond the tab.

let state = null;
let tab = 'recent';

const $ = (id) => document.getElementById(id);

function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}

function avatar(picture, name, big) {
  const box = el('div', big ? 'avatar big' : 'avatar');
  if (picture) {
    const img = document.createElement('img');
    img.setAttribute('src', picture);
    box.appendChild(img);
  } else {
    box.appendChild(el('div', 'initial', (name || '?').trim().charAt(0).toUpperCase()));
  }
  return box;
}

// The game's clock is HHMM on a 24-hour day; the phone's status bar shows it as 12-hour time.
function clock(hhmm) {
  const h = Math.floor(hhmm / 100), m = hhmm % 100;
  const h12 = h % 12 === 0 ? 12 : h % 12;
  return h12 + ':' + String(m).padStart(2, '0') + ' ' + (h < 12 ? 'AM' : 'PM');
}

function when(day, time) {
  const ago = state.today - day;
  const date = ago <= 0 ? t('Today') : ago === 1 ? t('Yesterday') : t('{0} days ago', ago);
  return date + ', ' + clock(time);
}

function outcomeText(outcome) {
  if (outcome === 'missed') return t('Missed');
  if (outcome === 'declined') return t('Declined');
  return t('Answered');
}

function renderTabs() {
  $('tab-recent').classList.toggle('active', tab === 'recent');
  $('tab-ringtone').classList.toggle('active', tab === 'ringtone');
  $('pane-recent').classList.toggle('hidden', tab !== 'recent');
  $('pane-ringtone').classList.toggle('hidden', tab !== 'ringtone');
}

function renderHistory() {
  const list = $('history');
  list.replaceChildren();
  const entries = state.history || [];
  $('history-empty').classList.toggle('hidden', entries.length > 0);
  list.classList.toggle('hidden', entries.length === 0);
  for (const e of entries) {
    const row = el('div', 'call');
    row.appendChild(avatar(e.picture, e.caller, false));
    const who = el('div', 'who');
    who.appendChild(el('div', e.outcome === 'missed' ? 'caller missed' : 'caller', e.caller));
    who.appendChild(el('div', 'outcome', outcomeText(e.outcome)));
    row.appendChild(who);
    row.appendChild(el('div', 'when', when(e.day, e.time)));
    list.appendChild(row);
  }
}

function renderTones() {
  const list = $('tones');
  list.replaceChildren();
  for (const tone of state.ringtones || []) {
    const row = el('button', tone.id === state.settings.ringtone ? 'tone active' : 'tone');
    row.id = 'tone-' + tone.id;
    row.appendChild(el('div', 'dot'));
    row.appendChild(el('div', 'tone-name', tone.builtIn ? t(tone.name) : tone.name));
    if (!tone.builtIn) row.appendChild(el('div', 'tone-from', t('From a mod')));
    row.addEventListener('click', () => {
      s1.call('calls.ringtone', tone.id);
      s1.call('calls.preview', tone.id);
      refresh();
    });
    list.appendChild(row);
  }

  const volume = Math.round((state.settings.volume || 0) * 100);
  $('volume').value = volume;
  $('volume-out').textContent = String(volume);

  const muted = !!state.settings.muted;
  const mute = $('mute');
  mute.textContent = muted ? t('Ringer off') : t('Ringer on');
  mute.classList.toggle('on', muted);
  $('mute-hint').textContent = muted ? t('Calls show without a sound.') : '';
}

function renderIncoming() {
  const call = state.ringing;
  const box = $('incoming');
  box.classList.toggle('hidden', !call);
  if (!call) return;
  const slot = $('in-avatar');
  slot.replaceChildren();
  const pic = avatar(call.picture, call.caller, true);
  for (const child of Array.from(pic.children)) slot.appendChild(child);
  $('in-name').textContent = call.caller;
}

function render() {
  if (!state) return;
  renderTabs();
  renderHistory();
  renderTones();
  renderIncoming();
}

function refresh() {
  try { state = JSON.parse(s1.call('calls.state')); }
  catch (e) { console.error('calls: the state could not be read: ' + e.message); return; }
  render();
}

$('tab-recent').addEventListener('click', () => { tab = 'recent'; renderTabs(); });
$('tab-ringtone').addEventListener('click', () => { tab = 'ringtone'; renderTabs(); });

$('answer').addEventListener('click', () => {
  const answer = s1.call('calls.answer');
  if (answer !== 'ok') console.warn('calls: answer refused: ' + answer);
});
$('decline').addEventListener('click', () => {
  const answer = s1.call('calls.decline');
  if (answer !== 'ok') console.warn('calls: decline refused: ' + answer);
});

$('volume').addEventListener('input', () => { $('volume-out').textContent = String($('volume').value); });
$('volume').addEventListener('change', () => {
  s1.call('calls.volume', String($('volume').value / 100));
  s1.call('calls.preview', state.settings.ringtone);
  refresh();
});
$('mute').addEventListener('click', () => {
  s1.call('calls.muted', state.settings.muted ? 'false' : 'true');
  refresh();
});

s1.on('calls.changed', (payload) => {
  try { state = JSON.parse(payload); }
  catch (e) { console.error('calls: an update could not be read: ' + e.message); return; }
  render();
});

refresh();
