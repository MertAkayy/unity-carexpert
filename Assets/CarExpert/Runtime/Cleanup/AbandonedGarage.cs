using System.Collections.Generic;
using System.IO;
using CarExpert.Driving;
using CarExpert.Hud;
using CarExpert.Placement;
using CarExpert.Player;
using CarExpert.Saving;
using CarExpert.Surface;
using UnityEngine;

namespace CarExpert.Cleanup
{
    /// <summary>
    /// Pressing Play starts in an abandoned garage: walls, floor and ceiling are filthy, the movable props
    /// (<see cref="PlaceableItem"/>) lie around and trash is everywhere. The player washes it with the washer's water, puts
    /// the props back (E: a tipped one stands up again) and takes the trash to the skip. A list shows what is left.
    /// Put it on the <see cref="GarageArea"/> with Tools > CarExpert > Garage > Start With Abandoned Garage; untick or
    /// remove it to start tidy. It only changes things in Play mode: the scene keeps its tidy layout.
    /// </summary>
    [DisallowMultipleComponent]
    public class AbandonedGarage : MonoBehaviour, ITaskList
    {
        [Header("Dirt")]
        [SerializeField] private bool dirtyWallsAndFloor = true;
        [Tooltip("How strong the dirt looks.")]
        [Range(0.2f, 1f)] [SerializeField] private float dirtStrength = 1f;
        [Tooltip("How much dirt the washer's water takes off per second (4 = clean in a quarter of a second).")]
        [SerializeField] private float washSpeed = 4f;
        [Tooltip("Seconds until washed spots are dry.")]
        [SerializeField] private float dryTime = 20f;
        [Tooltip("When this much of the floor (or the walls) is clean, it counts as done and the last bits fade away.")]
        [Range(0.9f, 1f)] [SerializeField] private float doneAtShare = 0.99f;
        [Tooltip("The pieces of the building that get dirty. Empty = found by themselves: the big things in the garage area.")]
        [SerializeField] private List<Renderer> building = new();

        [Header("Mess")]
        [SerializeField] private bool throwPropsAround = true;
        [Tooltip("Trash bags and boxes lying in the garage (copies of the ones already in the scene).")]
        [Range(0, 30)] [SerializeField] private int trashCount = 9;
        [Tooltip("The same mess every time for the same number. 0 = different every time.")]
        [SerializeField] private int seed;

        [Header("Checklist")]
        [SerializeField] private bool showChecklist = true;

        private static AbandonedGarage _active;

        private RoomGrime _grime;
        private RoomGrime.Area _floor, _walls;
        private readonly List<PlaceableItem> _messy = new();
        private readonly List<TrashItem> _trash = new();
        private System.Random _random;
        private float _floorClean = 1f, _wallsClean = 1f, _nextCount, _doneAt = -1f;
        private bool _started, _floorDone, _wallsDone;
        private int _tidied, _binned;
        private readonly List<string> _trashKinds = new(); // which one of the scene each piece of _trash is a copy of

        public enum Step { Prop, Trash, Floor, Walls, All }
        /// <summary>Something got done, and how many of them.</summary>
        public static event System.Action<Step, int> Progress;
        private GUIStyle _title, _line;

        public float FloorClean => _floorClean;
        public float WallsClean => _wallsClean;
        public int PropsTidied => _tidied;
        public int PropsTotal => _messy.Count;
        public int TrashGone => _binned;
        public int TrashTotal => _trash.Count;
        public bool IsDone => _doneAt >= 0f;
        public bool HasStarted => _started;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _active = null;

        private void OnEnable()
        {
            _active = this;
            TaskBoard.Add(this);
        }

        private void OnDisable()
        {
            if (_active == this) _active = null;
            TaskBoard.Remove(this);
        }

        private void OnDestroy() => _grime?.Dispose();

