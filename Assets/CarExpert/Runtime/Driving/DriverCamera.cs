using UnityEngine;

namespace CarExpert.Driving
{
    /// <summary>
    /// First-person driver's-seat camera. Sits rigidly at the driver's eye point (a child anchor of the car),
    /// so the interior never swims in view, and adds a subtle, comfortable head motion:
    /// - leans back when accelerating, forward when braking, sideways in turns (damped spring),
    /// - a tiny road vibration that grows with speed,
    /// - a touch of head tilt into corners.
    /// Hold the right mouse button to look around; it eases back to the road when released.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class DriverCamera : MonoBehaviour
    {
        [SerializeField] private VehicleDriveController car;
        [Tooltip("Driver's eye point, a child of the car.")]
        [SerializeField] private Transform eyeAnchor;

        [Header("Head motion (keep it subtle)")]
        [Tooltip("Head offset (m) per m/s² of acceleration, car-local (x sideways, y up, z forward).")]
        [SerializeField] private Vector3 accelerationSway = new(0.0025f, 0.0015f, 0.004f);
        [SerializeField] private float maxSway = 0.035f;
        [SerializeField] private float swayStiffness = 40f;
        [SerializeField] private float swayDamping = 9f;
        [Tooltip("Degrees of head roll per m/s² of sideways acceleration.")]
        [SerializeField] private float rollPerG = 0.12f;
        [Tooltip("Road vibration amplitude (m) at top speed.")]
        [SerializeField] private float roadVibration = 0.0025f;

        [Header("Look around")]
        [SerializeField] private float lookSensitivity = 0.12f;
        [SerializeField] private float maxYaw = 110f, maxPitch = 50f;

        private Vector3 _sway, _swayVel;
        private float _roll;
        private float _yaw, _pitch;

        public void Configure(VehicleDriveController controller, Transform anchor)
        {
            car = controller;
            eyeAnchor = anchor;
        }

        private void OnEnable()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void LateUpdate()
        {
            if (car == null || eyeAnchor == null) return;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);

            // spring toward an offset opposite to the acceleration (inertia of the head)
            Vector3 a = car.LocalAcceleration;
            Vector3 target = new(-a.x * accelerationSway.x, -a.y * accelerationSway.y, -a.z * accelerationSway.z);
            target = Vector3.ClampMagnitude(target, maxSway);
            Vector3 force = (target - _sway) * swayStiffness - _swayVel * swayDamping;
            _swayVel += force * dt;
            _sway += _swayVel * dt;
            _sway = Vector3.ClampMagnitude(_sway, maxSway * 1.5f);

            _roll = Mathf.Lerp(_roll, Mathf.Clamp(-a.x * rollPerG, -2f, 2f), 1f - Mathf.Exp(-dt * 4f));

            // road vibration: small, smooth noise scaled by speed
            float s = Mathf.Clamp01(car.SpeedKmh / Mathf.Max(1f, car.MaxSpeedKmh));
            float tt = Time.time * 13f;
            Vector3 shake = new Vector3(
                (Mathf.PerlinNoise(tt, 0.3f) - 0.5f) * 0.6f,
                Mathf.PerlinNoise(0.7f, tt) - 0.5f,
                0f) * (roadVibration * s * 2f);

            // look around with the right mouse button
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                _yaw = Mathf.Clamp(_yaw + d.x, -maxYaw, maxYaw);
                _pitch = Mathf.Clamp(_pitch - d.y, -maxPitch, maxPitch);
            }
            else
            {
                float k = 1f - Mathf.Exp(-dt * 5f);
                _yaw = Mathf.Lerp(_yaw, 0f, k);
                _pitch = Mathf.Lerp(_pitch, 0f, k);
            }

            Vector3 pos = eyeAnchor.TransformPoint(_sway + shake);
            Quaternion rot = eyeAnchor.rotation * Quaternion.Euler(_pitch, _yaw, _roll);
            transform.SetPositionAndRotation(pos, rot);
        }
    }
}
