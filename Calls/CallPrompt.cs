using DooDesch.Localization;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI;
using Il2CppScheduleOne.UI.Input;
using Il2CppScheduleOne.UI.Phone;
using Sideload.Phone;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;
using Il2CppActionList = Il2CppSystem.Collections.Generic.List<UnityEngine.InputSystem.InputActionReference>;
using Il2CppDescriptorList = Il2CppSystem.Collections.Generic.List<Il2CppScheduleOne.UI.Input.InputPromptsDescriptorData>;

namespace Sideload.Calls
{
    /// <summary>
    /// The line in the game's key-hint strip that teaches the phone key during a call: "Minimize Call" while the call
    /// is in the middle of the screen, "Expand Call" while it runs in the small dialog on the left.
    ///
    /// Same mechanism as <see cref="TurnPrompt"/>: the line is asked of <see cref="InputPromptsManager"/>, so the
    /// typeface, the key badge and a rebind all come from the game. The badge resolves from the game's own phone
    /// action (<c>GameplayMenu._toggleAction</c>), the one <see cref="CallKeys"/> reads.
    /// </summary>
    internal static class CallPrompt
    {
        private const string ModuleId = "sideload-call-view";

        private enum Line { None, Minimize, Expand }

        private static Line _shown = Line.None;
        private static InputPromptsData _module;
        private static InputPromptsDescriptorData _descriptor;
        private static bool _warned;

        /// <summary>Called every frame from <see cref="CallCenter.Tick"/>; an unchanged state costs one comparison.</summary>
        internal static void Tick(CallCenter.Call call)
        {
            Line wanted = Wanted(call);
            if (wanted == _shown) return;

            try
            {
                if (_shown != Line.None && Singleton<InputPromptsManager>.InstanceExists)
                    Singleton<InputPromptsManager>.Instance.UnloadModule(ModuleId);
                _shown = Line.None;
                if (wanted == Line.None) { Core.Log?.Msg("calls: call view hint hidden."); return; }

                if (!Singleton<InputPromptsManager>.InstanceExists) { WarnOnce("the input prompts manager is not up"); return; }
                InputPromptsData module = Module(wanted);
                if (module == null) return;
                Singleton<InputPromptsManager>.Instance.LoadModule(module, EInputPromptPosition.BottomLeftInGame);
                _shown = wanted;
                Core.Log?.Msg($"calls: call view hint shown ({Text(wanted)}).");
            }
            catch (Exception e)
            {
                Core.Log?.Warning("calls: the call view hint could not be changed: " + e.Message);
                _shown = Line.None;
            }
        }

        /// <summary>A new scene took the strip with it.</summary>
        internal static void SceneChanged() => _shown = Line.None;

        private static Line Wanted(CallCenter.Call call)
        {
            if (call == null || call.State != CallCenter.State.Talking) return Line.None;
            if (call.Drive) return DrivePanel.IsCentered ? Line.Minimize : Line.Expand;

            CallInterface ci = Singleton<CallInterface>.InstanceExists ? Singleton<CallInterface>.Instance : null;
            return ci != null && ci.IsOpen && call.StartAt < 0f ? Line.Minimize : Line.None;
        }

        private static string Text(Line line) => line == Line.Minimize ? L10n.T("Minimize Call") : L10n.T("Expand Call");

        /// <summary>One module, kept; only its label changes with the line and the language.</summary>
        private static InputPromptsData Module(Line line)
        {
            if (_module == null)
            {
                InputActionReference toggle = Singleton<GameplayMenu>.InstanceExists ? Singleton<GameplayMenu>.Instance._toggleAction : null;
                if (toggle == null) { WarnOnce("the phone key action is not up yet"); return null; }

                var actions = new Il2CppActionList();
                actions.Add(toggle);

                _descriptor = ScriptableObject.CreateInstance<InputPromptsDescriptorData>();
                _descriptor.DisplayColor = Color.white;
                _descriptor.Actions = actions;

                var descriptors = new Il2CppDescriptorList();
                descriptors.Add(_descriptor);

                _module = ScriptableObject.CreateInstance<InputPromptsData>();
                _module.Id = ModuleId;
                _module.Position = EInputPromptPosition.BottomLeftInGame;
                _module.Descriptors = descriptors;
                _module.EnablePulseAnimation = false;

                // Neither object belongs to a scene; without this the first scene change destroys both.
                Object.DontDestroyOnLoad(_descriptor);
                Object.DontDestroyOnLoad(_module);
            }

            PromptName.Set(_descriptor, Text(line));
            return _module;
        }

        private static void WarnOnce(string reason)
        {
            if (_warned) return;
            _warned = true;
            Core.Log?.Warning($"calls: no call view hint in the key strip - {reason}. The phone key still switches the view.");
        }
    }
}
