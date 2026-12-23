using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// Shared visibility gate for tutorial UI hints (<see cref="TutorialFocusMask"/> and <see cref="TutorialFinger"/>).
    /// Combines:
    /// 1) Game-registered popup/ad predicates (catches native ads, paused states, and popups that do not cover the whole screen).
    /// 2) Zero-allocation <see cref="EventSystem.RaycastAll"/> target reachability (catches any UI popup/overlay covering the target,
    ///    while allowing hints whose target is inside the currently open popup).
    /// </summary>
    public static class TutorialPopupGate
    {
        /// <summary>
        /// Returns true if a tutorial hint targeting <paramref name="target"/> (or null for non-UI / world hints)
        /// must be hidden because a modal popup, menu or ad overlay is open.
        /// Hints targeting an element inside the currently open popup should return false unless another overlay is on top.
        /// </summary>
        public delegate bool BlockPredicate(RectTransform target);

        private static readonly List<BlockPredicate> _predicates = new List<BlockPredicate>();
        private static readonly List<RaycastResult> _raycastResults = new List<RaycastResult>(16);
        private static PointerEventData _pointerData;
        private static EventSystem _pointerEventSystem;
        private static Transform _cachedTopTransform;
        private static Canvas _cachedTopCanvas;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _predicates.Clear();
            _raycastResults.Clear();
            _pointerData = null;
            _pointerEventSystem = null;
            _cachedTopTransform = null;
            _cachedTopCanvas = null;
        }

        public static void Register(BlockPredicate predicate)
        {
            if (predicate != null && !_predicates.Contains(predicate))
                _predicates.Add(predicate);
        }

        public static void Unregister(BlockPredicate predicate)
        {
            if (predicate != null)
                _predicates.Remove(predicate);
        }

        /// <summary>
        /// True when any registered game gate blocks a tutorial hint for <paramref name="target"/>
        /// (pass null for world-space or non-UI hints).
        /// </summary>
        public static bool IsBlocked(RectTransform target = null)
        {
            for (var i = 0; i < _predicates.Count; i++)
            {
                if (_predicates[i](target))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// True when <paramref name="target"/> should be hidden because either a registered game popup/ad gate
        /// blocks it or another UI element sits in front of <paramref name="target"/> at <paramref name="screenPoint"/>.
        /// </summary>
        internal static bool ShouldHide(RectTransform target, Vector2 screenPoint, Transform ignoreRoot = null, Canvas targetEffectiveCanvas = null)
        {
            if (IsBlocked(target)) return true;
            return IsTargetOccluded(target, screenPoint, ignoreRoot, targetEffectiveCanvas);
        }

        /// <summary>
        /// Checks whether another UI element blocks pointer hits to <paramref name="target"/> at <paramref name="screenPoint"/>.
        /// Allocates nothing after the first call.
        /// </summary>
        internal static bool IsTargetOccluded(RectTransform target, Vector2 screenPoint, Transform ignoreRoot = null, Canvas targetEffectiveCanvas = null)
        {
            if (target == null) return false;
            var eventSystem = EventSystem.current;
            if (eventSystem == null) return false;

            if (_pointerData == null || _pointerEventSystem != eventSystem)
            {
                _pointerEventSystem = eventSystem;
                _pointerData = new PointerEventData(eventSystem);
            }

            _pointerData.position = screenPoint;
            _raycastResults.Clear();
            eventSystem.RaycastAll(_pointerData, _raycastResults);

            var count = _raycastResults.Count;
            if (count == 0) return false;

            // Find the first non-ignored hit and check whether target (or a child) is hit at all.
            var firstNonIgnored = -1;
            var targetHitIndex = -1;
            for (var i = 0; i < count; i++)
            {
                var go = _raycastResults[i].gameObject;
                if (go == null) continue;
                var t = go.transform;
                if (IsIgnored(t, ignoreRoot)) continue;

                if (firstNonIgnored < 0) firstNonIgnored = i;
                if (t == target || t.IsChildOf(target))
                {
                    targetHitIndex = i;
                    break;
                }
            }

            if (firstNonIgnored < 0) return false;

            // If target (or its child) is the topmost non-ignored hit, it is directly reachable.
            if (targetHitIndex == firstNonIgnored) return false;

            // If target (or its child) is hit behind another element, check if every element in front is merely an ancestor.
            if (targetHitIndex > firstNonIgnored)
            {
                for (var i = firstNonIgnored; i < targetHitIndex; i++)
                {
                    var go = _raycastResults[i].gameObject;
                    if (go == null) continue;
                    var t = go.transform;
                    if (IsIgnored(t, ignoreRoot)) continue;
                    if (t == target || t.IsChildOf(target) || target.IsChildOf(t)) continue;
                    return true;
                }

                return false;
            }

            // Target itself was not hit (e.g. a virtual RectTransform without a Graphic, like a joystick focus rect).
            // Only treat the topmost hit as an occluder if it renders in front of target's own Canvas.
            var topResult = _raycastResults[firstNonIgnored];
            var topTransform = topResult.gameObject.transform;
            if (target.IsChildOf(topTransform)) return false;

            var targetCanvas = targetEffectiveCanvas != null ? targetEffectiveCanvas : EffectiveCanvas(target);
            if (targetCanvas == null) return false;

            var topLayer = SortingLayer.GetLayerValueFromID(topResult.sortingLayer);
            var targetLayer = SortingLayer.GetLayerValueFromID(targetCanvas.sortingLayerID);
            if (topLayer != targetLayer) return topLayer > targetLayer;
            if (topResult.sortingOrder != targetCanvas.sortingOrder) return topResult.sortingOrder > targetCanvas.sortingOrder;

            // Same sorting layer and order: a hit on a different root canvas or later sibling is in front.
            if (_cachedTopTransform != topTransform)
            {
                _cachedTopTransform = topTransform;
                _cachedTopCanvas = EffectiveCanvas(topTransform);
            }

            var topCanvas = _cachedTopCanvas;
            if (topCanvas == null) return false;
            if (topCanvas.rootCanvas != targetCanvas.rootCanvas) return true;
            return IsDrawnAfter(topTransform, target);
        }

        private static bool IsIgnored(Transform t, Transform ignoreRoot)
        {
            if (ignoreRoot != null && (t == ignoreRoot || t.IsChildOf(ignoreRoot))) return true;
            return TutorialFocusMask.IsMaskOrLifted(t);
        }

        internal static Canvas EffectiveCanvas(Transform t)
        {
            var canvas = t.GetComponentInParent<Canvas>(true);
            while (canvas != null && !canvas.isRootCanvas && !canvas.overrideSorting)
                canvas = canvas.transform.parent != null ? canvas.transform.parent.GetComponentInParent<Canvas>(true) : null;
            return canvas;
        }

        private static bool IsDrawnAfter(Transform a, Transform b)
        {
            // Find lowest common ancestor and compare sibling indices.
            for (var ca = a; ca != null; ca = ca.parent)
            {
                var parent = ca.parent;
                if (parent == null) break;
                for (var cb = b; cb != null; cb = cb.parent)
                {
                    if (cb.parent == parent)
                        return ca.GetSiblingIndex() > cb.GetSiblingIndex();
                }
            }

            return false;
        }
    }
}
