using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI.Phone;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sideload.Calls
{
    /// <summary>
    /// The call at the wheel: the game's own call dialog, copied, shrunk and moved to the left edge of the screen.
    ///
    /// The game's call screen itself cannot open in a car: it pushes a UI state that takes the steering and the cursor,
    /// and closing it ends the camera's transform override, which drops the driver's camera to the road. In the car
    /// the phone key therefore moves this copy between the left edge and the middle of the screen instead. The copy is plain uGUI on a canvas without a raycaster, so every key still goes to the
    /// vehicle. It shows the same portrait, name and text as the original, and its lines move on by themselves after
    /// their reading time (CallCenter.LineSeconds) instead of waiting for a key.
    /// </summary>
    internal static class DrivePanel
    {
        private const float Scale = 0.62f;
        private const float MoveSeconds = 0.25f;
        private static readonly Vector2 SidePosition = new Vector2(36f, 90f);
        private static readonly Vector2 MiddlePosition = new Vector2(0f, 60f);
        private const float SecondsPerChar = 0.015f;   // the game's own typewriter speed (CallInterface.TimePerChar)

        private static GameObject _root;
        private static RectTransform _bubble;
        private static Image _picture;
        private static TextMeshProUGUI _name;
        private static TextMeshProUGUI _text;
        private static CallInterface _source;
        private static float _rollStart;
        private static int _length;
        private static bool _centered;
        private static float _blend;   // 0 at the left edge, 1 in the middle

        internal static bool IsCentered => _centered;

        /// <summary>Moves the dialog to the middle (full size) or back to the left edge, with a short glide.</summary>
        internal static void SetCentered(bool centered, bool instant = false)
        {
            _centered = centered;
            if (instant) { _blend = centered ? 1f : 0f; Place(); }
        }

        internal static bool IsShown => _root != null && _root.activeSelf;

        /// <summary>Shows the bubble for this caller. False when the game's dialog could not be copied.</summary>
        internal static bool Show(Sprite picture, string caller)
        {
            try
            {
                if (_root == null && !Build()) return false;
                if (_picture != null) _picture.sprite = picture;
                if (_name != null) _name.text = caller ?? "";
                if (_text != null) _text.text = "";
                _root.SetActive(true);
                return true;
            }
            catch (Exception e)
            {
                Core.Log?.Error("calls: showing the call at the wheel failed: " + e);
                return false;
            }
        }

        /// <summary>Starts one line, typed out at the game's speed, with the game's own markup applied.</summary>
        internal static void SetLine(string line)
        {
            if (_text == null) return;
            string shown = line ?? "";
            try { if (_source != null) shown = _source.ProcessText(shown); }
            catch (Exception e)
            {
                Core.Log?.Warning("calls: the game's text markup failed, the line shows without it: " + e.Message);
                shown = CallCenter.Plain(line);
            }
            _text.text = shown;
            _text.maxVisibleCharacters = 0;
            _text.ForceMeshUpdate();
            _length = _text.GetParsedText().Length;
            _rollStart = Time.time;
        }

        internal static void Tick()
        {
            if (!IsShown || _text == null) return;
            float target = _centered ? 1f : 0f;
            if (_blend != target)
            {
                _blend = Mathf.MoveTowards(_blend, target, Time.unscaledDeltaTime / MoveSeconds);
                Place();
            }
            int visible = Mathf.Min(_length, (int)((Time.time - _rollStart) / SecondsPerChar));
            if (_text.maxVisibleCharacters != visible) _text.maxVisibleCharacters = visible;
        }

        internal static void Hide()
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            SetCentered(false, true);
        }

        /// <summary>
        /// Puts the dialog between the left edge and the middle. Both ends are expressed from the centre of the canvas,
        /// so one eased value can carry position and size together.
        /// </summary>
        private static void Place()
        {
            if (_bubble == null || _root == null) return;
            var canvas = _root.GetComponent<RectTransform>();
            float width = canvas != null ? canvas.rect.width : 1920f;
            Vector2 size = _bubble.rect.size;
            float t = Mathf.SmoothStep(0f, 1f, _blend);
            var side = new Vector2(-width / 2f + SidePosition.x + size.x * Scale / 2f, SidePosition.y);
            float scale = Mathf.Lerp(Scale, 1f, t);
            _bubble.anchorMin = new Vector2(0.5f, 0.5f);
            _bubble.anchorMax = new Vector2(0.5f, 0.5f);
            _bubble.pivot = new Vector2(0.5f, 0.5f);
            _bubble.anchoredPosition = Vector2.Lerp(side, MiddlePosition, t);
            _bubble.localScale = new Vector3(scale, scale, 1f);
        }

        private static bool Build()
        {
            _source = Singleton<CallInterface>.InstanceExists ? Singleton<CallInterface>.Instance : null;
            if (_source == null || _source.Container == null)
            {
                Core.Log?.Warning("calls: the game's call dialog is missing - the call at the wheel has nothing to copy.");
                return false;
            }

            _root = new GameObject("Sideload.CallAtTheWheel");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;

            // Scaled like the original, so the copy has the original's proportions before it is shrunk.
            var scaler = _root.AddComponent<CanvasScaler>();
            CanvasScaler original = _source.Canvas != null ? _source.Canvas.GetComponent<CanvasScaler>() : null;
            if (original != null)
            {
                scaler.uiScaleMode = original.uiScaleMode;
                scaler.referenceResolution = original.referenceResolution;
                scaler.matchWidthOrHeight = original.matchWidthOrHeight;
                scaler.screenMatchMode = original.screenMatchMode;
            }
            else
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }

            Transform container = _source.Container;
            GameObject copy = UnityEngine.Object.Instantiate(container.gameObject, _root.transform, false);
            copy.name = "Bubble";
            copy.SetActive(true);
            _bubble = copy.GetComponent<RectTransform>();

            _picture = Twin<Image>(container, copy.transform, _source.ProfilePicture != null ? _source.ProfilePicture.transform : null);
            _name = Twin<TextMeshProUGUI>(container, copy.transform, _source.NameLabel != null ? _source.NameLabel.transform : null);
            _text = Twin<TextMeshProUGUI>(container, copy.transform, _source.MainText != null ? _source.MainText.transform : null);
            Transform prompt = Twin<Transform>(container, copy.transform, _source.ContinuePrompt);
            if (prompt != null) prompt.gameObject.SetActive(false);   // the lines move on by themselves here

            // Nothing in the copy may act like the original: no script, no open animation, no input, fully visible.
            foreach (CallInterface stray in copy.GetComponentsInChildren<CallInterface>(true)) UnityEngine.Object.Destroy(stray);
            // By type name: the Animation component lives in a module Sideload does not reference.
            foreach (Behaviour part in copy.GetComponentsInChildren<Behaviour>(true))
                if (part != null && part.GetIl2CppType().Name == "Animation") part.enabled = false;
            foreach (CanvasGroup group in copy.GetComponentsInChildren<CanvasGroup>(true))
            {
                group.alpha = 1f;
                group.interactable = false;
                group.blocksRaycasts = false;
            }

            _bubble.anchorMin = new Vector2(0.5f, 0.5f);
            _bubble.anchorMax = new Vector2(0.5f, 0.5f);
            _bubble.pivot = new Vector2(0.5f, 0.5f);
            _blend = 0f;
            Place();

            if (_picture == null || _name == null || _text == null)
                Core.Log?.Warning($"calls: the copied call dialog lacks a part (picture {_picture != null}, name {_name != null}, text {_text != null}) - it shows what it has.");
            Core.Log?.Msg($"calls: the call dialog for the wheel is built from '{container.name}' ({_bubble.sizeDelta.x:0}x{_bubble.sizeDelta.y:0} at {Scale:0.##}x).");
            return true;
        }

        /// <summary>The copy's counterpart of a part of the original, found by its path below the container.</summary>
        private static T Twin<T>(Transform original, Transform copy, Transform part) where T : Component
        {
            if (part == null) return null;
            var path = new List<string>();
            for (Transform t = part; t != null && t != original; t = t.parent) path.Insert(0, t.name);
            if (part != original && (part.parent == null || !part.IsChildOf(original)))
            {
                Core.Log?.Warning($"calls: '{part.name}' is not inside the call dialog's container - the copy goes without it.");
                return null;
            }
            Transform found = path.Count == 0 ? copy : copy.Find(string.Join("/", path));
            if (found == null) { Core.Log?.Warning($"calls: '{string.Join("/", path)}' is missing in the copied call dialog."); return null; }
            if (typeof(T) == typeof(Transform)) return (T)(Component)found;
            return found.GetComponent<T>();
        }
    }
}
