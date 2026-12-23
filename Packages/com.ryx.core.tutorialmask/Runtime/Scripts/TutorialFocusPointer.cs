using UnityEngine;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// One finger, drawn on the focus canvas itself. Scene hands are a sprite plus an animator that
    /// rewrites anchoredPosition and pulses localScale between 0.6 and 0.8, on whatever parent the
    /// tutorial parented them to, so the same art is a different size on every button and often sits
    /// under the dim. This rect is parented to the mask, uses the sprite's own pixel size, and is not
    /// maskable, so it stays the same size and stays above the hole.
    /// The art points up-left; the tip pivot is the opaque fingertip of that texture.
    /// </summary>
    public static class TutorialFocusPointer
    {
        public const string ResourceName = "RyxTutorialMask/TutorialFocusHand";
        public const string SceneSpriteName = "Tutorial_Focus_Icon_Hand";

        private const float TipPixelX = 9f;
        private const float TipPixelYFromTop = 3f;
        private const float TipInset = 10f;
        private const float Nudge = 22f;
        private const float NudgePeriod = 0.9f;

        public static RectTransform Create(Transform parent, out Image image)
        {
            var go = new GameObject("Pointer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.localScale = Vector3.one;

            image = go.GetComponent<Image>();
            image.raycastTarget = false;
            image.maskable = false;
            image.preserveAspect = true;
            image.sprite = Resources.Load<Sprite>(ResourceName);
            if (image.sprite != null)
            {
                var size = image.sprite.rect.size;
                rect.pivot = size.x > 1f && size.y > 1f
                    ? new Vector2(TipPixelX / size.x, (size.y - TipPixelYFromTop) / size.y)
                    : new Vector2(0.05f, 0.98f);
                rect.sizeDelta = size;
            }

            go.SetActive(false);
            if (image.sprite == null)
                Debug.LogWarning("TutorialFocusMask: TutorialFocusHand sprite is missing. Scene fingers stay as they are.");
            return rect;
        }

        public static void Hide(RectTransform pointer)
        {
            if (pointer != null && pointer.gameObject.activeSelf) pointer.gameObject.SetActive(false);
        }

        /// <summary>
        /// Puts the fingertip on the hole corner that leaves the hand the most room, then eases it
        /// toward the hole and back. Size is not touched here.
        /// </summary>
        public static void Place(RectTransform pointer, Vector2 holeCenter, Vector2 holeSize, Rect canvasRect, bool visible)
        {
            if (pointer == null) return;
            if (!visible)
            {
                Hide(pointer);
                return;
            }

            if (!pointer.gameObject.activeSelf) pointer.gameObject.SetActive(true);

            var half = holeSize * 0.5f;
            var inset = Mathf.Min(TipInset, Mathf.Max(0f, Mathf.Min(half.x, half.y) * 0.35f));
            var size = pointer.sizeDelta;
            var pivot = pointer.pivot;
            var best = float.MaxValue;
            var bestRot = 0f;
            var bestTip = holeCenter;
            Consider(0f, new Vector2(half.x - inset, -half.y + inset), holeCenter, size, pivot, canvasRect, ref best, ref bestRot, ref bestTip);
            Consider(-90f, new Vector2(-half.x + inset, -half.y + inset), holeCenter, size, pivot, canvasRect, ref best, ref bestRot, ref bestTip);
            Consider(90f, new Vector2(half.x - inset, half.y - inset), holeCenter, size, pivot, canvasRect, ref best, ref bestRot, ref bestTip);
            Consider(180f, new Vector2(-half.x + inset, half.y - inset), holeCenter, size, pivot, canvasRect, ref best, ref bestRot, ref bestTip);

            var toward = holeCenter - bestTip;
            var distance = toward.magnitude;
            if (distance > 1f)
            {
                var wave = 0.5f - 0.5f * Mathf.Cos(Time.unscaledTime * (Mathf.PI * 2f / NudgePeriod));
                var amp = wave * Nudge;
                var limit = distance * 0.45f;
                if (amp > limit) amp = limit;
                bestTip += toward / distance * amp;
            }

            var rotation = Quaternion.Euler(0f, 0f, bestRot);
            if (pointer.localRotation != rotation) pointer.localRotation = rotation;
            if (pointer.anchoredPosition != bestTip) pointer.anchoredPosition = bestTip;
        }

        /// <summary>
        /// A finger that runs its own gesture (the joystick swipe) instead of the shared pulse animator.
        /// The mask leaves that object alone and does not draw a second finger on top of it.
        /// </summary>
        public static bool IsCustomHint(GameObject go)
        {
            if (go == null) return false;
            var behaviours = go.GetComponents<MonoBehaviour>();
            for (var i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                // Animator is a Behaviour, not a MonoBehaviour, so it never shows up here.
                if (behaviour == null || behaviour is Graphic || behaviour is GraphicRaycaster || behaviour is BaseMeshEffect)
                    continue;
                return true;
            }

            return false;
        }

        public static bool IsSceneHand(GameObject go)
        {
            if (go == null) return false;
            if (NameIsHand(go.name)) return true;
            var images = go.GetComponentsInChildren<Image>(true);
            for (var i = 0; i < images.Length; i++)
            {
                var sprite = images[i].sprite;
                if (sprite != null && sprite.name == SceneSpriteName) return true;
            }

            return false;
        }

        public static bool NameIsHand(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            var count = name.Length;
            for (var i = 0; i < count; i++)
            {
                if (SliceEquals(name, i, "finger")) return true;
                if (SliceEquals(name, i, "hand") && !SliceEquals(name, i, "handle")) return true;
            }

            return false;
        }

        private static void Consider(float degrees, Vector2 corner, Vector2 holeCenter, Vector2 size, Vector2 pivot, Rect canvas,
            ref float best, ref float bestRot, ref Vector2 bestTip)
        {
            var tip = holeCenter + corner;
            var score = Overflow(tip, degrees, size, pivot, canvas) + (degrees == 0f ? 0f : 0.25f);
            if (score >= best) return;
            best = score;
            bestRot = degrees;
            bestTip = tip;
        }

        private static float Overflow(Vector2 tip, float degrees, Vector2 size, Vector2 pivot, Rect canvas)
        {
            var rad = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);
            var left = -pivot.x * size.x;
            var right = (1f - pivot.x) * size.x;
            var bottom = -pivot.y * size.y;
            var top = (1f - pivot.y) * size.y;
            return Outside(tip, left, bottom, cos, sin, canvas)
                   + Outside(tip, right, bottom, cos, sin, canvas)
                   + Outside(tip, right, top, cos, sin, canvas)
                   + Outside(tip, left, top, cos, sin, canvas);
        }

        private static float Outside(Vector2 tip, float x, float y, float cos, float sin, Rect canvas)
        {
            var wx = tip.x + (x * cos - y * sin);
            var wy = tip.y + (x * sin + y * cos);
            var overflow = 0f;
            if (wx < canvas.xMin) overflow += canvas.xMin - wx;
            else if (wx > canvas.xMax) overflow += wx - canvas.xMax;
            if (wy < canvas.yMin) overflow += canvas.yMin - wy;
            else if (wy > canvas.yMax) overflow += wy - canvas.yMax;
            return overflow;
        }

        private static bool SliceEquals(string name, int start, string token)
        {
            if (start + token.Length > name.Length) return false;
            for (var i = 0; i < token.Length; i++)
            {
                var a = name[start + i];
                var b = token[i];
                if (a >= 'A' && a <= 'Z') a = (char)(a + 32);
                if (a != b) return false;
            }

            return true;
        }
    }
}
