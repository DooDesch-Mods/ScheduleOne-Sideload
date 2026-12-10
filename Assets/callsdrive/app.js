// The call at the wheel. The host moves the call on to the next line; this page types each line out and runs the
// bar under it for the line's reading time, so the player can see how long the line stays.

let line = -1;
let typed = 0;
let full = '';
let started = 0;
let seconds = 0;
let timer = null;

const $ = (id) => document.getElementById(id);

function show(state) {
  const call = state && state.talking && state.talking.drive ? state.talking : null;
  $('card').classList.toggle('hidden', !call);
  if (!call) { stop(); line = -1; return; }

  $('name').textContent = call.caller;
  $('count').textContent = (call.line + 1) + ' / ' + call.lines;

  const slot = $('avatar');
  if (slot.getAttribute('data-for') !== call.id) {
    slot.setAttribute('data-for', call.id);
    slot.replaceChildren();
    if (call.picture) {
      const img = document.createElement('img');
      img.setAttribute('src', call.picture);
      slot.appendChild(img);
    } else {
      const initial = document.createElement('div');
      initial.className = 'initial';
      initial.textContent = (call.caller || '?').trim().charAt(0).toUpperCase();
      slot.appendChild(initial);
    }
  }

  if (call.line !== line) {
    line = call.line;
    full = call.text || '';
    typed = 0;
    started = Date.now();
    seconds = Math.max(0.5, call.seconds || 3);
    $('text').textContent = '';
    start();
  }
}

function start() {
  if (timer != null) return;
  timer = setInterval(step, 30);
}

function stop() {
  if (timer != null) clearInterval(timer);
  timer = null;
}

function step() {
  if (typed < full.length) {
    typed = Math.min(full.length, typed + 2);
    $('text').textContent = full.substring(0, typed);
  }
  const share = Math.min(1, (Date.now() - started) / (seconds * 1000));
  $('fill').style.width = Math.round(share * 100) + '%';
  if (typed >= full.length && share >= 1) stop();
}

s1.on('calls.changed', (payload) => {
  try { show(JSON.parse(payload)); }
  catch (e) { console.error('call panel: an update could not be read: ' + e.message); }
});

try { show(JSON.parse(s1.call('calls.state'))); }
catch (e) { console.error('call panel: the state could not be read: ' + e.message); }
