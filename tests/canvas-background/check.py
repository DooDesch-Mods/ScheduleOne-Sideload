"""Canvas background check against a running game (Debug Sideload). PASS/FAIL per check.

A short page with a background on <body> or <html> must colour the whole phone screen, as a browser colours the
whole window. The check writes such a page into the self-test app, takes a screenshot and compares the pixel just
below the text with one at the bottom of the phone screen.

  python check.py --port 6166 --root "<game folder>"
"""
import argparse, sys, time

sys.path.insert(0, r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge")
from s1 import Game  # noqa: E402
from PIL import Image  # noqa: E402

APP = "sideload-selftest"

# Pixels on a 1920x1080 shot with the phone raised in landscape: the screen spans about x 535-1385, y 280-740.
TOP = (960, 300)
BOTTOM = (960, 720)

CASES = [
    ("body background", "document.documentElement.style.background = '';"
                        "document.body.style.background = 'rgb(32, 48, 64)';", (32, 48, 64)),
    ("html background", "document.body.style.background = '';"
                        "document.documentElement.style.background = 'rgb(96, 24, 24)';", (96, 24, 24)),
]


def result(ok, name, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (" - " + detail if detail else ""), flush=True)
    return ok


def close(a, b, tol=40):
    return all(abs(x - y) <= tol for x, y in zip(a, b))


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--port", type=int, required=True)
    p.add_argument("--root", required=True)
    a = p.parse_args()

    g = Game.__new__(Game)
    g.slot, g.port, g.root = "canvas", a.port, a.root

    r = g.call("sideload_open_app", {"appId": APP}, timeout_ms=20000)
    if not result(bool(r.get("ok")), "self-test app opened", str(r.get("error") or "")):
        return 1
    time.sleep(1.5)

    ok = True
    for name, js, want in CASES:
        code = ("document.body.innerHTML = '<p style=\"padding:16px;color:#fff;font-size:22px\">Short page</p>';"
                + js + " 'ok'")
        r = g.call("sideload_eval", {"appId": APP, "code": code}, timeout_ms=20000)
        if not result(bool(r.get("ok")), name + ": page written", str(r.get("error") or "")):
            ok = False
            continue
        time.sleep(1.5)
        shot = g.shot()
        img = Image.open(shot).convert("RGB")
        top, bottom = img.getpixel(TOP), img.getpixel(BOTTOM)
        print("   ", shot, "top", top, "bottom", bottom, flush=True)
        ok &= result(close(top, bottom, 6), name + ": bottom of the screen matches the top", "%s vs %s" % (top, bottom))
        ok &= result(close(bottom, want), name + ": colour is the page's", "%s vs %s" % (bottom, want))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
