#if DEBUG
using Il2CppScheduleOne.NPCs;
using UnityEngine;

namespace Sideload.Devtools
{
    /// <summary>
    /// DEBUG-only console commands for the call system. <c>callshelp</c> lists them.
    /// </summary>
    internal static class CallsConsole
    {
        private static int _lastFrame = -1;

        private const string Help =
            "callshelp - this list\n" +
            "callsring [id] [npcId|-] [ringForSeconds] - ring a test call (npc '-' = no NPC)\n" +
            "callsanswer [drive] - take the ringing call; 'drive' forces the side panel\n" +
            "callsdecline - decline the ringing call\n" +
            "callshangup - close the open call before its last line\n" +
            "callsnext - move the open call screen to its next line\n" +
            "callsview - move the running call between the small dialog and the middle, as the phone key does\n" +
            "callswithdraw <id> - take a call back\n" +
            "callsstate - log the state the Calls app sees\n" +
            "callstone <id> - play one pass of a ringtone\n" +
            "callsback - a right click on the open Calls app, through the app host's exit handler\n" +
            "callscar enter|exit|cam - enter the nearest vehicle (spawnvehicle first), leave it, or log the camera\n" +
            "callshomescroll [delta] [times] - scroll the phone home screen with the wheel and log its geometry\n" +
            "callsscroll [to] - log the scroll areas of the Calls app on screen; with a number 0..1 (1 = top) scroll them there first";

        internal static bool TryHandle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            return Dispatch(raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        }

        internal static bool TryHandle(Il2CppSystem.Collections.Generic.List<string> args)
        {
            if (args == null || args.Count == 0) return false;
            var parts = new string[args.Count];
            for (int i = 0; i < args.Count; i++) parts[i] = args[i];
            return Dispatch(parts);
        }

        private static bool Dispatch(string[] parts)
        {
            if (parts.Length == 0 || !parts[0].StartsWith("calls", StringComparison.OrdinalIgnoreCase)) return false;
            string cmd = parts[0].ToLowerInvariant();
            if (cmd != "callshelp" && cmd != "callsring" && cmd != "callsanswer" && cmd != "callsdecline" && cmd != "callshangup"
                && cmd != "callsnext" && cmd != "callsview" && cmd != "callswithdraw" && cmd != "callsstate" && cmd != "callstone" && cmd != "callshomescroll" && cmd != "callsback" && cmd != "callscar" && cmd != "callsscroll") return false;

            // Both SubmitCommand overloads are patched and the string one calls the list one.
            if (Time.frameCount == _lastFrame) return true;
            _lastFrame = Time.frameCount;

            try
            {
                switch (cmd)
                {
                    case "callshelp": Core.Log?.Msg("[callshelp]\n" + Help); break;
                    case "callsring": Ring(parts); break;
                    case "callsanswer":
                        Report("callsanswer", Calls.CallCenter.Answer(parts.Length > 1 && parts[1].Equals("drive", StringComparison.OrdinalIgnoreCase)));
                        break;
                    case "callsdecline": Report("callsdecline", Calls.CallCenter.Decline()); break;
                    case "callshangup": Report("callshangup", Calls.CallCenter.HangUp()); break;
                    case "callsnext": Next(); break;
                    case "callsview": Calls.CallCenter.ToggleView(); Core.Log?.Msg("[callsview] done."); break;
                    case "callswithdraw":
                        if (parts.Length < 2) Core.Log?.Warning("callswithdraw: give the call id.");
                        else Calls.CallCenter.Withdraw(parts[1], "console");
                        break;
                    case "callsstate": Core.Log?.Msg("[callsstate] " + Calls.CallCenter.StateJson()); break;
                    case "callshomescroll": HomeScroll(parts); break;
                    case "callsback": Back(); break;
                    case "callsscroll": AppScroll(parts); break;
                    case "callscar": Car(parts.Length > 1 ? parts[1].ToLowerInvariant() : "cam"); break;
                    case "callstone":
                        if (parts.Length < 2) Core.Log?.Warning("callstone: give the ringtone id.");
                        else Calls.Ringtones.Preview(parts[1], Calls.CallStore.Volume);
                        break;
                }
            }
            catch (Exception e) { Core.Log?.Error($"{cmd} failed: {e}"); }
            return true;
        }

