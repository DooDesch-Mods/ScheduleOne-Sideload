using System.Linq;
using System.Globalization;
using System.Text;
using DooDesch.Localization;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.NPCs;
using Il2CppScheduleOne.Persistence;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.ScriptableObjects;
using Il2CppScheduleOne.UI.Phone;
using UnityEngine;
using UnityEngine.Events;

namespace Sideload.Calls
{
    /// <summary>
    /// Phone calls from mods to the local player.
    ///
    /// The game has the parts but never put them together: a "Incoming Call" card (<c>CallNotification</c>) that no
    /// vanilla code shows, and the call screen (<c>CallInterface</c>) that only the pay phone opens. This puts a mod's
    /// call through both: the card and a ringtone while the phone is in the pocket, the Calls app's incoming screen
    /// once the player takes the phone out, the game's own call screen on foot, and a small side panel at the wheel,
    /// where the call screen would take the controls and the camera away.
    ///
    /// Everything here is local to this player. A mod that wants the same call on every client rings it on every
    /// client; nothing is sent over the network.
    /// </summary>
    internal static class CallCenter
    {
        internal enum State { Queued, Ringing, Talking, Done }

        internal sealed class Call
        {
            internal string Id;
            internal string Caller;
            internal string NpcId;
            internal Sprite Picture;
            internal string[] Lines;
            internal bool RingAgainIfHungUp = true;
            internal float RingFor;
            internal Action<string> OnEvent;
            internal string Source;

            internal State State = State.Queued;
            internal float RingStarted;
            internal float RetryAt;
            internal bool Withdrawn;
            internal PhoneCallData Data;
            internal bool Completed;

            internal bool Drive;
            internal int DriveLine;
            internal bool WasInVehicle; // the small dialog moves to the middle when the player gets out of the car
            internal int StartLine;    // the first line the call screen shows, after leaving the car mid-call
            internal float DriveNext;
            internal float StartAt = -1f;
            internal float OpenedAt;
        }

        /// <summary>How long a hung-up call waits before it rings again.</summary>
        private const float RedialDelay = 4f;

        private static readonly List<Call> _calls = new List<Call>();
        private static bool _cardShown;
        private static bool _wasRaised;
        private static string _savePath;
        private static int _missedUnseen;
        private static readonly HashSet<string> _suppliedPictures = new HashSet<string>(StringComparer.Ordinal);

        internal static Call Current
        {
            get
            {
                for (int i = 0; i < _calls.Count; i++)
                    if (_calls[i].State != State.Done) return _calls[i];
                return null;
            }
        }

        private static Call Find(string id)
        {
            for (int i = 0; i < _calls.Count; i++)
                if (_calls[i].State != State.Done && string.Equals(_calls[i].Id, id, StringComparison.OrdinalIgnoreCase)) return _calls[i];
            return null;
        }

        // ------------------------------------------------------------------ API --

