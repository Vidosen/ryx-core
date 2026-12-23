using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// Inverted UI mask for tutorial focus screens.
    /// The Image on this object is drawn everywhere EXCEPT the area of the parent mask,
    /// which gives a dimmed screen with a "hole" over the highlighted element.
    /// With a <see cref="ReverseMaskHole"/> parent the dimmed area also blocks all taps,
    /// while taps inside the hole go through to the highlighted element.
    ///
    /// Hierarchy:
    ///   Hole     - Image (hole shape, Raycast Target off) + ReverseMaskHole (Show Mask Graphic off), placed over the target.
    ///     Overlay - Image (dark semi-transparent color, Raycast Target on) + ReverseMask, large enough to cover the screen.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Image))]
    public class ReverseMask : MonoBehaviour, IMaterialModifier, ICanvasRaycastFilter
    {
        private static readonly int StencilCompId = Shader.PropertyToID("_StencilComp");

        [Tooltip("Optional. When set, only taps inside both the hole and this rect pass through, so the hole's padding cannot reach a neighbouring button.")]
        public RectTransform passThrough;

        private Image _image;
        private Mask _hole;
        private Material _sourceMaterial;
        private Material _customMaterial;

        private void OnEnable()
        {
            _image = GetComponent<Image>();
            _hole = null;
            if (_image != null) _image.SetMaterialDirty();
        }

        private void OnDisable()
        {
            if (_image != null) _image.SetMaterialDirty();
            ReleaseMaterial();
        }

        private void OnDestroy()
        {
            ReleaseMaterial();
        }

        private void OnTransformParentChanged()
        {
            _hole = null;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (_image == null) _image = GetComponent<Image>();
            if (_image != null) _image.SetMaterialDirty();

            var hole = GetComponentInParent<Mask>();
            if (hole != null && (!(hole is ReverseMaskHole) || _image == null || !_image.raycastTarget))
            {
                Debug.LogWarning(
                    $"ReverseMask '{name}': the dimmed area does not block input. Use ReverseMaskHole instead of Mask " +
                    $"on '{hole.name}' and keep Raycast Target on for this Image.", this);
            }
        }
#endif

        public Material GetModifiedMaterial(Material baseMaterial)
        {
            if (!isActiveAndEnabled || baseMaterial == null) return baseMaterial;

            // Invert only a material that is actually clipped by a parent mask (stencil test Equal).
            // Without an active mask the overlay is drawn as a plain full image.
            if (!baseMaterial.HasProperty(StencilCompId) ||
                (CompareFunction)Mathf.RoundToInt(baseMaterial.GetFloat(StencilCompId)) != CompareFunction.Equal)
            {
                return baseMaterial;
            }

            // baseMaterial is the stencil material produced by the parent mask (cached by StencilMaterial),
            // so the inverted copy is rebuilt only when that material actually changes.
            if (_customMaterial == null || _sourceMaterial != baseMaterial)
            {
                ReleaseMaterial();
                _sourceMaterial = baseMaterial;
                _customMaterial = new Material(baseMaterial)
                {
                    name = baseMaterial.name + " (ReverseMask)",
                    hideFlags = HideFlags.HideAndDontSave
                };
                _customMaterial.SetFloat(StencilCompId, (float)CompareFunction.NotEqual);
            }

            return _customMaterial;
        }

        // The dimmed area takes taps; taps inside the hole pass through to the highlighted element.
        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            if (!isActiveAndEnabled) return true;
            if (_hole == null) _hole = GetComponentInParent<Mask>();
            if (_hole == null || !_hole.MaskEnabled()) return true;

            if (!RectTransformUtility.RectangleContainsScreenPoint(_hole.rectTransform, screenPoint, eventCamera)) return true;
            return passThrough != null && !RectTransformUtility.RectangleContainsScreenPoint(passThrough, screenPoint, eventCamera);
        }

        private void ReleaseMaterial()
        {
            _sourceMaterial = null;
            if (_customMaterial == null) return;

            if (Application.isPlaying) Destroy(_customMaterial);
            else DestroyImmediate(_customMaterial);
            _customMaterial = null;
        }
    }
}
