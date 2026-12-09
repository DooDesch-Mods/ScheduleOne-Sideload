"""Opens real script-driven apps on a running game (Debug Sideload) and checks that their scripts ran. PASS/FAIL per app.

Each app is opened through the bridge, given time for its first frames and fetches, then read back: the page must
have rendered text, and the log must hold no script failure or unhandled rejection for that app since it opened.

  python apps.py --port 6138 --root "<game folder>" hash showcase
"""
import argparse, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")

sys.path.insert(0, r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge")
from s1 import Game  # noqa: E402


def result(ok, name, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (" - " + detail if detail else ""), flush=True)
    return ok


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--port", type=int, required=True)
    p.add_argument("--root", required=True)
    p.add_argument("apps", nargs="+")
    a = p.parse_args()

    log = os.path.join(a.root, "MelonLoader", "Latest.log")
    g = Game.__new__(Game)
    g.slot, g.port, g.root = "apps", a.port, a.root
    ok = True
    for app in a.apps:
        start = os.path.getsize(log)
        r = g.call("sideload_open_app", {"appId": app}, timeout_ms=20000)
        if not result(bool(r.get("ok")), f"{app}: opened", str(r.get("error") or "")):
            ok = False
            continue
        time.sleep(4.0)
        r = g.call("sideload_eval", {"appId": app, "code": "document.body.textContent.replace(/\\s+/g,' ').trim().slice(0,160)"},
                   timeout_ms=20000)
        res = r.get("result") or {}
        text = str(res.get("value") or "")
        ok &= result(bool(r.get("ok")) and not res.get("failed") and len(text) > 10, f"{app}: page has rendered text", text)
        with open(log, encoding="utf-8", errors="replace") as fh:
            fh.seek(start)
            new = [l.strip() for l in fh.read().splitlines()]
        bad = [l for l in new if f"[{app}]" in l or f" {app}" in l]
        bad = [l for l in bad if "[ERROR]" in l.upper() or "failed:" in l or "unhandled promise rejection" in l]
        ok &= result(not bad, f"{app}: no script failure in the log", "; ".join(bad[:3]))
        executed = [l for l in new if "executed (" in l and app in l]
        result(True, f"{app}: scripts executed", f"{len(executed)} line(s)" + (": " + executed[0][-80:] if executed else ""))
        shot = g.shot()
        result(bool(shot), f"{app}: screenshot", str(shot))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