        /// <summary>
        /// Ring the local player, or update a call already waiting under this id. A call with the same id never
        /// rings twice: lines, name, picture and the event callback are replaced, and it keeps its place.
        /// </summary>
        /// <param name="options">"key=value" pairs separated by ';': ringAgainIfHungUp (true|false, default true),
        /// ringFor (seconds, 0 = until answered). A string so the bridge signature never has to change.</param>
        internal static bool Ring(string id, string caller, string npcId, object picture, string[] lines, string options,
                                  Action<string> onEvent, string source)
        {
            if (string.IsNullOrWhiteSpace(id)) { Core.Log?.Warning($"calls: a call from {source} has no id - it does not ring."); return false; }
            id = id.Trim();

            var clean = new List<string>();
            if (lines != null) foreach (string line in lines) if (!string.IsNullOrWhiteSpace(line)) clean.Add(line);
            if (clean.Count == 0) { Core.Log?.Warning($"calls: '{id}' from {source} has no lines - it does not ring."); return false; }

            NPC npc = null;
            if (!string.IsNullOrWhiteSpace(npcId))
            {
                try { npc = NPCManager.GetNPC(npcId.Trim()); }
                catch (Exception e) { Core.Log?.Warning($"calls: looking up the NPC '{npcId}' for '{id}' failed: {e.Message}"); }
                if (npc == null) Core.Log?.Warning($"calls: '{id}' names the NPC '{npcId}', which is not in the game - name and picture come from the call itself.");
            }

            string name = !string.IsNullOrWhiteSpace(caller) ? caller.Trim()
                        : npc != null ? DooDesch.Compat.GameCompat.NpcFullName(npc)
                        : L10n.T("Unknown caller");
            Sprite sprite = Portraits.FromObject(picture, id);
            if (sprite == null && npc != null)
            {
                try { sprite = npc.MugshotSprite; }
                catch (Exception e) { Core.Log?.Warning($"calls: the mugshot of '{npcId}' could not be read: {e.Message}"); }
            }

            Call call = Find(id);
            bool isNew = call == null;
            if (isNew)
            {
                call = new Call { Id = id };
                _calls.Add(call);
            }

            call.Caller = name;
            call.NpcId = npc != null ? npcId.Trim() : null;
            call.Picture = sprite;
            call.Lines = clean.ToArray();
            call.OnEvent = onEvent;
            call.Source = source ?? "?";
            ApplyOptions(call, options);

            // A call on screen keeps the data the call screen is showing; the new lines apply to a later ring.
            if (call.State != State.Talking) call.Data = null;

            if (isNew) Core.Log?.Msg($"calls: '{id}' from {call.Source} queued ({call.Lines.Length} lines, caller '{name}'" +
                                      (call.RingFor > 0 ? $", rings for {call.RingFor:0}s" : "") + ").");
            Changed();
            return true;
        }

        private static void ApplyOptions(Call call, string options)
        {
            if (string.IsNullOrWhiteSpace(options)) return;
            foreach (string pair in options.Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string key = pair.Substring(0, eq).Trim();
                string value = pair.Substring(eq + 1).Trim();
                if (key.Equals("ringAgainIfHungUp", StringComparison.OrdinalIgnoreCase))
                    call.RingAgainIfHungUp = !value.Equals("false", StringComparison.OrdinalIgnoreCase);
                else if (key.Equals("ringFor", StringComparison.OrdinalIgnoreCase)
                         && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float s))
                    call.RingFor = Math.Max(0f, s);
                else
                    Core.Log?.Warning($"calls: '{call.Id}' has the unknown option '{key}' - ignored.");
            }
        }

        /// <summary>
        /// Take a call back. A waiting or ringing call goes away without a trace. A call the player is already
        /// listening to is left to finish, but it will not ring again.
        /// </summary>
        internal static void Withdraw(string id, string reason)
        {
            Call call = Find(id);
            if (call == null) { Core.Log?.Msg($"calls: withdraw '{id}': no such call is waiting."); return; }

            string why = string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason;
            if (call.State == State.Talking)
            {
                call.Withdrawn = true;
                call.RingAgainIfHungUp = false;
                Core.Log?.Msg($"calls: '{call.Id}' withdrawn while the player listens ({why}) - it finishes, and does not ring again.");
                return;
            }

            Core.Log?.Msg($"calls: '{call.Id}' withdrawn ({why}).");
            Finish(call, "withdrawn", null);
        }

        /// <summary>none, queued, ringing or talking.</summary>
        internal static string StateOf(string id)
        {
            Call call = Find(id);
            if (call == null) return "none";
            if (call.State == State.Ringing && call.RetryAt > Time.time) return "queued";
            return call.State.ToString().ToLowerInvariant();
        }

        // ------------------------------------------------------------- the player --

