using Sideload.Host;
using Sideload.Paint;
using UnityEngine;
using UnityEngine.UI;
using Il2CppInterop.Runtime;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI;
using Il2CppScheduleOne.UI.Phone;
using Object = UnityEngine.Object;

namespace Sideload.Phone
{
    /// <summary>
    /// One registered app as a live phone app: a panel in the AppsCanvas, an icon on the home screen, and the
    /// open/close plumbing the vanilla apps use (active-app bookkeeping, orientation, camera offset, exit key).
    ///
    /// Sideload owns this instead of deriving from S1API's PhoneApp: S1API discovers apps by TYPE and instantiates
    /// each parameterless subclass once (Internal/Patches/HomeScreen.Start.cs), which cannot express "N apps declared
    /// at runtime by N different mods", and its SpawnUI/SpawnIcon are internal.
    ///
    /// Both halves are built rather than cloned from a vanilla app: the panel because cloning one runs the App
    /// component's Awake, the icon because it comes from the same prefab HomeScreen uses for its own.
    /// </summary>
    internal sealed class PhoneAppHost
    {
        private readonly AppRegistration _reg;

        private GameObject _panel;
        private GameObject _container;
        private GameObject _icon;
        private HomeScreen _home;
        private WebView _view;
        private Transform _appsCanvas;   // kept: the orientation templates are measured off it whenever the app turns
        private Transform _badge;        // the icon's unread badge, part of the vanilla prefab
        private Text _badgeText;                       // the count on 0.4.7
        private Il2CppTMPro.TMP_Text _badgeTmp;        // the count on 0.4.8

        private System.Action _closeAppsHandler;
        private GameInput.ExitDelegate _exitHandler;

        private PhoneAppHost(AppRegistration reg) { _reg = reg; }

        internal string Id => _reg.Id;

        /// <summary>True while this app is the one the phone has open - whether or not the phone itself is up.</summary>
        internal bool IsOpen => _panel != null && _panel.activeInHierarchy && Il2CppScheduleOne.UI.Phone.Phone.ActiveApp == _panel;

        /// <summary>
        /// True while the player can actually SEE this app. Closing the phone leaves the app panel active and still
        /// registered as the phone's ActiveApp - vanilla's SetIsOpen(false) only raises an event - so <see cref="IsOpen"/>
        /// stays true with the phone in the player's pocket. A mod asking "are they looking at this?" before raising a
        /// notification would then stay silent in exactly the case the notification exists for.
        /// </summary>
        internal bool IsShowing =>
            IsOpen && Il2CppScheduleOne.UI.Phone.Phone.InstanceExists && Il2CppScheduleOne.UI.Phone.Phone.Instance.IsOpen;

        /// <summary>
        /// Build panel and icon for one registration. Returns null (after logging) when the phone hierarchy does not
        /// look the way we expect, so a game update degrades to "app missing" instead of an exception storm.
        /// </summary>
        internal static PhoneAppHost Spawn(HomeScreen home, AppRegistration reg)
        {
            var host = new PhoneAppHost(reg);
            return host.Build(home) ? host : null;
        }

        private bool Build(HomeScreen home)
        {
            Transform appsCanvas = home.transform.parent != null ? home.transform.parent.Find("AppsCanvas") : null;
            if (appsCanvas == null) { Core.Log?.Error($"AppsCanvas not found - '{_reg.Id}' not spawned."); return false; }

            string panelName = "Sideload_" + _reg.Id;

            // A re-entered Main scene runs HomeScreen.Start again; drop the panel from last time rather than stacking
            // copies. Immediate, not deferred, so the name is free again before the replacement is created.
            Transform existing = appsCanvas.Find(panelName);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);

            _appsCanvas = appsCanvas;

            // Before the first app is mounted, not after: this is the moment the scene is still coming up and a
            // few hundred milliseconds cost nobody a frame they would notice.
            WarmUp.Once(appsCanvas);

            // The player's own choice outranks the app's declared default, and is dropped silently if the app no
            // longer supports it - a mod update that removes portrait must not strand anyone in it.
            bool? remembered = OrientationStore.Remembered(_reg);
            if (remembered.HasValue) _reg.Portrait = remembered.Value;

            // Measured from a vanilla app rather than cloned from one. Instantiating that panel runs Awake on the
            // App component it carries, and App.OnStartClient generates a home-screen icon and adds itself to the
            // static app list - so every Sideload app used to put a second "Products" icon on the phone. A vanilla
            // panel root is a bare RectTransform plus that component, so copying the geometry loses nothing.
            _panel = new GameObject(panelName);
            RectTransform panelRect = _panel.AddComponent<RectTransform>();
            panelRect.SetParent(appsCanvas, false);

