using HarmonyLib;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI;
using UnityEngine;

namespace Sideload.Calls
{
    /// <summary>
    /// The phone key during a call. While a call runs the phone has nothing to offer, so its key (Tab by default, the
    /// game's own rebindable action) moves the call between the small dialog on the left, where it runs alongside
    /// whatever the player is doing, and the game's call screen in the middle, where the player reads at their own pace.
    ///
    /// GameplayMenu.Update is where the game reads that key and raises the phone. The prefix reads the same action
    /// first and, on the one frame it was pressed during a call, takes the press and skips the rest of that Update.
    /// Every other frame, and every frame without a call, the game's Update runs untouched. No S1API surface covers
    /// the phone key; this patch is the only way to keep the press from also opening the phone.
    /// </summary>
    [HarmonyPatch(typeof(GameplayMenu), "Update")]
    internal static class CallKeys
    {
        private static bool _warned;
        private static int _lastFrame = -1;

        private static bool Prefix(GameplayMenu __instance)
        {
            if (!CallCenter.IsTalking) return true;
            try
            {
                if (GameInput.IsTyping) return true;
                if (Singleton<PauseMenu>.InstanceExists && Singleton<PauseMenu>.Instance.IsPaused) return true;
                if (__instance._toggleAction == null || __instance._toggleAction.action == null) return true;
                if (!__instance._toggleAction.action.WasPressedThisFrame()) return true;

                // One press, one toggle: when Update runs twice in a frame the second run must not undo the first.
                if (_lastFrame == Time.frameCount) return false;
                _lastFrame = Time.frameCount;

                var control = __instance._toggleAction.action.activeControl;
                Core.Log?.Msg("calls: the phone key (" + (control != null ? control.path : "no control") + ") toggles the call view.");
                CallCenter.ToggleView();
                return false;
            }
            catch (Exception e)
            {
                // A broken read must not take the phone key away from the player: let the game have it.
                if (!_warned) Core.Log?.Warning("calls: reading the phone key during a call failed, the key opens the phone as usual: " + e.Message);
                _warned = true;
                return true;
            }
        }
    }
}