        /// <summary>Take the ringing call. Returns why not, or null when it was taken.</summary>
        internal static string Answer(bool forceDrive = false)
        {
            Call call = Current;
            if (call == null || call.State != State.Ringing || call.RetryAt > Time.time) return "no call is ringing";

            Player local = Player.Local;
            bool drive = forceDrive || (local != null && local.IsInVehicle);

            StopRinging();
            call.State = State.Talking;
            call.Completed = false;
            call.Drive = drive;
            call.WasInVehicle = local != null && local.IsInVehicle;
            call.StartLine = 0;
            call.Data = null;
            Phone.PhoneScreen.Lower();

            if (drive && DrivePanel.Show(call.Picture, call.Caller))
            {
                call.DriveLine = 0;
                call.DriveNext = Time.time + LineSeconds(call.Lines[0]);
                DrivePanel.SetLine(call.Lines[0]);
                Core.Log?.Msg($"calls: '{call.Id}' answered at the wheel - it plays in the small call dialog on the left.");
            }
            else if (drive)
            {
                call.Drive = false;
                call.StartAt = Time.unscaledTime + 0.35f;
                Core.Log?.Warning($"calls: '{call.Id}' answered at the wheel, but the small call dialog is not available - the call screen opens.");
            }
            else
            {
                // The phone slides away first; the call screen pushes its own UI state, and pushing it under a menu
                // that is still closing leaves the two fighting over the cursor.
                call.StartAt = Time.unscaledTime + 0.35f;
                Core.Log?.Msg($"calls: '{call.Id}' answered - the call screen opens.");
            }

            Fire(call, "answered");
            Changed();
            return null;
        }

        /// <summary>True while the player is in a call, in either view.</summary>
        internal static bool IsTalking
        {
            get { Call call = Current; return call != null && call.State == State.Talking; }
        }

        /// <summary>
        /// Moves the running call between the small dialog on the left (it runs alongside, lines move on by themselves)
        /// and the game's call screen in the middle (the player moves on with the key). The line on screen carries over.
        /// </summary>
        internal static void ToggleView()
        {
            Call call = Current;
            if (call == null || call.State != State.Talking) { Core.Log?.Msg("calls: the phone key toggles nothing - no call is running."); return; }

            Player me = Player.Local;
            if (call.Drive && me != null && me.IsInVehicle)
            {
                // In the car the game's call screen must not open (see DrivePanel): the copy moves instead.
                bool middle = !DrivePanel.IsCentered;
                DrivePanel.SetCentered(middle);
                Core.Log?.Msg($"calls: '{call.Id}' moves to the {(middle ? "middle" : "small dialog")} in the car.");
                Changed();
                return;
            }

            if (call.Drive)
            {
                DrivePanel.Hide();
                call.Drive = false;
                call.StartLine = Math.Min(call.DriveLine, call.Lines.Length - 1);
                call.Data = null;
                call.StartAt = Time.unscaledTime;
                Core.Log?.Msg($"calls: '{call.Id}' moves to the middle at line {call.StartLine + 1}.");
                Changed();
                return;
            }

            CallInterface ci = Singleton<CallInterface>.InstanceExists ? Singleton<CallInterface>.Instance : null;
            if (call.StartAt >= 0f || ci == null || !ci.IsOpen) { Core.Log?.Msg($"calls: '{call.Id}' is still opening - the phone key waits for the call screen."); return; }

            int line = call.StartLine;
            try { line = call.StartLine + Math.Max(0, ci.currentCallStage); }
            catch (Exception e) { Core.Log?.Warning("calls: the call screen's line could not be read, the small dialog starts at the first line it had: " + e.Message); }
            line = Math.Min(line, call.Lines.Length - 1);

            if (!DrivePanel.Show(call.Picture, call.Caller)) { Core.Log?.Warning($"calls: '{call.Id}' stays in the middle - the small dialog is not available."); return; }
            call.Drive = true;
            call.DriveLine = line;
            call.DriveNext = Time.time + LineSeconds(call.Lines[line]);
            Player local = Player.Local;
            call.WasInVehicle = local != null && local.IsInVehicle;
            ci.Close();
            DrivePanel.SetLine(call.Lines[line]);
            Core.Log?.Msg($"calls: '{call.Id}' moves to the small dialog at line {line + 1}.");
            Changed();
        }

        internal static string Decline()
        {
            Call call = Current;
            if (call == null || call.State != State.Ringing || call.RetryAt > Time.time) return "no call is ringing";
            Core.Log?.Msg($"calls: '{call.Id}' declined.");
            Finish(call, "declined", "declined");
            return null;
        }

        /// <summary>Debug: end the call on screen as if the player closed it early.</summary>
        internal static string HangUp()
        {
            Call call = Current;
            if (call == null || call.State != State.Talking) return "no call is open";
            if (call.Drive) { HungUp(call); return null; }

            CallInterface ci = Singleton<CallInterface>.InstanceExists ? Singleton<CallInterface>.Instance : null;
            if (ci == null || !ci.IsOpen) return "the call screen is not open";
            ci.Close();
            return null;
        }

