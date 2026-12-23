using UnityEngine;
using UnityEngine.UI;

namespace Ryx.Core.TutorialMask
{
    /// <summary>
    /// Quad whose shader clips a rounded rect. The radius lives in the vertices, because the mask
    /// stencil material is a copy and would not see later changes on the source material.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TutorialFocusHoleGraphic : MaskableGraphic
    {
        private float _radius = -1f;

        public float Radius
        {
            get => _radius;
            set
            {
                if (Mathf.Approximately(_radius, value)) return;
                _radius = value;
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            var rect = GetPixelAdjustedRect();
            var extra = new Vector4(Mathf.Max(0f, _radius), rect.width, rect.height, 0f);
            var color32 = (Color32)color;
            vh.Clear();
            AddVert(vh, new Vector2(rect.x, rect.y), new Vector2(0f, 0f), extra, color32);
            AddVert(vh, new Vector2(rect.x, rect.yMax), new Vector2(0f, 1f), extra, color32);
            AddVert(vh, new Vector2(rect.xMax, rect.yMax), new Vector2(1f, 1f), extra, color32);
            AddVert(vh, new Vector2(rect.xMax, rect.y), new Vector2(1f, 0f), extra, color32);
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
        }

        private static void AddVert(VertexHelper vh, Vector2 position, Vector2 uv, Vector4 extra, Color32 color32)
        {
            var vertex = UIVertex.simpleVert;
            vertex.position = position;
            vertex.uv0 = uv;
            vertex.uv1 = extra;
            vertex.color = color32;
            vh.AddVert(vertex);
        }
    }
}
