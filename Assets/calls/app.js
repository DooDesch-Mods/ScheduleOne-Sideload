// The Calls app: the incoming-call screen, this save's call history with each call's transcript, and the ringtone
// settings. Everything it shows comes from s1.call('calls.state') and the 'calls.changed' event; it keeps only the
// view the player is on.

let state = null;
let view = 'recent';      // recent, tone, detail
let detail = -1;          // index into state.history while view is detail
let breathe = false;
let breatheTimer = null;
let incomingShown = false;

const MODES = ['ring', 'vibrate', 'silent'];

const $ = (id) => document.getElementById(id);

function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}

// Fills an avatar box with the round portrait, or the caller's initial when there is none.
function fillAvatar(box, picture, name) {
  box.replaceChildren();
  box.classList.toggle('has-pic', !!picture);
  if (picture) {
    const img = document.createElement('img');
    img.setAttribute('src', picture);
    box.appendChild(img);
  } else {
    box.appendChild(el('div', 'initial', (name || '?').trim().charAt(0).toUpperCase()));
  }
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

function outcomeIcon(outcome) {
  if (outcome === 'missed') return 'out-missed.png';
  if (outcome === 'declined') return 'out-declined.png';
  return 'out-answered.png';
}

// ------------------------------------------------------------- animation --

// Starts an element in its "before" class and lets the stylesheet's transition carry it to its resting state.
// The class has to be on screen for a frame first, hence the timeout.
function settle(node, cls, delay) {
  node.classList.add(cls);
  setTimeout(() => node.classList.remove(cls), 40 + (delay || 0));
}

// Rows and bubbles come in one after another; past the first few they arrive together so a long list is not slow.
function stagger(nodes) {
  nodes.forEach((n, i) => settle(n, 'pre', Math.min(i, 6) * 55));
}

// ------------------------------------------------------------------ views --

function show(next, fromLeft) {
  if (next === view) return;
  view = next;
  renderViews();
  const page = $('view-' + view);
  page.classList.toggle('from-left', !!fromLeft);
  settle(page, 'enter');
  if (view === 'recent') stagger(Array.from($('history').children));
  if (view === 'detail') stagger(Array.from($('transcript').children));
}

function renderViews() {
  $('view-recent').classList.toggle('hidden', view !== 'recent');
  $('view-tone').classList.toggle('hidden', view !== 'tone');
  $('view-detail').classList.toggle('hidden', view !== 'detail');
  $('nav').classList.toggle('hidden', view === 'detail');
  $('nav-recent').classList.toggle('active', view === 'recent');
  $('nav-tone').classList.toggle('active', view === 'tone');
  $('nav-recent-icon').setAttribute('src', view === 'recent' ? 'nav-recent-on.png' : 'nav-recent.png');
  $('nav-tone-icon').setAttribute('src', view === 'tone' ? 'nav-tone-on.png' : 'nav-tone.png');
}

function renderHistory() {
  const list = $('history');
  list.replaceChildren();
  const entries = state.history || [];
  $('history-empty').classList.toggle('hidden', entries.length > 0);
  list.classList.toggle('hidden', entries.length === 0);
  entries.forEach((e, i) => {
    const row = el('button', 'call rise');
    row.id = 'call-' + i;
    const pic = el('div', 'avatar');
    fillAvatar(pic, e.picture, e.caller);
    row.appendChild(pic);

    const who = el('div', 'who');
    who.appendChild(el('div', e.outcome === 'missed' ? 'caller missed' : 'caller', e.caller));
    const meta = el('div', 'meta');
    const icon = document.createElement('img');
    icon.setAttribute('src', outcomeIcon(e.outcome));
    meta.appendChild(icon);
    meta.appendChild(el('div', 'meta-line', outcomeText(e.outcome) + ' · ' + when(e.day, e.time)));
    who.appendChild(meta);
    row.appendChild(who);

    row.addEventListener('click', () => { detail = i; renderDetail(); show('detail'); });
    list.appendChild(row);
  });
}

function renderDetail() {
  const e = (state.history || [])[detail];
  if (!e) { if (view === 'detail') show('recent', true); return; }
  fillAvatar($('detail-avatar'), e.picture, e.caller);
  $('detail-name').textContent = e.caller;
  $('detail-icon').setAttribute('src', outcomeIcon(e.outcome));
  $('detail-meta').textContent = outcomeText(e.outcome) + ' · ' + when(e.day, e.time);

  const box = $('transcript');
  box.replaceChildren();
  const lines = e.lines || [];
  if (lines.length === 0) {
    box.appendChild(el('div', 'unheard rise', t('This call was not answered.')));
    return;
  }
  for (const line of lines) box.appendChild(el('div', 'bubble rise', line));
}

function renderTones() {
  const list = $('tones');
  list.replaceChildren();
  for (const tone of state.ringtones || []) {
    const row = el('button', tone.id === state.settings.ringtone ? 'tone active' : 'tone');
    row.id = 'tone-' + tone.id;
    const radio = el('div', 'radio');
    radio.appendChild(el('div', 'dot'));
    row.appendChild(radio);
    const text = el('div', 'tone-text');
    text.appendChild(el('div', 'tone-name', tone.builtIn ? t(tone.name) : tone.name));
    if (!tone.builtIn) text.appendChild(el('div', 'tone-from', t('From a mod')));
    row.appendChild(text);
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

  const mode = MODES.indexOf(state.settings.mode) >= 0 ? state.settings.mode : 'ring';
  for (const m of MODES) {
    $('mode-' + m).classList.toggle('active', m === mode);
    $('mode-' + m + '-icon').setAttribute('src', m === mode ? 'mode-' + m + '-on.png' : 'mode-' + m + '.png');
  }
  $('mode-hint').textContent = mode === 'vibrate' ? t('Calls vibrate without a ringtone.')
                             : mode === 'silent' ? t('Calls show without a sound.') : '';
}

function renderIncoming() {
  const call = state.ringing;
  const box = $('incoming');
  box.classList.toggle('hidden', !call);
  if (!call) { incomingShown = false; stopBreathing(); return; }
  fillAvatar($('in-avatar'), call.picture, call.caller);
  $('in-name').textContent = call.caller;
  if (!incomingShown) { incomingShown = true; settle(box, 'pre'); }
  startBreathing();
}

// While the phone rings the rings around the portrait swell and settle and the answer button lifts a little; the
// transitions in app.css do the motion.
function startBreathing() {
  if (breatheTimer != null) return;
  breatheTimer = setInterval(() => {
    breathe = !breathe;
    $('ring-outer').classList.toggle('out', breathe);
    $('ring-inner').classList.toggle('out', breathe);
    $('answer').classList.toggle('nudge', breathe);
  }, 1300);
}

function stopBreathing() {
  if (breatheTimer != null) clearInterval(breatheTimer);
  breatheTimer = null;
}

function render() {
  if (!state) return;
  renderViews();
  renderHistory();
  if (view === 'detail') renderDetail();
  renderTones();
  renderIncoming();
}

function refresh() {
  try { state = JSON.parse(s1.call('calls.state')); }
  catch (e) { console.error('calls: the state could not be read: ' + e.message); return; }
  render();
}

// ----------------------------------------------------------------- wiring --

$('nav-recent').addEventListener('click', () => show('recent'));
$('nav-tone').addEventListener('click', () => show('tone'));
$('back').addEventListener('click', () => show('recent', true));

// Right click and Escape: out of a call's transcript they go back to the list, as on a phone. Anywhere else the
// phone closes the app as usual.
document.body.addEventListener('back', (e) => {
  if (view !== 'detail') return;
  e.preventDefault();
  show('recent', true);
});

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
for (const m of MODES) {
  $('mode-' + m).addEventListener('click', () => {
    const answer = s1.call('calls.mode', m);
    if (answer !== 'ok') console.warn('calls: mode refused: ' + answer);
    refresh();
  });
}

s1.on('calls.changed', (payload) => {
  try { state = JSON.parse(payload); }
  catch (e) { console.error('calls: an update could not be read: ' + e.message); return; }
  render();
});

refresh();
stagger(Array.from($('history').children));
