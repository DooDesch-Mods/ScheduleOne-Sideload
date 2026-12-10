using System.Reflection;

namespace Sideload
{
    /// <summary>
    /// One app declared by a host mod. Created by <see cref="Registry.RegisterApp"/> (via the Sideload.Api shim)
    /// during mod init, long before the phone exists; <see cref="Phone.HomeScreenPatch"/> turns each entry into a
    /// live panel and home-screen icon once the gameplay scene's HomeScreen starts.
    /// </summary>
    internal sealed class AppRegistration
    {
        /// <summary>Stable id, unique per app. Doubles as the GameObject name and the override folder name.</summary>
        internal string Id;

        /// <summary>Human-readable app title.</summary>
        internal string Title;

        /// <summary>Caption under the home-screen icon.</summary>
        internal string IconLabel;

        /// <summary>Embedded-resource prefix of the web bundle inside <see cref="HostAssembly"/>.</summary>
        internal string BundlePrefix;

        /// <summary>The host mod's assembly - the web files are embedded resources in it.</summary>
        internal Assembly HostAssembly;

        /// <summary>Resolves bundle paths for this app (embedded resource, overridden by a file on disk).</summary>
        internal Bundle.AppBundle Bundle;

        /// <summary>Home-screen picture, built on first use by <see cref="Phone.AppIconSprite"/> and kept for reuse.</summary>
        internal UnityEngine.Sprite IconSprite;

        /// <summary>Which way the phone is holding this app right now.</summary>
        internal bool Portrait;

        /// <summary>
        /// The orientation the app named FIRST - what it opens in when the player has no saved preference. Kept apart
        /// from <see cref="Portrait"/> so "what may this app do" never depends on what it happens to be doing.
        /// Landscape by default: it is the wider viewport, and an app that says nothing has only styled that one.
        /// </summary>
        internal bool DeclaredPortrait;

        /// <summary>
        /// Whether the app declared both orientations. Only an app that says so may be turned - by the player or by
        /// its own page - because turning one that never styled the other shape produces a screen the player is
        /// stuck in.
        /// </summary>
        internal bool CanTurn;

        /// <summary>True when this app is willing to be held the given way round.</summary>
        internal bool Supports(bool portrait) => CanTurn || DeclaredPortrait == portrait;

        /// <summary>
        /// Unread count on the home-screen icon. Held here rather than on the live host because the phone is rebuilt
        /// on a scene change and the count is not: a mod sets it once and it survives being respawned.
        /// </summary>
        internal int Badge;

        /// <summary>
        /// Suppresses the home-screen icon. For an app whose way in already exists somewhere else - a hijacked
        /// vanilla icon, a world object, another app. Without an icon <see cref="Registry.SetAppOpen"/> is the only
        /// route in, so an app that sets this and never opens itself is unreachable.
        /// </summary>
        internal bool Iconless;

        /// <summary>
        /// Puts the icon in front of the game's own apps instead of after them. Only Sideload's Calls app sets it:
        /// the phone's dialler belongs in the first slot, and a mod API for it would let every app claim that slot.
        /// </summary>
        internal bool FirstOnHome;

        /// <summary>Raised when a live app turns. True when it was turned on request (<see cref="Registry.SetOrientation"/>),
        /// false when its mod declared a different default after the app was already spawned.</summary>
        internal Action<bool> OrientationChanged;
    }

    /// <summary>
    /// The set of apps host mods have declared. Registration happens at mod-init time and is pure bookkeeping - no
    /// Unity object is touched here, so load order between Sideload and its consumers does not matter.
    /// </summary>
    internal static class Registry
    {
        private static readonly List<AppRegistration> _apps = new List<AppRegistration>();

        internal static IReadOnlyList<AppRegistration> Apps => _apps;

        /// <summary>
        /// Declare an app. Called through the reflection bridge by Sideload.Api, so every parameter is a plain BCL
        /// type. A duplicate id replaces the earlier entry rather than adding a second icon for the same app.
        /// </summary>
        internal static void RegisterApp(string id, string title, string iconLabel, string bundlePrefix, Assembly host) =>
            RegisterApp(id, title, iconLabel, bundlePrefix, host, null);

