"""Script engine check against a running game (Debug Sideload, save loaded). PASS/FAIL per check.

Covers the embedded Jint and Acornima versions, modern language features, error reporting, timers, promises, fetch,
DOM events and navigator.language in the self-test app. Async cases are started by one eval and read back by a
later one, because an eval returns before timers and promise jobs run.

  python check.py --port 6138 --root "<game folder>"
"""
import argparse, os, re, sys, time
sys.stdout.reconfigure(encoding="utf-8")

sys.path.insert(0, r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge")
from s1 import Game  # noqa: E402

APP = "sideload-selftest"


def result(ok, name, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (" - " + detail if detail else ""), flush=True)
    return ok


def run(g, code):
    r = g.call("sideload_eval", {"appId": APP, "code": code}, timeout_ms=20000)
    res = r.get("result") or {}
    if r.get("ok") and not res.get("failed"):
        return True, str(res.get("value"))
    return False, str(res.get("scriptError") or r.get("error"))


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--port", type=int, required=True)
    p.add_argument("--root", required=True)
    a = p.parse_args()

    ok = True
    text = open(os.path.join(a.root, "MelonLoader", "Latest.log"), encoding="utf-8", errors="replace").read()
    # The preload names the version it loaded, or the one an earlier bind already resolved (the resolver is on from
    # the moment MelonLoader creates the melon, so a type scan before Sideload's init can load them first).
    def loaded_version(name):
        m = re.search(r"(?:preloaded|resolved) %s (\d\S*)|%s (\d\S*) was already resolved" % (name, name), text)
        return (m.group(1) or m.group(2)) if m else None
    v = loaded_version("Jint")
    ok &= result(bool(v) and v.startswith("4.18."), "embedded Jint is 4.18.x", v or "no load line")
    v = loaded_version("Acornima")
    ok &= result(bool(v) and v.startswith("1.9."), "embedded Acornima is 1.9.x", v or "no load line")
    ok &= result("Esprima" not in "\n".join(l for l in text.splitlines() if "[Sideload]" in l),
                 "no Esprima mention in the Sideload log")

    g = Game.__new__(Game)
    g.slot, g.port, g.root = "script", a.port, a.root
    r = g.call("sideload_open_app", {"appId": APP}, timeout_ms=20000)
    if not result(bool(r.get("ok")), "self-test app opened", str(r.get("error") or "")):
        return 1
    time.sleep(1.5)

    sync_cases = [
        ("class with private field", "new (class { #n = 3; get n() { return this.#n; } })().n", lambda v: v == "3"),
        ("optional chaining and nullish", "var o = {a:{b:null}}; String(o?.a?.b?.c ?? 'none')", lambda v: v == "none"),
        ("generator and spread", "function* g(){ yield 1; yield 2; } [...g()].join(',')", lambda v: v == "1,2"),
        ("Object.groupBy and toSorted",
         "var r = Object.groupBy([1,2,3,4], x => x % 2 ? 'odd' : 'even'); r.odd.join(',') + '|' + [3,1,2].toSorted().join(',')",
         lambda v: v == "1,3|1,2,3"),
        ("syntax error is reported as SyntaxError",
         "try { eval('var = ;'); 'no error' } catch (e) { e.name }", lambda v: v == "SyntaxError"),
        ("navigator.language is a language tag", "navigator.language", lambda v: bool(re.match(r"^[a-z]{2}(-[A-Za-z]{2,})?$", v))),
        ("DOM click event reaches its listener",
         "document.body.innerHTML = '<button id=b>x</button>'; var hits = 0;"
         "document.getElementById('b').addEventListener('click', function(){ hits++; });"
         "document.getElementById('b').click(); hits", lambda v: v == "1"),
    ]
    for name, code, good in sync_cases:
        good_run, value = run(g, code)
        ok &= result(good_run and good(value), name, value)

    good_run, value = run(g, "throw new Error('boom')")
    ok &= result(not good_run and "boom" in value, "thrown error comes back with its message", value)

    # Async: start everything, give the frame loop time, then read the results.
    run(g, "window.__t = {};"
           "setTimeout(function(){ window.__t.timer = 'fired'; }, 50);"
           "Promise.resolve(2).then(function(v){ window.__t.promise = v * 21; });"
           "(async function(){ await null; window.__t.async = 'done'; })();"
           "fetch('relative.json').then(function(){ window.__t.fetch = 'resolved'; },"
           "  function(e){ window.__t.fetch = 'rejected: ' + e; });"
           "(async function(){ try { await fetch('relative.json'); window.__t.awaitFetch = 'resolved'; }"
           "  catch (e) { window.__t.awaitFetch = 'caught'; } })();"
           "'started'")
    time.sleep(2.0)
    for key, name, good in [
        ("timer", "setTimeout callback runs", lambda v: v == "fired"),
        ("promise", "Promise.then continuation runs", lambda v: v == "42"),
        ("async", "async function resumes after await", lambda v: v == "done"),
        ("fetch", "fetch settles its promise (relative URL is rejected)", lambda v: v.startswith("rejected") and "absolute" in v),
        ("awaitFetch", "await on a fetch settled a frame later resumes without freezing", lambda v: v == "caught"),
    ]:
        good_run, value = run(g, f"String(window.__t.{key})")
        ok &= result(good_run and good(value), name, value)

    errors = [l.strip() for l in open(os.path.join(a.root, "MelonLoader", "Latest.log"), encoding="utf-8",
                                       errors="replace").read().splitlines()
              if "[Sideload]" in l and ("[ERROR]" in l.upper() or "exception" in l.lower()) and "boom" not in l]
    ok &= result(not errors, "no Sideload error lines", "; ".join(errors[:3]))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
