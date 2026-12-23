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
import re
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


START = {"offset": 0}


def fresh(game, text):
    """Log lines holding `text`, written since this run started. A check that read the whole log would pass on
    a line an earlier run left behind."""
    path = game.log_path()
    if not path:
        return []
    with open(path, "rb") as handle:
        handle.seek(START["offset"])
        data = handle.read().decode("utf-8", errors="replace")
    return [l for l in data.splitlines() if text in l]


def mark_start(game):
    path = game.log_path()
    START["offset"] = os.path.getsize(path) if path and os.path.exists(path) else 0


def has(found, text):    return any(text in l for l in found)


def camera(game):
    """(in vehicle, camera-to-player distance) from the callscar cam probe, or None."""
    found = lines_of(game.run("callscar cam", until=r"\[callscar\] cam"))
    for l in found:
        m = re.search(r"in vehicle (True|False).*apart ([0-9.]+) m", l)
        if m:
            return (m.group(1) == "True", float(m.group(2)))
    return None


def state(game):    # Through the page first: with transcripts in the history the state outgrows a log line.
    try:
        raw = game.eval(APP, "s1.call('calls.state')")
        if isinstance(raw, str) and raw.startswith("{"):
            return json.loads(raw)
        print("    state through the page gave %r, falling back to the log" % (raw if raw is None else str(raw)[:80]))
    except Exception as e:
        print("    state through the page failed (%s), falling back to the log" % e)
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


