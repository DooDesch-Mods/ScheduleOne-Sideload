using System;
using DooDesch.Compat;
using Il2CppScheduleOne.UI.Input;

namespace Sideload.Phone
{
    /// <summary>
    /// Sets the label of a hint-strip line. Game 0.4.7 has a writable <c>DisplayName</c>; since 0.4.8 it is read-only
    /// and returns the value of the <c>LocalizableString _displayName</c>, so the text goes in as a non-localized value.
    /// </summary>
    internal static class PromptName
    {
        private const string LocalizableType = "Il2CppScheduleOne.Core.Localization.LocalizableString";

        internal static void Set(InputPromptsDescriptorData descriptor, string text)
        {
            if (!GameCompat.TryGet<object>(descriptor, out var localizable, "_displayName"))
            {
                // Game 0.4.7: plain writable string.
                if (!GameCompat.Set(descriptor, text, "DisplayName"))
                    Core.Log?.Warning("could not set the label '" + text + "' on the turn hint.");
                return;
            }

            try
            {
                bool created = false;
                if (localizable == null)
                {
                    var type = GameCompat.FindType(LocalizableType);
                    if (type == null) { Core.Log?.Warning("the game has no LocalizableString type - the label '" + text + "' is not set."); return; }
                    localizable = Activator.CreateInstance(type);
                    created = true;
                }

                GameCompat.Call(localizable, new[] { "SetNonLocalizedString" }, text);
                var setMode = GameCompat.FindMethod(localizable.GetType(), new[] { "SetMode" }, 1);
                if (setMode != null) setMode.Invoke(localizable, new[] { Enum.ToObject(setMode.GetParameters()[0].ParameterType, 0) });
                else Core.Log?.Warning("LocalizableString has no SetMode - the label '" + text + "' may follow the game language.");
                if (created) GameCompat.Set(descriptor, localizable, "_displayName");
            }
            catch (Exception e)
            {
                Core.Log?.Error("could not set the label '" + text + "' on the turn hint: " + e);
            }
        }
    }
}
