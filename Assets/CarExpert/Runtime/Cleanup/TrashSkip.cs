using System.Collections;
using System.Collections.Generic;
using CarExpert.Core;
using CarExpert.Player;
using UnityEngine;

namespace CarExpert.Cleanup
{
    /// <summary>
    /// A skip / dumpster. While carrying a <see cref="TrashItem"/>, look at it and press E: the item drops in through the opening
    /// and disappears. Carried items that are put down or thrown into the <see cref="opening"/> trigger fall in too.
    /// Set up with Tools > CarExpert > Cleanup > Make Skip, which adds the opening trigger as a child.
    /// The kinematic Rigidbody makes the child trigger report to this component.
    /// Optional <see cref="lids"/> swing open while the player carries trash nearby, and close again afterwards.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public class TrashSkip : Interactable
    {
        [Tooltip("Trigger box inside the open part of the skip: its top is the rim, its bottom is where items disappear.")]
        [SerializeField] private BoxCollider opening;

        [Header("Lids (optional)")]
        [Tooltip("Lid objects with their pivot on the hinge. They open while the player carries trash nearby.")]
        [SerializeField] private Transform[] lids = new Transform[0];
        [SerializeField, Range(30f, 180f)] private float lidOpenAngle = 100f;
        [Tooltip("The lids open when a player carrying trash is this close (metres).")]
        [SerializeField] private float lidOpenDistance = 4f;
        [SerializeField] private float lidOpenTime = 0.35f;
        [Tooltip("Seconds the lids take to close.")]
        [SerializeField] private float lidCloseTime = 1.2f;
        [Tooltip("Seconds the lids stay open after the last item went in or the player walked away.")]
        [SerializeField] private float lidCloseDelay = 1f;

        private Quaternion[] _lidClosed, _lidOpen;
        private float _lidAmount;
        private int _swallowing;
        private float _lastWanted = float.NegativeInfinity;

        public static readonly List<TrashSkip> All = new();

        /// <summary>Raised when an item has disappeared inside (its display name).</summary>
        public event System.Action<string> ItemDisposed;
        public int DisposedCount { get; private set; }

        public BoxCollider Opening
        {
            get => opening;
            set => opening = value;
        }

        public Transform[] Lids
        {
            get => lids;
            set => lids = value;
        }

        public override bool CanInteract => base.CanInteract && opening != null && PlayerCarry.Active != null;

        public override string GetPrompt() => PlayerCarry.Active != null && PlayerCarry.Active.Item != null
            ? $"Put {PlayerCarry.Active.Item.DisplayName} in the {DisplayName}"
            : DisplayName;

        public override void Interact(PlayerInteractor interactor)
        {
            var item = PlayerCarry.For(interactor).HandOver();
            if (item != null) StartCoroutine(Swallow(item, 0.4f));
        }

        private void Reset()
        {
            DisplayName = "Skip";
            if (TryGetComponent(out Rigidbody body)) body.isKinematic = true;
        }

        private void Awake()
        {
            var body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            if (opening == null)
                Debug.LogWarning($"[CarExpert] Skip '{name}' has no opening trigger; use Tools > CarExpert > Cleanup > Make Skip.", this);
            else
                opening.isTrigger = true;
            Focusable = false; // only while the player carries something (PlayerCarry)
            SetupLids();
        }

        // ------------------------------------------------------------------ lids

        private void SetupLids()
        {
            // the body itself is never a lid (the biggest mesh of the skip)
            Renderer biggest = null;
            float biggestVolume = -1f;
            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                var e = r.bounds.size;
                if (e.x * e.y * e.z > biggestVolume) { biggestVolume = e.x * e.y * e.z; biggest = r; }
            }
            var list = new List<Transform>();
            foreach (var lid in lids ?? new Transform[0])
            {
                if (lid == null || lid == transform) continue;
                if (biggest != null && lid == biggest.transform)
                {
                    Debug.LogWarning($"[CarExpert] '{lid.name}' is the body of '{name}', not a lid: it stays put. " +
                                     "Run Tools > CarExpert > Cleanup > Make Skip again to fix the setup.", this);
                    continue;
                }
                list.Add(lid);
            }
            lids = list.ToArray();

            int n = lids.Length;
            _lidClosed = new Quaternion[n];
            _lidOpen = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                var lid = lids[i];
                if (lid == null) continue;
                _lidClosed[i] = lid.localRotation;

                // hinge: horizontal axis through the pivot, across the line from the pivot to the middle of the lid
                Vector3 centre = lid.TryGetComponent(out Renderer r) ? r.bounds.center : lid.position + lid.forward;
                Vector3 toCentre = Vector3.ProjectOnPlane(centre - lid.position, Vector3.up);
                if (toCentre.sqrMagnitude < 1e-6f) toCentre = Vector3.ProjectOnPlane(lid.forward, Vector3.up);
                Vector3 axis = Vector3.Cross(Vector3.up, toCentre).normalized;
                // whichever way lifts the lid
                var a = Quaternion.AngleAxis(lidOpenAngle, axis);
                var b = Quaternion.AngleAxis(-lidOpenAngle, axis);
                var rot = (a * (centre - lid.position)).y > (b * (centre - lid.position)).y ? a : b;
                var parent = lid.parent != null ? lid.parent.rotation : Quaternion.identity;
                _lidOpen[i] = Quaternion.Inverse(parent) * (rot * lid.rotation);
            }
        }

        private void Update()
        {
            if (_lidClosed == null || _lidClosed.Length == 0) return;
            bool open = _swallowing > 0;
            var carrier = PlayerCarry.Active;
            if (!open && carrier != null && carrier.Item != null)
                open = (carrier.transform.position - transform.position).sqrMagnitude < lidOpenDistance * lidOpenDistance;

            if (open) _lastWanted = Time.time;
            else open = Time.time - _lastWanted < lidCloseDelay;

            float target = open ? 1f : 0f;
            if (Mathf.Approximately(_lidAmount, target)) return;
            float duration = open ? lidOpenTime : lidCloseTime;
            _lidAmount = Mathf.MoveTowards(_lidAmount, target, Time.deltaTime / Mathf.Max(0.01f, duration));
            float k = Mathf.SmoothStep(0f, 1f, _lidAmount);
            for (int i = 0; i < _lidClosed.Length; i++)
                if (lids[i] != null) lids[i].localRotation = Quaternion.Slerp(_lidClosed[i], _lidOpen[i], k);
        }

        // ------------------------------------------------------------------ trash

        private void OnEnable()
        {
            All.Add(this);
            if (PlayerCarry.Active != null) Focusable = true;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            All.Remove(this);
        }

        // put down or thrown into the opening: falls in
        private void OnTriggerEnter(Collider other)
        {
            var item = other.attachedRigidbody != null ? other.attachedRigidbody.GetComponent<TrashItem>() : null;
            if (item == null || item.IsBusy || !item.WasCarried) return;
            item.Take();
            StartCoroutine(Swallow(item, 0.12f));
        }

        /// <summary>Over the rim, down into the skip, gone.</summary>
        private IEnumerator Swallow(TrashItem item, float toOpeningTime)
        {
            _swallowing++;
            try
            {
                foreach (var step in SwallowSteps(item, toOpeningTime)) yield return step;
            }
            finally
            {
                _swallowing--;
            }
        }

        private IEnumerable<object> SwallowSteps(TrashItem item, float toOpeningTime)
        {
            var t = item.transform;
            string itemName = item.DisplayName;
            var b = item.WorldBounds();
            Vector3 localCentre = t.InverseTransformPoint(b.center);
            Vector3 startScale = t.localScale;
            var box = opening.transform;
            Vector3 up = box.up;
            float depth = opening.size.y * box.lossyScale.y;
            Vector3 rim = box.TransformPoint(opening.center + Vector3.up * opening.size.y * 0.5f);
            float width = Mathf.Min(opening.size.x * box.lossyScale.x, opening.size.z * box.lossyScale.z);
            // big boxes are squeezed a little so they fit through the opening
            float fit = Mathf.Min(1f, 0.85f * width / Mathf.Max(0.01f, 2f * Mathf.Max(b.extents.x, b.extents.z)));
            Vector3 from = b.center;
            Vector3 above = rim + up * (b.extents.y * fit + 0.1f);
            Vector3 bottom = rim - up * depth + up * (b.extents.y * fit * 0.5f);

            for (float time = 0f; time < toOpeningTime && item != null; time += Time.deltaTime)
            {
                float k = time / toOpeningTime;
                float arc = Mathf.Sin(k * Mathf.PI) * Mathf.Min(0.35f, toOpeningTime);
                Place(t, localCentre, Vector3.Lerp(from, above, k) + up * arc, startScale * Mathf.Lerp(1f, fit, k));
                yield return null;
            }

            const float fallTime = 0.4f, shrinkTime = 0.15f;
            for (float time = 0f; time < fallTime && item != null; time += Time.deltaTime)
            {
                float k = time / fallTime;
                Place(t, localCentre, Vector3.Lerp(above, bottom, k * k), startScale * fit);
                yield return null;
            }
            for (float time = 0f; time < shrinkTime && item != null; time += Time.deltaTime)
            {
                Place(t, localCentre, bottom, startScale * (fit * (1f - 0.95f * time / shrinkTime)));
                yield return null;
            }
            if (item == null) yield break;

            Destroy(item.gameObject);
            DisposedCount++;
            ItemDisposed?.Invoke(itemName);
        }

        private static void Place(Transform t, Vector3 localCentre, Vector3 centre, Vector3 scale)
        {
            t.localScale = scale;
            t.position = centre - t.TransformVector(localCentre);
        }
    }
}