        /// <summary>
        /// The same, for an app whose files live in a folder rather than in a mod's assembly - see
        /// <see cref="Bundle.ManifestApps"/>. A registration by a mod wins over a folder app of the same id, whichever
        /// came first: the mod is code someone chose to install, the folder may be a download that happens to collide.
        /// </summary>
        internal static void RegisterApp(string id, string title, string iconLabel, string bundlePrefix, Assembly host, string folderRoot)
        {
            if (string.IsNullOrWhiteSpace(id) || host == null) return;

            AppRegistration existing = Find(id);
            if (folderRoot != null && existing != null && existing.Bundle?.FolderRoot == null)
            {
                Core.Log?.Warning($"the app folder {folderRoot} uses the id '{id.Trim()}', which a mod already registered - the mod's app is kept.");
                return;
            }

            var reg = new AppRegistration
            {
                Id = id.Trim(),
                Title = string.IsNullOrWhiteSpace(title) ? id : title,
                IconLabel = string.IsNullOrWhiteSpace(iconLabel) ? (string.IsNullOrWhiteSpace(title) ? id : title) : iconLabel,
                BundlePrefix = bundlePrefix ?? "",
                HostAssembly = host,
            };
            reg.Bundle = new Bundle.AppBundle(reg.Id, reg.BundlePrefix, host, folderRoot);

            for (int i = 0; i < _apps.Count; i++)
            {
                if (string.Equals(_apps[i].Id, reg.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _apps[i] = reg;
                    Core.Log?.Warning($"app '{reg.Id}' registered twice; the later registration wins.");
                    Phone.HomeScreenPatch.SpawnLate(reg);
                    return;
                }
            }

            _apps.Add(reg);
            Core.Log?.Msg($"app registered: {reg.Id} ('{reg.Title}') from {host.GetName().Name}");
            Phone.HomeScreenPatch.SpawnLate(reg);
        }

        /// <summary>
        /// Forget an app and take it off the phone. For an app that only existed for a while - a studio project that
        /// was closed - rather than for a mod's own apps, which live as long as the game. Its handlers stay
        /// registered: they are keyed by id, and registering the id again picks them back up.
        /// </summary>
        internal static void UnregisterApp(string appId)
        {
            AppRegistration reg = Find(appId);
            if (reg == null)
            {
                Core.Log?.Warning($"unregister of '{appId}' ignored: no such app is registered.");
                return;
            }

            _apps.Remove(reg);
            Phone.HomeScreenPatch.Despawn(reg.Id);
            Core.Log?.Msg($"app unregistered: {reg.Id}");
        }

        /// <summary>Reload an app's page from disk - the override folder first, as always. Empty reloads every app on
        /// the phone. A page that was never opened is built from disk the first time anyway.</summary>
        internal static void ReloadApp(string appId) => Phone.HomeScreenPatch.Reload(appId);

        /// <summary>
        /// Declare which orientations an app supports, in preference order: the first is what it opens in, and naming
        /// a second is what permits turning at all. Called through the bridge by the mod, so the set arrives as one
        /// comma-separated string and the delegate signature never has to change.
        ///
        /// Naming nothing recognisable leaves the app landscape-only, which is what an app that never mentions
        /// orientation gets - and the only safe reading of silence.
        /// </summary>
        internal static void DeclareOrientations(string appId, string orientations)
        {
            AppRegistration reg = Find(appId);
            if (reg == null) { Core.Log?.Warning($"orientation: no app '{appId}'."); return; }

            Model.OrientationSet set = Model.OrientationSet.Parse(orientations);

            foreach (string bad in set.Ignored)
                Core.Log?.Warning($"'{appId}' declared orientation '{bad}', which is neither 'portrait' " +
                                  "nor 'landscape' - ignored.");

            if (!set.Declared) return;

            bool wasPortrait = reg.Portrait;
            reg.DeclaredPortrait = set.Portrait;
            reg.CanTurn = set.CanTurn;
            reg.Portrait = set.Portrait;

            // An app registered while the game runs is spawned inside RegisterApp, before its mod can declare
            // anything, so its panel was built landscape. Without this the phone turns for a portrait app and the
            // page stays on its side.
            if (wasPortrait != reg.Portrait) reg.OrientationChanged?.Invoke(false);
        }

        /// <summary>
        /// Turn a live app. Reached from three places - the player's rotate key, <c>s1.setOrientation</c> in the page,
        /// and the remembered choice at spawn - and all three are refused the same way when the app never declared
        /// that orientation.
        /// </summary>
        internal static void SetOrientation(string appId, string orientation)
        {
            AppRegistration reg = Find(appId);
            if (reg == null) { Core.Log?.Warning($"setOrientation: no app '{appId}'."); return; }

            bool portrait = string.Equals((orientation ?? "").Trim(), "portrait", StringComparison.OrdinalIgnoreCase);
            if (reg.Portrait == portrait) return;

            if (!reg.Supports(portrait))
            {
                Core.Log?.Warning($"'{reg.Id}' was asked for {(portrait ? "portrait" : "landscape")} but " +
                                  "only declared the other one - ignored. Declare both to allow turning: " +
                                  "Apps.Register(...).Orientation(\"landscape\", \"portrait\").");
                return;
            }

            reg.Portrait = portrait;
            reg.OrientationChanged?.Invoke(true);
        }

        /// <summary>
        /// Put an unread count on an app's home-screen icon, zero to clear it. Recorded even when the phone does not
        /// exist yet, so a mod may set it during init and it appears the moment the app is spawned.
        /// </summary>
        internal static void SetBadge(string appId, int count)
        {
            AppRegistration reg = Find(appId);
            if (reg == null) { Core.Log?.Warning($"badge: no app '{appId}'."); return; }

            reg.Badge = Math.Max(0, count);
            BadgeTap?.Invoke(reg.Id, reg.Badge);
            if (BadgeTaps != null) Script.Taps.Each(BadgeTaps, t => t(reg.Id, reg.Badge));

            Phone.PhoneAppHost host = LiveHost(appId);
            if (host != null) host.SetBadge(reg.Badge);
        }

        /// <summary>
        /// Raise one of the game's own phone notifications for an app. Silently does nothing when the app is not on a
        /// phone yet - a notification with nothing behind it is worse than none.
        /// </summary>
        internal static void Notify(string appId, string title, string subtitle)
        {
            NotifyFor(appId, title, subtitle, 0f);
        }

        /// <summary>
        /// The same notification, with the app saying how long it stays up. Zero leaves the choice to Sideload.
        ///
        /// A second entry point rather than a wider Notify: the API shim binds these by name AND signature, so
        /// changing the existing one would break every mod compiled against another version of Sideload in both
        /// directions at once.
        /// </summary>
        internal static void NotifyFor(string appId, string title, string subtitle, float seconds)
        {
            // Before the early return, for the same reason the emit tap is: a companion device wants the
            // notification even when the app was never spawned on the in-game phone.
            NotifyTap?.Invoke(appId, title ?? "", subtitle ?? "");
            if (NotifyTaps != null) Script.Taps.Each(NotifyTaps, t => t(appId, title ?? "", subtitle ?? ""));

            // "Who spoke to you last" is the tie-break for a key two apps both want, and this is the only place that
            // knows. Recorded even for an app with no phone behind it - the notification still happened, it just had
            // nowhere to draw itself.
            Input.GlobalKeys.Attend(appId);

            Phone.PhoneAppHost host = LiveHost(appId);
            if (host == null) return;

            host.Notify(title, subtitle, seconds);
        }

        /// <summary>
        /// Let an app be reached by a key with the phone still in the player's pocket.
        ///
        /// The declaration is a whitespace- or comma-separated list spelled like a <c>data-keys</c> attribute -
        /// <c>Enter</c>, <c>F8</c>, <c>Ctrl+Shift+K</c>. The handler receives (appId, key) and returns whether it TOOK
        /// the press; returning false passes it to the next app that wants the same key. A null handler gives every
        /// key this app holds back.
        ///
        /// Pure bookkeeping, like registration itself: a mod may call this during init, long before there is a phone.
        /// </summary>
        internal static void ClaimKeys(string appId, string declaration, Func<string, string, bool> handler) =>
            Input.GlobalKeys.Claim(appId, declaration, handler);

        /// <summary>appId, count - every badge change, for a mirror of the phone outside this process.</summary>
        internal static Action<string, int> BadgeTap;

        /// <summary>appId, title, subtitle - every notification, mirrored the same way.</summary>
        internal static Action<string, string, string> NotifyTap;

        /// <summary>Further listeners on the same two pushes, multicast, for consumers beside the companion that owns
        /// <see cref="BadgeTap"/> and <see cref="NotifyTap"/>.</summary>
        internal static Action<string, int> BadgeTaps;

        internal static Action<string, string, string> NotifyTaps;

        /// <summary>
        /// Whether this app is the one the phone is showing. A mod asks before interrupting: a message arriving in
        /// the conversation already on screen is not worth a notification, and the same message arriving while the
        /// phone is in the player's pocket is.
        /// </summary>
        internal static bool IsOnScreen(string appId)
        {
            Phone.PhoneAppHost host = LiveHost(appId);
            return host != null && host.IsShowing;
        }

        /// <summary>
        /// Suppress or restore an app's home-screen icon.
        ///
        /// Recorded on the registration AND applied to the phone that is up. The registration is what a mod setting
        /// this during init needs - there is no phone yet, and the choice has to survive to the spawn - and every
        /// scene change respawns from it. The live half is for an app whose answer changes while the player is
        /// holding the thing: hash shows an icon exactly while the console is switched on, and that is a toggle in
        /// the settings window.
        /// </summary>
        internal static void SetIconHidden(string appId, bool hidden)
        {
            AppRegistration reg = Find(appId);
            if (reg == null) { Core.Log?.Warning($"icon: no app '{appId}'."); return; }

            reg.Iconless = hidden;
            LiveHost(appId)?.SetIconVisible(!hidden);
        }

        /// <summary>
        /// Open or close an app from code, exactly as pressing its icon would. Deliberately the same entry point as
        /// the icon rather than a second one: two ways to open an app are two behaviours to keep in step, and this is
        /// the one that already closes whatever else is open and turns the phone.
        ///
        /// Does nothing while the app is not on a phone - before the home screen exists there is nothing to open.
        /// </summary>
        internal static void SetAppOpen(string appId, bool open)
        {
            Phone.PhoneAppHost host = LiveHost(appId);
            if (host == null) { Core.Log?.Warning($"open: '{appId}' is not on a phone."); return; }

            if (open) host.Open(); else host.Close();
        }

        /// <summary>
        /// Take the phone out or put it away. Independent of any app, because the phone is: an app opened while the
        /// phone is in the player's pocket is open and invisible, which is the correct behaviour for a background
        /// update and the wrong one for a key the player just pressed.
        ///
        /// Returns whether the game allowed it. Raising is refused while paused, asleep, dead or arrested; lowering
        /// is refused when the phone was not out to begin with.
        /// </summary>
        internal static bool SetPhoneRaised(bool raised) =>
            raised ? Phone.PhoneScreen.Raise() : Phone.PhoneScreen.Lower();

        /// <summary>Whether the phone is out and showing its home screen or an app, as opposed to the character
        /// tab.</summary>
        internal static bool IsPhoneRaised() => Phone.PhoneScreen.IsRaised;

        /// <summary>
        /// Whether this app is the one the phone has open - even with the phone in the player's pocket. For "can the
        /// player SEE it", <see cref="IsOnScreen"/> is the right question.
        /// </summary>
        internal static bool IsAppOpen(string appId)
        {
            Phone.PhoneAppHost host = LiveHost(appId);
            return host != null && host.IsOpen;
        }

        private static Phone.PhoneAppHost LiveHost(string appId)
        {
            IReadOnlyList<Phone.PhoneAppHost> hosts = Phone.HomeScreenPatch.Hosts;

            for (int i = 0; i < hosts.Count; i++)
                if (string.Equals(hosts[i].Id, appId, StringComparison.OrdinalIgnoreCase) && hosts[i].IsAlive)
                    return hosts[i];

            return null;
        }

        /// <summary>The registration for an id, or null. Case-insensitive, like every other id comparison here.</summary>
        internal static AppRegistration Find(string appId)
        {
            if (string.IsNullOrWhiteSpace(appId)) return null;

            for (int i = 0; i < _apps.Count; i++)
                if (string.Equals(_apps[i].Id, appId, StringComparison.OrdinalIgnoreCase)) return _apps[i];

            return null;
        }
    }
}
