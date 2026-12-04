using UnityEngine;

namespace CarExpert.Driving
{
    /// <summary>
    /// Turns the steering wheel with the car's steering, around the real steering column axis.
    ///
    /// The pivot point and column axis are stored in car-local space (computed from the wheel mesh by the
    /// Test Drive scene builder), so the wheel meshes don't need a special pivot or reparenting:
    /// each rotating part is rotated around that axis from its rest pose every frame.
    /// </summary>
    public class SteeringWheelAnimator : MonoBehaviour
    {
        [SerializeField] private VehicleDriveController car;
        [Tooltip("Meshes that turn with the wheel (rim, hub, horn pad). Column stalks stay fixed.")]
        [SerializeField] private Transform[] rotatingParts = new Transform[0];
        [Tooltip("Centre of the wheel rim, car-local.")]
        [SerializeField] private Vector3 pivotLocal;
        [Tooltip("Steering column axis, car-local, pointing from the wheel toward the driver.")]
        [SerializeField] private Vector3 axisLocal = Vector3.back;
        [Tooltip("Steering ratio: wheel degrees per degree of front wheel angle.")]
        [SerializeField] private float steeringRatio = 14f;
        [Tooltip("Steering wheel lock (degrees each way).")]
        [SerializeField] private float maxWheelAngle = 450f;
        [Tooltip("Smoothing time of the wheel's motion.")]
        [SerializeField] private float smoothTime = 0.06f;

        private Vector3[] _restPos;      // in car-local space
        private Quaternion[] _restRot;
        private float _angle, _velocity;

        public float Angle => _angle;

        public void Configure(VehicleDriveController controller, Transform[] parts, Vector3 pivot, Vector3 axis)
        {
            car = controller;
            rotatingParts = parts;
            pivotLocal = pivot;
            axisLocal = axis;
        }

        private void Awake()
        {
            if (car == null) car = GetComponentInParent<VehicleDriveController>();
            var root = car != null ? car.transform : transform;
            _restPos = new Vector3[rotatingParts.Length];
            _restRot = new Quaternion[rotatingParts.Length];
            for (int i = 0; i < rotatingParts.Length; i++)
            {
                if (rotatingParts[i] == null) continue;
                _restPos[i] = root.InverseTransformPoint(rotatingParts[i].position);
                _restRot[i] = Quaternion.Inverse(root.rotation) * rotatingParts[i].rotation;
            }
        }

        private void LateUpdate()
        {
            if (car == null) return;
            // Unity is left-handed: a positive angle about an axis pointing at the driver turns the wheel
            // clockwise as the driver sees it. Turning right (positive steer) = clockwise.
            float target = Mathf.Clamp(car.SteerAngle * steeringRatio, -maxWheelAngle, maxWheelAngle);
            _angle = Mathf.SmoothDamp(_angle, target, ref _velocity, smoothTime);

            var root = car.transform;
            Quaternion spin = Quaternion.AngleAxis(_angle, axisLocal.normalized);
            for (int i = 0; i < rotatingParts.Length; i++)
            {
                var t = rotatingParts[i];
                if (t == null) continue;
                Vector3 local = pivotLocal + spin * (_restPos[i] - pivotLocal);
                t.SetPositionAndRotation(root.TransformPoint(local), root.rotation * (spin * _restRot[i]));
            }
        }

        private void OnDrawGizmosSelected()
        {
            var root = car != null ? car.transform : transform;
            Vector3 p = root.TransformPoint(pivotLocal);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(p - root.TransformDirection(axisLocal.normalized) * 0.3f, p + root.TransformDirection(axisLocal.normalized) * 0.3f);
            Gizmos.DrawWireSphere(p, 0.03f);
        }
    }
}
