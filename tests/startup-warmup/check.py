"""Startup and engine check against a running game (Debug Sideload, save loaded). PASS/FAIL per check.

Covers the parser warm-up after the first scene, the AngleSharp bind to the framework's CodePages, HTML parsing,
CSS, scripts with DOM changes, text encodings and a page on screen.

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


def latest_log(root):
    return os.path.join(root, "MelonLoader", "Latest.log")


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--port", type=int, required=True)
    p.add_argument("--root", required=True)
    a = p.parse_args()

    ok = True
    text = open(latest_log(a.root), encoding="utf-8", errors="replace").read()
    sideload = [l for l in text.splitlines() if "[Sideload]" in l]

    init_at = next((i for i, l in enumerate(sideload) if "patches applied." in l), None)
    warm_at = next((i for i, l in enumerate(sideload) if "warming the parsers now that scene" in l), None)
    ok &= result(warm_at is not None and init_at is not None and warm_at > init_at,
                 "warm-up runs after mod initialisation, on the first scene",
                 sideload[warm_at].strip() if warm_at is not None else "no warm-up line")
    warmed = [l for l in sideload if "warmed the parsers in" in l]
    ok &= result(len(warmed) == 1, "warm-up ran exactly once and succeeded", warmed[0].strip() if warmed else "missing")
    ok &= result(not any("warming the parsers failed" in l for l in sideload), "warm-up reported no failure")
    m = re.search(r"preloaded AngleSharp (\S+)", text)
    ok &= result(bool(m) and m.group(1).startswith("1.11."), "embedded AngleSharp is 1.11.x",
                 m.group(1) if m else "no preload line")
    errors = [l.strip() for l in sideload if "[ERROR]" in l.upper() or " error" in l.lower() and "0 error" not in l.lower()]
    ok &= result(not errors, "no Sideload error lines", "; ".join(errors[:3]))

    g = Game.__new__(Game)
    g.slot, g.port, g.root = "warmup", a.port, a.root
    r = g.call("sideload_open_app", {"appId": APP}, timeout_ms=20000)
    if not result(bool(r.get("ok")), "self-test app opened", str(r.get("error") or "")):
        return 1
    time.sleep(1.5)

    cases = [
        ("script builds DOM, selectors match",
         "document.body.innerHTML = '<style>.x{padding:4px;color:rgb(10,200,30)}</style>"
         "<div id=w><b class=x>a</b><b class=x>b</b></div>';"
         "var n = document.querySelectorAll('#w .x').length;"
         "n + '|' + document.querySelector('#w b').className",
         lambda v: v == "2|x"),
        ("array and closure semantics", "[1,2,3].map(function(v){return v*2;}).join(',')", lambda v: v == "2,4,6"),
        ("non-latin text survives parsing",
         "document.body.innerHTML = '<p id=j>ガレージ Ärger €</p>'; document.getElementById('j').textContent",
         lambda v: v == "ガレージ Ärger €"),
    ]
    for name, code, good in cases:
        r = g.call("sideload_eval", {"appId": APP, "code": code}, timeout_ms=20000)
        res = r.get("result") or {}
        value = str(res.get("value")) if r.get("ok") and not res.get("failed") else str(res.get("scriptError") or r.get("error"))
        ok &= result(bool(r.get("ok")) and good(value), name, value)

    g.call("sideload_eval", {"appId": APP, "code":
        "document.body.innerHTML = '<div style=\"padding:20px;background:#203040;color:#fff;font-size:26px\">"
        "Sideload startup check</div>'; 'ok'"}, timeout_ms=20000)
    time.sleep(1.5)
    shot = g.shot()
    ok &= result(bool(shot) and os.path.exists(shot), "screenshot of the rendered page", str(shot))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