            if (!ApplyOrientation()) { Core.Log?.Error($"no vanilla app panel to measure - '{_reg.Id}' not spawned."); return false; }

            // The container fills the panel outright, in both orientations. A vanilla app insets its container to
            // leave room for its own chrome; a Sideload app has no chrome but the page, so it gets the whole screen.
            _container = new GameObject("Container");
            RectTransform containerRect = _container.AddComponent<RectTransform>();
            containerRect.SetParent(_panel.transform, false);
            containerRect.anchorMin = Vector2.zero;
            containerRect.anchorMax = Vector2.one;
            containerRect.pivot = new Vector2(0.5f, 0.5f);
            containerRect.anchoredPosition = Vector2.zero;
            containerRect.sizeDelta = Vector2.zero;

            _view = WebView.Mount(containerRect, _reg.Bundle, _reg.Id);

            // "Can the player see this", which the view cannot work out for itself: an app stays open on a phone that
            // has gone back in the pocket, and its container stays active the whole time. The page's data-typing rule
            // hangs off this, and getting it wrong means taking the keyboard away with the phone - see
            // WebView.HoldTyping.
            _view.IsVisible = () => IsShowing;

            // Assigned, not combined: HomeScreen.Start can run again for a fresh hierarchy, and a += would leave the
            // dead host of the previous one listening.
            _reg.OrientationChanged = OnOrientationChanged;

            _panel.SetActive(true);
            _container.SetActive(false);   // the panel stays alive; only the contents show while the app is open

            // Kept so the icon can appear later. An app whose way in is a key may still want a square once some
            // condition holds - hash shows one exactly when the game's console is switched on, because that is when
            // it can do anything at all.
            _home = home;

            // An iconless app is opened by whoever owns its entry point instead - it still gets a panel, a page and
            // the exit key, just no square on the home screen.
            if (!_reg.Iconless) SpawnIcon(home);

            SubscribeShellEvents();

            Core.Log?.Msg($"'{_reg.Id}' spawned on the phone.");
            return true;
        }

        /// <summary>
        /// Give the panel the shape the app's current orientation calls for, measured off a vanilla app that already
        /// has it. Both shapes exist on every phone and they are not variations of one another:
        ///
        ///   landscape  1201 x 655   anchors 0,0-1,1 (stretch)   rotation 0
        ///   portrait    655 x 1201  anchors centred, fixed      rotation 90
        ///
        /// The portrait one is turned inside the canvas, which is why deriving it by swapping width and height alone
        /// would render the page on its side. Returns false only when the phone holds no app panel at all.
        /// </summary>
        private bool ApplyOrientation()
        {
            if (_panel == null || _appsCanvas == null) return false;

            Transform template = FindPanelTemplate(_appsCanvas, _reg.Portrait)
                              ?? FindPanelTemplate(_appsCanvas, !_reg.Portrait);
            if (template == null) return false;

            CopyRect(template.GetComponent<RectTransform>(), _panel.GetComponent<RectTransform>());
            return true;
        }

        /// <summary>
        /// A vanilla app panel of the requested shape. Selected by MEASURING rather than by name, because which app is
        /// portrait is a property of the game's scene, not something the decompiled source states.
        /// </summary>
        private static Transform FindPanelTemplate(Transform appsCanvas, bool portrait)
        {
            for (int i = 0; i < appsCanvas.childCount; i++)
            {
                Transform child = appsCanvas.GetChild(i);
                if (child.name.StartsWith("Sideload_", StringComparison.Ordinal)) continue;

                var rect = child.GetComponent<RectTransform>();
                if (rect == null) continue;

                Rect r = rect.rect;
                if (r.width < 1f || r.height < 1f) continue;
                if (r.height > r.width == portrait) return child;
            }
            return null;
        }

        /// <summary>
        /// The app was told to turn. Reshape the panel, turn the phone with it if the app is on screen, and let the
        /// page lay itself out again against the new viewport - document and script intact, so nothing on screen is
        /// lost and `@media (orientation: ...)` decides what changes.
        /// </summary>
        private void OnOrientationChanged(bool requested)
        {
            try
            {
                // A late declaration is the app's default, not a turn. The player's remembered choice still outranks
                // it, as it does at spawn, and the default is not written back as if the player had picked it.
                if (!requested)
                {
                    bool? remembered = OrientationStore.Remembered(_reg);
                    if (remembered.HasValue) _reg.Portrait = remembered.Value;
                }

                if (!ApplyOrientation()) { Core.Log?.Warning($"'{_reg.Id}' could not be turned - no vanilla app panel to measure."); return; }

                if (requested) OrientationStore.Remember(_reg.Id, _reg.Portrait);

                if (IsOpen && Il2CppScheduleOne.UI.Phone.Phone.InstanceExists)
                {
                    Il2CppScheduleOne.UI.Phone.Phone.Instance.SetIsHorizontal(!_reg.Portrait);
                    Il2CppScheduleOne.UI.Phone.Phone.Instance.SetLookOffsetMultiplier(_reg.Portrait ? 1f : 0.6f);
                }

                Canvas.ForceUpdateCanvases();
                _view?.QueueResize();
            }
            catch (Exception e) { Core.Log?.Error($"turning '{_reg.Id}' failed: {e.Message}"); }
        }

