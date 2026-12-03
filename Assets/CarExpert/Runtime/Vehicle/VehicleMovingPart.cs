using CarExpert.Core;
using CarExpert.Player;
using UnityEngine;
using UnityEngine.Events;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// Base for car parts that animate between a closed (0) and open (1) state:
    /// doors, trunk, hood, windows... Interacting toggles the target state; interacting
    /// mid-animation reverses it. Subclasses only decide how a 0..1 value maps to a pose.
    /// </summary>
    public abstract class VehicleMovingPart : Interactable
    {
        [Header("Animation")]
        [Tooltip("Seconds for a full open or close.")]
        [SerializeField] private float duration = 0.8f;
        [SerializeField] private AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [SerializeField] private bool startOpen;

        [Header("Rules")]
        [Tooltip("Part can't be opened while locked.")]
        [SerializeField] private bool isLocked;
        [Tooltip("These parts must be open before this one can move (e.g. a window that only works with the door open). Usually empty.")]
        [SerializeField] private VehicleMovingPart[] requiresOpen;

        [Header("Audio (optional)")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip openClip;
        [SerializeField] private AudioClip closeClip;

        [Header("Events")]
        public UnityEvent onOpened;
        public UnityEvent onClosed;

        private float _progress;   // linear 0..1
        private bool _targetOpen;
        private bool _wasMoving;

        public bool IsOpen => _targetOpen;
        public bool IsMoving => !Mathf.Approximately(_progress, _targetOpen ? 1f : 0f);
        public bool IsFullyClosed => !_targetOpen && !IsMoving;
        public float Progress => _progress;

        public bool IsLocked
        {
            get => isLocked;
            set => isLocked = value;
        }

        /// <summary>Verb pair used in prompts, e.g. ("Open", "Close") or ("Lower", "Raise").</summary>
        protected virtual string OpenVerb => "Open";
        protected virtual string CloseVerb => "Close";

        /// <summary>Capture the closed pose (called once in Awake).</summary>
        protected abstract void CaptureClosedPose();

        /// <summary>Apply the pose for an eased value t in 0..1.</summary>
        protected abstract void ApplyPose(float t);

        protected virtual void Awake()
        {
            CaptureClosedPose();
            _targetOpen = startOpen;
            _progress = startOpen ? 1f : 0f;
            ApplyPose(easing.Evaluate(_progress));
        }

        public override bool CanInteract => base.CanInteract && BlockReason() == null;

        public override string GetPrompt()
        {
            string reason = BlockReason();
            if (reason != null) return $"{DisplayName} ({reason})";
            return $"{(_targetOpen ? CloseVerb : OpenVerb)} {DisplayName}";
        }

        public override void Interact(PlayerInteractor interactor) => Toggle();

        public void Toggle() => SetOpen(!_targetOpen);
        public void Open() => SetOpen(true);
        public void Close() => SetOpen(false);

        public void SetOpen(bool open)
        {
            if (open == _targetOpen) return;
            if (open && BlockReason() != null) return;

            _targetOpen = open;
            PlayClip(open ? openClip : closeClip);
        }

        /// <summary>Jump straight to a state without animating.</summary>
        public void SetOpenImmediate(bool open)
        {
            _targetOpen = open;
            _progress = open ? 1f : 0f;
            ApplyPose(easing.Evaluate(_progress));
        }

        /// <summary>Returns why the part can't be opened right now, or null if it can.</summary>
        protected virtual string BlockReason()
        {
            // Closing is always allowed; rules only stop opening.
            if (_targetOpen) return null;
            if (isLocked) return "Locked";
            if (requiresOpen != null)
            {
                foreach (var part in requiresOpen)
                    if (part != null && !part.IsOpen)
                        return $"Open {part.DisplayName} first";
            }
            return null;
        }

        protected virtual void Update()
        {
            float target = _targetOpen ? 1f : 0f;
            if (Mathf.Approximately(_progress, target))
            {
                if (_wasMoving)
                {
                    _wasMoving = false;
                    (_targetOpen ? onOpened : onClosed)?.Invoke();
                }
                return;
            }

            _wasMoving = true;
            float step = duration <= 0f ? 1f : Time.deltaTime / duration;
            _progress = Mathf.MoveTowards(_progress, target, step);
            ApplyPose(easing.Evaluate(_progress));
        }

        private void PlayClip(AudioClip clip)
        {
            if (audioSource != null && clip != null)
                audioSource.PlayOneShot(clip);
        }
    }
}