        // Start, not OnEnable: coming back from a test drive switches the garage on again and must not mess it up again
        private void Start()
        {
            _random = seed != 0 ? new System.Random(seed) : new System.Random();
            Physics.SyncTransforms();
            var pieces = Pieces();
            if (pieces.Count == 0)
            {
                Debug.LogWarning("[CarExpert] Abandoned Garage: no building found in the Garage Area. Add its walls and floor to 'Building'.", this);
                return;
            }
            var room = new RoomGrime(pieces, dirtStrength, dryTime);
            if (!room.IsReady)
            {
                Debug.LogWarning("[CarExpert] Abandoned Garage: no floor to stand on was found inside the building (its walls and floor need colliders).", this);
                room.Dispose();
                return;
            }
            _grime = room;
            GarageArea.CoverRoom(room.Inside); // an area drawn too small would keep props away from the walls
            _floor = room.MakeArea(room.Floor);
            _walls = room.MakeArea(room.Walls);
            if (SaveGame.WillLoad(SaveGame.GarageProgress)) { GarageArea.CoverPlacedItems(); return; } // SaveGame goes on with Load
            Begin();
        }

        /// <summary>A new, messy garage.</summary>
        internal void Begin()
        {
            if (_grime == null || _started) return;
            if (throwPropsAround) ThrowPropsAround();
            AddTrash();
            if (!dirtyWallsAndFloor) { _grime.FinishAll(); _floorDone = _wallsDone = true; }
            _started = true;
            Count();
        }

        /// <summary>Walls, floors and ceiling: the big things in the garage area that aren't props, cars or the ground outside.</summary>
        private List<Renderer> Pieces()
        {
            building.RemoveAll(r => r == null);
            if (building.Count > 0) return building;
            var found = new List<Renderer>();
            foreach (var area in GarageArea.All)
            {
                var box = new Bounds(area.transform.position, area.Size);
                foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                {
                    if (!r.enabled || found.Contains(r) || !r.bounds.Intersects(box)) continue;
                    Vector3 s = r.bounds.size;
                    float longest = Mathf.Max(s.x, s.z);
                    if (longest < 2f || longest > Mathf.Max(area.Size.x, area.Size.z) * 2f) continue;
                    if (!r.TryGetComponent<Collider>(out var c) || !c.enabled || c.isTrigger) continue;
                    if (r.GetComponentInParent<PlaceableItem>() != null || r.GetComponentInParent<Rigidbody>() != null ||
                        r.GetComponentInParent<CarSurface>() != null || r.GetComponentInParent<PlayerInteractor>() != null) continue;
                    found.Add(r);
                }
            }
            return found;
        }

        // ------------------------------------------------------------------ washing (called by the washer)

        /// <summary>Is the garage's wall or floor dirty at this point?</summary>
        public static bool IsDirty(RaycastHit hit) =>
            _active != null && _active._grime != null && hit.collider != null && _active._grime.IsPartOf(hit.collider)
            && _active._grime.DirtAt(hit.point, hit.normal) > 0.35f;

        /// <summary>Can the washer clean here: the garage's walls, floor and ceiling from inside, clean or dirty, until all is done.</summary>
        public static bool IsWashable(RaycastHit hit) =>
            _active != null && _active._grime != null && !_active.IsDone && hit.collider != null
            && _active._grime.IsPartOf(hit.collider) && _active._grime.IsInside(hit.point, hit.normal);

        /// <summary>The washer's water jet on a wall or the floor.</summary>
        public static void Wash(RaycastHit hit, float radius, float deltaTime)
        {
            if (_active == null || _active._grime == null || !_active._grime.IsPartOf(hit.collider)) return;
            _active._grime.Wash(hit.point, hit.normal, radius, _active.washSpeed * deltaTime);
        }

        // ------------------------------------------------------------------ making the mess

        private float Range(float a, float b) => a + (float)_random.NextDouble() * (b - a);
        private bool Chance(float p) => _random.NextDouble() < p;

        private void ThrowPropsAround()
        {
            GarageArea.CoverPlacedItems(); // while the props still stand where they belong
            var big = new List<PlaceableItem>();
            var loose = new List<PlaceableItem>();
            foreach (var item in PlaceableItem.All)
            {
                if (item == null) continue;
                var b = item.WorldBounds();
                if (!_grime.Inside.Contains(b.center) || !FloorUnder(b.center, out float floor)) continue;
                bool raised = b.min.y > floor + 0.15f;
                if (raised && HangsOnWall(item, b)) continue;
                (raised ? loose : big).Add(item);
            }
            // furniture first (the biggest while there is room), then what was standing on it falls between it
            big.Sort((p, q) => Volume(q).CompareTo(Volume(p)));
            loose.Sort((p, q) => Volume(q).CompareTo(Volume(p)));
            foreach (var item in loose) item.gameObject.SetActive(false);
            foreach (var item in big) MessUp(item, false);
            foreach (var item in loose)
            {
                item.gameObject.SetActive(true);
                MessUp(item, true);
            }
        }

