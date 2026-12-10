using System.Reflection;

namespace Sideload.Bridge
{
    /// <summary>
    /// The host side of the reflection handshake with Sideload.Api. The shim locates this type by name and reads the
    /// static delegate fields; every signature uses only BCL types, so the two assemblies share no type and the shim
    /// stays a zero-overhead no-op when Sideload is not installed.
    ///
    /// Adding a field is backwards compatible (an older shim ignores it). Changing an existing signature is not -
    /// bump <see cref="AbiVersion"/> in that case so old shims refuse to bind instead of failing halfway.
    /// </summary>
    public static class SideloadBridge
    {
        /// <summary>Bumped only on a breaking change to an existing delegate signature.</summary>
        public static readonly int AbiVersion = 1;

        /// <summary>id, title, iconLabel, bundlePrefix, hostAssembly.</summary>
        public static readonly Action<string, string, string, string, Assembly> RegisterApp = Registry.RegisterApp;

        /// <summary>appId, name, handler(appId, argument) -> answer. Backs `s1.call(name, arg)` in the page.
        /// A null appId registers the handler for every app.</summary>
        public static readonly Action<string, string, Func<string, string, string>> Handle = Script.Bridge.Handle;

        /// <summary>appId, name, payload. Backs `s1.on(name, fn)` in the page. A null appId reaches every app.</summary>
        public static readonly Action<string, string, string> Emit = Script.Bridge.Emit;

        /// <summary>appId, host. Lets one app's page reach one host with `fetch`. Nothing is reachable without it -
        /// the allowlist starts empty and stays that way unless the app's own mod adds to it.</summary>
        public static readonly Action<string, string> AllowHost = Net.HostAllowlist.Allow;

        /// <summary>appId, and the orientations the app supports as a comma-separated list in preference order -
        /// "landscape", "portrait" or "landscape,portrait". The first is what the app opens in; naming two is what
        /// lets the player turn it. A list rather than a second delegate so this signature never has to change.</summary>
        public static readonly Action<string, string> DeclareOrientations = Registry.DeclareOrientations;

        /// <summary>appId, count. The unread badge on the app's home-screen icon; zero clears it.</summary>
        public static readonly Action<string, int> SetBadge = Registry.SetBadge;

        /// <summary>appId, title, subtitle. Raises one of the game's own phone notifications, with this app's icon.</summary>
        public static readonly Action<string, string, string> Notify = Registry.Notify;

        /// <summary>appId -> is this app the one on screen right now. What a mod needs to decide whether an event is
        /// worth interrupting the player for, or whether they are already looking at it.</summary>
        public static readonly Func<string, bool> IsAppOnScreen = Registry.IsOnScreen;

        /// <summary>appId, name, PNG bytes. A picture the mod produced at runtime, for the page to draw with
        /// <c>src="s1://&lt;name&gt;"</c>. Null or empty bytes remove it.</summary>
        public static readonly Action<string, string, byte[]> SetImage = Paint.ImageCache.Supply;

        // ---------------------------------------------------------------- added after ABI 1 --
        // Fields only, no changed signatures, so AbiVersion stays 1: an older shim never looks these up and binds
        // exactly as before. A NEWER shim against an OLDER host is the case that matters, and it is covered by the
        // shim leaving its delegate null and reporting the capability as absent.

        /// <summary>appId, hidden. Suppresses the home-screen icon, for an app whose way in is somewhere else.
        /// With no icon, <see cref="SetAppOpen"/> is the only route in.</summary>
        public static readonly Action<string, bool> SetIconHidden = Registry.SetIconHidden;

        /// <summary>appId, open. Opens or closes an app as pressing its icon would - closing whatever else is open
        /// and turning the phone to this app's orientation.</summary>
        public static readonly Action<string, bool> SetAppOpen = Registry.SetAppOpen;

        /// <summary>appId -> is this the app the phone has open, whether or not the phone itself is up.</summary>
        public static readonly Func<string, bool> IsAppOpen = Registry.IsAppOpen;

        /// <summary>raised -> did the game allow it. Takes the phone out of the player's pocket or puts it away.
        /// Deliberately not part of opening an app: a background update must not raise the phone.</summary>
        public static readonly Func<bool, bool> SetPhoneRaised = Registry.SetPhoneRaised;

        /// <summary>Is the phone out and on its phone screen right now.</summary>
        public static readonly Func<bool> IsPhoneRaised = Registry.IsPhoneRaised;

