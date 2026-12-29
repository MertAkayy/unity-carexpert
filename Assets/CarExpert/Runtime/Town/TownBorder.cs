using CarExpert.Driving;
using CarExpert.Player;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// An invisible wall around the town, at the foot of the mountains, so the player can't climb out and see the empty side.
    /// Its corners are found with Tools > CarExpert > Town > Make Border.
    /// </summary>
    public class TownBorder : MonoBehaviour
    {
        private const float Height = 80f, Thickness = 2f;

        [Tooltip("The corners of the wall, in order. Drag them out by changing the numbers, or run Make Border again.")]
        [SerializeField] private Vector3[] corners = new Vector3[0];
        [Tooltip("Shown when the player walks against the wall. One of them, at random.")]
        [SerializeField] private string[] lines =
        {
            "Only mountains out there. The garage is the other way, Bob.",
            "Bob doesn't climb. Bob fixes cars.",
            "Nothing to repair up there. Better go back.",
        };

        private Transform _player;
        private GUIStyle _style;
        private string _line = "";
        private float _until, _nextCheck;
        private bool _near;

        public Vector3[] Corners { get => corners; set => corners = value; }

        private void Awake()
        {
            if (corners.Length < 3) return;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector3 a = corners[i], b = corners[(i + 1) % corners.Length], d = b - a;
                d.y = 0f;
                if (d.sqrMagnitude < 0.01f) continue;
                var wall = new GameObject("Wall") { layer = 2 }; // Ignore Raycast: tools and the crosshair don't see it
                wall.transform.SetParent(transform, false);
                wall.transform.SetPositionAndRotation((a + b) * 0.5f + Vector3.up * (Height * 0.5f - 15f), Quaternion.LookRotation(d));
                var box = wall.AddComponent<BoxCollider>();
                box.size = new Vector3(Thickness, Height, d.magnitude + Thickness); // longer: no gap at the corners
            }
        }

        private void Start()
        {
            var player = FindFirstObjectByType<FirstPersonController>();
            if (player != null) _player = player.transform;
        }

        /// <summary>Metres to the wall.</summary>
        public float Distance(Vector3 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 a = new(corners[i].x, corners[i].z), b = new(corners[(i + 1) % corners.Length].x, corners[(i + 1) % corners.Length].z), q = new(p.x, p.z);
                float t = Mathf.Clamp01(Vector2.Dot(q - a, b - a) / Mathf.Max(0.001f, (b - a).sqrMagnitude));
                best = Mathf.Min(best, (a + (b - a) * t - q).magnitude);
            }
            return best;
        }

        public bool Contains(Vector3 p)
        {
            bool inside = false;
            for (int i = 0, j = corners.Length - 1; i < corners.Length; j = i++)
                if (corners[i].z > p.z != corners[j].z > p.z &&
                    p.x < (corners[j].x - corners[i].x) * (p.z - corners[i].z) / (corners[j].z - corners[i].z) + corners[i].x) inside = !inside;
            return inside;
        }

        private void Update()
        {
            if (_player == null || corners.Length < 3 || lines.Length == 0 || Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.2f;
            bool near = Distance(_player.position) < Thickness * 0.5f + 0.7f;
            if (near && !_near) _line = lines[Random.Range(0, lines.Length)];
            if (near) _until = Time.time + 2.5f;
            _near = near;
        }

        private void OnGUI()
        {
            if (Time.time > _until || TestDriveSession.IsDriving) return;
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            var size = _style.CalcSize(new GUIContent(_line));
            var r = new Rect((Screen.width - size.x) * 0.5f - 16f, Screen.height * 0.68f, size.x + 32f, 38f);
            var before = GUI.color;
            float shown = Mathf.Clamp01((_until - Time.time) * 2f);
            GUI.color = new Color(0f, 0f, 0f, 0.6f * shown);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, shown);
            GUI.Label(r, _line, _style);
            GUI.color = before;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.3f, 0.2f);
            for (int i = 0; i < corners.Length; i++)
            {
                Vector3 a = corners[i], b = corners[(i + 1) % corners.Length];
                for (float y = 0f; y < 9f; y += 4f) Gizmos.DrawLine(a + Vector3.up * y, b + Vector3.up * y);
                Gizmos.DrawLine(a, a + Vector3.up * 8f);
            }
        }
    }
}
