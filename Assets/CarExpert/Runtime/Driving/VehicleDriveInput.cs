using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Driving
{
    /// <summary>
    /// Keyboard driving input for <see cref="VehicleDriveController"/>.
    /// W / Up: accelerate · S / Down: brake / reverse · A D / arrows: steer · Space: handbrake ·
    /// N: neutral · P: park (when stopped) · T / Esc: back to the garage.
    /// </summary>
    [RequireComponent(typeof(VehicleDriveController))]
    public class VehicleDriveInput : MonoBehaviour
    {
        [Tooltip("Seconds for a key press to reach full pedal / steering input (keyboard smoothing).")]
        [SerializeField] private float pedalRise = 0.25f;

        private VehicleDriveController _car;
        private float _fwd, _back;

        private void Awake() => _car = GetComponent<VehicleDriveController>();

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) { _car.SetInput(0, 0, 0, false); return; }

            bool fwd = kb.wKey.isPressed || kb.upArrowKey.isPressed;
            bool back = kb.sKey.isPressed || kb.downArrowKey.isPressed;
            float steer = 0f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer += 1f;

            float rise = Time.deltaTime / Mathf.Max(0.01f, pedalRise);
            _fwd = fwd ? Mathf.MoveTowards(_fwd, 1f, rise) : 0f;
            _back = back ? Mathf.MoveTowards(_back, 1f, rise) : 0f;

            _car.SetInput(_fwd, _back, steer, kb.spaceKey.isPressed);

            if (kb.nKey.wasPressedThisFrame) _car.ShiftTo(_car.Gear == DriveGear.N ? DriveGear.D : DriveGear.N);
            if (kb.pKey.wasPressedThisFrame) _car.ShiftTo(DriveGear.P);
            if (kb.tKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame) TestDriveSession.ReturnToGarage();
        }
    }
}