def until(probe, ok, seconds=5.0):
    """Polls probe() until ok(value) or the time is up; returns the last value. A raycast click lands on a later
    frame, and under load that frame can be well after a fixed sleep."""
    end = time.time() + seconds
    value = probe()
    while not ok(value) and time.time() < end:
        time.sleep(0.25)
        value = probe()
    return value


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
    mark_start(game)

    # 1. The app is on the phone.
    check(bool(game.log(grep="app registered: " + APP, lines=5)), "the Calls app is registered")
    check(bool(game.log(grep="'" + APP + "' icon placed first on the home screen", lines=5)), "the Calls icon is the first app")

    # 2. A call rings: state, ringtone, card.
    found = run(game, "callsring t1", until="ringtone '.*' plays|rings silently", wait_ms=6000)
    s = state(game)
    check(s is not None and s.get("ringing") and s["ringing"]["id"] == "t1", "t1 rings (state)")
    check(has(found, "plays at volume"), "the ringtone plays")
    noted = has(found, "'t1' is announced as a notification")
    check(noted or not has(found, "no incoming-call card"), "the call is announced (%s)" % ("notification" if noted else "card"))
    shot(game, a.out, "01-card.png")

    # 3. Taking the phone out shows the incoming screen.
    phone(game, True)
    check(bool(fresh(game, "incoming screen is shown")), "taking the phone out opens the incoming screen")
    shot(game, a.out, "02-incoming.png")

    # 4. Answer on foot through the real button: the game's call screen opens.
    hit = game.click(APP, "#answer")
    print("    click #answer: %s" % hit)
    time.sleep(1.5)
    check(bool(fresh(game, "'t1' is on the call screen")), "answering on foot opens the call screen")
    hints = fresh(game, "turn hint ")
    check(bool(hints) and hints[-1].rstrip().endswith("turn hint hidden."),
          "the Rotate Phone hint leaves with the phone (%s)" % (hints[-1].strip()[-20:] if hints else "no hint line"))
    shot(game, a.out, "03-callscreen.png")

    # 5. Closing early rings again after the delay.
    found = run(game, "callshangup", until="rings again in", wait_ms=5000)
    check(has(found, "rings again in"), "closing early schedules a second ring")
    time.sleep(5.0)
    found = run(game, "callsstate", until=r"\[callsstate\]")
    s = state(game)
    check(s is not None and s.get("ringing") and s["ringing"]["id"] == "t1", "t1 rings again after the delay")

    # 6. The phone key moves the call to the small dialog and back, then it is heard to the end.
    run(game, "callsanswer", until=r"\[callsanswer\]")
    time.sleep(1.5)
    run(game, "callsview", until=r"\[callsview\]")
    time.sleep(1.2)
    check(bool(fresh(game, "'t1' moves to the small dialog")), "the phone key moves a call on foot to the small dialog")
    shot(game, a.out, "03b-small.png")
    run(game, "callsview", until=r"\[callsview\]")
    time.sleep(1.5)
    check(bool(fresh(game, "'t1' moves to the middle")), "the phone key moves it back to the middle")
    for _ in range(8):
        if fresh(game, "heard 't1' out"):
            break
        run(game, "callsnext", until=r"\[callsnext\]")
        time.sleep(0.6)
    time.sleep(0.6)
    check(bool(fresh(game, "heard 't1' out")), "t1 heard to the end")
    check(bool(fresh(game, "'t1' event: heard")), "the mod gets the heard event")

    # 7. Declined.
    run(game, "callsring t2", until="rings")
    time.sleep(0.5)
    found = run(game, "callsdecline", until=r"\[callsdecline\]")
    time.sleep(0.3)
    check(bool(fresh(game, "'t2' event: declined")), "declining fires declined")

    # 8. Missed after its ring time, with badge and notification.
    run(game, "callsring t3 - 3", until="rings")
    time.sleep(4.5)
    check(bool(fresh(game, "'t3' was not answered within")), "an unanswered call with ringFor is missed")
    s = state(game)
    check(s is not None and s.get("missed", 0) >= 1, "the missed call counts on the app badge")

    # 9. At the wheel: the side panel plays the lines by itself.
    run(game, "callsring t4", until="rings")
    time.sleep(0.5)
    run(game, "callsanswer drive", until=r"\[callsanswer\]")
    time.sleep(1.8)
    check(bool(fresh(game, "'t4' answered at the wheel")), "a call at the wheel uses the small call dialog")
    shot(game, a.out, "04-drive.png")
    deadline = time.time() + 45
    heard = False
    while time.time() < deadline and not heard:
        time.sleep(2)
        heard = bool(fresh(game, "heard 't4' out"))
    check(heard, "the side panel reaches the last line by itself")

    # 9b. In a real car: the phone key three times (side, middle, side) must leave the driver's camera alone, and
    #     getting out moves the call to the game's call screen.
    run(game, "spawnvehicle shitbox", until="spawn|Spawn|vehicle", wait_ms=6000)
    time.sleep(2.0)
    run(game, "callscar enter", until=r"\[callscar\]")
    time.sleep(2.5)
    before = camera(game)
    check(before is not None and before[0], "the player sits in the test car (%s)" % (before,))
    run(game, "callsring t7", until="rings")
    time.sleep(0.5)
    run(game, "callsanswer", until=r"\[callsanswer\]")
    time.sleep(1.5)
    check(bool(fresh(game, "'t7' answered at the wheel")), "a call answered in the car plays in the small dialog")
    for i in range(3):
        run(game, "callsview", until=r"\[callsview\]")
        time.sleep(0.8)
        if i == 0:
            shot(game, a.out, "04b-car-middle.png")
    check(len(fresh(game, "'t7' moves to the middle in the car")) >= 2 and len(fresh(game, "'t7' moves to the small dialog in the car")) >= 1,
          "the phone key moves the call between side and middle in the car")
    check(not fresh(game, "'t7' is on the call screen"), "the game's call screen never opens in the car")
    after = camera(game)
    check(before is not None and after is not None and after[0] and abs(after[1] - before[1]) < 0.3,
          "the driver's camera stays where it was (%s -> %s)" % (before, after))
    run(game, "callscar exit", until=r"\[callscar\]")
    time.sleep(2.0)
    check(bool(fresh(game, "the player left the car during 't7'")), "getting out moves the call to the call screen")
    run(game, "callshangup", until=r"\[callshangup\]")
    run(game, "callswithdraw t7", until="withdrawn|refused")
    time.sleep(0.5)
    # 10. Withdrawn while ringing.
    run(game, "callsring t5", until="rings")
    run(game, "callswithdraw t5", until="withdrawn")
    time.sleep(0.3)
    check(bool(fresh(game, "'t5' event: withdrawn")), "withdrawing fires withdrawn")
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
    check(game.eval(APP, "s1.orientation") == "portrait", "the app opens in portrait")
    shot(game, a.out, "05-recent.png")
    s = state(game)
    history = (s or {}).get("history", [])
    heard = next((i for i, h in enumerate(history) if h["outcome"] == "answered" and h.get("lines")), -1)
    check(heard >= 0, "an answered call keeps what was said (%d entries)" % len(history))
    if heard >= 0:
        print("    click call: %s" % game.click(APP, "#call-%d" % heard))
        want = str(len(history[heard]["lines"]))
        bubbles = until(lambda: game.eval(APP, "document.querySelectorAll('#transcript .bubble').length"),
                        lambda v: str(v).split(".")[0] == want)
        check(str(bubbles).split(".")[0] == str(len(history[heard]["lines"])), "tapping it shows the transcript (%s bubbles)" % bubbles)
        shot(game, a.out, "05b-transcript.png")
        run(game, "callsback", until=r"\[callsback\]")
        time.sleep(0.6)
        check(bool(fresh(game, "[callsback] done - the Calls app is still open")), "right click in the transcript keeps the app open")
        check(game.eval(APP, "view") == "recent", "right click in the transcript goes back to the list")
    check(s is not None and (s.get("ringtones") or [{}])[0].get("id") == "marimba", "Marimba is the first and default tone")

    # Turned with Q/E: the app declares landscape too.
    game.eval(APP, "s1.setOrientation('landscape')")
    time.sleep(1.0)
    check(game.eval(APP, "s1.orientation") == "landscape", "the app turns to landscape")
    shot(game, a.out, "05c-landscape.png")
    game.eval(APP, "s1.setOrientation('portrait')")
    time.sleep(0.8)
    game.click(APP, "#nav-tone")
    time.sleep(0.6)
    # The settings are kept per install, so the tone to pick is one that is not set yet. The last tones sit low
    # on the page, partly behind the bottom bar, until the page is scrolled to its end.
    current = ((state(game) or {}).get("settings") or {}).get("ringtone")
    pick = "marimba" if current == "windchime" else "windchime"
    game.run("callsscroll 0", until=r"\[callsscroll\] \d+ area")
    time.sleep(0.4)
    print("    click tone: %s" % game.click(APP, "#tone-" + pick))
    s = until(lambda: state(game), lambda v: v is not None and v["settings"]["ringtone"] == pick)
    check(s is not None and s["settings"]["ringtone"] == pick, "picking a tone stores it (%s)" % (s or {}).get("settings"))
    # The modes sit at the top of the settings; picking the last tone may have scrolled them out of view.
    game.run("callsscroll 1", until=r"\[callsscroll\] \d+ area")
    time.sleep(0.4)
    print("    click vibrate: %s" % game.click(APP, "#mode-vibrate"))
    s = until(lambda: state(game), lambda v: v is not None and v["settings"].get("mode") == "vibrate")
    check(s is not None and s["settings"].get("mode") == "vibrate", "picking vibrate stores it (%s)" % (s or {}).get("settings"))
    shot(game, a.out, "06-ringtone.png")
    run(game, "callsring t6", until="ringtone '.*' plays|rings silently", wait_ms=6000)
    check(bool(fresh(game, "ringtone 'vibrate' plays")), "a call in vibrate mode buzzes instead of ringing")
    run(game, "callswithdraw t6", until="withdrawn")
    time.sleep(0.4)
    game.click(APP, "#mode-ring")
    s = until(lambda: state(game), lambda v: v is not None and v["settings"].get("mode") == "ring")
    check(s is not None and s["settings"].get("mode") == "ring", "picking ring stores it")
    files = glob.glob(os.path.join(game.root, "UserData", "Sideload", "Calls", "history-*.tsv"))
    check(len(files) > 0, "the history is written per save (%s)" % (files[0] if files else "none"))
    phone(game, False)

    # 12. No errors from the call system.
    errors = [l for l in fresh(game, "calls:") if " failed" in l or " threw" in l]
    check(not errors, "no call errors in the log" + ("" if not errors else ": " + " | ".join(errors)[:400]))

    print("%d check(s) failed" % failed if failed else "all checks passed")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