        /// <summary>
        /// Reproduce a RectTransform's placement on another one. GetComponent, not a managed cast: under Il2CppInterop
        /// the `as` operator tests the WRAPPER type, which is Transform here, so a cast silently yields null.
        /// </summary>
        private static void CopyRect(RectTransform from, RectTransform to)
        {
            if (from == null || to == null) return;

            to.anchorMin = from.anchorMin;
            to.anchorMax = from.anchorMax;
            to.pivot = from.pivot;
            to.anchoredPosition3D = from.anchoredPosition3D;
            to.sizeDelta = from.sizeDelta;
            to.localScale = from.localScale;
            to.localRotation = from.localRotation;
        }

        /// <summary>
        /// Show or hide this app's home-screen square while the game is running.
        ///
        /// Built on the first show rather than up front, because an app registered as iconless never made one -
        /// there is no hidden square waiting to be revealed. Hiding only deactivates, so its place on the home
        /// screen survives and it comes back where it was.
        /// </summary>
        internal void SetIconVisible(bool visible)
        {
            try
            {
                if (!visible)
                {
                    if (_icon != null) _icon.SetActive(false);
                    return;
                }

                if (_icon == null)
                {
                    if (_home == null) return;

                    SpawnIcon(_home);
                    return;
                }

                _icon.SetActive(true);
            }
            catch (Exception e)
            {
                Core.Log?.Warning($"'{_reg.Id}' could not change its icon: {e.Message}");
            }
        }

        /// <summary>
        /// Build this app's home-screen icon from the same prefab the game uses for its own, and dress it the way
        /// <c>HomeScreen.GenerateAppIcon</c> does: sprite into <c>Mask/Image</c>, caption into <c>Label</c>.
        ///
        /// The prefab matters. Cloning a neighbouring icon instead - which is what this did first - inherits that
        /// app's sprite and caption, so every Sideload app looked like whichever app happened to sit at index 0.
        /// The caption is the other half of it: it is a legacy <see cref="Text"/>, so a TextMeshPro-first search
        /// reported success while nothing on screen changed.
        /// </summary>
        private void SpawnIcon(HomeScreen home)
        {
            Transform icons = home.appIconContainer;
            GameObject prefab = home.appIconPrefab;
            if (icons == null || prefab == null)
            {
                Core.Log?.Warning($"HomeScreen exposes no icon prefab or container - '{_reg.Id}' has no home-screen icon.");
                return;
            }

            // HomeScreen.Start can run twice for one world load, so drop a previous icon before making a new one -
            // otherwise the app collects a second one on every re-entry.
            string iconName = "SideloadIcon_" + _reg.Id;
            Transform stale = icons.Find(iconName);
            if (stale != null) Object.DestroyImmediate(stale.gameObject);

            _icon = Object.Instantiate(prefab, icons);
            _icon.name = iconName;
            if (_reg.FirstOnHome)
            {
                _icon.transform.SetAsFirstSibling();
                Core.Log?.Msg($"'{Id}' icon placed first on the home screen, before {icons.childCount - 1} other icon(s).");
            }
            else _icon.transform.SetAsLastSibling();
            _icon.SetActive(true);

            Dress(_icon.transform, AppIconSprite.For(_reg), _reg.IconLabel, _reg.Id);

            var button = _icon.GetComponent<Button>();
            if (button != null)
            {
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener((UnityEngine.Events.UnityAction)(Open));
            }
            else Core.Log?.Warning($"the icon prefab has no Button component - '{_reg.Id}' cannot be opened from the home screen.");

            // Without this the icon exists but controller and arrow-key navigation walks straight past it.
            var selectable = _icon.GetComponent<Il2CppScheduleOne.UISelectable>();
            if (selectable != null && home.uiPanel != null) home.uiPanel.AddSelectable(selectable);

            // The unread badge is part of the prefab; the vanilla apps drive it through App.SetNotificationCount and
            // nothing else. Re-applied rather than reset, because a phone rebuilt on a scene change must not silently
            // drop a count the mod set before it.
            _badge = _icon.transform.Find("Notifications");
            Transform count = _badge != null ? _badge.Find("Text") : null;
            _badgeText = count != null ? count.GetComponent<Text>() : null;
            _badgeTmp = count != null ? count.GetComponent<Il2CppTMPro.TMP_Text>() : null;
            if (_badge == null) Core.Log?.Warning($"the icon prefab has no Notifications badge - '{_reg.Id}' cannot show a count.");
            else if (_badgeText == null && _badgeTmp == null) Core.Log?.Warning($"the badge on the icon for '{_reg.Id}' has no text - it shows without a count.");

            ApplyBadge();
        }