        // ------------------------------------------------------------------ tick --

        internal static void Tick()
        {
            TrackSave();
            Ringtones.Tick();

            // Looking at the app is what reads the missed calls.
            if (_missedUnseen > 0 && Registry.IsOnScreen(CallsApp.Id)) SeenMissed();

            Call call = Current;
            CallPrompt.Tick(call);
            if (call == null) { StopRinging(); return; }
            if (Player.Local == null) return;

            switch (call.State)
            {
                case State.Queued:
                    call.State = State.Ringing;
                    call.RingStarted = Time.time;
                    Core.Log?.Msg($"calls: '{call.Id}' rings.");
                    Fire(call, "ringing");
                    Changed();
                    break;
                case State.Ringing:
                    TickRinging(call);
                    break;
                case State.Talking:
                    if (call.Drive) TickDrive(call); else TickCallScreen(call);
                    break;
            }
        }

        private static void TickRinging(Call call)
        {
            if (call.RetryAt > Time.time) { StopRinging(); return; }
            if (call.RetryAt > 0f)
            {
                call.RetryAt = 0f;
                call.RingStarted = Time.time;
                Core.Log?.Msg($"calls: '{call.Id}' rings again.");
                Fire(call, "ringing");
                Changed();
            }

            // Somebody else's call is on the call screen - the pay phone, most likely. Ours waits quietly.
            CallInterface ci = Singleton<CallInterface>.InstanceExists ? Singleton<CallInterface>.Instance : null;
            if (ci != null && ci.IsOpen) { StopRinging(); return; }

            if (call.RingFor > 0f && Time.time - call.RingStarted > call.RingFor)
            {
                Core.Log?.Msg($"calls: '{call.Id}' was not answered within {call.RingFor:0}s.");
                Finish(call, "missed", "missed");
                return;
            }

            bool raised = Phone.PhoneScreen.IsRaised;
            if (raised && !_wasRaised)
            {
                Registry.SetAppOpen(CallsApp.Id, true);
                Core.Log?.Msg($"calls: the phone came out while '{call.Id}' rings - the incoming screen is shown.");
            }
            _wasRaised = raised;

            bool onScreen = Registry.IsOnScreen(CallsApp.Id);
            ShowCard(call, !onScreen);

            if (CallStore.Mode == "silent") { if (Ringtones.IsPlaying) Ringtones.Stop(); }
            else if (CallStore.Mode == "vibrate") Ringtones.Play(Ringtones.BuzzId, CallStore.Volume);
            else Ringtones.Play(CallStore.Ringtone, CallStore.Volume);
        }

        private static void TickCallScreen(Call call)
        {
            CallInterface ci = Singleton<CallInterface>.InstanceExists ? Singleton<CallInterface>.Instance : null;
            if (ci == null) { Core.Log?.Warning($"calls: '{call.Id}' has no call screen to open - it ends unheard."); HungUp(call); return; }

            if (call.StartAt >= 0f)
            {
                if (Time.unscaledTime < call.StartAt) return;
                call.StartAt = -1f;
                try
                {
                    PhoneCallData data = DataOf(call);
                    ci.StartCall(data, data.CallerID, 0);
                    call.OpenedAt = Time.unscaledTime;
                    Core.Log?.Msg($"calls: '{call.Id}' is on the call screen.");
                }
                catch (Exception e)
                {
                    Core.Log?.Error($"calls: opening the call screen for '{call.Id}' failed: {e}");
                    HungUp(call);
                }
                return;
            }

            if (call.Completed) { Heard(call); return; }
            if (!ci.IsOpen && Time.unscaledTime - call.OpenedAt > 0.2f) HungUp(call);
        }

