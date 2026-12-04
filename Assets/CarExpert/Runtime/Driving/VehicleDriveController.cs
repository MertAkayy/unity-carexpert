using UnityEngine;

namespace CarExpert.Driving
{
    /// <summary>Automatic gear selector position.</summary>
    public enum DriveGear { P, R, N, D }

    /// <summary>
    /// WheelCollider car physics for the test drive: front-wheel drive, automatic gearbox (P / R / N / D),
    /// smooth throttle, braking, handbrake and speed-dependent steering.
    ///
    /// Inputs come from <see cref="VehicleDriveInput"/> (or any other script) through <see cref="SetInput"/>.
    /// Wheel visuals follow the colliders; their rest offsets are captured on Awake, so the visual meshes
    /// stay where the sedan model has them (no reparenting).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class VehicleDriveController : MonoBehaviour
    {
        [System.Serializable]
        public class Wheel
        {
            public WheelCollider collider;
            [Tooltip("Visual meshes of this wheel (rim, tyre). They follow the collider's pose.")]
            public Transform[] visuals;
            public bool steer;
            public bool drive;
            public bool handbrake;

            [System.NonSerialized] public Vector3[] restPos;      // visual pose relative to the collider's rest pose
            [System.NonSerialized] public Quaternion[] restRot;
        }

        [Header("Wheels")]
        [SerializeField] private Wheel[] wheels = new Wheel[0];

        [Header("Body")]
        [SerializeField] private float mass = 1300f;
        [Tooltip("Centre of mass in car-local space (low = stable).")]
        [SerializeField] private Vector3 centerOfMass = new(0f, 0.45f, 0.1f);

        [Header("Engine & speed")]
        [Tooltip("Total torque at the driven wheels at full throttle (Nm).")]
        [SerializeField] private float maxDriveTorque = 1800f;
        [SerializeField] private float maxSpeedKmh = 130f;
        [SerializeField] private float maxReverseKmh = 25f;
        [Tooltip("Seconds for the throttle to go from 0 to 1 (smooth acceleration).")]
        [SerializeField] private float throttleRise = 0.6f;

        [Header("Brakes")]
        [Tooltip("Brake torque per wheel at full pedal (Nm).")]
        [SerializeField] private float brakeTorque = 1600f;
        [SerializeField] private float handbrakeTorque = 4000f;
        [Tooltip("Gentle drag when coasting (engine braking), per wheel.")]
        [SerializeField] private float coastBrakeTorque = 60f;
        [SerializeField] private float parkBrakeTorque = 3000f;

        [Header("Steering")]
        [Tooltip("Front wheel angle at full lock, at walking speed.")]
        [SerializeField] private float maxSteerAngle = 33f;
        [Tooltip("Front wheel angle at full lock, at top speed (speed-dependent sensitivity).")]
        [SerializeField] private float maxSteerAngleAtSpeed = 7f;
        [Tooltip("How fast the steering moves toward the input (full lock per second).")]
        [SerializeField] private float steerSpeed = 2.2f;
        [Tooltip("How fast it returns to centre when the input is released.")]
        [SerializeField] private float steerReturnSpeed = 3f;

        [Header("Gearbox (for RPM display)")]
        [SerializeField] private float[] gearRatios = { 3.4f, 2.1f, 1.45f, 1.1f, 0.85f };
        [SerializeField] private float finalDrive = 3.9f;
        [SerializeField] private float idleRpm = 850f;
        [SerializeField] private float redlineRpm = 6500f;
        [SerializeField] private float upshiftRpm = 5200f;
        [SerializeField] private float downshiftRpm = 2200f;

        private Rigidbody _rb;
        private float _throttleIn, _brakeIn, _steerIn;
        private bool _handbrakeIn;
        private float _throttle, _steer;
        private float _rpm;
        private int _autoGear = 1;

        public DriveGear Gear { get; private set; } = DriveGear.P;
        /// <summary>Current automatic gear (1..n) while in D.</summary>
        public int AutoGear => _autoGear;
        /// <summary>Signed forward speed in km/h (negative = rolling backwards).</summary>
        public float ForwardSpeedKmh { get; private set; }
        public float SpeedKmh => Mathf.Abs(ForwardSpeedKmh);
        public float EngineRpm => _rpm;
        public float RedlineRpm => redlineRpm;
        public float MaxSpeedKmh => maxSpeedKmh;
        /// <summary>Smoothed steering, -1 (left) .. 1 (right).</summary>
        public float Steer => _steer;
        /// <summary>Current front wheel angle in degrees (negative = left).</summary>
        public float SteerAngle { get; private set; }
        public float Throttle => _throttle;
        public bool Braking { get; private set; }
        public bool Handbrake => _handbrakeIn;
        /// <summary>Car-local acceleration (m/s²), for camera effects.</summary>
        public Vector3 LocalAcceleration { get; private set; }
        public Rigidbody Body => _rb;

        private Vector3 _lastVelocity;

        /// <summary>
        /// Driver inputs: throttle 0..1 (W), brake 0..1 (S), steer -1..1, handbrake.
        /// W and S are "forward" and "backward" pedals: the gearbox decides whether they drive or brake.
        /// </summary>
        public void SetInput(float forward, float backward, float steer, bool handbrake)
        {
            _throttleIn = Mathf.Clamp01(forward);
            _brakeIn = Mathf.Clamp01(backward);
            _steerIn = Mathf.Clamp(steer, -1f, 1f);
            _handbrakeIn = handbrake;
        }

        public void ShiftTo(DriveGear gear)
        {
            if ((gear == DriveGear.P || gear == DriveGear.R) && SpeedKmh > 3f) return; // only when (nearly) stopped
            Gear = gear;
            if (gear == DriveGear.D) _autoGear = 1;
        }

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.mass = mass;
            _rb.centerOfMass = centerOfMass;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            foreach (var w in wheels)
            {
                if (w.collider == null) continue;
                w.collider.ConfigureVehicleSubsteps(5f, 12, 15);
                // The modelled wheel centre (visual bounds) is where the collider's wheel sits at rest.
                Vector3 restCenter = w.collider.transform.position
                                     - w.collider.transform.up * (w.collider.suspensionDistance * (1f - w.collider.suspensionSpring.targetPosition));
                var b = new Bounds();
                bool any = false;
                foreach (var v in w.visuals)
                    if (v != null)
                        foreach (var r in v.GetComponentsInChildren<Renderer>())
                        {
                            if (!any) { b = r.bounds; any = true; }
                            else b.Encapsulate(r.bounds);
                        }
                if (any) restCenter = b.center;
                Quaternion restFrame = w.collider.transform.rotation;
                int n = w.visuals?.Length ?? 0;
                w.restPos = new Vector3[n];
                w.restRot = new Quaternion[n];
                for (int i = 0; i < n; i++)
                {
                    if (w.visuals[i] == null) continue;
                    w.restPos[i] = Quaternion.Inverse(restFrame) * (w.visuals[i].position - restCenter);
                    w.restRot[i] = Quaternion.Inverse(restFrame) * w.visuals[i].rotation;
                }
            }
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            Vector3 localVel = transform.InverseTransformDirection(_rb.linearVelocity);
            ForwardSpeedKmh = localVel.z * 3.6f;
            LocalAcceleration = transform.InverseTransformDirection((_rb.linearVelocity - _lastVelocity) / dt);
            _lastVelocity = _rb.linearVelocity;

            UpdateGearSelector();

            // --- pedals -> drive / brake, depending on gear and direction of travel
            float drive = 0f, brake = 0f;
            switch (Gear)
            {
                case DriveGear.D:
                    drive = _throttleIn;
                    brake = _brakeIn;
                    break;
                case DriveGear.R:
                    drive = _brakeIn;   // S drives backwards
                    brake = _throttleIn;
                    break;
            }
            // smooth throttle (no instant torque), instant release
            float targetThrottle = drive;
            _throttle = targetThrottle > _throttle
                ? Mathf.MoveTowards(_throttle, targetThrottle, dt / Mathf.Max(0.01f, throttleRise))
                : Mathf.MoveTowards(_throttle, targetThrottle, dt * 4f);
            Braking = brake > 0.01f;

            // torque falls off toward top speed
            float limit = Gear == DriveGear.R ? maxReverseKmh : maxSpeedKmh;
            float speedFactor = 1f - Mathf.Clamp01((SpeedKmh - limit * 0.7f) / (limit * 0.3f));
            float lowGearBoost = Gear == DriveGear.D ? Mathf.Lerp(1.15f, 0.8f, (_autoGear - 1f) / Mathf.Max(1, gearRatios.Length - 1)) : 1.2f;
            float torque = _throttle * maxDriveTorque * speedFactor * lowGearBoost;
            if (Gear == DriveGear.R) torque = -torque;

            // --- steering: gradual, returns to centre, less lock at speed
            bool turningIn = Mathf.Abs(_steerIn) > 0.01f && (Mathf.Abs(_steer) < 0.01f || Mathf.Sign(_steerIn) == Mathf.Sign(_steer));
            float rate = turningIn ? steerSpeed : steerReturnSpeed;
            _steer = Mathf.MoveTowards(_steer, _steerIn, rate * dt);
            float speedT = Mathf.Clamp01(SpeedKmh / maxSpeedKmh);
            float lockAngle = Mathf.Lerp(maxSteerAngle, maxSteerAngleAtSpeed, Mathf.Sqrt(speedT));
            SteerAngle = _steer * lockAngle;

            // --- apply to wheels
            int driven = 0;
            foreach (var w in wheels) if (w.drive && w.collider != null) driven++;
            foreach (var w in wheels)
            {
                var c = w.collider;
                if (c == null) continue;
                if (w.steer) c.steerAngle = SteerAngle;
                c.motorTorque = w.drive && driven > 0 ? torque / driven : 0f;

                float b = brake * brakeTorque * (w.steer ? 1.15f : 0.85f); // a bit more at the front
                if (drive < 0.01f && brake < 0.01f) b = coastBrakeTorque;
                if (Gear == DriveGear.P) b = parkBrakeTorque;
                if (_handbrakeIn && w.handbrake) b = Mathf.Max(b, handbrakeTorque);
                c.brakeTorque = b;
            }

            UpdateEngine(dt);
        }

