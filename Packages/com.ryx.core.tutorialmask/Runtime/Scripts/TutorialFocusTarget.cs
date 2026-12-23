using UnityEngine;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// Optional setup for a tutorial focus target. <see cref="deltaSize"/> is added on top of the mask
    /// padding, in this rect's local units. <see cref="source"/> is the graphic whose sliced border
    /// defines the corner, when that graphic is not the Image on this object.
    /// <see cref="cornerRadius"/> overrides the measured corner, in the same local units. 0 keeps the measured
    /// shape. Half the shorter side or more is a pill.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("UI/Tutorial Focus Target")]
    public sealed class TutorialFocusTarget : MonoBehaviour
    {
        public Vector2 deltaSize;
        public Image source;
        public float cornerRadius;
    }
}