        private static void TickDrive(Call call)
        {
            // Out of the car mid-call: the rest of the call moves to the game's call screen, from the line it was on.
            Player local = Player.Local;
            bool inCar = local != null && local.IsInVehicle;
            bool leftCar = call.WasInVehicle && !inCar;
            call.WasInVehicle = inCar;
            if (leftCar)
            {
                DrivePanel.Hide();
                call.Drive = false;
                call.StartLine = Math.Min(call.DriveLine, call.Lines.Length - 1);
                call.Data = null;
                call.StartAt = Time.unscaledTime + 0.35f;
                Core.Log?.Msg($"calls: the player left the car during '{call.Id}' - the call screen takes over at line {call.StartLine + 1}.");
                Changed();
                return;
            }

            DrivePanel.Tick();
            if (Time.time < call.DriveNext) return;
            call.DriveLine++;
            if (call.DriveLine >= call.Lines.Length) { DrivePanel.Hide(); Heard(call); return; }
            call.DriveNext = Time.time + LineSeconds(call.Lines[call.DriveLine]);
            DrivePanel.SetLine(call.Lines[call.DriveLine]);
            Changed();
        }

        /// <summary>Reading time for one line at the wheel: a base plus a little per character, bounded so a short
        /// line stays readable and a long one does not hold the panel forever.</summary>
        private static float LineSeconds(string line) =>
            Mathf.Clamp(2.2f + 0.055f * Plain(line).Length, 3f, 11f);

        // ------------------------------------------------------------- outcomes --

        private static void Heard(Call call)
        {
            Core.Log?.Msg($"calls: the player heard '{call.Id}' out.");
            Finish(call, "heard", "answered");
        }

        private static void HungUp(Call call)
        {
            DrivePanel.Hide();
            Fire(call, "hungup");
            if (call.RingAgainIfHungUp && !call.Withdrawn)
            {
                call.State = State.Ringing;
                call.RetryAt = Time.time + RedialDelay;
                call.Data = null;
                Core.Log?.Msg($"calls: '{call.Id}' was closed before its last line - it rings again in {RedialDelay:0}s.");
                Changed();
                return;
            }
            Core.Log?.Msg($"calls: '{call.Id}' was closed before its last line.");
            Finish(call, null, "answered");
        }

        private static void Finish(Call call, string evt, string outcome)
        {
            if (call.State == State.Ringing) StopRinging();
            call.State = State.Done;
            _calls.Remove(call);

            if (outcome != null) Record(call, outcome);
            if (outcome == "missed")
            {
                _missedUnseen++;
                Registry.SetBadge(CallsApp.Id, _missedUnseen);
                Registry.Notify(CallsApp.Id, L10n.T("Missed call"), call.Caller);
            }

            if (evt != null) Fire(call, evt);
            Changed();
        }

        private static void Record(Call call, string outcome)
        {
            int day = 0, time = 0;
            try
            {
                if (NetworkSingleton<TimeManager>.InstanceExists)
                {
                    day = NetworkSingleton<TimeManager>.Instance.ElapsedDays;
                    time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
                }
            }
            catch (Exception e) { Core.Log?.Warning("calls: the game clock could not be read for the history: " + e.Message); }

            // The transcript keeps what the player was told; a call nobody took has none.
            string[] said = outcome == "answered" ? call.Lines.Select(Plain).ToArray() : new string[0];
            CallStore.Add(new CallStore.Entry { CallId = call.Id, Caller = call.Caller, NpcId = call.NpcId, Outcome = outcome, Day = day, Time = time, Lines = said });
        }

        private static void Fire(Call call, string evt)
        {
            if (call.OnEvent == null) return;
            try { call.OnEvent(evt); }
            catch (Exception e) { Core.Log?.Error($"calls: the {evt} callback of '{call.Id}' ({call.Source}) threw: {e}"); }
        }

        internal static void SeenMissed()
        {
            if (_missedUnseen == 0) return;
            _missedUnseen = 0;
            Registry.SetBadge(CallsApp.Id, 0);
        }

        // ------------------------------------------------------------- the card --

        private const float NoticeSeconds = 10f;
        private static Call _noticeCall;
        private static float _noticeRing;

        private static void ShowCard(Call call, bool visible)
        {
            if (visible == _cardShown) return;
            CallNotification card = Singleton<CallNotification>.InstanceExists ? Singleton<CallNotification>.Instance : null;
            if (card == null)
            {
                if (visible) Announce(call);
                return;
            }
            try
            {
                card.SetIsOpen(visible, visible ? DataOf(call).CallerID : null);
                _cardShown = visible;
            }
            catch (Exception e) { Core.Log?.Error($"calls: the incoming-call card failed for '{call.Id}': {e.Message}"); }
        }

