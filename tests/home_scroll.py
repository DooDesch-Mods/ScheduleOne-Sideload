"""Home screen scroll with S1API's scroll view: continuous wheel scrolling must not make the icon grid jump.

Before/after in one boot: `sideloadpad fix off` before the phone first opens leaves S1API's scrollbar linked (the
bug), `sideloadpad fix on` applies Sideload's repair. Each half scrolls one notch per frame and reports jumps.

    python tests/home_scroll.py --slot mptest2 --out <dir>
"""
import argparse
import os
import re
import shutil
import sys
import time

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "..", "Workspace", "tools", "bridge"))
import s1  # noqa: E402

failed = 0


def check(ok, text):
    global failed
    print(("PASS " if ok else "FAIL ") + text)
    if not ok:
        failed += 1


def probe(game, delta, times):
    res = game.run("callshomescroll %s %s frames" % (delta, times), until=r"\[callshomescroll\] frames", max_wait_ms=15000)
    for raw in (res.get("result") or {}).get("lines") or []:
        line = raw if isinstance(raw, str) else raw.get("text", str(raw))
        m = re.search(r"jumps (\d+), furthest ([0-9.]+) px, settled at (-?[0-9.]+) px, scrollbar assigned (\w+), movement (\w+)", line)
        if m:
            print("    " + line[line.index("[callshomescroll]"):])
            return int(m.group(1)), float(m.group(2)), float(m.group(3)), m.group(4) == "True", m.group(5)
    return None


def shot(game, out, name):
    time.sleep(0.6)
    path = game.shot()
    if path and os.path.exists(path):
        shutil.copyfile(path, os.path.join(out, name))
        print("    screenshot " + os.path.join(out, name))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    game = s1.Game(a.slot)

    game.run("sideloadpad fix off", until="sideloadpad fix", max_wait_ms=5000)
    game.call("phone", {"open": True})
    time.sleep(1.5)
    before = probe(game, -1, 60)
    print("    before (scrollbar linked): %s" % (before,))
    down_up = probe(game, 1, 60)
    print("    before, back up: %s" % (down_up,))

    game.call("phone", {"open": False})
    time.sleep(0.8)
    game.run("sideloadpad fix on", until="sideloadpad fix", max_wait_ms=5000)
    game.call("phone", {"open": True})
    time.sleep(1.5)
    after = probe(game, -1, 60)
    check(after is not None and not after[3], "the scrollbar is decoupled from the scroll view (%s)" % (after,))
    check(after is not None and after[4] == "Elastic", "the scroll view stays elastic")
    check(after is not None and after[0] == 0, "no jumps while scrolling down without pause (%s)" % (after,))
    check(after is not None and abs(after[2]) < 2.0, "the grid springs back to its place")
    check(after is not None and after[1] <= 70.0, "the grid stays within 60 px past its edge (furthest %s px)" % (after[1] if after else "?"))
    up = probe(game, 1, 60)
    check(up is not None and up[0] == 0 and abs(up[2]) < 2.0, "no jumps scrolling up either (%s)" % (up,))
    shot(game, a.out, "home-after.png")
    game.call("phone", {"open": False})

    print("    before the fix: jumps %s, furthest %s px" % ((before[0], before[1]) if before else ("?", "?")))
    print("%d check(s) failed" % failed if failed else "all checks passed")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
