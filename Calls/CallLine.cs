using System;
using System.Collections.Generic;
using DooDesch.Compat;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppScheduleOne.ScriptableObjects;

namespace Sideload.Calls
{
    /// <summary>
    /// One spoken line as a stage of the game's call screen.
    ///
    /// Game 0.4.7 shows the plain string <c>Stage.Text</c>. Game 0.4.8 shows
    /// <c>Stage.LocalizedText.GetLocalizedString()</c>, and a Unity LocalizedString only points into a string table: it
    /// cannot hold plain text, and an empty one throws. So on 0.4.8 every line gets a LocalizedString of its own, and a
    /// prefix on GetLocalizedString answers for exactly those. The patch is applied with the first call that rings.
    /// </summary>
    internal static class CallLine
    {
        // Keyed by the native pointer, because IL2CPP hands out a new managed wrapper on every read. The wrapper is kept
        // with the text so the native object lives on and its address is not used again.
        private static readonly Dictionary<IntPtr, (object Owner, string Text)> Lines = new Dictionary<IntPtr, (object, string)>();
        private static bool _patched;

        internal static PhoneCallData.Stage Stage(string text)
        {
            var stage = new PhoneCallData.Stage();
            if (!GameCompat.Is048)
            {
                GameCompat.Set(stage, text, "Text");
                return stage;
            }

            Type type = typeof(PhoneCallData.Stage).GetProperty("LocalizedText")?.PropertyType;
            if (type == null)
            {
                Core.Log?.Error("calls: the game's call stage has no LocalizedText - the call screen cannot show this line.");
                return stage;
            }

            object localized = Activator.CreateInstance(type);
            Lines[((Il2CppObjectBase)localized).Pointer] = (localized, text);
            GameCompat.Set(stage, localized, "LocalizedText");
            Patch(type);
            return stage;
        }

        private static void Patch(Type localizedString)
        {
            if (_patched) return;
            try
            {
                var target = AccessTools.Method(localizedString, "GetLocalizedString", Type.EmptyTypes);
                if (target == null)
                {
                    Core.Log?.Error("calls: LocalizedString.GetLocalizedString() not found - calls from mods show no text.");
                    return;
                }
                new HarmonyLib.Harmony("doodesch.sideload.calls").Patch(target,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(CallLine), nameof(Answer))));
                _patched = true;
                Core.Log?.Msg("calls: the call screen reads mod lines from Sideload.");
            }
            catch (Exception e)
            {
                Core.Log?.Error("calls: patching LocalizedString.GetLocalizedString() failed - calls from mods show no text: " + e);
            }
        }

        private static bool Answer(Il2CppObjectBase __instance, ref string __result)
        {
            if (__instance == null || !Lines.TryGetValue(__instance.Pointer, out var line)) return true;
            __result = line.Text;
            return false;
        }
    }
}
