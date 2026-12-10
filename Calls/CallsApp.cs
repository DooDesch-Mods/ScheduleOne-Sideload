using System.Globalization;
using DooDesch.Localization;

namespace Sideload.Calls
{
    /// <summary>
    /// The Calls app Sideload brings itself: the incoming-call screen, the call history of this save and the ringtone
    /// settings. Registered in every build, because calls from other mods need somewhere to be answered.
    /// </summary>
    internal static class CallsApp
    {
        internal const string Id = "sideload-calls";

        internal static void Register()
        {
            CallStore.LoadSettings();

            Registry.RegisterApp(Id, L10n.T("Calls"), L10n.T("Calls"), "Sideload.Assets.calls", typeof(Core).Assembly);
            Registry.DeclareOrientations(Id, "portrait,landscape");
            var reg = Registry.Find(Id);
            if (reg != null) reg.FirstOnHome = true;
            else Core.Log?.Warning("calls: the Calls app is not in the registry after registering - its icon goes last.");

            Script.Bridge.Handle(Id, "calls.state", (_, __) => CallCenter.StateJson());
            Script.Bridge.Handle(Id, "calls.answer", (_, __) => CallCenter.Answer() ?? "ok");
            Script.Bridge.Handle(Id, "calls.decline", (_, __) => CallCenter.Decline() ?? "ok");
            Script.Bridge.Handle(Id, "calls.seen", (_, __) => { CallCenter.SeenMissed(); return "ok"; });
            Script.Bridge.Handle(Id, "calls.preview", (_, arg) => Ringtones.Preview(arg, CallStore.Volume) ? "ok" : "no such tone");
            Script.Bridge.Handle(Id, "calls.ringtone", (_, arg) => SetRingtone(arg));
            Script.Bridge.Handle(Id, "calls.volume", (_, arg) => SetVolume(arg));
            Script.Bridge.Handle(Id, "calls.mode", (_, arg) => SetMode(arg));
        }

        private static string SetRingtone(string id)
        {
            if (Ringtones.Find(id) == null) { Core.Log?.Warning($"calls: the page picked the unknown ringtone '{id}'."); return "no such tone"; }
            CallStore.Ringtone = Ringtones.Find(id).Id;
            CallStore.SaveSettings();
            return "ok";
        }

        private static string SetVolume(string value)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
            {
                Core.Log?.Warning($"calls: the page sent the unreadable volume '{value}'.");
                return "not a number";
            }
            CallStore.Volume = Math.Max(0f, Math.Min(1f, v));
            CallStore.SaveSettings();
            return "ok";
        }

        /// <summary>Ring, vibrate or silent. A ringing call switches over on the next frame; picking vibrate lets the
        /// player hear the buzz once.</summary>
        private static string SetMode(string value)
        {
            string mode = (value ?? "").Trim().ToLowerInvariant();
            if (!CallStore.IsMode(mode)) { Core.Log?.Warning($"calls: the page sent the unknown mode '{value}'."); return "no such mode"; }
            CallStore.Mode = mode;
            Ringtones.Stop();
            if (mode == "vibrate") Ringtones.Preview(Ringtones.BuzzId, CallStore.Volume);
            CallStore.SaveSettings();
            return "ok";
        }
    }
}
