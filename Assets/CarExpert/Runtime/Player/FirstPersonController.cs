using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Player
{
    /// <summary>
    /// Simple first-person controller built on Unity's CharacterController.
    /// WASD move, mouse look, Shift sprint, Space jump, C / Left Ctrl crouch.
    /// Esc frees the cursor, left click captures it again.
    /// The GameObject's pivot is expected at the character's feet.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonController : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Child transform that holds the camera. Rotated for pitch; raised/lowered for crouch.")]
        [SerializeField] private Transform cameraPivot;

        [Header("Movement")]
        [SerializeField] private float walkSpeed = 3.5f;
        [SerializeField] private float sprintSpeed = 6f;
        [SerializeField] private float crouchSpeed = 1.8f;
        [Tooltip("How fast horizontal velocity reaches the target speed.")]
        [SerializeField] private float acceleration = 12f;
        [SerializeField] private float jumpHeight = 1.0f;
        [SerializeField] private float gravity = -20f;

        [Header("Look")]
        [Tooltip("Degrees per pixel of mouse movement.")]
        [SerializeField] private float mouseSensitivity = 0.1f;
        [SerializeField] private float minPitch = -85f;
        [SerializeField] private float maxPitch = 85f;

        [Header("Crouch")]
        [SerializeField] private float standHeight = 1.8f;
        [SerializeField] private float crouchHeight = 1.1f;
        [Tooltip("Distance from the top of the capsule to the eyes.")]
        [SerializeField] private float eyeOffsetFromTop = 0.12f;
        [SerializeField] private float crouchTransitionSpeed = 10f;
        [Tooltip("Hold to crouch (true) or press to toggle (false).")]
        [SerializeField] private bool holdToCrouch = true;

        private CharacterController _controller;
        private Vector3 _horizontalVelocity;
        private float _verticalVelocity;
        private float _pitch;
        private bool _isCrouching;
        private float _currentHeight;

        /// <summary>Turn off to freeze the player (e.g. while a UI is open).</summary>
        public bool InputEnabled { get; set; } = true;

        public float Pitch => _pitch;

        /// <summary>Puts the player somewhere at once, for example from a saved game.</summary>
        public void Place(Vector3 position, float yaw, float pitch)
        {
            _controller.enabled = false; // it would push the player back
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            _controller.enabled = true;
            _pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            if (cameraPivot != null) cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            _horizontalVelocity = Vector3.zero;
            _verticalVelocity = 0f;
        }

        public bool IsGrounded => _controller.isGrounded;
        public bool IsCrouching => _isCrouching;

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            if (cameraPivot == null && Camera.main != null)
                cameraPivot = Camera.main.transform;

            _currentHeight = standHeight;
            ApplyHeight(_currentHeight);
        }

        private void OnEnable() => SetCursorLocked(true);

        private void OnDisable() => SetCursorLocked(false);

        private void Update()
        {
            HandleCursor();

            bool canControl = InputEnabled && Cursor.lockState == CursorLockMode.Locked;
            if (canControl) HandleLook();

            HandleCrouch(canControl);
            HandleMovement(canControl);
        }

        private static void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void HandleCursor()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                SetCursorLocked(false);
            else if (InputEnabled && mouse != null && mouse.leftButton.wasPressedThisFrame &&
                     Cursor.lockState != CursorLockMode.Locked)
                SetCursorLocked(true);
        }

        private void HandleLook()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;

            Vector2 delta = mouse.delta.ReadValue() * mouseSensitivity;
            transform.Rotate(0f, delta.x, 0f, Space.Self);

            _pitch = Mathf.Clamp(_pitch - delta.y, minPitch, maxPitch);
            if (cameraPivot != null)
                cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
        }

        private void HandleMovement(bool canControl)
        {
            var keyboard = Keyboard.current;
            Vector2 input = Vector2.zero;
            bool sprint = false, jump = false;

            if (canControl && keyboard != null)
            {
                if (keyboard.wKey.isPressed) input.y += 1f;
                if (keyboard.sKey.isPressed) input.y -= 1f;
                if (keyboard.dKey.isPressed) input.x += 1f;
                if (keyboard.aKey.isPressed) input.x -= 1f;
                sprint = keyboard.leftShiftKey.isPressed;
                jump = keyboard.spaceKey.wasPressedThisFrame;
            }
            input = Vector2.ClampMagnitude(input, 1f);

            float speed = _isCrouching ? crouchSpeed : (sprint && input.y > 0f ? sprintSpeed : walkSpeed);
            Vector3 targetVelocity = (transform.right * input.x + transform.forward * input.y) * speed;
            _horizontalVelocity = Vector3.Lerp(_horizontalVelocity, targetVelocity, 1f - Mathf.Exp(-acceleration * Time.deltaTime));

            if (_controller.isGrounded)
            {
                if (_verticalVelocity < 0f) _verticalVelocity = -2f; // keep snapped to the ground
                if (jump && !_isCrouching)
                    _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }
            _verticalVelocity += gravity * Time.deltaTime;

            Vector3 motion = (_horizontalVelocity + Vector3.up * _verticalVelocity) * Time.deltaTime;
            var flags = _controller.Move(motion);

            if ((flags & CollisionFlags.Above) != 0 && _verticalVelocity > 0f)
                _verticalVelocity = 0f;
        }

        private void HandleCrouch(bool canControl)
        {
            var keyboard = Keyboard.current;
            if (canControl && keyboard != null)
            {
                bool crouchHeld = keyboard.cKey.isPressed || keyboard.leftCtrlKey.isPressed;
                bool crouchPressed = keyboard.cKey.wasPressedThisFrame || keyboard.leftCtrlKey.wasPressedThisFrame;

                bool wantsCrouch = holdToCrouch ? crouchHeld : (crouchPressed ? !_isCrouching : _isCrouching);
                if (wantsCrouch) _isCrouching = true;
                else if (_isCrouching && CanStandUp()) _isCrouching = false;
            }

            float targetHeight = _isCrouching ? crouchHeight : standHeight;
            if (!Mathf.Approximately(_currentHeight, targetHeight))
            {
                _currentHeight = Mathf.MoveTowards(_currentHeight, targetHeight,
                    crouchTransitionSpeed * (standHeight - crouchHeight) * Time.deltaTime);
                ApplyHeight(_currentHeight);
            }
        }

        private bool CanStandUp()
        {
            float radius = _controller.radius * 0.95f;
            Vector3 start = transform.position + Vector3.up * (_currentHeight - radius);
            float distance = standHeight - _currentHeight;
            return !Physics.SphereCast(start, radius, Vector3.up, out _, distance,
                ~0, QueryTriggerInteraction.Ignore) || distance <= 0f;
        }

        private void ApplyHeight(float height)
        {
            _controller.height = height;
            _controller.center = new Vector3(0f, height * 0.5f, 0f);
            if (cameraPivot != null)
            {
                var p = cameraPivot.localPosition;
                cameraPivot.localPosition = new Vector3(p.x, height - eyeOffsetFromTop, p.z);
            }
        }
    }
}
