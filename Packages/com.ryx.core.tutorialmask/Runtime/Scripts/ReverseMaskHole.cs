using UnityEngine;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// Hole for a <see cref="ReverseMask"/> overlay. Works like a regular <see cref="Mask"/>,
    /// but does not limit raycasts of its children to its own rect. A plain Mask lets the overlay
    /// receive taps only inside the hole, so the dimmed area could not block anything; with this
    /// component the overlay blocks the whole dimmed area and ReverseMask lets taps through the hole.
    /// </summary>
    [AddComponentMenu("UI/Reverse Mask Hole")]
    public class ReverseMaskHole : Mask
    {
        public override bool IsRaycastLocationValid(Vector2 sp, Camera eventCamera)
        {
            return true;
        }

#if UNITY_EDITOR
        protected override void Reset()
        {
            base.Reset();
            // The hole itself must not take taps meant for the highlighted element.
            if (graphic != null) graphic.raycastTarget = false;
        }
#endif
    }
}
