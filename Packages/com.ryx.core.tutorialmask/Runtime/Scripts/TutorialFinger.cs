using UnityEngine;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// The tutorial finger on its own: points at a UI element without dimming the screen and without blocking taps,
    /// so the player can still walk, turn the camera or press anything else. Same art, size and motion as the finger of
    /// <see cref="TutorialFocusMask"/>; use the mask instead when the step must stop every other input.
    ///
    /// The finger follows the target every frame, hides while the target is inactive or off screen, and steps aside
    /// while the focus mask highlights the same target (the mask draws its own finger). It takes no taps.
    /// Call <see cref="Show"/> when the step starts (calling it again every frame is free) and <see cref="Hide"/> with
    /// the same owner when it ends. One finger is shown at a time; a new owner replaces the previous one.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TutorialFinger : MonoBehaviour
    {
        private const int SortingOrder = 30003;
        private const float Padding = 12f;
        private const float ReferenceShortSide = 1080f;

        private static TutorialFinger _instance;

        private readonly Vector3[] _corners = new Vector3[4];

        private Canvas _canvas;
        private RectTransform _canvasRect;
        private RectTransform _pointer;
        private object _owner;
        private RectTransform _target;
        private Canvas _targetRoot;
        private Canvas _targetEffectiveCanvas;

        /// <summary>Finger on <paramref name="target"/>. A null target hides this owner's finger.</summary>
        public static void Show(object owner, RectTransform target)
        {
            if (target == null)
            {
                Hide(owner);
                return;
            }

            var finger = _instance != null ? _instance : Create();
            if (ReferenceEquals(finger._owner, owner) && finger._target == target) return;
            finger._owner = owner;
            finger._target = target;
            finger._targetRoot = RootCanvasOf(target);
            finger._targetEffectiveCanvas = TutorialPopupGate.EffectiveCanvas(target);
            finger.ConfigureCanvas();
            finger.Refresh();
        }

        public static void Hide(object owner)
        {
            if (_instance != null && ReferenceEquals(_instance._owner, owner)) _instance.Clear();
        }

        private static TutorialFinger Create()
        {
            var go = new GameObject("TutorialFinger", typeof(RectTransform), typeof(Canvas));
            var finger = go.AddComponent<TutorialFinger>();
            finger._canvas = go.GetComponent<Canvas>();
            finger._canvasRect = (RectTransform)go.transform;
            finger._canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            finger._pointer = TutorialFocusPointer.Create(go.transform, out _);
            _instance = finger;
            return finger;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void LateUpdate()
        {
            if (_owner != null) Refresh();
        }

        private void Clear()
        {
            _owner = null;
            _target = null;
            _targetRoot = null;
            _targetEffectiveCanvas = null;
            TutorialFocusPointer.Hide(_pointer);
        }

        private void ConfigureCanvas()
        {
            var root = _targetRoot;
            if (root != null && root.renderMode == RenderMode.ScreenSpaceCamera && root.worldCamera != null)
            {
                _canvas.renderMode = RenderMode.ScreenSpaceCamera;
                _canvas.worldCamera = root.worldCamera;
                _canvas.planeDistance = root.planeDistance;
            }
            else
            {
                _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            }

            _canvas.sortingLayerID = TutorialFocusMask.TopSortingLayerId();
            _canvas.sortingOrder = SortingOrder;
        }

        private void Refresh()
        {
            if (_target == null)
            {
                Clear();
                return;
            }

            if (!_target.gameObject.activeInHierarchy || TutorialFocusMask.IsFocusing(_target))
            {
                TutorialFocusPointer.Hide(_pointer);
                return;
            }

            var scale = _targetRoot != null && _targetRoot.renderMode != RenderMode.WorldSpace
                ? _targetRoot.scaleFactor
                : Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height) / ReferenceShortSide);
            if (!Mathf.Approximately(_canvas.scaleFactor, scale)) _canvas.scaleFactor = scale;

            var eventCamera = _targetRoot == null || _targetRoot.renderMode == RenderMode.ScreenSpaceOverlay
                ? null
                : _targetRoot.worldCamera != null ? _targetRoot.worldCamera : Camera.main;
            _target.GetWorldCorners(_corners);
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (var i = 0; i < 4; i++)
            {
                var point = RectTransformUtility.WorldToScreenPoint(eventCamera, _corners[i]);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            var onScreen = max.x > 0f && max.y > 0f && min.x < Screen.width && min.y < Screen.height;
            var screenCenter = (min + max) * 0.5f;
            var canvasCamera = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            if (!onScreen
                || TutorialPopupGate.ShouldHide(_target, screenCenter, transform, _targetEffectiveCanvas)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, min, canvasCamera, out var localMin)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, max, canvasCamera, out var localMax))
            {
                TutorialFocusPointer.Hide(_pointer);
                return;
            }

            var center = (localMin + localMax) * 0.5f;
            var size = localMax - localMin + new Vector2(Padding * 2f, Padding * 2f);
            TutorialFocusPointer.Place(_pointer, center, size, _canvasRect.rect, true);
        }

        private static Canvas RootCanvasOf(Transform target)
        {
            var canvas = target.GetComponentInParent<Canvas>(true);
            return canvas != null ? canvas.rootCanvas : null;
        }
    }
}
