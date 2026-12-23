using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// Runtime focus mask for a tutorial step that asks the player to press one specific UI element.
    /// Dims the whole screen except a hole over the target and blocks every tap in the dimmed area, including
    /// camera, build and zoom input that checks the EventSystem; only taps on the target's own rect reach it
    /// (the hole's padding and badges stay blocked, so a neighbouring button cannot be hit).
    /// Built from <see cref="ReverseMaskHole"/> and <see cref="ReverseMask"/> on its own top-most canvas, so scenes and
    /// prefabs stay unchanged.
    ///
    /// The hole follows the target every frame, including child graphics such as a badge. The first time a target is
    /// shown, and again whenever it returns from being inactive or off screen, the opening eases onto the target.
    /// The corner radius is measured from the sprite's solid silhouette: a 9-slice border is only the slice cell and
    /// is often half the sprite, which would turn a rounded square into a circle. A round button starts large enough
    /// to cover the screen. <see cref="TutorialFocusTarget.cornerRadius"/> overrides the measured corner. The picture
    /// itself is not the hole. The mask clears itself when the target is destroyed.
    ///
    /// Usage: call <c>Show(target, hintText)</c> once when the step starts and <c>Hide()</c> when it ends or the
    /// tutorial is skipped. When more than one tutorial can be active, pass the same owner to <c>Show</c> and
    /// <c>Hide</c> so one step cannot clear another step's mask. The mask draws its own finger on the target:
    /// one size, always above the dim. A scene hand passed in <c>keepAbove</c> (or parented under the target)
    /// is hidden while the mask is up, so it does not sit under the dim or at the parent's scale. Other
    /// <c>keepAbove</c> objects, such as hint text, are drawn above the dim and stop taking taps while lifted.
    /// See the package README for setup.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TutorialFocusMask : MonoBehaviour
    {
        private const int MaskSortingOrder = 30000;
        private const float Padding = 12f;
        private const float ReferenceShortSide = 1080f;
        private const float IntroDuration = 0.32f;
        private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.55f);

        private struct LiftedHint
        {
            public GameObject Hint;
            public Canvas Canvas;
            public bool AddedCanvas;
            public bool OverrideSorting;
            public int SortingLayerId;
            public int SortingOrder;
        }

        private struct MutedGraphic
        {
            public Graphic Graphic;
            public bool Enabled;
        }

        private static TutorialFocusMask _instance;
        private static Material _holeMaterial;
#if UNITY_6000_3_OR_NEWER
        private static readonly Dictionary<EntityId, MeasuredCorner> _cornersBySprite = new Dictionary<EntityId, MeasuredCorner>();
#else
        private static readonly Dictionary<int, MeasuredCorner> _cornersBySprite = new Dictionary<int, MeasuredCorner>();
