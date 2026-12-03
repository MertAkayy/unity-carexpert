using UnityEngine;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// A part that swings around a hinge: doors, trunk/boot lid, hood/bonnet, fuel cap, glovebox...
    /// Put this on a transform whose pivot sits ON the hinge line (if your model's pivot is elsewhere,
    /// create an empty parent at the hinge, move the mesh under it and put this script on the parent).
    /// Select the object in the Scene view to see the hinge axis and swing arc.
    /// </summary>
    public class VehicleHingedPart : VehicleMovingPart
    {
        [Header("Hinge")]
        [Tooltip("Hinge axis in local space. Doors: (0,1,0). Trunk / hood: (1,0,0).")]
        [SerializeField] private Vector3 hingeAxis = Vector3.up;
        [Tooltip("Open angle in degrees. Flip the sign if it swings the wrong way.")]
        [SerializeField] private float openAngle = 70f;

        private Quaternion _closedRotation;

        public Vector3 HingeAxis { get => hingeAxis; set => hingeAxis = value; }
        public float OpenAngle { get => openAngle; set => openAngle = value; }

        protected override void CaptureClosedPose()
        {
            _closedRotation = transform.localRotation;
        }

        protected override void ApplyPose(float t)
        {
            transform.localRotation = _closedRotation * Quaternion.AngleAxis(openAngle * t, hingeAxis.normalized);
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            var axisWorld = transform.TransformDirection(hingeAxis.normalized);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(transform.position - axisWorld * 0.5f, transform.position + axisWorld * 0.5f);

            // Approximate the arc using the renderer bounds' farthest point from the hinge.
            var r = GetComponentInChildren<Renderer>();
            if (r == null) return;
            Vector3 far = r.bounds.center - transform.position;
            far -= Vector3.Project(far, axisWorld);
            far *= 2f;

            UnityEditor.Handles.color = new Color(0f, 1f, 1f, 0.15f);
            UnityEditor.Handles.DrawSolidArc(transform.position, axisWorld, far, openAngle, far.magnitude);
        }
#endif
    }
}