        /// <summary>
        /// Put an unread count on the app's home-screen icon, or clear it with zero. Exactly what
        /// <c>App.SetNotificationCount</c> does for a vanilla app, on the same prefab child.
        /// </summary>
        internal void SetBadge(int count)
        {
            _reg.Badge = Math.Max(0, count);
            ApplyBadge();
        }

        private void ApplyBadge()
        {
            if (_badge == null) return;

            string shown = _reg.Badge > 99 ? "99+" : _reg.Badge.ToString();
            if (_badgeText != null) _badgeText.text = shown;
            else if (_badgeTmp != null) _badgeTmp.text = shown;
            _badge.gameObject.SetActive(_reg.Badge > 0);
        }

        /// <summary>
        /// How long a slide-in stays up when the app does not say, in seconds.
        ///
        /// Longer than the game's own default of five (ScheduleOne.UI/NotificationsManager.cs:27). Vanilla notifies
        /// in fragments - a payment, a call missed - which five seconds is plenty for. A mod app's notification is a
        /// headline plus a sentence saying what it means and where to go, and the report was that it was gone before
        /// it could be read. It cannot be pressed and it does not come back, so the only thing that decides whether
        /// it was any use is whether it was still there when the player looked up.
        /// </summary>
        private const float NotifySeconds = 9f;

        /// <summary>
        /// The range an app may ask for. Under two seconds nothing can be read, and a banner that outstays half a
        /// minute is a mod holding a corner of somebody else's screen - there is no dismiss button on it.
        /// </summary>
        private const float NotifyMinSeconds = 2f;
        private const float NotifyMaxSeconds = 30f;

        /// <summary>
        /// Raise one of the game's own phone notifications for this app - the slide-in the vanilla apps use, with
        /// this app's icon on it, so a message arriving while the phone is closed reads like any other.
        /// </summary>
        internal void Notify(string title, string subtitle, float seconds)
        {
            try
            {
                if (!Il2CppScheduleOne.DevUtilities.Singleton<NotificationsManager>.InstanceExists) return;

                // Anything at or below zero means the app did not ask, which is the common case and the one every
                // caller got before this was settable.
                float upFor = seconds > 0f
                    ? Mathf.Clamp(seconds, NotifyMinSeconds, NotifyMaxSeconds)
                    : NotifySeconds;

                NotificationsManager manager = Il2CppScheduleOne.DevUtilities.Singleton<NotificationsManager>.Instance;
                manager.SendNotification(title ?? "", subtitle ?? "", AppIconSprite.For(_reg), upFor, true);
                Widen(manager);
            }
            catch (Exception e) { Core.Log?.Error($"notification from '{_reg.Id}' failed: {e.Message}"); }
        }

        /// <summary>
        /// As narrow as it may get: the icon, a short line and the padding around them.
        ///
        /// NOT the prefab's 500. Holding that as a floor left a short notice sitting in a box two thirds empty, which
        /// reads as a layout fault rather than as a small message. The box follows the text in both directions.
        /// </summary>
        private const float NotifyMinWidth = 280f;

        /// <summary>As wide as it may grow. Past this a notification stops being a glance and starts being a wall.</summary>
        private const float NotifyMaxWidth = 900f;

        /// <summary>Breathing room past the text, so the last word never touches the edge of the box.</summary>
        private const float NotifyTextPadding = 18f;