        /// <summary>appId, key declaration, handler(appId, key) -> did you take it. A key that reaches the app with
        /// the phone in the player's pocket. When more than one app wants the same key it goes to whichever notified
        /// last; a handler returning false passes it to the next one. A null handler releases this app's keys.</summary>
        public static readonly Action<string, string, Func<string, string, bool>> ClaimKeys = Registry.ClaimKeys;

        // ------------------------------------------------------- companion mirror (added after ABI 1) --
        // For a server that serves the SAME bundle to a real phone. Read-only apart from Invoke, which is the call a
        // page already makes - none of this grants a capability that did not exist, it moves the existing surface to
        // a second screen. All of it is main-thread only.

        /// <summary>Every registered app as JSON: id, title, iconLabel, portrait, declaredPortrait, canTurn,
        /// iconless, badge.</summary>
        public static readonly Func<string> ListAppsJson = CompanionAccess.ListAppsJson;

        /// <summary>appId, bundle-relative path -> file bytes, or null. Resolved exactly as the in-game view does,
        /// so the Mods folder override wins.</summary>
        public static readonly Func<string, string, byte[]> ReadBundleFile = CompanionAccess.ReadBundleFile;

        /// <summary>Framework file by name - `s1.css`. The same bytes a page linking it receives.</summary>
        public static readonly Func<string, byte[]> ReadFrameworkAsset = CompanionAccess.ReadFrameworkAsset;

        /// <summary>appId, name -> the PNG behind <c>s1://&lt;name&gt;</c>, or null.</summary>
        public static readonly Func<string, string, byte[]> ReadRuntimeImage = CompanionAccess.ReadRuntimeImage;

        /// <summary>appId, name, argument -> answer. Runs the app's `s1.call` handler with no page involved.</summary>
        public static readonly Func<string, string, string, string> Invoke = CompanionAccess.Invoke;

        /// <summary>Taps on everything the host pushes at pages: emit(appId,name,payload), badge(appId,count),
        /// notify(appId,title,subtitle). Null clears one. Fires on the main thread inside whatever caused it, so a
        /// tap must queue and return.</summary>
        public static readonly Action<Action<string, string, string>, Action<string, int>, Action<string, string, string>>
            SetCompanionTaps = CompanionAccess.SetTaps;

        /// <summary>Further taps on the same three pushes, beside the one <see cref="SetCompanionTaps"/> owns: added and
        /// removed as a set, nulls skipped. For a second consumer - a studio next to a phone companion - that must not
        /// unplug the first. Same rule: main thread, queue and return.</summary>
        public static readonly Action<Action<string, string, string>, Action<string, int>, Action<string, string, string>>
            AddCompanionTaps = CompanionAccess.AddTaps;

        public static readonly Action<Action<string, string, string>, Action<string, int>, Action<string, string, string>>
            RemoveCompanionTaps = CompanionAccess.RemoveTaps;

        /// <summary>A listener on every <c>s1.call</c> as it is answered: (appId, name, argument, answer, milliseconds,
        /// origin), origin "page" or "companion". Costs nothing while nobody listens.</summary>
        public static readonly Action<Action<string, string, string, string, double, string>> AddCallTap = CompanionAccess.AddCallTap;

        public static readonly Action<Action<string, string, string, string, double, string>> RemoveCallTap = CompanionAccess.RemoveCallTap;

        /// <summary>A listener on every page's console and uncaught errors: (appId, level, line). Level is "log",
        /// "info", "warn", "error" or "exception".</summary>
        public static readonly Action<Action<string, string, string>> AddConsoleTap = CompanionAccess.AddConsoleTap;

        public static readonly Action<Action<string, string, string>> RemoveConsoleTap = CompanionAccess.RemoveConsoleTap;

        /// <summary>appId -> the call names its page can reach, own and global, as a JSON array.</summary>
        public static readonly Func<string, string> ListHandlers = CompanionAccess.ListHandlersJson;

        // ------------------------------------------------------- live editing (added after ABI 1) --

        /// <summary>appId. Rebuilds the app's page from disk, script engine included - what saving a file in
        /// <c>Mods/&lt;id&gt;/</c> means. Empty reloads every app on the phone. A page never opened is a no-op: it
        /// builds from disk the first time anyway.</summary>
        public static readonly Action<string> ReloadApp = Registry.ReloadApp;

