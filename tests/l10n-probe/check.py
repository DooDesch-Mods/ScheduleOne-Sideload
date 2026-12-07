"""Page translation check against a running game. PASS/FAIL per check.

Install the probe first: copy this folder to <game>/UserData/Sideload/apps/l10n-probe/ (Debug build of Sideload).

  python check.py --port 6166 --root "<game folder>" open           open the probe app on the phone
  python check.py --port 6166 --root "<game folder>" expect ja 0    page shows Japanese, 0 languagechange events so far

Live switch: copy this folder to <game>/Mods/surfacetest/, run the console command `sideloadsurface` in game,
return to the main menu, pick another language in Settings, then `expect <lang> 1 --app surfacetest`.
"""
import argparse, json, sys, time

sys.path.insert(0, r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge")
from s1 import Game  # noqa: E402

EXPECTED = {
    "en": {"title": "Garage", "cost": "Repair costs $250", "search": "Search parts"},
    "ja": {"title": "ガレージ", "cost": "修理代は $250 です", "search": "部品を検索"},
    "es": {"title": "Taller", "cost": "La reparación cuesta $250", "search": "Buscar piezas"},
    "de": {"title": "Garage", "cost": "Repair costs $250", "search": "Search parts"},  # no de.json: English
}

READ = ("JSON.stringify({title: document.getElementById('title').textContent,"
        " cost: document.getElementById('cost').textContent,"
        " search: document.getElementById('search').getAttribute('placeholder'),"
        " state: document.getElementById('state').textContent,"
        " lang: document.documentElement.getAttribute('lang')})")


def result(ok, name, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (" - " + detail if detail else ""), flush=True)
    return ok


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    p = argparse.ArgumentParser()
    p.add_argument("--port", type=int, required=True)
    p.add_argument("--root", required=True)
    # "surfacetest" reads the probe through the dev command `sideloadsurface` with the probe files copied to
    # Mods/surfacetest/. That page survives a return to the main menu, where the game's language setting is.
    p.add_argument("--app", default="l10n-probe")
    p.add_argument("cmd", choices=["open", "expect"])
    p.add_argument("lang", nargs="?")
    p.add_argument("changes", nargs="?", type=int, default=0)
    a = p.parse_args()

    g = Game.__new__(Game)
    g.slot, g.port, g.root = "probe", a.port, a.root

    if a.cmd == "open":
        r = g.call("sideload_open_app", {"appId": a.app}, timeout_ms=20000)
        return 0 if result(bool(r.get("ok")), "probe app opened", json.dumps(r.get("error") or "", ensure_ascii=False)) else 1

    r = g.call("sideload_eval", {"appId": a.app, "code": READ}, timeout_ms=20000)
    raw = (r.get("result") or {}).get("value")
    if not result(bool(raw), "page readable", json.dumps(r, ensure_ascii=False)[:300]):
        return 1
    page = json.loads(raw)
    want = EXPECTED[a.lang]
    ok = True
    ok &= result(page["title"] == want["title"], "data-l10n heading in " + a.lang, page["title"])
    ok &= result(page["search"] == want["search"], "data-l10n placeholder in " + a.lang, page["search"])
    ok &= result(page["cost"] == want["cost"], "t() with argument in " + a.lang, page["cost"])
    ok &= result(page["state"] == "%s / %d" % (a.lang, a.changes), "navigator.language and languagechange count", page["state"])
    ok &= result(page["lang"] == a.lang, "<html lang>", str(page["lang"]))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
