using UnityEngine;

namespace CarExpert.Inspection
{
    /// <summary>
    /// A soft 3D mask volume that marks part of a panel as locally repainted or body-filled.
    /// Add it to an empty child of the panel, then position / rotate / scale it over the area:
    /// the transform's scale is the size of the region (an ellipsoid of radius 0.5 * scale, or a box of size = scale).
    ///
    /// Volumes are used instead of UV textures because low-poly atlas-textured cars (e.g. Synty)
    /// have collapsed UVs, so a painted texture mask can't address part of a panel.
    /// </summary>
    public class PaintMaskRegion : MonoBehaviour
    {
        [SerializeField] private PaintMaskKind kind = PaintMaskKind.Repaint;
        [SerializeField] private PaintMaskShape shape = PaintMaskShape.Ellipsoid;
        [Tooltip("Width of the soft edge, as a fraction of the region size.")]
        [Range(0.01f, 1f)]
        [SerializeField] private float softness = 0.35f;

        public PaintMaskKind Kind { get => kind; set => kind = value; }
        public PaintMaskShape Shape { get => shape; set => shape = value; }
        public float Softness { get => softness; set => softness = Mathf.Clamp(value, 0.01f, 1f); }

        /// <summary>
        /// Matrix taking a point in <paramref name="renderer"/>'s object space into this region's unit space
        /// (inside = length &lt; 1 for ellipsoids, max(|xyz|) &lt; 1 for boxes).
        /// </summary>
        public Matrix4x4 ObjectToRegion(Transform rendererTransform)
        {
            // Region unit space: scale so the region's extents map to [-1, 1].
            var toUnit = Matrix4x4.Scale(new Vector3(2f, 2f, 2f));
            return toUnit * transform.worldToLocalMatrix * rendererTransform.localToWorldMatrix;
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            var c = kind == PaintMaskKind.BodyFiller ? new Color(0.3f, 0.7f, 1f) : new Color(0.7f, 0.3f, 1f);
            Gizmos.color = new Color(c.r, c.g, c.b, 0.5f);
            if (shape == PaintMaskShape.Box) Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
            else Gizmos.DrawWireSphere(Vector3.zero, 0.5f);
            Gizmos.matrix = Matrix4x4.identity;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            var c = kind == PaintMaskKind.BodyFiller ? new Color(0.3f, 0.7f, 1f, 0.25f) : new Color(0.7f, 0.3f, 1f, 0.25f);
            Gizmos.color = c;
            if (shape == PaintMaskShape.Box) Gizmos.DrawCube(Vector3.zero, Vector3.one);
            else Gizmos.DrawSphere(Vector3.zero, 0.5f);
            Gizmos.matrix = Matrix4x4.identity;
        }
#endif
    }
}