        /// <summary>appId. Forgets an app and takes it off the phone while the game runs. Registering an app while the
        /// phone is up puts it there at once, so the two together let an app come and go.</summary>
        public static readonly Action<string> UnregisterApp = Registry.UnregisterApp;

        /// <summary>appId, area. Lets one app's page change the game through <c>s1api</c> in that area - "money",
        /// "leveling", or "*" for all. Nothing is writable without it: like <see cref="AllowHost"/>, the permission comes
        /// from the mod's code, never from the page.</summary>
        public static readonly Action<string, string> AllowGameWrites = Script.GameWrites.Allow;

        // ------------------------------------------------- seeing the rendered page (added after ABI 1) --

        /// <summary>appId -> the mounted page as JSON: { ok, appId, open, onScreen, phoneRaised, viewport, script,
        /// tree }, each node { tag, id, class, text, x, y, w, h, children } in CSS pixels. For an editor or an agent
        /// that has to see what actually rendered.</summary>
        public static readonly Func<string, string> InspectApp = StudioAccess.InspectJson;

        /// <summary>appId, JavaScript -> { ok, value, failed } evaluated in the page's own engine.</summary>
        public static readonly Func<string, string, string> EvalInApp = StudioAccess.EvalJson;

        /// <summary>appId, done. A PNG of the app as it is on screen, handed to done on the main thread after the frame
        /// rendered; null when it is not on screen. An empty appId takes the whole screen.</summary>
        public static readonly Action<string, Action<byte[]>> CaptureApp = StudioAccess.Capture;

        // ------------------------------------------------------------ surfaces (added after ABI 1) --

        /// <summary>
        /// hostRect, id, bundlePrefix, hostAssembly, referenceShortSide -> mounted. Renders a bundle into a panel
        /// that is not the phone.
        ///
        /// The rect crosses as <c>object</c> so the shim - which a mod may compile in as a single file - still needs
        /// no UnityEngine reference. A caller that has Unity passes its RectTransform straight in; anything else is
        /// refused with a log line. The last argument is what the panel's short side is worth in CSS pixels, or 0
        /// for device pixels; see <see cref="Host.Surfaces.Mount"/> for why that cannot be one fixed number the way
        /// the phone's 400 is.
        /// </summary>
        public static readonly Func<object, string, string, Assembly, float, bool> MountSurface = Host.Surfaces.Mount;

        /// <summary>id. Takes a mounted surface down. A surface whose panel was destroyed goes on its own.</summary>
        public static readonly Action<string> UnmountSurface = Host.Surfaces.Unmount;

        /// <summary>id -> is a surface under this id on screen right now. False once its panel is gone, which is what
        /// lets a caller remount after a scene reload without watching scenes itself.</summary>
        public static readonly Func<string, bool> IsSurfaceMounted = Host.Surfaces.IsMounted;

        // --------------------------------------------------------------- calls (added after ABI 1) --

        /// <summary>
        /// id, callerName, npcId, picture, lines, options, onEvent(name), caller assembly -> queued. Rings the local
        /// player's phone. The same id again updates the waiting call instead of ringing twice. The picture crosses
        /// as object (a Sprite or Texture2D) so the shim needs no Unity reference. Options are "key=value" pairs
        /// separated by ';' (ringAgainIfHungUp, ringFor) so new ones never change this signature. Events: ringing,
        /// answered, heard, declined, missed, hungup, withdrawn.
        /// </summary>
        public static readonly Func<string, string, string, object, string[], string, Action<string>, Assembly, bool> RingCall =
            (id, caller, npcId, picture, lines, options, onEvent, source) =>
                Calls.CallCenter.Ring(id, caller, npcId, picture, lines, options, onEvent, source?.GetName().Name);

        /// <summary>id, reason. Takes a waiting or ringing call back; a call being listened to finishes but does not
        /// ring again.</summary>
        public static readonly Action<string, string> WithdrawCall = Calls.CallCenter.Withdraw;

        /// <summary>id -> "none", "queued", "ringing" or "talking".</summary>
        public static readonly Func<string, string> CallState = Calls.CallCenter.StateOf;

        /// <summary>id, display name, AudioClip (as object), caller assembly -> registered. A ringtone the player can
        /// pick in the Calls app.</summary>
        public static readonly Func<string, string, object, Assembly, bool> RegisterRingtone =
            (id, name, clip, source) => Calls.Ringtones.Register(id, name, clip, source?.GetName().Name);
    }
}