        /// <summary>
        /// Game 0.4.8 has no incoming-call card in its scenes. One notification per ring names the caller instead.
        /// </summary>
        private static void Announce(Call call)
        {
            if (_noticeCall == call && _noticeRing == call.RingStarted) return;
            _noticeCall = call;
            _noticeRing = call.RingStarted;
            Registry.NotifyFor(CallsApp.Id, L10n.T("Incoming call"), call.Caller, NoticeSeconds);
            Core.Log?.Msg($"calls: the game has no incoming-call card - '{call.Id}' is announced as a notification.");
        }

        private static void StopRinging()
        {
            if (Ringtones.IsPlaying) Ringtones.Stop();
            if (_cardShown) ShowCard(null, false);
            _wasRaised = Phone.PhoneScreen.IsRaised;
        }

        private static PhoneCallData DataOf(Call call)
        {
            if (call.Data != null) return call.Data;

            var caller = ScriptableObject.CreateInstance<CallerID>();
            caller.Name = call.Caller;
            caller.ProfilePicture = call.Picture;
            caller.hideFlags = HideFlags.DontUnloadUnusedAsset;

            var data = ScriptableObject.CreateInstance<PhoneCallData>();
            data.name = "Sideload.Call." + call.Id;
            data.hideFlags = HideFlags.DontUnloadUnusedAsset;
            data.CallerID = caller;
            int first = Math.Max(0, Math.Min(call.StartLine, call.Lines.Length - 1));
            var stages = new Il2CppReferenceArray<PhoneCallData.Stage>(call.Lines.Length - first);
            for (int i = first; i < call.Lines.Length; i++) stages[i - first] = CallLine.Stage(call.Lines[i]);
            data.Stages = stages;
            data.onCallCompleted = new UnityEvent();
            Call owner = call;
            data.onCallCompleted.AddListener((Action)(() =>
            {
                owner.Completed = true;
                Core.Log?.Msg($"calls: the call screen reports '{owner.Id}' complete.");
            }));

            call.Data = data;
            return data;
        }

        // ------------------------------------------------------------ the save --

        private static void TrackSave()
        {
            string path = null;
            try
            {
                if (Singleton<LoadManager>.InstanceExists && Singleton<LoadManager>.Instance.IsGameLoaded)
                    path = Singleton<LoadManager>.Instance.LoadedGameFolderPath;
            }
            catch (Exception e) { Core.Log?.Warning("calls: reading the loaded save failed: " + e.Message); }

            if (string.Equals(path ?? "", _savePath ?? "", StringComparison.OrdinalIgnoreCase)) return;
            _savePath = path;

            if (_calls.Count > 0)
            {
                Core.Log?.Msg($"calls: the save changed - {_calls.Count} waiting call(s) are dropped.");
                foreach (Call c in _calls.ToArray()) { c.State = State.Done; Fire(c, "withdrawn"); }
                _calls.Clear();
            }
            StopRinging();
            _cardShown = false;
            DrivePanel.Hide();
            _missedUnseen = 0;
            _suppliedPictures.Clear();
            CallStore.UseSave(path);
            Changed();
        }

        // ------------------------------------------------------------ the pages --

