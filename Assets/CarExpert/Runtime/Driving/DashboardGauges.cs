using UnityEngine;

namespace CarExpert.Driving
{
    /// <summary>
    /// Moves the instrument cluster needles: speedometer and rev counter.
    /// Each needle turns around its own origin, about the gauge face normal (car-local, pointing at the driver).
    /// </summary>
    public class DashboardGauges : MonoBehaviour
    {
        [System.Serializable]
        public class Needle
        {
            public Transform needle;
            [Tooltip("Gauge face normal, car-local, pointing toward the driver.")]
            public Vector3 axisLocal = Vector3.back;
            [Tooltip("Value at the needle's rest position and at full sweep.")]
            public float minValue, maxValue = 1f;
            [Tooltip("Degrees from min to max (clockwise as the driver sees it).")]
            public float sweep = 240f;

            [System.NonSerialized] public Quaternion restLocal;
            [System.NonSerialized] public float angle;
        }

        [SerializeField] private VehicleDriveController car;
        [SerializeField] private Needle speedometer = new() { maxValue = 200f };
        [SerializeField] private Needle tachometer = new() { maxValue = 8000f };
        [SerializeField] private float responsiveness = 10f;

        public void Configure(VehicleDriveController controller, Transform speedNeedle, Vector3 speedAxis, Transform rpmNeedle, Vector3 rpmAxis)
        {
            car = controller;
            speedometer.needle = speedNeedle; speedometer.axisLocal = speedAxis;
            tachometer.needle = rpmNeedle; tachometer.axisLocal = rpmAxis;
        }

        private void Awake()
        {
            if (car == null) car = GetComponentInParent<VehicleDriveController>();
            foreach (var n in new[] { speedometer, tachometer })
                if (n.needle != null) n.restLocal = n.needle.localRotation;
        }

        private void LateUpdate()
        {
            if (car == null) return;
            Drive(speedometer, car.SpeedKmh);
            Drive(tachometer, car.EngineRpm);
        }

        private void Drive(Needle n, float value)
        {
            if (n.needle == null) return;
            float t = Mathf.InverseLerp(n.minValue, n.maxValue, value);
            n.angle = Mathf.Lerp(n.angle, t * n.sweep, 1f - Mathf.Exp(-Time.deltaTime * responsiveness));

            // axis: car-local -> needle parent's local space
            var parent = n.needle.parent;
            Vector3 axisWorld = car.transform.TransformDirection(n.axisLocal.normalized);
            Vector3 axisParent = parent != null ? parent.InverseTransformDirection(axisWorld) : axisWorld;
            // Unity is left-handed: positive about an axis pointing at the driver = clockwise as the driver sees it
            n.needle.localRotation = Quaternion.AngleAxis(n.angle, axisParent) * n.restLocal;
        }
    }
}