        /// <summary>
        /// Sizes the notification the game has just built to its own text, in both directions.
        ///
        /// The prefab is a fixed 500, which is what vanilla puts in it - "Payment received", "$500". A mod app sends
        /// a headline plus a sentence, and TextMeshPro cut them off mid-word: "One of the named str...". A short one
        /// gets a small box for the same reason: 500 around four words reads as a layout fault.
        ///
        /// It has to happen afterwards. The game instantiates the prefab inside SendNotification and hands nothing
        /// back, so the entry is picked up as the last child of EntryContainer - which SendNotification guarantees by
        /// calling SetAsLastSibling on it (ScheduleOne.UI/NotificationsManager.cs:29-30).
        ///
        /// ONLY THE ROOT IS SIZED. Measured from the live prefab: Container, Background, Title and Subtitle are all
        /// stretched (anchors 0..1) and follow it, each with its own inset - Background hangs 10 past both edges,
        /// Title gives up 52.5 to the icon. Setting them individually would fight those insets instead of using them.
        ///
        /// Best-effort throughout: a prefab that changes shape in a game update should cost a notification its width,
        /// never the notification.
        /// </summary>
        private void Widen(NotificationsManager manager)
        {
            try
            {
                RectTransform container = manager != null ? manager.EntryContainer : null;
                if (container == null || container.childCount == 0)
                {
                    Core.Log?.Warning("notification: no entry to widen.");
                    return;
                }

                RectTransform entry = container.GetChild(container.childCount - 1)?.GetComponent<RectTransform>();
                if (entry == null)
                {
                    Core.Log?.Warning("notification: the new entry has no RectTransform.");
                    return;
                }

                Transform box = entry.Find("Container");
                if (box == null)
                {
                    Core.Log?.Warning("notification: no 'Container' under the entry - left at prefab width.");
                    return;
                }

                float needed = NotifyMinWidth;
                needed = Mathf.Max(needed, Needed(box.Find("Title")));
                needed = Mathf.Max(needed, Needed(box.Find("Subtitle")));

                SetWidth(entry, Mathf.Min(needed, NotifyMaxWidth));
                PinLeftEdge(container);
            }
            catch (Exception e) { Core.Log?.Warning($"widening a notification failed: {e.Message}"); }
        }

        /// <summary>
        /// Makes the notification column grow to the RIGHT.
        ///
        /// Measured, after two wrong guesses: the container is a VerticalLayoutGroup with childAlignment
        /// `LowerRight`, sitting against the left edge of the screen with a ContentSizeFitter. Right alignment pins
        /// the right edge, so every pixel of extra width goes the other way - straight off the screen. That is why a
        /// widened notification came out with its first words missing, and why moving anchoredPosition did nothing:
        /// the group put it back on the next layout pass.
        ///
        /// Left alignment costs the vanilla notifications nothing. They are all one width, and the fitter sizes the
        /// column to its widest child, so with nothing wider than 500 in it the two alignments place them
        /// identically.
        /// </summary>
        private static void PinLeftEdge(RectTransform container)
        {
            HorizontalOrVerticalLayoutGroup group = container.GetComponent<HorizontalOrVerticalLayoutGroup>();
            if (group == null || group.childAlignment == TextAnchor.LowerLeft) return;

            group.childAlignment = TextAnchor.LowerLeft;
        }

        /// <summary>
        /// How wide the whole entry has to be for one of its text nodes to fit on one line.
        ///
        /// The text is stretched inside the entry and gives up room to the icon, which a stretched RectTransform
        /// states as a NEGATIVE sizeDelta.x. Adding that back is what turns "the text needs 600" into "the box needs
        /// 652.5", and it is read from the node rather than hard-coded so a re-laid-out prefab still lands right.
        /// </summary>
        private static float Needed(Transform node)
        {
            if (node == null) return 0f;

            Il2CppTMPro.TextMeshProUGUI text = node.GetComponent<Il2CppTMPro.TextMeshProUGUI>();
            RectTransform rt = node.GetComponent<RectTransform>();
            if (text == null || rt == null) return 0f;

            float inset = Mathf.Max(0f, -rt.sizeDelta.x);
            return text.preferredWidth + inset + NotifyTextPadding;
        }

        /// <summary>
        /// Sets the entry's width, stated twice because which one is read depends on how it is parented.
        ///
        /// A layout group rewrites sizeDelta on every pass and reads the LayoutElement instead - the first attempt
        /// set sizeDelta alone and the box was back to 500 by the next frame. sizeDelta stays for the case where
        /// there is no group. Where the extra width GOES is not decided here; see PinLeftEdge.
        /// </summary>
        private static void SetWidth(RectTransform entry, float width)
        {
            entry.sizeDelta = new Vector2(width, entry.sizeDelta.y);

            LayoutElement element = entry.GetComponent<LayoutElement>();
            if (element == null) return;

            element.minWidth = width;
            element.preferredWidth = width;
        }

        /// <summary>
        /// Put the picture and the caption on a fresh icon. The paths are the ones the game itself uses, with a
        /// component-wide search as the fallback so a renamed child degrades to a wrong-looking icon, not an exception.
        /// </summary>
        private static void Dress(Transform icon, Sprite sprite, string caption, string appId)
        {
            Transform image = icon.Find("Mask/Image");
            var picture = image != null ? image.GetComponent<Image>() : icon.GetComponentInChildren<Image>(true);
            if (picture != null && sprite != null) picture.sprite = sprite;
            else if (picture == null) Core.Log?.Warning($"no Image under the icon for '{appId}' - it keeps the prefab's picture.");

            if (!SetIconLabel(icon.gameObject, caption))
                Core.Log?.Warning($"no label found on the icon for '{appId}' - it stays unnamed.");
        }

