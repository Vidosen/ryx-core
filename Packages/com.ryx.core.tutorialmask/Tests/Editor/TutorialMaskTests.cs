using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask.Tests
{
    public sealed class TutorialMaskTests
    {
        private const int Size = 100;

        [Test]
        public void Corner_Circle_IsDetectedAsCircle()
        {
            var measured = TutorialFocusMask.CornerFromPixels(RoundedSquare(50f), Size, Size);

            Assert.That(measured.Circle, Is.True);
            Assert.That(measured.RadiusPixels, Is.EqualTo(50f).Within(1f));
        }

        [Test]
        public void Corner_RoundedSquare_IsNotCircle()
        {
            var measured = TutorialFocusMask.CornerFromPixels(RoundedSquare(20f), Size, Size);

            Assert.That(measured.Circle, Is.False);
            Assert.That(measured.RadiusPixels, Is.InRange(10f, 20f));
        }

        [Test]
        public void Corner_SharpSquareAndEmptySprite_HaveNoRadius()
        {
            Assert.That(TutorialFocusMask.CornerFromPixels(RoundedSquare(0f), Size, Size).RadiusPixels, Is.Zero);
            Assert.That(TutorialFocusMask.CornerFromPixels(new Color32[Size * Size], Size, Size).RadiusPixels, Is.Zero);
        }

        [TestCase("TutorHand", true)]
        [TestCase("finger_01", true)]
        [TestCase("Handle", false)]
        [TestCase("HintText", false)]
        [TestCase(null, false)]
        public void NameIsHand_MatchesOnlyHands(string name, bool expected)
        {
            Assert.That(TutorialFocusPointer.NameIsHand(name), Is.EqualTo(expected));
        }

        [Test]
        public void PopupGate_BlocksOnlyWhilePredicateIsRegistered()
        {
            TutorialPopupGate.BlockPredicate block = _ => true;
            TutorialPopupGate.Register(block);
            try
            {
                Assert.That(TutorialPopupGate.IsBlocked(), Is.True);
            }
            finally
            {
                TutorialPopupGate.Unregister(block);
            }

            Assert.That(TutorialPopupGate.IsBlocked(), Is.False);
        }

        [Test]
        public void Resources_AreFound()
        {
            Assert.That(Resources.Load<Sprite>(TutorialFocusPointer.ResourceName), Is.Not.Null);
            Assert.That(Resources.Load<Shader>("RyxTutorialMask/TutorialFocusHole"), Is.Not.Null);
        }

        [Test]
        public void ReverseMask_BlocksEverythingExceptPassThroughInsideHole()
        {
            var hole = new GameObject("Hole", typeof(RectTransform), typeof(Image), typeof(ReverseMaskHole));
            var overlay = new GameObject("Overlay", typeof(RectTransform), typeof(Image), typeof(ReverseMask));
            var target = new GameObject("Target", typeof(RectTransform));
            try
            {
                ((RectTransform)hole.transform).sizeDelta = new Vector2(100f, 100f);
                ((RectTransform)target.transform).sizeDelta = new Vector2(50f, 50f);
                overlay.transform.SetParent(hole.transform, false);
                var mask = overlay.GetComponent<ReverseMask>();

                Assert.That(mask.IsRaycastLocationValid(new Vector2(80f, 0f), null), Is.True, "dimmed area takes the tap");
                Assert.That(mask.IsRaycastLocationValid(new Vector2(40f, 0f), null), Is.False, "hole lets the tap through");

                mask.passThrough = (RectTransform)target.transform;
                Assert.That(mask.IsRaycastLocationValid(new Vector2(40f, 0f), null), Is.True, "hole padding takes the tap");
                Assert.That(mask.IsRaycastLocationValid(Vector2.zero, null), Is.False, "target gets the tap");
            }
            finally
            {
                Object.DestroyImmediate(hole);
                Object.DestroyImmediate(target);
            }
        }

        private static Color32[] RoundedSquare(float radius)
        {
            var pixels = new Color32[Size * Size];
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var dx = Mathf.Max(0f, Mathf.Abs(x + 0.5f - Size * 0.5f) - (Size * 0.5f - radius));
                    var dy = Mathf.Max(0f, Mathf.Abs(y + 0.5f - Size * 0.5f) - (Size * 0.5f - radius));
                    if (dx * dx + dy * dy <= radius * radius) pixels[y * Size + x] = new Color32(255, 255, 255, 255);
                }
            }

            return pixels;
        }
    }
}