        /// <summary>Everything the Calls app and the side panel draw, as one JSON object.</summary>
        internal static string StateJson()
        {
            var sb = new StringBuilder("{");
            Call call = Current;
            bool waiting = call != null && call.State == State.Ringing && call.RetryAt <= Time.time;

            sb.Append("\"ringing\":");
            if (waiting) CallJson(sb, call); else sb.Append("null");

            sb.Append(",\"talking\":");
            if (call != null && call.State == State.Talking) CallJson(sb, call); else sb.Append("null");

            int today = 0;
            try { if (NetworkSingleton<TimeManager>.InstanceExists) today = NetworkSingleton<TimeManager>.Instance.ElapsedDays; }
            catch (Exception e) { Core.Log?.Warning("calls: the game day could not be read: " + e.Message); }
            sb.Append(",\"today\":").Append(today);
            sb.Append(",\"missed\":").Append(_missedUnseen);

            sb.Append(",\"history\":[");
            for (int i = 0; i < CallStore.History.Count; i++)
            {
                CallStore.Entry e = CallStore.History[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"caller\":"); Json.Str(sb, e.Caller);
                sb.Append(",\"outcome\":"); Json.Str(sb, e.Outcome);
                sb.Append(",\"day\":").Append(e.Day).Append(",\"time\":").Append(e.Time);
                sb.Append(",\"picture\":"); Json.Str(sb, NpcPicture(e.NpcId));
                sb.Append(",\"lines\":[");
                string[] said = e.Lines ?? new string[0];
                for (int j = 0; j < said.Length; j++) { if (j > 0) sb.Append(','); Json.Str(sb, said[j]); }
                sb.Append("]}");
            }
            sb.Append(']');

            sb.Append(",\"settings\":{\"ringtone\":"); Json.Str(sb, CallStore.Ringtone);
            sb.Append(",\"volume\":").Append(CallStore.Volume.ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(",\"muted\":").Append(CallStore.Muted ? "true" : "false");
            sb.Append(",\"mode\":\"").Append(CallStore.Mode).Append("\"}");

            sb.Append(",\"ringtones\":[");
            for (int i = 0; i < Ringtones.All.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":"); Json.Str(sb, Ringtones.All[i].Id);
                sb.Append(",\"name\":"); Json.Str(sb, Ringtones.All[i].Name);
                sb.Append(",\"builtIn\":").Append(Ringtones.All[i].Source == "Sideload" ? "true" : "false").Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void CallJson(StringBuilder sb, Call call)
        {
            sb.Append("{\"id\":"); Json.Str(sb, call.Id);
            sb.Append(",\"caller\":"); Json.Str(sb, call.Caller);
            sb.Append(",\"picture\":"); Json.Str(sb, CallPicture(call));
            sb.Append(",\"drive\":").Append(call.Drive ? "true" : "false");
            int line = Math.Min(call.DriveLine, call.Lines.Length - 1);
            sb.Append(",\"line\":").Append(line);
            sb.Append(",\"lines\":").Append(call.Lines.Length);
            sb.Append(",\"text\":"); Json.Str(sb, call.Drive ? Plain(call.Lines[line]) : "");
            sb.Append(",\"seconds\":").Append((call.Drive ? Math.Max(0f, call.DriveNext - Time.time) : 0f).ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append('}');
        }

        private static string CallPicture(Call call)
        {
            if (call.Picture == null) return "";
            string name = "caller/" + (call.NpcId ?? call.Id);
            return Supply(name, call.Picture);
        }

        private static string NpcPicture(string npcId)
        {
            if (string.IsNullOrWhiteSpace(npcId)) return "";
            string name = "caller/" + npcId;
            if (_suppliedPictures.Contains(name)) return "s1://" + name;
            Sprite sprite = null;
            try { sprite = NPCManager.GetNPC(npcId)?.MugshotSprite; }
            catch (Exception e) { Core.Log?.Warning($"calls: the mugshot of '{npcId}' for the history could not be read: {e.Message}"); }
            return sprite == null ? "" : Supply(name, sprite);
        }

        /// <summary>Hands the picture to both pages under one name, once per session.</summary>
        private static string Supply(string name, Sprite sprite)
        {
            if (!_suppliedPictures.Contains(name))
            {
                byte[] png = Portraits.Png(sprite);
                if (png == null) return "";
                Paint.ImageCache.Supply(CallsApp.Id, name, png);
                _suppliedPictures.Add(name);
            }
            return "s1://" + name;
        }

        /// <summary>A line without the call screen's markup, for the side panel: highlight tags dropped, input
        /// placeholders reduced to the button's name.</summary>
        internal static string Plain(string line)
        {
            if (string.IsNullOrEmpty(line)) return "";
            string s = System.Text.RegularExpressions.Regex.Replace(line, "<Input_([a-zA-Z0-9]+)>", "[$1]");
            return System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "");
        }

        private static void Changed()
        {
            string state = StateJson();
            Script.Bridge.Emit(CallsApp.Id, "calls.changed", state);
        }
    }
}
