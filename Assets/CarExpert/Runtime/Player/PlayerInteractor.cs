using CarExpert.Cleanup;
using CarExpert.Core;
using CarExpert.Placement;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Player
{
    /// <summary>
    /// Casts a ray from the camera, highlights the <see cref="Interactable"/> under the crosshair
    /// and calls Interact() when E is pressed. Draws a crosshair and prompt with OnGUI so it works
    /// without any UI setup (swap for a Canvas/TMP prompt later by listening to <see cref="FocusChanged"/>).
    /// </summary>
    public class PlayerInteractor : MonoBehaviour
    {
        [SerializeField] private Camera viewCamera;
        [Tooltip("Max distance from the camera, in metres.")]
        [SerializeField] private float interactRange = 3.5f;
        [SerializeField] private LayerMask interactMask = ~0;
        [SerializeField] private Key interactKey = Key.E;
        [Tooltip("Keep the current target focused this long after the ray slips off it (stops edge flicker).")]
        [SerializeField] private float loseFocusDelay = 0.12f;

        [Header("On-screen prompt")]
        [SerializeField] private bool drawDefaultGui = true;
        [SerializeField] private Color crosshairColor = new(1f, 1f, 1f, 0.8f);

        [Header("Debug")]
        [Tooltip("Shows what the ray hits (name + distance) in the top-left corner and draws the ray in the Scene view.")]
        [SerializeField] private bool showDebug;

        private readonly RaycastHit[] _hits = new RaycastHit[16];
        private float _lastSeenTime;
        private string _debugText = "";

        private Interactable _focused;
        private GUIStyle _promptStyle;

        public Interactable Focused => _focused;
        public event System.Action<Interactable> FocusChanged;

        private void Awake()
        {
            if (viewCamera == null) viewCamera = GetComponentInChildren<Camera>();
            if (viewCamera == null) viewCamera = Camera.main;
        }

        private void OnDisable() => SetFocus(null);

        private void Update()
        {
            // moving a garage prop: PlayerPlacer handles the keys
            if (PlayerPlacer.Active != null && PlayerPlacer.Active.gameObject == gameObject)
            {
                SetFocus(null);
                return;
            }

            var target = FindTarget();
            // hands full: only a skip can be used
            bool carrying = IsCarrying;
            if (carrying && target is not TrashSkip) target = null;
            if (carrying && _focused is not TrashSkip) SetFocus(null);
            if (target != null)
            {
                _lastSeenTime = Time.time;
                SetFocus(target);
            }
            else if (_focused == null || !_focused.isActiveAndEnabled || Time.time - _lastSeenTime > loseFocusDelay)
            {
                SetFocus(null);
            }

            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard[interactKey].wasPressedThisFrame || Cursor.lockState != CursorLockMode.Locked) return;
            if (_focused != null)
            {
                if (_focused.CanInteract) _focused.Interact(this);
            }
            else if (carrying)
            {
                PlayerCarry.Active.PutDown();
            }
        }

        private bool IsCarrying => PlayerCarry.Active != null && PlayerCarry.Active.Item != null && PlayerCarry.Active.gameObject == gameObject;

        private Interactable FindTarget()
        {
            if (viewCamera == null) return null;

            var ray = new Ray(viewCamera.transform.position, viewCamera.transform.forward);
            int count = Physics.RaycastNonAlloc(ray, _hits, interactRange, interactMask, QueryTriggerInteraction.Collide);

            // Closest hit that isn't part of the player itself.
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (_hits[i].collider.transform.IsChildOf(transform)) continue;
                if (best < 0 || _hits[i].distance < _hits[best].distance) best = i;
            }

            if (showDebug)
            {
                Debug.DrawRay(ray.origin, ray.direction * (best >= 0 ? _hits[best].distance : interactRange),
                    best >= 0 ? Color.green : Color.red);
                _debugText = best >= 0
                    ? $"Ray hit: {_hits[best].collider.name}  ({_hits[best].distance:0.00} m / range {interactRange:0.0})"
                    : $"Ray hit: nothing within {interactRange:0.0} m";
            }

            if (best < 0) return null;
            var target = Interactable.FindFocusable(_hits[best].collider.transform);
            return target != null && target.isActiveAndEnabled ? target : null;
        }

        private void SetFocus(Interactable target)
        {
            if (target == _focused) return;
            if (_focused != null) _focused.SetFocused(false);
            _focused = target;
            if (_focused != null) _focused.SetFocused(true);
            FocusChanged?.Invoke(_focused);
        }

        private void OnGUI()
        {
            if (!drawDefaultGui || Cursor.lockState != CursorLockMode.Locked) return;

            _promptStyle ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };

            if (showDebug)
                GUI.Label(new Rect(10f, 10f, 600f, 25f), _debugText);

            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;

            // crosshair dot
            var previous = GUI.color;
            GUI.color = _focused != null ? new Color(1f, 0.8f, 0.2f, 1f) : crosshairColor;
            GUI.DrawTexture(new Rect(cx - 3f, cy - 3f, 6f, 6f), Texture2D.whiteTexture);
            GUI.color = previous;

            if (_focused == null && !IsCarrying) return;

            string text = _focused == null ? $"[{interactKey}]  Put down {PlayerCarry.Active.Item.DisplayName}    [LMB]  Throw"
                : _focused.CanInteract
                ? $"[{interactKey}]  {_focused.GetPrompt()}"
                : _focused.GetPrompt();
            var rect = new Rect(cx - 250f, cy + 30f, 500f, 30f);

            // drop shadow for readability
            var shadow = new GUIStyle(_promptStyle) { normal = { textColor = new Color(0, 0, 0, 0.75f) } };
            GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, shadow);
            GUI.Label(rect, text, _promptStyle);
        }
    }
}