        /// <summary>
        /// Wheel scrolling on the phone's home screen, through the ScrollRect's own OnScroll as a mouse wheel would,
        /// then the geometry of the scroll view, its content and every icon, to see what scrolling does to them.
        /// </summary>
        private static void HomeScroll(string[] parts)
        {
            float delta = parts.Length > 1 && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float d) ? d : -1f;
            int times = parts.Length > 2 && int.TryParse(parts[2], out int n) ? n : 10;
            var home = Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.UI.Phone.HomeScreen>.InstanceExists
                ? Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.UI.Phone.HomeScreen>.Instance : null;
            if (home == null) { Core.Log?.Warning("[callshomescroll] refused: no home screen."); return; }
            var scroll = home.GetComponentInChildren<UnityEngine.UI.ScrollRect>(true);
            if (scroll == null) { Core.Log?.Warning("[callshomescroll] refused: the home screen has no ScrollRect (no scroll mod)."); return; }

            var system = UnityEngine.EventSystems.EventSystem.current;
            if (parts.Length > 3 && parts[3].Equals("frames", StringComparison.OrdinalIgnoreCase))
            {
                MelonLoader.MelonCoroutines.Start(ScrollOverFrames(scroll, delta, times));
                return;
            }
            for (int i = 0; i < times; i++)
            {
                var ev = new UnityEngine.EventSystems.PointerEventData(system) { scrollDelta = new Vector2(0f, delta) };
                scroll.OnScroll(ev);
            }

            RectTransform content = scroll.content;
            RectTransform viewport = scroll.viewport;
            Core.Log?.Msg($"[callshomescroll] {times} x {delta}: normalized {scroll.verticalNormalizedPosition:0.###}, velocity {scroll.velocity}, "
                          + $"viewport {viewport?.rect.size}, content {content?.rect.size} at {content?.anchoredPosition}, movement {scroll.movementType}.");
            if (content == null) return;
            for (int i = 0; i < content.childCount; i++)
            {
                var child = content.GetChild(i).Cast<RectTransform>();
                Core.Log?.Msg($"[callshomescroll]   #{i} '{child.name}' active {child.gameObject.activeSelf} pos {child.anchoredPosition} size {child.rect.size}");
            }
        }