        /// <summary>
        /// Write the caption. "Label" first, because that is where <c>GenerateAppIcon</c> writes: a legacy
        /// <see cref="Text"/> on 0.4.7, TextMeshPro on 0.4.8. The subtree sweep afterwards is only there to survive a renamed child in a game update.
        /// </summary>
        private static bool SetIconLabel(GameObject icon, string caption)
        {
            Transform label = icon.transform.Find("Label");
            if (label != null)
            {
                var text = label.GetComponent<Text>();
                if (text != null) { text.text = caption; return true; }

                var tmp = label.GetComponent<Il2CppTMPro.TextMeshProUGUI>();
                if (tmp != null) { tmp.text = caption; return true; }
            }

            foreach (Text legacy in icon.GetComponentsInChildren<Text>(true))
            {
                // "Notifications/Text" is the unread badge, not the caption - writing the app name into it would put
                // the name inside the little red circle.
                if (legacy.transform.parent != null && legacy.transform.parent.name == "Notifications") continue;
                legacy.text = caption;
                return true;
            }

            foreach (Il2CppTMPro.TextMeshProUGUI tmp in icon.GetComponentsInChildren<Il2CppTMPro.TextMeshProUGUI>(true))
            {
                tmp.text = caption;
                return true;
            }

            return false;
        }

        private void SubscribeShellEvents()
        {
            if (!Il2CppScheduleOne.UI.Phone.Phone.InstanceExists) return;

            _closeAppsHandler = Close;
            Il2CppScheduleOne.UI.Phone.Phone.Instance.closeApps += _closeAppsHandler;

            _exitHandler = DelegateSupport.ConvertDelegate<GameInput.ExitDelegate>(new System.Action<ExitAction>(OnExit));
            GameInput.RegisterExitListener(_exitHandler, 1);
        }

        /// <summary>
        /// Escape or right-click - the game raises both through the same chain (GameInput.cs:219-235), and the vanilla
        /// apps treat them alike: right-click steps back out of a conversation before it closes Messages.
        ///
        /// So the page gets first refusal. A page that navigated somewhere calls preventDefault() and the app stays
        /// open one level up; a page that did not, or that never listened, closes exactly as it always did. The press
        /// is marked used either way, otherwise the same press would also open the pause menu.
        /// </summary>
        /// <summary>
        /// The same press, arriving the one way the game cannot deliver it. See <see cref="TypingExit"/>: while a
        /// field holds the caret the game refuses to raise the exit action at all, so this is the rescue path rather
        /// than a second way in - it builds the action the listener would have received and runs the same handler.
        /// </summary>
        internal void ExitWhileTyping(bool secondary)
        {
            // Whether the game's own listener chain already delivered this press decides everything, and it depends on
            // a script execution order: if TextMeshPro deactivated the field before GameInput read the keyboard, the
            // real exit fired and this call is the same press arriving twice - which would step out of a conversation
            // AND close the app on one Escape. The frame stamp is the only thing that can tell the two apart.
            if (_exitFrame == UnityEngine.Time.frameCount) return;

            // Let go of the keyboard FIRST. A page that takes the back and stays open must not immediately be handed
            // the caret again by the data-typing rule, or the next press is swallowed exactly like this one was.
            Paint.Painter.ReleaseKeyboard();

            OnExit(new ExitAction(secondary ? ExitType.Secondary : ExitType.Primary));
        }

        /// <summary>The frame <see cref="OnExit"/> last acted on, so the rescue path can tell "the game never
        /// delivered this press" from "it did, and I am the echo".</summary>
        private int _exitFrame = -1;

        private void OnExit(ExitAction exit)
        {
            if (exit.Used || !IsShowing) return;

            exit.Used = true;
            _exitFrame = UnityEngine.Time.frameCount;

            try
            {
                // ExitType collapsed to Primary/Secondary in 0.4.6f11; Secondary is the old right-click.
                if (_view != null && _view.DispatchBack(exit.Type == ExitType.Secondary ? "rightClick" : "escape"))
                    return;
            }
            catch (Exception e) { Core.Log?.Error($"the back handler of '{_reg.Id}' threw: {e.Message}"); }

            Close();
        }

        /// <summary>True while this host's panel still exists - a destroyed one means the phone was rebuilt.</summary>
        internal bool IsAlive => _panel != null;

        /// <summary>
        /// Throw the page away and build it again from disk, script engine included - what a save in the override
        /// folder means to the person editing it. A page that was never opened has nothing to throw away and builds
        /// from disk anyway the first time it is.
        /// </summary>
        internal void Reload() => _view?.Reload();