        private void UpdateGearSelector()
        {
            bool stopped = SpeedKmh < 1.5f;
            switch (Gear)
            {
                case DriveGear.P:
                case DriveGear.N:
                    if (_throttleIn > 0.1f && stopped) ShiftTo(DriveGear.D);
                    else if (_brakeIn > 0.1f && stopped) ShiftTo(DriveGear.R);
                    break;
                case DriveGear.D:
                    // holding S at a standstill selects reverse
                    if (_brakeIn > 0.1f && _throttleIn < 0.1f && stopped) ShiftTo(DriveGear.R);
                    break;
                case DriveGear.R:
                    if (_throttleIn > 0.1f && _brakeIn < 0.1f && stopped) ShiftTo(DriveGear.D);
                    break;
            }
        }

        private void UpdateEngine(float dt)
        {
            // Wheel speed -> engine speed through the current gear (automatic up/down shifts).
            float radius = 0.4f;
            foreach (var w in wheels) if (w.collider != null) { radius = w.collider.radius; break; }
            float wheelRpm = SpeedKmh / 3.6f / (2f * Mathf.PI * radius) * 60f;

            float target;
            if (Gear == DriveGear.D || Gear == DriveGear.R)
            {
                if (Gear == DriveGear.R) _autoGear = 1;
                float geared = wheelRpm * gearRatios[_autoGear - 1] * finalDrive;
                if (Gear == DriveGear.D)
                {
                    if (geared > upshiftRpm && _autoGear < gearRatios.Length) _autoGear++;
                    else if (geared < downshiftRpm && _autoGear > 1) _autoGear--;
                    geared = wheelRpm * gearRatios[_autoGear - 1] * finalDrive;
                }
                // torque converter slip: revs rise with throttle even before the car moves
                float slip = idleRpm + _throttle * 2200f * (1f - Mathf.Clamp01(geared / 3000f));
                target = Mathf.Max(geared, slip);
            }
            else
            {
                target = idleRpm + _throttleIn * (redlineRpm - idleRpm) * 0.85f; // free revving in P / N
            }
            target = Mathf.Clamp(target, idleRpm, redlineRpm);
            _rpm = Mathf.Lerp(_rpm < 1f ? idleRpm : _rpm, target, 1f - Mathf.Exp(-dt * 8f));
        }

        private void LateUpdate()
        {
            // Wheel meshes follow the colliders (spin, steer, suspension).
            foreach (var w in wheels)
            {
                if (w.collider == null || w.visuals == null || w.restPos == null) continue;
                w.collider.GetWorldPose(out var pos, out var rot);
                for (int i = 0; i < w.visuals.Length; i++)
                {
                    var v = w.visuals[i];
                    if (v == null) continue;
                    v.SetPositionAndRotation(pos + rot * w.restPos[i], rot * w.restRot[i]);
                }
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(transform.TransformPoint(centerOfMass), 0.1f);
        }
    }
}
