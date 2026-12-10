using UnityEngine;
using UnityEngine.UI;

namespace Sideload.Calls
{
    /// <summary>
    /// The call at the wheel: a small panel at the left edge of the screen with the caller and the current line.
    ///
    /// The game's call screen pushes a UI state that takes the steering, the camera and the cursor, which is fine on
    /// foot and dangerous in a car. This panel takes nothing: it has no raycaster, so every click and key still goes
    /// to the vehicle, and its lines move on by themselves after their reading time (CallCenter.LineSeconds).
    /// </summary>
    internal static class DrivePanel
    {
        internal const string Id = "sideload-calls-drive";

        private static GameObject _root;
        private static RectTransform _panel;

        internal static void Show()
        {
            try
            {
                if (_root == null) Build();
                _root.SetActive(true);
                if (!Host.Surfaces.IsMounted(Id))
                {
                    Canvas.ForceUpdateCanvases();
                    if (!Host.Surfaces.Mount(_panel, Id, "Sideload.Assets.callsdrive", typeof(Core).Assembly, 0f))
                        Core.Log?.Error("calls: the side panel could not be mounted - the call plays without text.");
                }
            }
            catch (Exception e)
            {
                Core.Log?.Error("calls: showing the side panel failed: " + e);
            }
        }

        internal static void Hide()
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
        }

        private static void Build()
        {
            _root = new GameObject("Sideload.CallPanel");
            UnityEngine.Object.DontDestroyOnLoad(_root);

            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;

            var scaler = _root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var panel = new GameObject("Panel");
            panel.transform.SetParent(_root.transform, false);
            _panel = panel.AddComponent<RectTransform>();
            _panel.anchorMin = new Vector2(0f, 0.5f);
            _panel.anchorMax = new Vector2(0f, 0.5f);
            _panel.pivot = new Vector2(0f, 0.5f);
            _panel.anchoredPosition = new Vector2(32f, 40f);
            _panel.sizeDelta = new Vector2(480f, 200f);

            Core.Log?.Msg("calls: side panel built.");
        }
    }
}
