using UnityEngine;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// A window glass that slides down into the door and back up.
    /// Make the glass a child of the door so it swings with it.
    /// "Open" = lowered, "Closed" = raised.
    ///
    /// Two ways to define the lowered position:
    ///  - Lowered Pose: an empty transform (usually a sibling under the door) placed where the
    ///    fully lowered glass should be. Position AND rotation are used, good for curved glass.
    ///  - Otherwise: slide along Lower Direction for Travel Distance.
    /// </summary>
    public class VehicleWindow : VehicleMovingPart
    {
        [Header("Slide")]
        [Tooltip("Optional. Where the fully lowered glass should be (position + rotation). Overrides direction/distance.")]
        [SerializeField] private Transform loweredPose;
        [Tooltip("Direction the glass travels when lowering, in the PARENT's local space (usually down).")]
        [SerializeField] private Vector3 lowerDirection = Vector3.down;
        [Tooltip("How far the glass travels, in metres (parent space).")]
        [SerializeField] private float travelDistance = 0.4f;

        private Vector3 _closedPos, _openPos;
        private Quaternion _closedRot, _openRot;

        public Transform LoweredPose { get => loweredPose; set => loweredPose = value; }
        public Vector3 LowerDirection { get => lowerDirection; set => lowerDirection = value; }
        public float TravelDistance { get => travelDistance; set => travelDistance = value; }

        protected override string OpenVerb => "Lower";
        protected override string CloseVerb => "Raise";

        protected override void CaptureClosedPose()
        {
            _closedPos = transform.localPosition;
            _closedRot = transform.localRotation;

            if (loweredPose != null)
            {
                var parent = transform.parent;
                if (loweredPose.parent == parent)
                {
                    _openPos = loweredPose.localPosition;
                    _openRot = loweredPose.localRotation;
                }
                else if (parent != null)
                {
                    _openPos = parent.InverseTransformPoint(loweredPose.position);
                    _openRot = Quaternion.Inverse(parent.rotation) * loweredPose.rotation;
                }
                else
                {
                    _openPos = loweredPose.position;
                    _openRot = loweredPose.rotation;
                }
            }
            else
            {
                _openPos = _closedPos + lowerDirection.normalized * travelDistance;
                _openRot = _closedRot;
            }
        }

        protected override void ApplyPose(float t)
        {
            transform.localPosition = Vector3.LerpUnclamped(_closedPos, _openPos, t);
            transform.localRotation = Quaternion.SlerpUnclamped(_closedRot, _openRot, t);
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Vector3 start, end;
            if (loweredPose != null)
            {
                start = transform.position;
                end = loweredPose.position;
            }
            else
            {
                start = transform.position;
                end = start + (transform.parent != null
                    ? transform.parent.TransformVector(lowerDirection.normalized * travelDistance)
                    : lowerDirection.normalized * travelDistance);
            }
            if (Application.isPlaying && transform.parent != null)
            {
                start = transform.parent.TransformPoint(_closedPos);
                end = transform.parent.TransformPoint(_openPos);
            }

            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(start, end);
            Gizmos.DrawWireSphere(end, 0.03f);
        }
#endif
    }
}
