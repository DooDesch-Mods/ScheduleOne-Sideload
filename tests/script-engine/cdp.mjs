// Devtools protocol check against a running game with Sideload's DevTools preference on. PASS/FAIL per check.
// Lists the targets, attaches to one app, evaluates an expression, reads an error back with its exception details.
//
//   node cdp.mjs 9335 showcase
const port = process.argv[2] ?? '9335';
const app = process.argv[3] ?? 'showcase';
let ok = true;
const result = (good, name, detail = '') => {
  console.log(`${good ? 'PASS' : 'FAIL'} ${name}${detail ? ' - ' + detail : ''}`);
  ok &&= good;
};

const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
result(Array.isArray(targets) && targets.length > 0, 'target list', targets.map(t => t.title || t.id).join(', '));
const target = targets.find(t => JSON.stringify(t).includes(app)) ?? targets[0];
if (!target?.webSocketDebuggerUrl) {
  result(false, 'target has a websocket url', JSON.stringify(target));
  process.exit(1);
}

const ws = new WebSocket(target.webSocketDebuggerUrl);
await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej; });
let id = 0;
const pending = new Map();
ws.onmessage = ev => {
  const msg = JSON.parse(ev.data);
  if (msg.id && pending.has(msg.id)) { pending.get(msg.id)(msg); pending.delete(msg.id); }
};
const send = (method, params = {}) => new Promise((res, rej) => {
  const n = ++id;
  pending.set(n, res);
  ws.send(JSON.stringify({ id: n, method, params }));
  setTimeout(() => rej(new Error(`${method} timed out`)), 10000);
});

await send('Runtime.enable');
let r = await send('Runtime.evaluate', { expression: '[1,2,3].map(x => x * 7).join("-")', returnByValue: true });
result(r.result?.result?.value === '7-14-21', 'Runtime.evaluate returns a value', JSON.stringify(r.result?.result?.value));

r = await send('Runtime.evaluate', { expression: 'document.body.childElementCount', returnByValue: true });
result(typeof r.result?.result?.value === 'number', 'evaluate reaches the page DOM', String(r.result?.result?.value));

r = await send('Runtime.evaluate', { expression: 'null.boom' });
const ex = r.result?.exceptionDetails;
result(!!ex, 'a thrown error comes back as exceptionDetails', ex ? (ex.exception?.description || ex.text || '').slice(0, 80) : JSON.stringify(r));

ws.close();
process.exit(ok ? 0 : 1);
