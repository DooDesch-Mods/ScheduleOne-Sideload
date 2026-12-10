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
            "callstone <id> - play one pass of a ringtone";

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
                && cmd != "callsnext" && cmd != "callsview" && cmd != "callswithdraw" && cmd != "callsstate" && cmd != "callstone") return false;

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
                    case "callstone":
                        if (parts.Length < 2) Core.Log?.Warning("callstone: give the ringtone id.");
                        else Calls.Ringtones.Preview(parts[1], Calls.CallStore.Volume);
                        break;
                }
            }
            catch (Exception e) { Core.Log?.Error($"{cmd} failed: {e}"); }
            return true;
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