        private static float Volume(PlaceableItem item)
        {
            var s = item.WorldBounds().size;
            return s.x * s.y * s.z;
        }

        /// <summary>A flat thing with nothing under it (a tool board): stays where it is.</summary>
        private static bool HangsOnWall(PlaceableItem item, Bounds b)
        {
            if (Mathf.Min(b.size.x, b.size.z) > 0.25f || b.size.y < 0.4f) return false;
            var half = new Vector3(b.extents.x * 0.6f, 0.05f, b.extents.z * 0.6f);
            foreach (var c in Physics.OverlapBox(new Vector3(b.center.x, b.min.y - 0.02f, b.center.z), half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                if (!c.transform.IsChildOf(item.transform)) return false;
            return true;
        }

        private void MessUp(PlaceableItem item, bool fell)
        {
            var t = item.transform;
            Vector3 startPos = t.position;
            Quaternion upright = t.rotation;
            var b = item.WorldBounds();
            float width = Mathf.Max(b.size.x, b.size.z);
            // low flat things lie flat already; long low ones (workbench, sofa) are too heavy to tip over
            bool canTip = b.size.y > 0.12f && (fell || width < 1.3f || b.size.y > 1.5f);
            bool heavy = !fell && width >= 1.3f;

            for (int attempt = 0; attempt < 600; attempt++)
            {
                bool tip = canTip && attempt < 400 && Chance(fell ? 0.8f : 0.65f);
                var rot = upright;
                if (tip)
                {
                    // falls over to one of its four sides
                    Vector3 side = upright * (Chance(0.5f) ? Vector3.right : Vector3.forward);
                    side.y = 0f;
                    if (side.sqrMagnitude < 0.01f) side = Vector3.right;
                    rot = Quaternion.AngleAxis(Chance(0.5f) ? 90f : -90f, side.normalized) * rot;
                }
                float turn = heavy && !tip ? Range(8f, 28f) * (Chance(0.5f) ? 1f : -1f) : Range(0f, 360f);
                rot = Quaternion.AngleAxis(turn, Vector3.up) * rot;

                // furniture is only pushed about; the rest lands anywhere, mostly not far from where it was
                var spot = _grime.Floor[_random.Next(_grime.Floor.Count)].Point;
                float far = heavy ? 1.2f : attempt < 200 ? 2.5f : 100f;
                if (new Vector2(spot.x - b.center.x, spot.z - b.center.z).magnitude > far) continue;
                spot += new Vector3(Range(-0.15f, 0.15f), 0f, Range(-0.15f, 0.15f));
                if (!Fits(item.LocalBounds, rot, t.lossyScale, spot, out var pos)) continue;

                t.SetPositionAndRotation(pos, rot);
                Physics.SyncTransforms();
                item.MarkMessy(upright, tip);
                _messy.Add(item);
                return;
            }
            // no room for it: furniture stays; something from a shelf is put back (it may have to be moved by hand)
            t.SetPositionAndRotation(startPos, upright);
            Physics.SyncTransforms();
        }

        private void AddTrash()
        {
            var kinds = new List<TrashItem>();
            foreach (var t in TrashItem.All) if (t != null) kinds.Add(t);
            if (kinds.Count == 0) return;
            for (int k = 0; k < trashCount; k++)
            {
                var kind = kinds[_random.Next(kinds.Count)];
                var lb = PlaceableItem.LocalBoundsOf(kind.transform, kind.GetComponentsInChildren<Renderer>());
                for (int attempt = 0; attempt < 60; attempt++)
                {
                    var rot = Quaternion.AngleAxis(Range(0f, 360f), Vector3.up) * kind.Upright;
                    var spot = _grime.Floor[_random.Next(_grime.Floor.Count)].Point;
                    if (!Fits(lb, rot, kind.transform.lossyScale, spot, out var pos)) continue;
                    var copy = Instantiate(kind, pos, rot);
                    copy.name = kind.name;
                    _trash.Add(copy);
                    _trashKinds.Add(SaveGame.KeyOf(kind));
                    Physics.SyncTransforms();
                    break;
                }
            }
        }

        private readonly List<Vector3> _corners = new();

        /// <summary>Standing or lying on the floor at a spot: is it all inside, touching nothing?</summary>
        private bool Fits(Bounds lb, Quaternion rot, Vector3 scale, Vector3 spot, out Vector3 pos)
        {
            var m = Matrix4x4.TRS(Vector3.zero, rot, scale);
            Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var c = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, PlaceableItem.Corner(i)));
                min = Vector3.Min(min, c);
                max = Vector3.Max(max, c);
            }
            pos = spot - new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);