        /// <summary>
        /// One wheel notch per frame, as a player scrolling without pause, then 40 frames to settle. A jump is a frame
        /// in which the grid moved against the wheel by more than 4 px while the wheel was still pushing - the snap the
        /// scrollbar feedback caused.
        /// </summary>
        private static System.Collections.IEnumerator ScrollOverFrames(UnityEngine.UI.ScrollRect scroll, float delta, int times)
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            float last = scroll.content.anchoredPosition.y, maxOff = 0f;
            int jumps = 0;
            float push = -Mathf.Sign(delta);   // a negative wheel delta moves the content up (positive y)
            for (int i = 0; i < times + 40; i++)
            {
                if (scroll == null || scroll.content == null) { Core.Log?.Warning("[callshomescroll] frames: the scroll view went away."); yield break; }
                if (i < times) scroll.OnScroll(new UnityEngine.EventSystems.PointerEventData(system) { scrollDelta = new Vector2(0f, delta) });
                yield return null;
                float y = scroll.content.anchoredPosition.y;
                if (i < times && (y - last) * push < -4f) jumps++;
                maxOff = Mathf.Max(maxOff, Mathf.Abs(y));
                last = y;
            }
            Core.Log?.Msg($"[callshomescroll] frames {times} x {delta}: jumps {jumps}, furthest {maxOff:0.0} px, settled at {scroll.content.anchoredPosition.y:0.0} px, "
                          + $"scrollbar assigned {scroll.verticalScrollbar != null}, movement {scroll.movementType}.");
        }

        /// <summary>Gets the player in and out of a car for the call tests, and reports where the camera sits relative
        /// to the player: a driver's camera that dropped out of the car shows up as a large offset or a low height.</summary>
        private static void Car(string op)
        {
            var me = Il2CppScheduleOne.PlayerScripts.Player.Local;
            if (me == null) { Core.Log?.Warning("[callscar] refused: no local player."); return; }
            var cam = Camera.main;
            if (op == "cam")
            {
                Vector3 c = cam != null ? cam.transform.position : Vector3.zero;
                Vector3 p = me.transform.position;
                Core.Log?.Msg($"[callscar] cam: in vehicle {me.IsInVehicle}, camera {c}, player {p}, camera above player {c.y - p.y:0.00} m, apart {Vector3.Distance(c, p):0.00} m.");
                return;
            }
            Il2CppScheduleOne.Vehicles.LandVehicle best = null;
            float bestDistance = 30f;
            foreach (var lv in UnityEngine.Object.FindObjectsOfType<Il2CppScheduleOne.Vehicles.LandVehicle>())
            {
                if (op == "exit" && lv.LocalPlayerIsInVehicle) { best = lv; break; }
                float d = Vector3.Distance(lv.transform.position, me.transform.position);
                if (op == "enter" && d < bestDistance) { best = lv; bestDistance = d; }
            }
            if (best == null) { Core.Log?.Warning($"[callscar] refused: no vehicle to {op}."); return; }
            if (op == "enter") best.EnterVehicle(); else best.ExitVehicle();
            Core.Log?.Msg($"[callscar] {op} '{best.name}' done.");
        }

        /// <summary>
        /// The Calls app's scroll areas that are on screen: their content height and normalised position (1 = top).
        /// With a number, every area that can scroll is first moved there, the way a wheel would leave it.
        /// </summary>
        private static void AppScroll(string[] parts)
        {
            Host.WebView view = Host.WebView.Find(Calls.CallsApp.Id);
            if (view == null || view.RootRect == null) { Core.Log?.Warning("[callsscroll] refused: the Calls app has no page mounted."); return; }
            bool set = parts.Length > 1 && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float to);
            float target = set ? Mathf.Clamp01(float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)) : 0f;
            var areas = view.RootRect.GetComponentsInChildren<UnityEngine.UI.ScrollRect>(false);
            int scrollable = 0;
            foreach (var area in areas)
            {
                float content = area.content != null ? area.content.rect.height : 0f;
                float port = area.viewport != null ? area.viewport.rect.height : 0f;
                bool can = content > port + 1f;
                if (can) scrollable++;
                if (set && can) area.verticalNormalizedPosition = target;
                string owner = area.transform.parent != null ? area.transform.parent.name : "?";
                Core.Log?.Msg($"[callsscroll] area under '{owner}': content {content:0} px, view {port:0} px, position {area.verticalNormalizedPosition:0.000}{(can ? "" : " (fits, no scrolling)")}.");
            }
            Core.Log?.Msg($"[callsscroll] {areas.Length} area(s) on screen, {scrollable} can scroll{(set ? $", moved to {target:0.###}" : "")}.");
        }
        private static void Back()
        {
            foreach (var host in Phone.HomeScreenPatch.Hosts)
            {
                if (!string.Equals(host.Id, Calls.CallsApp.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (!host.IsShowing) { Core.Log?.Warning("[callsback] refused: the Calls app is not on screen."); return; }
                host.ExitWhileTyping(true);
                Core.Log?.Msg($"[callsback] done - the Calls app is {(host.IsShowing ? "still open" : "closed")}.");
                return;
            }
            Core.Log?.Warning("[callsback] refused: the Calls app has no host on this phone.");
        }

        private static void Next()
        {
            var ci = Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.UI.Phone.CallInterface>.InstanceExists
                ? Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.UI.Phone.CallInterface>.Instance : null;
            if (ci == null || !ci.IsOpen) { Core.Log?.Warning("[callsnext] refused: the call screen is not open."); return; }
            ci.Continue();
            Core.Log?.Msg("[callsnext] done.");
        }

        private static void Report(string cmd, string refusal)
        {
            if (refusal == null) Core.Log?.Msg($"[{cmd}] done.");
            else Core.Log?.Warning($"[{cmd}] refused: {refusal}.");
        }

        private static void Ring(string[] parts)
        {
            string id = parts.Length > 1 ? parts[1] : "test";
            string npcId = parts.Length > 2 ? parts[2] : null;
            if (npcId == "-") npcId = null;
            else if (npcId == null)
            {
                // The first NPC with a mugshot stands in, so the picture path is exercised without naming anyone.
                foreach (NPC npc in NPCManager.NPCRegistry)
                    if (npc != null && npc.MugshotSprite != null) { npcId = npc.ID; break; }
            }
            string ringFor = parts.Length > 3 ? parts[3] : "0";

            string[] lines =
            {
                "Hey, it's me. Got a minute?",
                "I need you at the <h1>docks</h> tonight. Come alone.",
                "Press <Input_Submit> when you are ready to hear the rest - no, wait, that was the last line.",
            };
            bool queued = Calls.CallCenter.Ring(id, npcId == null ? "Test Caller" : null, npcId, null, lines,
                                                "ringFor=" + ringFor, evt => Core.Log?.Msg($"[callsring] '{id}' event: {evt}"), "console");
            Core.Log?.Msg($"[callsring] '{id}' {(queued ? "queued" : "refused")} (npc {npcId ?? "none"}).");
        }
    }
}
#endif
