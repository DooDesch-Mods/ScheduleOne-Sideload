"""
Calls app details: the recorded vibration buzz, the phone-key line in the game's key strip during a call, and the
history list keeping its scroll position across a transcript and back.

Needs a running Debug build of Sideload in a loaded save:

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Sideload-<topic> -NoApp
    python -I tests/calls_ux.py --slot mptest --out <folder>

Reports PASS or FAIL per check and exits 1 when one failed.
"""
import argparse
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import calls as base  # noqa: E402  (check, run, fresh, mark_start, shot, phone, s1)

APP = base.APP


def scroll_areas(game, to=None):
    """[(content px, view px, position)] of the Calls app's scroll areas that can scroll."""
    cmd = "callsscroll" + ("" if to is None else " %s" % to)
    found = base.lines_of(game.run(cmd, until=r"\[callsscroll\] \d+ area"))
    areas = []
    for l in found:
        m = re.search(r"content (\d+) px, view (\d+) px, position ([0-9.]+)\.$", l.strip())
        if m:
            areas.append((int(m.group(1)), int(m.group(2)), float(m.group(3))))
    print("    scroll areas: %s" % areas)
    return areas


def open_app(game):
    base.phone(game, True)
    try:
        game.call("sideload_open_app", {"appId": APP})
    except Exception as e:
        print("    sideload_open_app failed: %s" % e)
    time.sleep(1.5)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--slot", default=None)
    p.add_argument("--out", default=os.path.join(HERE, "out", "calls_ux"))
    p.add_argument("--only", choices=["scroll"], default=None, help="run only one section")
    a = p.parse_args()
    os.makedirs(a.out, exist_ok=True)
    game = base.s1.Game(a.slot) if a.slot else base.s1.Game()
    base.mark_start(game)
    check = base.check

    if a.only == "scroll":
        return scroll_section(game, a)

    # 1. Vibrate mode plays the recorded buzz.
    open_app(game)
    print("    mode: %s" % game.eval(APP, "s1.call('calls.mode', 'vibrate')"))
    base.phone(game, False)
    base.run(game, "callsring v0 -", until="ringtone '.*' plays|rings silently", wait_ms=6000)
    time.sleep(0.5)
    # The sound is built once per game, so another test in the same game may have logged the load already.
    # Latest.log starts fresh with each launch, so reading all of it reads only this game.
    with open(game.log_path(), "rb") as handle:
        whole = handle.read().decode("utf-8", errors="replace")
    check("sound 'vibrate' loaded from Sideload.Calls.vibrate.wav" in whole, "the recorded vibration loads")
    check(bool(base.fresh(game, "ringtone 'vibrate' plays")), "vibrate mode plays the buzz")
    base.run(game, "callsdecline", until=r"\[callsdecline\]")
    open_app(game)
    print("    mode: %s" % game.eval(APP, "s1.call('calls.mode', 'ring')"))

    # 1b. The Sideload tone is the embedded techno loop, in stereo, not the synthesised stand-in.
    before = game.eval(APP, "JSON.parse(s1.call('calls.state')).settings.ringtone")
    print("    tone: %s" % game.eval(APP, "s1.call('calls.ringtone', 'sideload')"))
    base.phone(game, False)
    base.run(game, "callsring r0 -", until="ringtone '.*' plays|rings silently", wait_ms=6000)
    time.sleep(0.5)
    with open(game.log_path(), "rb") as handle:
        whole = handle.read().decode("utf-8", errors="replace")
    check("sound 'sideload' loaded from Sideload.Calls.sideload.wav: 7.38 s at 48000 Hz, 2 channel(s)" in whole,
          "the Sideload ringtone loads as a 7.38 s stereo loop")
    check(bool(base.fresh(game, "ringtone 'sideload' plays")), "the Sideload ringtone plays on a call")
    check("Sideload ringtone could not be loaded" not in whole, "the Sideload ringtone needs no stand-in")
    base.run(game, "callsdecline", until=r"\[callsdecline\]")
    open_app(game)
    print("    tone back: %s" % game.eval(APP, "s1.call('calls.ringtone', '%s')" % before))
    base.phone(game, False)

    # 2. The phone key is explained in the key strip, with the label of the view it leads to.
    base.run(game, "callsring h1 -", until="rings")
    time.sleep(0.5)
    base.run(game, "callsanswer", until=r"\[callsanswer\]")
    time.sleep(2.0)
    shown = base.fresh(game, "call view hint shown")
    check(len(shown) >= 1, "the call screen shows the phone-key hint (%s)" % (shown[-1].split("shown", 1)[1].strip() if shown else "none"))
    base.shot(game, a.out, "01-hint-middle.png")
    base.run(game, "callsview", until=r"\[callsview\]")
    time.sleep(1.5)
    shown2 = base.fresh(game, "call view hint shown")
    label = lambda l: l.split("shown", 1)[1].strip()
    check(len(shown2) >= 2 and label(shown2[-1]) != label(shown2[-2]),
          "the small dialog shows the other label (%s)" % (shown2[-1].split("shown", 1)[1].strip() if shown2 else "none"))
    base.shot(game, a.out, "02-hint-small.png")
    for _ in range(12):
        if base.fresh(game, "heard 'h1' out"):
            break
        time.sleep(1.5)
    time.sleep(0.5)
    hidden = base.fresh(game, "call view hint hidden")
    check(bool(hidden), "the hint leaves when the call ends")

    scroll_section(game, a)


def scroll_section(game, a):
    check = base.check
    # 3. The history keeps its scroll position across a transcript and back.
    for i in range(2, 14):
        base.run(game, "callsring s%d -" % i, until="rings")
        time.sleep(0.4)
        base.run(game, "callsdecline", until=r"\[callsdecline\]")
    open_app(game)
    game.eval(APP, "show('recent')")
    time.sleep(1.0)
    before = scroll_areas(game, 0.3)
    check(len(before) == 1, "the history list can scroll (%d area(s))" % len(before))
    time.sleep(0.5)
    before = scroll_areas(game)
    base.shot(game, a.out, "03-list-scrolled.png")
    # A DOM click, not a raycast: the row may sit outside the visible part of the list.
    print("    click #call-8: %s" % game.eval(APP, "document.getElementById('call-8').click(); view"))
    time.sleep(1.2)
    v = game.eval(APP, "view")
    check(str(v) == "detail", "a row opens the transcript (view %r)" % v)
    base.run(game, "callsback", until=r"\[callsback\]")
    time.sleep(1.2)
    v = game.eval(APP, "view")
    check(str(v) == "recent", "back returns to the list (view %r)" % v)
    after = scroll_areas(game)
    base.shot(game, a.out, "04-list-after-back.png")
    ok = len(before) == 1 and len(after) == 1 and abs(after[0][2] - before[0][2]) < 0.03
    check(ok, "the list is where it was (%s -> %s)" % (before[0][2] if before else "?", after[0][2] if after else "?"))

    base.phone(game, False)
    finish()


def finish():
    print("all checks passed" if base.failed == 0 else "%d check(s) failed" % base.failed)
    sys.exit(1 if base.failed else 0)


if __name__ == "__main__":
    main()