        /// <summary>
        /// Take this app off the phone while the game runs: closed first if it is open, its game listeners released,
        /// its icon and panel destroyed. The page goes with the panel - the view notices its root is gone on the
        /// next tick and lets go of its engine, exactly as it does when the scene ends.
        /// </summary>
        internal void Teardown()
        {
            try { if (IsOpen) Close(); }
            catch (Exception e) { Core.Log?.Warning($"'{_reg.Id}' did not close before removal: {e.Message}"); }

            Release();

            if (_icon != null) Object.Destroy(_icon);
            if (_panel != null) Object.Destroy(_panel);
            _icon = null;
            _panel = null;
            _view = null;
        }

        /// <summary>Whether this app's page owns the keyboard, or would take it back next frame. The question
        /// <see cref="TypingExit"/> asks before rescuing a press, so it never takes one meant for the console.</summary>
        internal bool OwnsTyping => _view != null && _view.OwnsTyping;

#if DEBUG
        /// <summary>One line for the sideloadkeys console command: where this app's keyboard actually is.</summary>
        internal string TypingReport =>
            $"{Id}: caret in {_view?.FocusedFieldName ?? "nothing"}, "
            + $"data-typing on {_view?.TypingHomeName ?? "nothing"}, "
            + $"{(IsShowing ? "on screen" : "not on screen")}";
#endif

        /// <summary>Whether the app declared both orientations, and so may be turned by the player.</summary>
        internal bool CanTurn => _reg.CanTurn;

        /// <summary>Turn the phone the other way round. The player's half of the orientation.</summary>
        internal void Turn() => Registry.SetOrientation(_reg.Id, _reg.Portrait ? "landscape" : "portrait");

        internal void Open()
        {
            try
            {
                var phone = Il2CppScheduleOne.UI.Phone.Phone.Instance;
                if (Il2CppScheduleOne.UI.Phone.Phone.ActiveApp != null && Il2CppScheduleOne.UI.Phone.Phone.ActiveApp != _panel)
                    phone.RequestCloseApp();

                SetOpen(true);

                // The page is built on first open, not on spawn: a panel that has never been shown has no laid-out
                // rect, and measuring text against a zero-width viewport would wrap everything to nothing.
                Canvas.ForceUpdateCanvases();

                // Hidden BEFORE the build and faded up after it. The build freezes the frame it runs on, so the
                // finished page would otherwise snap into place at the far end of a stall - which reads as a
                // stutter rather than as loading. Nothing to cover on later opens, so nothing is done there.
                bool building = _view != null && !_view.Built;
                CanvasGroup fade = building ? AppFade.Hide(_container) : null;

                _view?.EnsureBuilt();

                // A reopen does not rebuild the page, so nothing in it asks for the caret back after SetOpen(false)
                // released the keyboard. Hand it back here, where every way of opening an app passes through.
                if (!building) _view?.RestoreFocus();

                // Switching the container off on close cost every text and picture its clip rectangle; a page that
                // was not built just now needs them back. See Paint/ClipMemory.cs.
                if (!building) _view?.ReassertClips();

                if (fade != null) AppFade.Play(fade);

#if DEBUG
                // The viewport constant in the design doc rests on this number, so measure it where it is real:
                // after the app is open and the canvas has laid the container out.
                Devtools.Probe.LogRect(_container != null ? _container.GetComponent<RectTransform>() : null, $"app container '{_reg.Id}'");
#endif
            }
            catch (Exception e) { Core.Log?.Error($"opening '{_reg.Id}' failed: {e.Message}"); }
        }

        /// <summary>
        /// Build the page without opening the app: the container is switched on invisible and without raycasts, built,
        /// and switched off again. Returns false, with the reason logged, when there is nothing to build or the panel
        /// cannot be laid out right now. Driven by Phone/Prebuild.cs.
        /// </summary>
        internal bool Prebuild()
        {
            if (_view == null || _container == null) { Core.Log?.Warning($"'{_reg.Id}' has no page to prebuild."); return false; }
            if (_view.Built) return false;
            if (_container.activeSelf) { Core.Log?.Msg($"'{_reg.Id}' is open - its page builds there."); return false; }
            if (_panel == null || !_panel.activeInHierarchy) { Core.Log?.Warning($"'{_reg.Id}' panel is inactive - its page builds on first open."); return false; }

            CanvasGroup group = _container.GetComponent<CanvasGroup>() ?? _container.AddComponent<CanvasGroup>();
            float alpha = group.alpha;
            bool raycasts = group.blocksRaycasts;
            group.alpha = 0f;
            group.blocksRaycasts = false;

            // AppsCanvas disables its Canvas while the phone is away. A disabled nested canvas is its own root, so
            // every clip rectangle the page measured would be in that canvas's space instead of the phone's - and
            // once the phone opens, text that should be cut off runs out of its box. The page is built under the
            // canvas exactly as an open app would be; the container's zero alpha keeps it unseen.
            Canvas apps = _appsCanvas != null ? _appsCanvas.GetComponent<Canvas>() : null;
            bool appsWasEnabled = apps != null && apps.enabled;
            if (apps == null) Core.Log?.Warning($"'{_reg.Id}' found no AppsCanvas canvas - its clip rectangles may be measured in the wrong space.");
            else apps.enabled = true;

            try
            {
                _container.SetActive(true);
                Canvas.ForceUpdateCanvases();
                _view.EnsureBuilt();
            }
            finally
            {
                if (apps != null) apps.enabled = appsWasEnabled;
                _container.SetActive(false);
                group.alpha = alpha;
                group.blocksRaycasts = raycasts;
            }

            return _view.Built;
        }