            _corners.Clear();
            for (int i = 0; i < 8; i++)
            {
                var c = pos + m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, PlaceableItem.Corner(i)));
                if (!_grime.Inside.Contains(c + Vector3.up * 0.01f)) return false;
                _corners.Add(c);
            }
            if (!GarageArea.AnyContainsAll(_corners)) return false;

            var half = Vector3.Scale(lb.extents, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            half = Vector3.Max(half - Vector3.one * 0.01f, Vector3.one * 0.005f);
            var centre = pos + m.MultiplyPoint3x4(lb.center) + Vector3.up * 0.02f;
            return Physics.OverlapBoxNonAlloc(centre, half, Overlaps, rot, ~0, QueryTriggerInteraction.Ignore) == 0;
        }

        private static readonly Collider[] Overlaps = new Collider[4];

        private bool FloorUnder(Vector3 p, out float height)
        {
            height = 0f;
            float best = 0.7f * 0.7f;
            bool any = false;
            foreach (var s in _grime.Floor)
            {
                float d = (s.Point.x - p.x) * (s.Point.x - p.x) + (s.Point.z - p.z) * (s.Point.z - p.z);
                if (s.Point.y > p.y || d >= best) continue;
                best = d;
                height = s.Point.y;
                any = true;
            }
            return any;
        }

        // ------------------------------------------------------------------ progress

        private void Update()
        {
            if (!_started) return;
            _grime.Update();
            if (Time.time < _nextCount) return;
            _nextCount = Time.time + 0.25f;
            Count();
        }

        private void Count()
        {
            if (!_floorDone)
            {
                _floorClean = _grime.Check(_floor);
                if (_floorClean >= doneAtShare) { _grime.Finish(_floor); _floorDone = true; Progress?.Invoke(Step.Floor, 1); }
            }
            if (!_wallsDone)
            {
                _wallsClean = _grime.Check(_walls);
                if (_wallsClean >= doneAtShare) { _grime.Finish(_walls); _wallsDone = true; Progress?.Invoke(Step.Walls, 1); }
            }
            if (_floorDone) _floorClean = 1f;
            if (_wallsDone) _wallsClean = 1f;
            int tidied = _tidied, binned = _binned;
            _tidied = 0;
            foreach (var item in _messy) if (item == null || !item.IsMessy) _tidied++;
            _binned = 0;
            foreach (var t in _trash) if (t == null) _binned++;
            if (_tidied > tidied) Progress?.Invoke(Step.Prop, _tidied - tidied);
            if (_binned > binned) Progress?.Invoke(Step.Trash, _binned - binned);

            if (_doneAt < 0f && _floorDone && _wallsDone && _tidied == _messy.Count && _binned == _trash.Count)
            {
                _doneAt = Time.time;
                _grime.FadeAll(); // the ceiling too
                Progress?.Invoke(Step.All, 1);
            }
        }

        // ------------------------------------------------------------------ saved game

        internal RoomGrime Dirt => _grime;

        internal void Save(BinaryWriter w)
        {
            w.Write(IsDone);
            w.Write(_floorDone);
            w.Write(_wallsDone);
            w.Write(_messy.Count);
            foreach (var item in _messy) w.Write(SaveGame.KeyOf(item) ?? "");
            w.Write(_trash.Count);
            for (int i = 0; i < _trash.Count; i++)
            {
                w.Write(_trashKinds[i] ?? "");
                SaveGame.WriteTrash(w, _trash[i]);
            }
        }

        /// <summary>Goes on where the saved game was (the props are put in their places by <see cref="SaveGame"/>).</summary>
        internal void Load(BinaryReader r, BinaryReader dirt)
        {
            if (_grime == null || _started) return;
            bool done = r.ReadBoolean();
            _floorDone = r.ReadBoolean();
            _wallsDone = r.ReadBoolean();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) _messy.Add(SaveGame.Find<PlaceableItem>(r.ReadString()));
            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                string kind = r.ReadString();
                _trashKinds.Add(kind);
                _trash.Add(SaveGame.ReadTrash(r, () =>
                {
                    var from = SaveGame.Find<TrashItem>(kind);
                    if (from == null) return null;
                    var copy = Instantiate(from, from.transform.position, from.Upright);
                    copy.name = from.name;
                    return copy;
                }));
            }
            if (done) { _doneAt = 0f; _grime.FinishAll(); }
            else if (dirt == null || !_grime.Load(dirt)) Debug.LogWarning("[CarExpert] The garage has changed since the game was saved: its walls and floor are dirty again.", this);
            else
            {
                if (_floorDone) { _grime.Check(_floor); _grime.Finish(_floor); }
                if (_wallsDone) { _grime.Check(_walls); _grime.Finish(_walls); }
            }
            // what is done already isn't news
            foreach (var item in _messy) if (item == null || !item.IsMessy) _tidied++;
            foreach (var t in _trash) if (t == null) _binned++;
            _started = true;
            Count();
        }

        public string TaskTitle => "Clean up the garage";
        public int TaskOrder => 0;

        public void GetTasks(List<TaskLine> lines)
        {
            if (!showChecklist || !_started) return;
            lines.Add(new TaskLine("Wash the floor", _floorDone, $"{Mathf.FloorToInt(_floorClean * 100f)}%", _floorClean));
            lines.Add(new TaskLine("Wash the walls", _wallsDone, $"{Mathf.FloorToInt(_wallsClean * 100f)}%", _wallsClean));
            if (_messy.Count > 0) lines.Add(new TaskLine("Put things in place", _tidied == _messy.Count, $"{_tidied} / {_messy.Count}", (float)_tidied / _messy.Count));
            if (_trash.Count > 0) lines.Add(new TaskLine("Trash into the skip", _binned == _trash.Count, $"{_binned} / {_trash.Count}", (float)_binned / _trash.Count));
        }

        // a scene without the task widget
        private void OnGUI()
        {
            if (GameHud.Current != null || !showChecklist || !_started || Cursor.lockState != CursorLockMode.Locked || TestDriveSession.IsDriving) return;
            if (IsDone && Time.time > _doneAt + 8f) return;
            _title ??= new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            _line ??= new GUIStyle(GUI.skin.label) { fontSize = 14 };

            var r = new Rect(12f, 12f, 250f, IsDone ? 34f : 122f);
            var prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
            if (IsDone)
            {
                GUI.color = Good;
                GUI.Label(new Rect(r.x + 10f, r.y + 5f, r.width, 24f), "The garage is clean and tidy!", _title);
                GUI.color = prev;
                return;
            }
            GUI.Label(new Rect(r.x + 10f, r.y + 5f, r.width, 24f), "Clean up the garage", _title);
            float y = r.y + 31f;
            Line(ref y, "Wash the floor", $"{Mathf.FloorToInt(_floorClean * 100f)}%", _floorDone);
            Line(ref y, "Wash the walls", $"{Mathf.FloorToInt(_wallsClean * 100f)}%", _wallsDone);
            Line(ref y, "Put things in place", $"{_tidied} / {_messy.Count}", _tidied == _messy.Count);
            Line(ref y, "Trash into the skip", $"{_binned} / {_trash.Count}", _binned == _trash.Count);
            GUI.color = prev;
        }

        private static readonly Color Good = new(0.5f, 1f, 0.5f);

        private void Line(ref float y, string what, string value, bool done)
        {
            GUI.color = done ? Good : Color.white;
            GUI.Label(new Rect(22f, y, 160f, 22f), what, _line);
            GUI.Label(new Rect(185f, y, 75f, 22f), done ? "done" : value, _line);
            y += 21f;
        }
    }
}
