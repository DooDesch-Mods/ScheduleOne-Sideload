"""
Phone calls: ring, incoming card, incoming screen, answering on foot and at the wheel, hanging up early, declining,
missing, withdrawing, the history and the ringtone setting.

Drives the Debug console commands of Sideload's call system (`callshelp` lists them) plus the phone and the Calls
app through the real raycast. Screenshots of the card, the incoming screen, the call screen, the side panel and
the ringtone tab land in the output folder. Needs a running Debug build of Sideload in a loaded save:

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Sideload-<topic> -NoApp
    python -I tests/calls.py --slot mptest --out <folder>

Reports PASS or FAIL per check and exits 1 when one failed.
"""
import argparse
import glob
import json
import os
import shutil
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))

import s1  # noqa: E402

APP = "sideload-calls"
failed = 0


def check(ok, what):
    global failed
    print(("PASS " if ok else "FAIL ") + what)
    if not ok:
        failed += 1
    return ok


def lines_of(answer):
    result = answer.get("result") or {}
    return [l if isinstance(l, str) else l.get("text", str(l)) for l in result.get("lines") or []]


def run(game, command, until=None, wait_ms=8000):
    found = lines_of(game.run(command, until=until, max_wait_ms=wait_ms))
    for l in found:
        if "calls" in l or "ringtone" in l or "Sideload" in l:
            print("    " + l.strip()[:220])
    return found


def has(found, text):
    return any(text in l for l in found)


def state(game):
    found = lines_of(game.run("callsstate", until=r"\[callsstate\]"))
    for l in found:
        if "[callsstate]" in l:
            return json.loads(l.split("[callsstate]", 1)[1].strip())
    return None


def shot(game, out, name):
    time.sleep(0.6)
    asked = time.time()
    path = game.shot()
    if path and os.path.exists(path) and os.path.getmtime(path) < asked - 2:
        print("    screenshot is stale (%s was written before this shot) - not used" % path)
        return None
    if path and os.path.exists(path):
        target = os.path.join(out, name)
        shutil.copyfile(path, target)
        print("    screenshot " + target)
        return target
    print("    screenshot missing")
    return None


def phone(game, up):
    game.call("phone", {"open": up})
    time.sleep(1.0)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--slot", default=None)
    p.add_argument("--out", default=os.path.join(HERE, "out", "calls"))
    a = p.parse_args()
    os.makedirs(a.out, exist_ok=True)
    game = s1.Game(a.slot) if a.slot else s1.Game()

    # 1. The app is on the phone.
    check(bool(game.log(grep="app registered: " + APP, lines=5)), "the Calls app is registered")

    # 2. A call rings: state, ringtone, card.
    found = run(game, "callsring t1", until="ringtone '.*' plays|rings silently", wait_ms=6000)
    s = state(game)
    check(s is not None and s.get("ringing") and s["ringing"]["id"] == "t1", "t1 rings (state)")
    check(has(found, "plays at volume"), "the ringtone plays")
    check(not has(found, "card is missing"), "the incoming-call card is there")
    shot(game, a.out, "01-card.png")

    # 3. Taking the phone out shows the incoming screen.
    phone(game, True)
    check(bool(game.log(grep="incoming screen is shown", lines=5)), "taking the phone out opens the incoming screen")
    shot(game, a.out, "02-incoming.png")

    # 4. Answer on foot through the real button: the game's call screen opens.
    hit = game.click(APP, "#answer")
    print("    click #answer: %s" % hit)
    time.sleep(1.5)
    check(bool(game.log(grep="'t1' is on the call screen", lines=5)), "answering on foot opens the call screen")
    shot(game, a.out, "03-callscreen.png")

    # 5. Closing early rings again after the delay.
    found = run(game, "callshangup", until="rings again in", wait_ms=5000)
    check(has(found, "rings again in"), "closing early schedules a second ring")
    time.sleep(5.0)
    found = run(game, "callsstate", until=r"\[callsstate\]")
    s = state(game)
    check(s is not None and s.get("ringing") and s["ringing"]["id"] == "t1", "t1 rings again after the delay")

    # 6. Heard to the end: three lines on the call screen.
    run(game, "callsanswer", until=r"\[callsanswer\]")
    time.sleep(1.2)
    for _ in range(3):
        run(game, "callsnext", until=r"\[callsnext\]")
        time.sleep(0.4)
    time.sleep(0.6)
    check(bool(game.log(grep="heard 't1' out", lines=5)), "t1 heard to the end")
    check(bool(game.log(grep="'t1' event: heard", lines=5)), "the mod gets the heard event")

    # 7. Declined.
    run(game, "callsring t2", until="rings")
    time.sleep(0.5)
    found = run(game, "callsdecline", until=r"\[callsdecline\]")
    time.sleep(0.3)
    check(bool(game.log(grep="'t2' event: declined", lines=5)), "declining fires declined")

    # 8. Missed after its ring time, with badge and notification.
    run(game, "callsring t3 - 3", until="rings")
    time.sleep(4.5)
    check(bool(game.log(grep="'t3' was not answered within", lines=5)), "an unanswered call with ringFor is missed")
    s = state(game)
    check(s is not None and s.get("missed", 0) >= 1, "the missed call counts on the app badge")

    # 9. At the wheel: the side panel plays the lines by itself.
    run(game, "callsring t4", until="rings")
    time.sleep(0.5)
    run(game, "callsanswer drive", until=r"\[callsanswer\]")
    time.sleep(1.8)
    check(bool(game.log(grep="'t4' answered at the wheel", lines=5)), "a call at the wheel uses the side panel")
    shot(game, a.out, "04-drive.png")
    deadline = time.time() + 45
    heard = False
    while time.time() < deadline and not heard:
        time.sleep(2)
        heard = bool(game.log(grep="heard 't4' out", lines=5))
    check(heard, "the side panel reaches the last line by itself")

    # 10. Withdrawn while ringing.
    run(game, "callsring t5", until="rings")
    run(game, "callswithdraw t5", until="withdrawn")
    time.sleep(0.3)
    check(bool(game.log(grep="'t5' event: withdrawn", lines=5)), "withdrawing fires withdrawn")
    s = state(game)
    check(s is not None and not s.get("ringing"), "nothing rings after the withdraw")

    # 11. History and settings in the app.
    s = state(game)
    outcomes = [h["outcome"] for h in (s or {}).get("history", [])]
    check("answered" in outcomes and "declined" in outcomes and "missed" in outcomes,
          "history holds answered, declined and missed (%s)" % ",".join(outcomes[:6]))
    phone(game, True)
    game.call("sideload_open_app", {"appId": APP})
    time.sleep(1.0)
    shot(game, a.out, "05-recent.png")
    game.click(APP, "#tab-ringtone")
    time.sleep(0.6)
    print("    click tone: %s" % game.click(APP, "#tone-marimba"))
    time.sleep(1.0)
    s = state(game)
    check(s is not None and s["settings"]["ringtone"] == "marimba", "picking a tone stores it (%s)" % (s or {}).get("settings"))
    shot(game, a.out, "06-ringtone.png")
    files = glob.glob(os.path.join(game.root, "UserData", "Sideload", "Calls", "history-*.tsv"))
    check(len(files) > 0, "the history is written per save (%s)" % (files[0] if files else "none"))
    phone(game, False)

    # 12. No errors from the call system.
    errors = [l for l in game.log(grep="calls:", lines=400) if " failed" in l or " threw" in l]
    check(not errors, "no call errors in the log" + ("" if not errors else ": " + " | ".join(errors)[:400]))

    print("%d check(s) failed" % failed if failed else "all checks passed")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