#endif

        internal struct MeasuredCorner
        {
            public float RadiusPixels;
            public bool Circle;
        }

        private static readonly GameObject[] _noHints = new GameObject[0];
        private static readonly GameObject[] _oneHint = new GameObject[1];

        private readonly List<LiftedHint> _lifted = new List<LiftedHint>();
        private readonly List<GameObject> _keepAbove = new List<GameObject>();
        private readonly List<MutedGraphic> _muted = new List<MutedGraphic>();
        private readonly Vector3[] _corners = new Vector3[4];

        private Canvas _canvas;
        private RectTransform _canvasRect;
        private RectTransform _hole;
        private TutorialFocusHoleGraphic _holeGraphic;
        private Image _overlayImage;
        private ReverseMask _overlayMask;
        private RectTransform _overlay;
        private RectTransform _pointer;
        private Image _pointerImage;
        private bool _replaceSceneHands;
        private bool _customPointer;

        private bool _hasTarget;
        private bool _suppressed;
        private RectTransform _target;
        private Canvas _targetRoot;
        private Canvas _targetEffectiveCanvas;
        private object _owner;
        private float _introTime;
        private bool _introPlaying;
        private int _introStartFrame;
        private int _introAdvancedFrame;
        private bool _introOriginReady;
        private Vector2 _introFromCenter;
        private Vector2 _introFromSize;
        private bool _roundedHole;
        private bool _circleHole;
        private float _radiusLocal;
        private Vector2 _focusDelta;

        /// <summary>
        /// Dims everything except <paramref name="target"/> (its rect plus a small padding) and points at it.
        /// <paramref name="keepAbove"/> objects other than scene hands are drawn above the dim and do not take taps
        /// while the mask is shown. The mask has no owner.
        /// </summary>
        public static void Show(RectTransform target, params GameObject[] keepAbove)
        {
            if (target == null)
            {
                Hide();
                return;
            }

            Present(null, target, keepAbove);
        }

        /// <summary>
        /// Same as <see cref="Show(RectTransform, GameObject[])"/>, but only <see cref="Hide(object)"/> with this
        /// <paramref name="owner"/> clears the mask. A null target hides this owner only.
        /// </summary>
        public static void Show(object owner, RectTransform target, params GameObject[] keepAbove)
        {
            if (target == null)
            {
                Hide(owner);
                return;
            }

            Present(owner, target, keepAbove);
        }

        /// <summary>
        /// Same as <see cref="Show(object, RectTransform, GameObject[])"/> without hints. Allocates nothing, so a step
        /// can call it every frame; showing the same target again is free.
        /// </summary>
        public static void Show(object owner, RectTransform target) => Show(owner, target, _noHints);

        /// <summary>One hint (usually the step text) above the dim. Allocates nothing.</summary>
        public static void Show(object owner, RectTransform target, GameObject keepAbove)
        {
            _oneHint[0] = keepAbove;
            try
            {
                Show(owner, target, _oneHint);
            }
            finally
            {
                _oneHint[0] = null;
            }
        }

        public static void Hide()
        {
            if (_instance != null) _instance.Clear();
        }

        /// <summary>Hides the mask only when <paramref name="owner"/> is the one that last showed it.</summary>
        public static void Hide(object owner)
        {
            if (_instance != null && ReferenceEquals(_instance._owner, owner)) _instance.Clear();
        }

        /// <summary>True while the hole is on <paramref name="target"/>; <see cref="TutorialFinger"/> then steps aside.</summary>
        public static bool IsFocusing(RectTransform target) =>
            _instance != null && _instance._hasTarget && !_instance._suppressed && target != null && _instance._target == target;

        /// <summary>True when <paramref name="t"/> belongs to the mask canvas or one of its lifted hints.</summary>
        internal static bool IsMaskOrLifted(Transform t)
        {
            var mask = _instance;
            if (mask == null || t == null) return false;
            if (t == mask.transform || t.IsChildOf(mask.transform)) return true;
            return mask.IsLiftedTree(t);
        }

        /// <summary>
        /// Sorting that draws a nested canvas above the dim and the lifted hints while the hole is on
        /// <paramref name="target"/>. False when the mask is hidden or highlights something else.
        /// </summary>
        public static bool TryGetSortingAbove(RectTransform target, out int sortingLayerId, out int sortingOrder)
        {
            sortingLayerId = 0;
            sortingOrder = 0;
            var mask = _instance;
            if (mask == null || !mask._hasTarget || mask._suppressed || target == null || mask._target != target) return false;
            sortingLayerId = mask._canvas.sortingLayerID;
            sortingOrder = MaskSortingOrder + 2;
            return true;
        }

        /// <summary>
        /// Optional. Returns true while the game draws its own finger on the given target (for example a joystick
        /// press-and-drag gesture); the mask then hides its finger. Called every frame, so it must not allocate.
        /// Cleared on play mode start: assign it from <see cref="RuntimeInitializeLoadType.BeforeSceneLoad"/> or later.
        /// </summary>
        public static Func<RectTransform, bool> ExternalPointerCheck { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ExternalPointerCheck = null;
        }

        private static bool HasExternalPointer(RectTransform target) =>
            ExternalPointerCheck != null && ExternalPointerCheck(target);

        private Camera CanvasCamera => _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;

        private static void Present(object owner, RectTransform target, GameObject[] keepAbove)
        {
            GetOrCreate().SetTarget(owner, target, keepAbove);
        }

        private static TutorialFocusMask GetOrCreate()
        {
            if (_instance != null) return _instance;
            var go = new GameObject("TutorialFocusMask", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            return go.AddComponent<TutorialFocusMask>();
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this);
                return;
            }

            _instance = this;
            _canvas = GetComponent<Canvas>();
            if (_canvas == null) _canvas = gameObject.AddComponent<Canvas>();
            if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)transform;
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = MaskSortingOrder;
            // The hole radius is in uv1. Canvases drop that channel unless asked.
            _canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;

            var holeGo = new GameObject("Hole", typeof(RectTransform), typeof(CanvasRenderer), typeof(TutorialFocusHoleGraphic), typeof(ReverseMaskHole));
            _hole = (RectTransform)holeGo.transform;
            _hole.SetParent(transform, false);
            CenterAnchors(_hole);
            _holeGraphic = holeGo.GetComponent<TutorialFocusHoleGraphic>();
            _holeGraphic.raycastTarget = false;
            _holeGraphic.material = HoleMaterial();
            holeGo.GetComponent<ReverseMaskHole>().showMaskGraphic = false;

            var overlayGo = new GameObject("Overlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ReverseMask));
            _overlay = (RectTransform)overlayGo.transform;
            _overlay.SetParent(_hole, false);
            CenterAnchors(_overlay);
            _overlayImage = overlayGo.GetComponent<Image>();
            _overlayMask = overlayGo.GetComponent<ReverseMask>();
            var hiddenDim = DimColor;
            hiddenDim.a = 0f;
            _overlayImage.color = hiddenDim;
            _overlayImage.raycastTarget = true;

            holeGo.SetActive(false);

            _pointer = TutorialFocusPointer.Create(transform, out _pointerImage);
            _replaceSceneHands = _pointerImage.sprite != null;
        }

        private void OnDestroy()
        {
            if (_instance != this) return;
            RestoreAllHints();
            RestoreSceneHands();
            _instance = null;
        }

        private void LateUpdate()
        {
            if (_hasTarget) Refresh();
        }

        private void SetTarget(object owner, RectTransform target, GameObject[] keepAbove)
        {
            var sameTarget = _hasTarget && _target == target;
            // Steps that sync every frame show the same target again: nothing to redo.
            if (sameTarget && ReferenceEquals(_owner, owner) && SameHints(keepAbove)) return;
            _owner = owner;
            _hasTarget = true;
            _suppressed = false;
            _target = target;
            _targetRoot = FindRootCanvas(target);
            _targetEffectiveCanvas = TutorialPopupGate.EffectiveCanvas(target);
            // Only the target itself takes taps: a button that pokes into the padded hole stays blocked.
            _overlayMask.passThrough = target;

            ConfigureCanvas(_targetRoot);
            CopyHoleShape(target.GetComponent<Image>());
            _customPointer = HasCustomPointer(keepAbove);
            LiftHints(keepAbove, target);
            SuppressSceneHands(keepAbove, target);
            _keepAbove.Clear();
            if (keepAbove != null)
                for (var i = 0; i < keepAbove.Length; i++)
                    _keepAbove.Add(keepAbove[i]);
            if (!sameTarget) BeginIntro();
            Refresh();
        }

        private void Clear()
        {
            _hasTarget = false;
            _suppressed = false;
            _target = null;
            _targetRoot = null;
            _targetEffectiveCanvas = null;
            if (_overlayMask != null) _overlayMask.passThrough = null;
            _owner = null;
            _introPlaying = false;
            _introTime = 0f;
            _introOriginReady = false;
            _customPointer = false;
            _keepAbove.Clear();
            RestoreAllHints();
            RestoreSceneHands();
            TutorialFocusPointer.Hide(_pointer);
            if (_hole != null) _hole.gameObject.SetActive(false);
        }

        private void BeginIntro()
        {
            _introPlaying = true;
            _introTime = 0f;
            _introStartFrame = Time.frameCount;
            _introAdvancedFrame = -1;
            _introOriginReady = false;
        }

        // Same render mode as the target's canvas (a camera canvas only sorts against canvases of its camera),
        // top sorting layer and a high order, so the dim covers all game UI.
        private void ConfigureCanvas(Canvas targetRoot)
        {
            if (targetRoot != null && targetRoot.renderMode == RenderMode.ScreenSpaceCamera && targetRoot.worldCamera != null)
            {
                _canvas.renderMode = RenderMode.ScreenSpaceCamera;
                _canvas.worldCamera = targetRoot.worldCamera;
                _canvas.planeDistance = targetRoot.planeDistance;
            }
            else
            {
                _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            }

            _canvas.sortingLayerID = TopSortingLayerId();
            _canvas.sortingOrder = MaskSortingOrder;
            if (targetRoot != null) _canvas.referencePixelsPerUnit = targetRoot.referencePixelsPerUnit;
            _canvas.scaleFactor = CurrentScale();
        }

        // The picture is not the hole. cornerRadius wins. Otherwise the radius is the solid silhouette, mapped
        // through the same scale the image uses to draw that sprite. A radius of half the shorter side is a circle.
        private void CopyHoleShape(Image targetImage)
        {
            var focus = _target != null ? _target.GetComponent<TutorialFocusTarget>() : null;
            _focusDelta = focus != null ? focus.deltaSize : Vector2.zero;
            if (focus != null && focus.source != null) targetImage = focus.source;

            _circleHole = false;
            _roundedHole = false;
            _radiusLocal = 0f;

            var explicitRadius = focus != null ? focus.cornerRadius : 0f;
            if (explicitRadius > 0f)
            {
                _radiusLocal = explicitRadius;
            }
            else if (targetImage != null && targetImage.sprite != null)
            {
                var measured = MeasureCorner(targetImage.sprite);
                if (measured.Circle) _circleHole = true;
                else _radiusLocal = RadiusLocal(targetImage, measured.RadiusPixels);
            }

            if (_circleHole) return;
            if (_radiusLocal > 0.5f && RadiusIsPill(_radiusLocal)) _circleHole = true;
            else if (_radiusLocal > 0.5f) _roundedHole = true;
        }

        // Sprite pixels to the target's local units. Sliced corners are scaled with the border cell, then shrunk
        // again when the two borders do not fit the rect.
        private static float RadiusLocal(Image image, float radiusPixels)
        {
            if (radiusPixels <= 0.5f || image == null || image.sprite == null) return 0f;

            var rect = image.rectTransform.rect;
            if (rect.width <= 1f || rect.height <= 1f) return 0f;

            if (image.type == Image.Type.Sliced)
            {
                var ppu = image.pixelsPerUnit * Mathf.Max(0.01f, image.pixelsPerUnitMultiplier);
                if (ppu <= 0.0001f) return 0f;
                var border = image.sprite.border;
                var scale = 1f;
                var sumX = (border.x + border.z) / ppu;
                var sumY = (border.y + border.w) / ppu;
                if (sumX > rect.width && sumX > 0f) scale = Mathf.Min(scale, rect.width / sumX);
                if (sumY > rect.height && sumY > 0f) scale = Mathf.Min(scale, rect.height / sumY);
                return radiusPixels / ppu * scale;
            }

            var sprite = image.sprite.rect;
            if (sprite.width < 1f || sprite.height < 1f) return 0f;
            var sx = rect.width / sprite.width;
            var sy = rect.height / sprite.height;
            if (image.preserveAspect)
            {
                var fit = Mathf.Min(sx, sy);
                sx = sy = fit;
            }

            return radiusPixels * Mathf.Min(sx, sy);
        }

        // Solid alpha only. The soft fringe is what made the stencil dirty, and the 9-slice border is not the
        // painted corner: on the inventory button the border is half the sprite while the corner is much smaller.
        private static MeasuredCorner MeasureCorner(Sprite sprite)
        {
#if UNITY_6000_3_OR_NEWER
            var id = sprite.GetEntityId();
#else
            var id = sprite.GetInstanceID();
#endif
            if (_cornersBySprite.TryGetValue(id, out var cached)) return cached;

            var measured = new MeasuredCorner();
            var tex = sprite.texture;
            var area = sprite.textureRect;
            var width = Mathf.RoundToInt(area.width);
            var height = Mathf.RoundToInt(area.height);
            if (tex == null || width < 4 || height < 4)
            {
                _cornersBySprite[id] = measured;
                return measured;
            }

            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            Texture2D readable = null;
            try
            {
                Graphics.Blit(tex, rt, new Vector2(area.width / tex.width, area.height / tex.height),
                    new Vector2(area.x / tex.width, area.y / tex.height));
                RenderTexture.active = rt;
                readable = new Texture2D(width, height, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                readable.Apply(false, false);
                measured = CornerFromPixels(readable.GetPixels32(), width, height);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                if (readable != null)
                {
                    if (Application.isPlaying) Destroy(readable);
                    else DestroyImmediate(readable);
                }
            }

            _cornersBySprite[id] = measured;
            return measured;
        }

        internal static MeasuredCorner CornerFromPixels(Color32[] pixels, int width, int height)
        {
            const byte solid = 128;
            var minX = width;
            var minY = height;
            var maxX = -1;
            var maxY = -1;
            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                {
                    if (pixels[row + x].a <= solid) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            var result = new MeasuredCorner();
            if (maxX < minX) return result;

            var boxW = maxX - minX + 1;
            var boxH = maxY - minY + 1;
            var vertical = StraightRun(pixels, width, minX, maxX, minY, maxY, true);
            var horizontal = StraightRun(pixels, width, minX, maxX, minY, maxY, false);
            // A circle is vertical only for a few rows around its middle. A rounded rect keeps a long flat side.
            var circle = vertical.Length < boxH * 0.34f && horizontal.Length < boxW * 0.34f;
            if (circle)
            {
                result.Circle = true;
                result.RadiusPixels = Mathf.Min(boxW, boxH) * 0.5f;
                return result;
            }

            var radius = vertical.Length >= horizontal.Length ? vertical.Start : horizontal.Start;
            if (vertical.Length > boxH * 0.34f && horizontal.Length > boxW * 0.34f)
                radius = Mathf.Min(vertical.Start, horizontal.Start);
            result.RadiusPixels = radius;
            return result;
        }

        private struct StraightSpan
        {
            public int Start;
            public int Length;
        }

        // Longest run of rows (or columns) whose solid edge sits on the bounding box. Start is where that flat side begins.
        private static StraightSpan StraightRun(Color32[] pixels, int width, int minX, int maxX, int minY, int maxY, bool alongY)
        {
            var extent = alongY ? maxY - minY : maxX - minX;
            var best = new StraightSpan();
            var run = 0;
            var runStart = 0;
            for (var d = 0; d <= extent; d++)
            {
                var inset = alongY
                    ? EdgeInset(pixels, width, minX, maxX, alongY: true, at: maxY - d, fromMin: true)
                    : EdgeInset(pixels, width, minY, maxY, alongY: false, at: minX + d, fromMin: true);
                if (inset <= 1)
                {
                    if (run == 0) runStart = d;
                    run++;
                    continue;
                }

                if (run > best.Length)
                {
                    best.Length = run;
                    best.Start = runStart;
                }

                run = 0;
            }

            if (run > best.Length)
            {
                best.Length = run;
                best.Start = runStart;
            }

            return best;
        }

        private static int EdgeInset(Color32[] pixels, int width, int min, int max, bool alongY, int at, bool fromMin)
        {
            const byte solid = 128;
            if (alongY)
            {
                var row = at * width;
                var first = -1;
                var last = -1;
                for (var x = min; x <= max; x++)
                    if (pixels[row + x].a > solid) { first = x; break; }
                for (var x = max; x >= min; x--)
                    if (pixels[row + x].a > solid) { last = x; break; }
                if (first < 0) return int.MaxValue;
                return fromMin ? first - min : max - last;
            }

            var firstY = -1;
            for (var y = min; y <= max; y++)
                if (pixels[y * width + at].a > solid) { firstY = y; break; }
            if (firstY < 0) return int.MaxValue;
            return fromMin ? firstY - min : max - firstY;
        }

        private bool RadiusIsPill(float radiusLocal)
        {
            if (_target == null) return false;
            var minSide = Mathf.Min(_target.rect.width, _target.rect.height);
            return minSide > 1f && radiusLocal >= minSide * 0.5f - 0.5f;
        }

        private static Material HoleMaterial()
        {
            if (_holeMaterial != null) return _holeMaterial;
            var shader = Resources.Load<Shader>("RyxTutorialMask/TutorialFocusHole");
            if (shader == null) return null;
            _holeMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            return _holeMaterial;
        }

        private void Refresh()
        {
            if (_target == null)
            {
                Clear();
                return;
            }

            if (!TryGetTargetScreenRect(out var min, out var max, out var targetCenter)
                || TutorialPopupGate.ShouldHide(_target, targetCenter, transform, _targetEffectiveCanvas))
            {
                SetSuppressed(true);
                return;
            }

            if (_suppressed) SetSuppressed(false);

            // Coming back from inactive or off-screen: morph from the full canvas again instead of popping the hole.
            if (!_hole.gameObject.activeSelf) BeginIntro();

            var scale = CurrentScale();
            if (!Mathf.Approximately(_canvas.scaleFactor, scale)) _canvas.scaleFactor = scale;

            var camera = CanvasCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, min, camera, out var localMin);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, max, camera, out var localMax);
            var center = (localMin + localMax) * 0.5f;
            var span = localMax - localMin;
            var finalSize = span + new Vector2(Padding * 2f, Padding * 2f) + FocusDeltaInCanvas(span);
            if (!ApplyHole(center, finalSize)) return;

            // Centered on the hole and twice the canvas size each way: covers the screen from any hole position.
            var overlaySize = _canvasRect.rect.size * 4f;
            if (_overlay.sizeDelta != overlaySize) _overlay.sizeDelta = overlaySize;

            if (!_hole.gameObject.activeSelf) _hole.gameObject.SetActive(true);
        }

        // Eases the full-canvas opening onto the target. No heap traffic: LateUpdate calls this every frame.
        // False while the canvas rect is not laid out yet, so a full-alpha dim is not shown over a tiny hole.
        private bool ApplyHole(Vector2 center, Vector2 finalSize)
        {
            var canvasRect = _canvasRect.rect;
            // A new overlay root stays at the default 100×100 until the canvas drives it to the display.
            if (!CanvasRectReady(canvasRect))
            {
                TutorialFocusPointer.Hide(_pointer);
                return false;
            }

            var holeCenter = center;
            var holeSize = finalSize;
            var eased = 1f;
            if (_introPlaying)
            {
                // Hole anchors sit on the canvas center, in the same local space as anchoredPosition.
                if (!_introOriginReady)
                {
                    _introFromCenter = canvasRect.center;
                    // A circle starts as a square the canvas diagonal wide, so its corners begin off screen.
                    if (_circleHole)
                    {
                        var diagonal = canvasRect.size.magnitude;
                        _introFromSize = new Vector2(diagonal, diagonal);
                    }
                    else
                    {
                        _introFromSize = canvasRect.size;
                    }

                    _introOriginReady = true;
                }

                var frame = Time.frameCount;
                if (frame != _introStartFrame && _introAdvancedFrame != frame)
                {
                    _introAdvancedFrame = frame;
                    _introTime += Time.unscaledDeltaTime;
                }

                var t = Mathf.Clamp01(_introTime / IntroDuration);
                eased = 1f - (1f - t) * (1f - t) * (1f - t);
                holeCenter = Vector2.Lerp(_introFromCenter, center, eased);
                holeSize = Vector2.Lerp(_introFromSize, finalSize, eased);
                if (t >= 1f) _introPlaying = false;
            }

            if (_hole.anchoredPosition != holeCenter) _hole.anchoredPosition = holeCenter;
            if (_hole.sizeDelta != holeSize) _hole.sizeDelta = holeSize;
            ApplyShape(holeSize, eased);

            var color = _overlayImage.color;
            if (!Mathf.Approximately(color.a, DimColor.a))
            {
                color.a = DimColor.a;
                _overlayImage.color = color;
            }

            // The finger tracks the settled hole. During the opening the hole still covers the screen,
            // and a finger on that corner would point at nothing. A joystick runs its own press-and-drag finger.
            if (_replaceSceneHands && !_customPointer && !HasExternalPointer(_target))
                TutorialFocusPointer.Place(_pointer, center, finalSize, canvasRect, !_introPlaying);
            else
                TutorialFocusPointer.Hide(_pointer);
            return true;
        }

        // Driven root rect is the display in canvas units (or in pixels, when scale is applied outside the rect).
        private bool CanvasRectReady(Rect canvasRect)
        {
            if (canvasRect.width < 1f || canvasRect.height < 1f) return false;

            var display = _canvas.renderingDisplaySize;
            var scale = _canvas.scaleFactor;
            if (display.x < 1f || display.y < 1f || scale < 0.001f) return false;

            var units = display / scale;
            var matchesUnits = Mathf.Abs(canvasRect.width - units.x) <= 1f && Mathf.Abs(canvasRect.height - units.y) <= 1f;
            var matchesPixels = Mathf.Abs(canvasRect.width - display.x) <= 1f && Mathf.Abs(canvasRect.height - display.y) <= 1f;
            return matchesUnits || matchesPixels;
        }

        // deltaSize is in the target's local units. Scale it the same way the target rect maps into the canvas.
        private Vector2 FocusDeltaInCanvas(Vector2 targetCanvasSize)
        {
            if (_focusDelta == Vector2.zero || _target == null) return Vector2.zero;

            var local = _target.rect.size;
            if (local.x <= 0.01f || local.y <= 0.01f) return Vector2.zero;
            return new Vector2(
                _focusDelta.x / local.x * targetCanvasSize.x,
                _focusDelta.y / local.y * targetCanvasSize.y);
        }

        // Circle radius follows the hole, so the opening is a shrinking circle. A rectangular corner stays a fixed
        // length and grows from zero, which keeps the first frame a sharp full-canvas rect.
        private void ApplyShape(Vector2 holeSize, float eased)
        {
            if (_holeGraphic == null) return;

            float radius;
            if (_circleHole)
                radius = Mathf.Min(holeSize.x, holeSize.y) * 0.5f;
            else if (_roundedHole)
                radius = CornerRadiusCanvas() * eased;
            else
                radius = 0f;

            _holeGraphic.Radius = radius;
        }

        private float CornerRadiusCanvas()
        {
            if (_radiusLocal <= 0f || _target == null || _canvasRect == null) return 0f;

            var targetScale = _target.lossyScale;
            var canvasScale = _canvasRect.lossyScale;
            var sx = Mathf.Abs(canvasScale.x) > 0.0001f ? Mathf.Abs(targetScale.x / canvasScale.x) : 0f;
            var sy = Mathf.Abs(canvasScale.y) > 0.0001f ? Mathf.Abs(targetScale.y / canvasScale.y) : 0f;
            var scale = Mathf.Min(sx, sy);
            return scale > 0.0001f ? _radiusLocal * scale : 0f;
        }

        // False while the target is inactive or completely off screen.
        private bool TryGetTargetScreenRect(out Vector2 min, out Vector2 max, out Vector2 targetCenter)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            targetCenter = Vector2.zero;
            if (!_target.gameObject.activeInHierarchy) return false;

            var camera = EventCameraOf(_targetRoot);
            _target.GetWorldCorners(_corners);
            for (var i = 0; i < 4; i++)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, _corners[i]);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            targetCenter = (min + max) * 0.5f;

            // Badges and labels sit outside the button rect. The pointing hand is lifted above the dim and is not part of the hole.
            AccumulateScreenRect(_target, camera, ref min, ref max);

            return max.x > 0f && max.y > 0f && min.x < Screen.width && min.y < Screen.height;
        }

        private void SetSuppressed(bool suppressed)
        {
            if (suppressed)
            {
                if (_hole.gameObject.activeSelf) _hole.gameObject.SetActive(false);
                TutorialFocusPointer.Hide(_pointer);
                if (_suppressed) return;
                _suppressed = true;
                for (var i = 0; i < _lifted.Count; i++)
                {
                    var lifted = _lifted[i];
                    if (lifted.Canvas == null) continue;
                    if (lifted.AddedCanvas)
                    {
                        lifted.Canvas.overrideSorting = false;
                    }
                    else
                    {
                        lifted.Canvas.overrideSorting = lifted.OverrideSorting;
                        lifted.Canvas.sortingLayerID = lifted.SortingLayerId;
                        lifted.Canvas.sortingOrder = lifted.SortingOrder;
                    }
                }

                return;
            }

            if (!_suppressed) return;
            _suppressed = false;
            for (var i = 0; i < _lifted.Count; i++)
            {
                var canvas = _lifted[i].Canvas;
                if (canvas == null) continue;
                canvas.overrideSorting = true;
                canvas.sortingLayerID = _canvas.sortingLayerID;
                canvas.sortingOrder = MaskSortingOrder + 1;
            }

            BeginIntro();
        }

        private void AccumulateScreenRect(Transform root, Camera camera, ref Vector2 min, ref Vector2 max)
        {
            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (!child.gameObject.activeInHierarchy || IsLiftedTree(child)) continue;
                if (child is RectTransform rect && child.TryGetComponent<Graphic>(out var graphic) && graphic.enabled)
                {
                    rect.GetWorldCorners(_corners);
                    for (var c = 0; c < 4; c++)
                    {
                        var point = RectTransformUtility.WorldToScreenPoint(camera, _corners[c]);
                        min = Vector2.Min(min, point);
                        max = Vector2.Max(max, point);
                    }
                }

                AccumulateScreenRect(child, camera, ref min, ref max);
            }
        }

        private bool IsLiftedTree(Transform t)
        {
            for (var i = 0; i < _lifted.Count; i++)
            {
                var hint = _lifted[i].Hint;
                if (hint == null) continue;
                var hintTransform = hint.transform;
                if (t == hintTransform || t.IsChildOf(hintTransform)) return true;
            }

            return false;
        }

        private float CurrentScale()
        {
            if (_targetRoot != null && _targetRoot.renderMode != RenderMode.WorldSpace) return _targetRoot.scaleFactor;
            return Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height) / ReferenceShortSide);
        }

        // keepAbove objects get an override-sorting Canvas just above the mask (or their own Canvas raised there).
        // An added Canvas has no GraphicRaycaster, so a lifted hint stops taking taps and cannot cover the hole.
        private void LiftHints(GameObject[] keepAbove, Transform target)
        {
            // Restore only hints that are no longer requested: removing and re-adding a Canvas on the same object
            // in one frame would hit the pending Destroy of the old one.
            for (var i = _lifted.Count - 1; i >= 0; i--)
            {
                var hint = _lifted[i].Hint;
                if (Contains(keepAbove, hint) && !ReplacesSceneHand(hint)) continue;
                Restore(_lifted[i]);
                _lifted.RemoveAt(i);
            }

            if (keepAbove != null)
            {
                for (var i = 0; i < keepAbove.Length; i++)
                {
                    var hint = keepAbove[i];
                    if (hint == null || IsLifted(hint) || ReplacesSceneHand(hint)) continue;
                    if (!(hint.transform is RectTransform))
                    {
                        Debug.LogWarning($"TutorialFocusMask: '{hint.name}' is not a UI object and cannot be drawn above the mask.", hint);
                        continue;
                    }

                    if (target.IsChildOf(hint.transform))
                    {
                        Debug.LogWarning($"TutorialFocusMask: '{hint.name}' contains the highlighted element; lifting it would stop the element taking taps.", hint);
                        continue;
                    }

                    var canvas = hint.GetComponent<Canvas>();
                    var lifted = new LiftedHint { Hint = hint, Canvas = canvas, AddedCanvas = canvas == null };
                    if (canvas == null)
                    {
                        lifted.Canvas = hint.AddComponent<Canvas>();
                    }
                    else
                    {
                        lifted.OverrideSorting = canvas.overrideSorting;
                        lifted.SortingLayerId = canvas.sortingLayerID;
                        lifted.SortingOrder = canvas.sortingOrder;
                    }

                    _lifted.Add(lifted);
                }
            }

            for (var i = 0; i < _lifted.Count; i++)
            {
                var canvas = _lifted[i].Canvas;
                if (canvas == null) continue;
                canvas.overrideSorting = true;
                canvas.sortingLayerID = _canvas.sortingLayerID;
                canvas.sortingOrder = MaskSortingOrder + 1;
            }
        }

        private bool ReplacesSceneHand(GameObject hint) =>
            _replaceSceneHands && !_customPointer && hint != null
            && !TutorialFocusPointer.IsCustomHint(hint) && TutorialFocusPointer.IsSceneHand(hint);

        private static bool HasCustomPointer(GameObject[] keepAbove)
        {
            if (keepAbove == null) return false;
            for (var i = 0; i < keepAbove.Length; i++)
            {
                var hint = keepAbove[i];
                if (hint != null && TutorialFocusPointer.IsSceneHand(hint) && TutorialFocusPointer.IsCustomHint(hint))
                    return true;
            }

            return false;
        }

        private void SuppressSceneHands(GameObject[] keepAbove, Transform target)
        {
            RestoreSceneHands();
            if (!_replaceSceneHands) return;

            if (keepAbove != null)
            {
                for (var i = 0; i < keepAbove.Length; i++)
                {
                    var hint = keepAbove[i];
                    if (ReplacesSceneHand(hint)) MuteGraphics(hint);
                }
            }

            if (target != null) MuteHandsUnder(target);
        }

        private void MuteHandsUnder(Transform root)
        {
            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (TutorialFocusPointer.IsCustomHint(child.gameObject)) continue;
                if (TutorialFocusPointer.IsSceneHand(child.gameObject))
                    MuteGraphics(child.gameObject);
                else
                    MuteHandsUnder(child);
            }
        }

        private void MuteGraphics(GameObject root)
        {
            var graphics = root.GetComponentsInChildren<Graphic>(true);
            for (var i = 0; i < graphics.Length; i++)
            {
                var graphic = graphics[i];
                if (graphic == null || !graphic.enabled || AlreadyMuted(graphic)) continue;
                _muted.Add(new MutedGraphic { Graphic = graphic, Enabled = true });
                graphic.enabled = false;
            }
        }

        private bool AlreadyMuted(Graphic graphic)
        {
            for (var i = 0; i < _muted.Count; i++)
            {
                if (_muted[i].Graphic == graphic) return true;
            }

            return false;
        }

        private void RestoreSceneHands()
        {
            for (var i = 0; i < _muted.Count; i++)
            {
                var graphic = _muted[i].Graphic;
                if (graphic != null) graphic.enabled = _muted[i].Enabled;
            }

            _muted.Clear();
        }

        private void RestoreAllHints()
        {
            for (var i = _lifted.Count - 1; i >= 0; i--) Restore(_lifted[i]);
            _lifted.Clear();
        }

        private static void Restore(LiftedHint lifted)
        {
            if (lifted.Canvas == null) return;
            if (lifted.AddedCanvas)
            {
                Destroy(lifted.Canvas);
                return;
            }

            lifted.Canvas.overrideSorting = lifted.OverrideSorting;
            lifted.Canvas.sortingLayerID = lifted.SortingLayerId;
            lifted.Canvas.sortingOrder = lifted.SortingOrder;
        }

        private bool IsLifted(GameObject hint)
        {
            for (var i = 0; i < _lifted.Count; i++)
            {
                if (_lifted[i].Hint == hint) return true;
            }

            return false;
        }

        private static bool Contains(GameObject[] objects, GameObject value)
        {
            if (objects == null || value == null) return false;
            for (var i = 0; i < objects.Length; i++)
            {
                if (objects[i] == value) return true;
            }

            return false;
        }

        private static Canvas FindRootCanvas(Transform target)
        {
            Canvas root = null;
            for (var current = target; current != null; current = current.parent)
            {
                var canvas = current.GetComponent<Canvas>();
                if (canvas != null) root = canvas;
            }

            return root;
        }

        private static Camera EventCameraOf(Canvas root)
        {
            if (root == null || root.renderMode == RenderMode.ScreenSpaceOverlay) return null;
            if (root.worldCamera != null) return root.worldCamera;
            return root.renderMode == RenderMode.WorldSpace ? Camera.main : null;
        }

        private bool SameHints(GameObject[] keepAbove)
        {
            var count = keepAbove != null ? keepAbove.Length : 0;
            if (count != _keepAbove.Count) return false;
            for (var i = 0; i < count; i++)
                if (keepAbove[i] != _keepAbove[i]) return false;
            return true;
        }

        internal static int TopSortingLayerId()
        {
            var layers = SortingLayer.layers;
            var id = 0;
            var best = int.MinValue;
            for (var i = 0; i < layers.Length; i++)
            {
                if (layers[i].value <= best) continue;
                best = layers[i].value;
                id = layers[i].id;
            }

            return id;
        }

        private static void CenterAnchors(RectTransform rect)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
        }
    }
}