        internal void Close()
        {
            try { if (IsOpen) SetOpen(false); }
            catch (Exception e) { Core.Log?.Error($"closing '{_reg.Id}' failed: {e.Message}"); }
        }

        /// <summary>
        /// Give the shell back its subscriptions. Called when this host is dropped, which is every time the player
        /// returns to the menu and loads back in.
        ///
        /// <para><b>Without this the listeners never went away.</b> <see cref="SubscribeShellEvents"/> registers one
        /// exit listener and one <c>closeApps</c> handler per app, <c>HomeScreenPatch</c> respawns every host on each
        /// <c>HomeScreen.Start</c>, and nothing ever deregistered. So every load cycle added one dead listener per
        /// installed app to <c>GameInput.exitListeners</c> - a list vanilla walks on every single Escape and
        /// right-click, calling into hosts whose panels were destroyed scenes ago.</para>
        ///
        /// <para>A tester's log showed <b>244</b> of them, and every press produced a wall of
        /// <c>NullReferenceException at ScheduleOne.UI.App`1[T].Exit</c> - one per corpse. It leaks in Release
        /// exactly as it does in Debug; the only difference is that a Debug build has a tracer that prints the
        /// count, so the number is visible rather than merely the consequences.</para>
        ///
        /// <para>Both handlers are released even if the first throws, and a missing <c>Phone</c> instance is normal
        /// at teardown rather than a fault - the shell can be gone before we are.</para>
        /// </summary>
        internal void Release()
        {
            try
            {
                if (_exitHandler != null)
                {
                    GameInput.DeregisterExitListener(_exitHandler);
                    _exitHandler = null;
                }
            }
            catch (Exception e)
            {
                Core.Log?.Warning($"'{_reg.Id}' kept its exit listener: {e.Message}");
            }

            try
            {
                if (_closeAppsHandler != null)
                {
                    if (Il2CppScheduleOne.UI.Phone.Phone.InstanceExists)
                        Il2CppScheduleOne.UI.Phone.Phone.Instance.closeApps -= _closeAppsHandler;

                    _closeAppsHandler = null;
                }
            }
            catch (Exception e)
            {
                Core.Log?.Warning($"'{_reg.Id}' kept its closeApps handler: {e.Message}");
            }
        }

        /// <summary>
        /// The open/close dance the vanilla App class performs: swap which canvas is live, record the active app, and
        /// rotate the phone plus pull the camera in for landscape.
        /// </summary>
        private void SetOpen(bool open)
        {
            if (open && Il2CppScheduleOne.UI.Phone.Phone.ActiveApp != null && Il2CppScheduleOne.UI.Phone.Phone.ActiveApp != _panel) return;

            if (AppsCanvas.InstanceExists) AppsCanvas.Instance.SetIsOpen(open);
            if (HomeScreen.InstanceExists) HomeScreen.Instance.SetIsOpen(!open);

            if (Il2CppScheduleOne.UI.Phone.Phone.InstanceExists)
            {
                // A portrait app leaves the phone upright, exactly as a vanilla Vertical app does - and the camera
                // only pulls in for the wide ones, which is where the extra width has to come from.
                bool horizontal = open && !_reg.Portrait;
                Il2CppScheduleOne.UI.Phone.Phone.Instance.SetIsHorizontal(horizontal);
                Il2CppScheduleOne.UI.Phone.Phone.Instance.SetLookOffsetMultiplier(horizontal ? 0.6f : 1f);
            }

            Il2CppScheduleOne.UI.Phone.Phone.ActiveApp = open ? _panel : null;

            // Let go of the keyboard before the page disappears.
            //
            // A focused TMP_InputField holds GameInput.IsTyping true so that typing "w" edits instead of walking.
            // Deactivating the container does NOT deselect it - the field simply vanishes with the flag still set,
            // and the game is then in a state with no way out of it: the player cannot move, Escape does nothing
            // (GameplayMenu ignores every key while IsTyping), and the phone key does nothing either. The only
            // thing still listening is whatever opened the app in the first place.
            if (!open) Paint.Painter.ReleaseKeyboard();

            if (_container != null) _container.SetActive(open);
        }
    }
}
