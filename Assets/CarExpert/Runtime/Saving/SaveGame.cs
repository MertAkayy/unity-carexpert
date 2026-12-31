using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CarExpert.Cleanup;
using CarExpert.Customization;
using CarExpert.Dents;
using CarExpert.Driving;
using CarExpert.Economy;
using CarExpert.Hud;
using CarExpert.Painting;
using CarExpert.Placement;
using CarExpert.Player;
using CarExpert.Repair;
using CarExpert.Surface;
using CarExpert.Town;
using CarExpert.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CarExpert.Saving
{
    /// <summary>
    /// Saves the game and goes on with it the next time: money and supplies, day and time, tasks, the player's place, the
    /// garage's dirt, props and trash, painted walls, and every car's dirt, paint, rust, dents, films and colour.
    /// It saves by itself every minute and when the game closes. One file per scene, in Application.persistentDataPath/SavedGames;
    /// the editor has its own, so testing never touches the saved game of a build.
    /// The people and the traffic, open doors, foam and puddles are not saved.
    /// Tools > CarExpert > Town > Add Money and Saving puts it in a scene.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class SaveGame : MonoBehaviour
    {
        [Tooltip("Off = every Play starts a new game and nothing is saved. The saved game stays as it is.")]
        [SerializeField] private bool continueSavedGame = true;
        [Tooltip("Real minutes between automatic saves.")]
        [Min(0.1f)] [SerializeField] private float autosaveMinutes = 1f;

        internal const string GarageProgress = "garage";
        private const string GarageDirt = "garage dirt", Money = "money", Day = "day", Tasks = "tasks", PlayerPlace = "player", Props = "props", Trash = "trash", Bays = "bays";
        private const char Slash = '\n', Hash = '\t';

        private readonly Dictionary<Transform, string> _keys = new();
        private readonly Dictionary<string, Transform> _byKey = new();
        private readonly List<TrashItem> _trash = new();
        private readonly List<string> _trashKeys = new();
        private readonly List<PlaceableItem> _props = new();
        private readonly List<(string key, CarSurface car)> _cars = new();
        private CarTestBay[] _bays;
        private AbandonedGarage _garage;
        private Wallet _wallet;
        private DayCycle _day;
        private DayTasks _tasks;
        private FirstPersonController _player;

        private Dictionary<string, SaveIO.Piece> _loaded;                               // what is read, until it is applied
        private readonly Dictionary<string, (long version, SaveIO.Piece piece)> _last = new(); // big pieces that didn't change are used again
        private string _path;
        private Job _job;
        private Task _writing;
        private volatile string _error;
        private float _nextSave, _savedAt = -100f, _curtain;
        private bool _ended, _backedUp;
        private GUIStyle _style;

        public static SaveGame Current { get; private set; }
        public bool IsLoading { get; private set; }
        public bool IsSaving => _job != null || _writing is { IsCompleted: false };
        public bool CanSave => continueSavedGame && !IsLoading && !_ended;
        /// <summary>Seconds since the last save, or less than 0.</summary>
        public float SinceSaved => _savedAt < 0f ? -1f : Time.realtimeSinceStartup - _savedAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Current = null;

        public static string PathFor(string scene) =>
            Path.Combine(Application.persistentDataPath, "SavedGames", scene + (Application.isEditor ? " (editor)" : "") + ".save");

        // ------------------------------------------------------------------ start

        private void Awake()
        {
            Current = this;
            _path = PathFor(gameObject.scene.name);
            _nextSave = Time.realtimeSinceStartup + autosaveMinutes * 60f;
            NameThings();
            if (continueSavedGame) _loaded = ReadFile();
            IsLoading = _loaded != null;
            _curtain = IsLoading ? 1f : 0f;
            Application.quitting += OnQuit;
        }

        private void OnDestroy()
        {
            Application.quitting -= OnQuit;
            if (Current == this) Current = null;
        }

        private void Start()
        {
            _wallet = FindFirstObjectByType<Wallet>();
            _day = FindFirstObjectByType<DayCycle>();
            _tasks = FindFirstObjectByType<DayTasks>();
            _player = FindFirstObjectByType<FirstPersonController>();
            if (IsLoading) StartCoroutine(Apply());
        }

        /// <summary>Names for what is in the scene now, before anything is moved, added or thrown away.</summary>
        private void NameThings()
        {
            var count = new Dictionary<string, int>();
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                count.TryGetValue(root.name, out int n);
                count[root.name] = n + 1;
                _keys[root.transform] = root.name + Hash + n;
            }
            _bays = Find<CarTestBay>();
            _garage = FindFirstObjectByType<AbandonedGarage>();
            foreach (var t in Find<TrashItem>()) { _trash.Add(t); _trashKeys.Add(Name(t)); }
            foreach (var p in Find<PlaceableItem>()) { _props.Add(p); Name(p); }
            foreach (var c in Find<CarSurface>()) _cars.Add((Name(c), c));
        }

        private T[] Find<T>() where T : Component
        {
            var all = FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            return System.Array.FindAll(all, c => c.gameObject.scene == gameObject.scene);
        }

        private string Name(Component c)
        {
            string key = MakeKey(c.transform);
            _keys[c.transform] = key;
            _byKey[key] = c.transform;
            return key;
        }

        private string MakeKey(Transform t)
        {
            if (_keys.TryGetValue(t, out string known)) return known;
            int n = 0;
            if (t.parent == null) return t.name + Hash + 0;
            foreach (Transform other in t.parent)
            {
                if (other == t) break;
                if (other.name == t.name) n++;
            }
            return MakeKey(t.parent) + Slash + t.name + Hash + n;
        }

        internal static string KeyOf(Component c) => c != null && Current != null ? Current.MakeKey(c.transform) : null;

        internal static T Find<T>(string key) where T : Component
        {
            var t = Current != null ? Current.Resolve(key) : null;
            return t != null && t.TryGetComponent<T>(out var c) ? c : null;
        }

        private Transform Resolve(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_byKey.TryGetValue(key, out var t)) return t;
            int cut = key.LastIndexOf(Slash);
            if (cut < 0)
            {
                foreach (var pair in _keys) if (pair.Value == key && pair.Key != null) return pair.Key;
                return null;
            }
            var parent = Resolve(key.Substring(0, cut));
            if (parent == null) return null;
            var last = key.Substring(cut + 1).Split(Hash);
            int n = int.Parse(last[1]);
            foreach (Transform child in parent)
                if (child.name == last[0] && n-- == 0) return child;
            return null;
        }

        /// <summary>A part of a car, seen from the car: works with Transform.Find.</summary>
        internal static string PathIn(Transform car, Transform part)
        {
            string path = "";
            for (; part != null && part != car; part = part.parent) path = path == "" ? part.name : part.name + "/" + path;
            return path;
        }

        /// <summary>A saved game is there and has this in it.</summary>
        internal static bool WillLoad(string piece) => Current != null && Current.IsLoading && Current._loaded.ContainsKey(piece);

        // ------------------------------------------------------------------ loading

        private Dictionary<string, SaveIO.Piece> ReadFile()
        {
            foreach (string path in new[] { _path, _path + ".before" })
            {
                try
                {
                    var pieces = SaveIO.ReadFile(path);
                    if (pieces != null) return pieces;
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning($"[CarExpert] The saved game {path} can't be used: {e.Message}.", this);
                    try { File.Copy(path, path + ".damaged", true); } catch { } // the next save would write over it
                }
            }
            return null;
        }

        private BinaryReader Open(string piece) =>
            _loaded.TryGetValue(piece, out var p) ? new BinaryReader(new MemoryStream(SaveIO.Unpack(p.Packed, p.Length))) : null;

        /// <summary>One part that can't be read doesn't stop the others.</summary>
        private bool Load(string piece, System.Action<BinaryReader> read)
        {
            try
            {
                using var r = Open(piece);
                if (r == null) return false;
                read(r);
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[CarExpert] '{piece.Replace(Slash, '/').Replace(Hash, ' ')}' of the saved game can't be used: {e}", this);
                return false;
            }
        }

        private IEnumerator Apply()
        {
            yield return null; // everything has started
            Load(Bays, r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    var bay = Find<CarTestBay>(r.ReadString());
                    int index = r.ReadInt32();
                    if (bay != null && (bay.Index != index || bay.Current == null)) bay.Show(index);
                }
            });
            yield return null; // a new car in the bay has started
            yield return null;

            Load(Props, r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    var item = Find<PlaceableItem>(r.ReadString());
                    Vector3 position = r.ReadVector3();
                    Quaternion rotation = r.ReadQuaternion();
                    bool messy = r.ReadBoolean(), tipped = r.ReadBoolean();
                    Quaternion upright = r.ReadQuaternion();
                    if (item != null) item.Restore(position, rotation, messy, tipped, upright);
                }
            });
            // after the props: it counts the ones that are still in a mess
            if (_garage != null)
            {
                bool there = Load(GarageProgress, r => { using var dirt = Open(GarageDirt); _garage.Load(r, dirt); });
                if (!there) _garage.Begin();
            }
            Load(Trash, r =>
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    var item = Find<TrashItem>(r.ReadString());
                    if (ReadTrash(r, () => item) == null && item != null) Destroy(item.gameObject);
                }
            });
            foreach (string piece in new List<string>(_loaded.Keys))
                if (piece.StartsWith("wall ")) Load(piece, r => { var on = Resolve(r.ReadString()); if (on != null) PaintableWall.LoadFace(on.gameObject, r); });
            foreach (var (key, car) in Cars())
            {
                Load("car " + key, r => ReadCar(r, car));
                Load("surface " + key, r => ReadSurface(r, car));
            }
            if (_day != null) Load(Day, r => _day.SetTime(r.ReadInt32(), r.ReadSingle()));
            if (_tasks != null) Load(Tasks, _tasks.Load);
            if (_wallet != null) Load(Money, _wallet.Load);
            if (_player != null) Load(PlayerPlace, r => _player.Place(r.ReadVector3(), r.ReadSingle(), r.ReadSingle()));
            Physics.SyncTransforms();
            _loaded = null;
            IsLoading = false;
            _savedAt = -1f;
        }

        // ------------------------------------------------------------------ saving

        private sealed class Job
        {
            public readonly Dictionary<string, SaveIO.Piece> Ready = new();
            public readonly List<(string name, long version, System.Func<byte[]> make)> ToPack = new();
            public readonly List<Readback> Waiting = new();
            public bool Started;
        }

        /// <summary>The surface of a car on its way from the graphics card.</summary>
        private sealed class Readback
        {
            public RenderTexture From;
            public AsyncGPUReadbackRequest Request;
            public ushort[] Data;
            public bool Failed;

            public void Take()
            {
                if (Data != null || Failed) return;
                if (Request.hasError || !Request.done) { Failed = true; return; }
                int layers = Request.layerCount;
                for (int i = 0; i < layers; i++)
                {
                    var layer = Request.GetData<ushort>(i);
                    Data ??= new ushort[layer.Length * layers];
                    Unity.Collections.NativeArray<ushort>.Copy(layer, 0, Data, i * layer.Length, layer.Length);
                }
            }
        }

        /// <summary>Saves in the background; the game goes on meanwhile. False if it can't now.</summary>
        public bool Save()
        {
            if (!CanSave || IsSaving) return false;
            _nextSave = Time.realtimeSinceStartup + autosaveMinutes * 60f;
            _job = Collect();
            var job = _job;
            foreach (var w in job.Waiting)
            {
                var one = w;
                one.Request = AsyncGPUReadback.Request(one.From, 0, TextureFormat.RGBAHalf, request => { one.Request = request; one.Take(); GoOn(job); });
            }
            GoOn(job);
            return true;
        }

        /// <summary>Saves and waits until it is on the disk.</summary>
        public void SaveNow()
        {
            if (!CanSave) return;
            _job = null; // one that is still being collected is out of date
            try { _writing?.Wait(); } catch { }
            var job = Collect();
            foreach (var w in job.Waiting)
            {
                w.Request = AsyncGPUReadback.Request(w.From, 0, TextureFormat.RGBAHalf);
                w.Request.WaitForCompletion();
                w.Take();
            }
            Write(job);
            Written();
        }

        private void GoOn(Job job)
        {
            if (job != _job || job.Started) return;
            foreach (var w in job.Waiting) if (w.Data == null && !w.Failed) return;
            job.Started = true;
            _writing = Task.Run(() => Write(job));
            _job = null;
        }

        /// <summary>In the background: only plain data here.</summary>
        private void Write(Job job)
        {
            try
            {
                foreach (var (name, version, make) in job.ToPack)
                {
                    var raw = make();
                    if (raw == null) { if (_last.TryGetValue(name, out var old)) job.Ready[name] = old.piece; continue; }
                    var piece = new SaveIO.Piece { Packed = SaveIO.Pack(raw), Length = raw.Length };
                    if (version != 0) _last[name] = (version, piece);
                    job.Ready[name] = piece;
                }
                if (!_backedUp && File.Exists(_path))
                {
                    _backedUp = true;
                    File.Copy(_path, _path + ".before", true); // the game as it was at the start
                }
                SaveIO.WriteFile(_path, job.Ready);
                _error = null;
            }
            catch (System.Exception e) { _error = e.Message; }
        }

        private void Written()
        {
            _writing = null;
            if (_error != null) { Debug.LogWarning("[CarExpert] The game could not be saved: " + _error, this); return; }
            _savedAt = Time.realtimeSinceStartup;
        }

        private static byte[] Bytes(System.Action<BinaryWriter> write)
        {
            using var to = new MemoryStream();
            using (var w = new BinaryWriter(to)) write(w);
            return to.ToArray();
        }

        private Job Collect()
        {
            var job = new Job();
            void Small(string name, System.Action<BinaryWriter> write)
            {
                var raw = Bytes(write);
                job.ToPack.Add((name, 0, () => raw));
            }
            // big: only when it changed
            bool Old(string name, long version)
            {
                if (!_last.TryGetValue(name, out var l) || l.version != version) return false;
                job.Ready[name] = l.piece;
                return true;
            }

            if (_wallet != null) Small(Money, _wallet.Save);
            if (_day != null) Small(Day, w => { w.Write(_day.Day); w.Write(_day.Hour); });
            if (_tasks != null) Small(Tasks, _tasks.Save);
            if (_player != null)
                Small(PlayerPlace, w => { w.Write(_player.transform.position); w.Write(_player.transform.eulerAngles.y); w.Write(_player.Pitch); });
            if (_garage != null && _garage.HasStarted)
            {
                Small(GarageProgress, _garage.Save);
                long version = _garage.Dirt.Version + 1L;
                if (!Old(GarageDirt, version))
                {
                    var raw = Bytes(_garage.Dirt.Save);
                    job.ToPack.Add((GarageDirt, version, () => raw));
                }
            }
            Small(Trash, w =>
            {
                w.Write(_trash.Count);
                for (int i = 0; i < _trash.Count; i++) { w.Write(_trashKeys[i]); WriteTrash(w, _trash[i]); }
            });
            Small(Props, w =>
            {
                var there = _props.FindAll(p => p != null);
                w.Write(there.Count);
                foreach (var p in there)
                {
                    w.Write(MakeKey(p.transform));
                    PlayerPlacer.RestingPose(p.transform, out var position, out var rotation);
                    w.Write(position);
                    w.Write(rotation);
                    w.Write(p.IsMessy);
                    w.Write(p.IsTipped);
                    w.Write(p.Upright);
                }
            });
            foreach (var wall in Find<PaintableWall>())
                for (int i = 0; i < wall.FaceCount; i++)
                {
                    string key = MakeKey(wall.transform), name = $"wall {i} {key}";
                    long version = wall.FaceVersion(i) + 1L;
                    if (version == 1L || Old(name, version)) continue;
                    int face = i;
                    var on = wall;
                    var raw = Bytes(w => { w.Write(key); on.SaveFace(face, w); });
                    job.ToPack.Add((name, version, () => raw));
                }
            Small(Bays, w =>
            {
                w.Write(_bays.Length);
                foreach (var b in _bays) { w.Write(MakeKey(b.transform)); w.Write(b.Index); }
            });
            foreach (var (key, car) in Cars())
            {
                var c = car;
                Small("car " + key, w => WriteCar(w, c));
                if (car.Changes == 0 || car.StateTexture == null) continue; // as dirty as at the start
                string name = "surface " + key;
                long version = ((long)car.GetInstanceID() << 32) ^ (uint)car.Changes;
                if (Old(name, version)) continue;
                var state = new Readback { From = car.StateTexture };
                var paint = new Readback { From = car.PaintTexture };
                job.Waiting.Add(state);
                job.Waiting.Add(paint);
                var cells = car.Cells;
                PrepareTables();
                job.ToPack.Add((name, version, () => PackSurface(cells, state.Data, paint.Data)));
            }
            return job;
        }

        // ------------------------------------------------------------------ parts

        internal static void WriteTrash(BinaryWriter w, TrashItem item)
        {
            bool held = item != null && PlayerCarry.Active != null && PlayerCarry.Active.Item == item;
            bool moved = item != null && PlayerPlacer.Moves(item.transform);
            bool there = item != null && (!item.IsBusy || held || moved); // the others are falling into the skip
            w.Write(there);
            if (!there) return;
            PlayerPlacer.RestingPose(item.transform, out var position, out var rotation);
            w.Write(position);
            w.Write(rotation);
            w.Write(held || !moved && item.IsFalling);
        }

        internal static TrashItem ReadTrash(BinaryReader r, System.Func<TrashItem> get)
        {
            if (!r.ReadBoolean()) return null;
            Vector3 position = r.ReadVector3();
            Quaternion rotation = r.ReadQuaternion();
            bool falling = r.ReadBoolean();
            var item = get();
            if (item == null) return null;
            item.transform.SetPositionAndRotation(position, rotation);
            if (falling) { item.Take(); item.Release(Vector3.zero); }
            return item;
        }

        private IEnumerable<(string key, CarSurface car)> Cars()
        {
            foreach (var c in _cars) if (c.car != null) yield return c;
            foreach (var bay in _bays)
                if (bay != null && bay.Current != null && bay.Current.TryGetComponent<CarSurface>(out var car)) yield return ("bay " + MakeKey(bay.transform), car);
        }

        private static void WriteCar(BinaryWriter w, CarSurface car)
        {
            var body = car.GetComponent<CarBodyColor>();
            w.Write(body != null);
            if (body != null)
            {
                Color c = body.CustomColor;
                w.Write(body.UseCustomColor);
                w.Write(c.r); w.Write(c.g); w.Write(c.b);
            }
            var rust = car.GetComponentsInChildren<RustRepairSpot>(true);
            w.Write(rust.Length);
            foreach (var spot in rust) spot.Save(w, car.transform);
            var dents = car.GetComponent<CarDents>();
            w.Write(dents != null);
            if (dents != null) dents.Save(w);
            var films = car.GetComponent<CarFilms>();
            w.Write(films != null);
            if (films != null) films.Save(w);
        }

        private static void ReadCar(BinaryReader r, CarSurface car)
        {
            if (r.ReadBoolean())
            {
                bool use = r.ReadBoolean();
                var c = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var body = car.GetComponent<CarBodyColor>();
                if (body == null && use) body = car.gameObject.AddComponent<CarBodyColor>();
                if (body != null) { body.Color = c; body.UseCustomColor = use; }
            }
            var rust = car.GetComponentsInChildren<RustRepairSpot>(true);
            int n = r.ReadInt32();
            if (n != rust.Length) throw new InvalidDataException("another number of rust patches");
            foreach (var spot in rust) spot.Load(r, car.transform);
            if (r.ReadBoolean())
            {
                var dents = car.GetComponent<CarDents>();
                if (dents == null) dents = car.gameObject.AddComponent<CarDents>();
                dents.Load(r);
            }
            if (r.ReadBoolean())
            {
                var films = CarFilms.For(car);
                films.Load(r);
            }
        }

        // A cell is 8 half floats; saved are dirt, bare metal and the paint (6 bytes, as square roots so dark colours keep
        // their steps). Foam and water dry by themselves.
        private static byte[] _toByte;
        private static ushort[] _toHalf;

        private static void PrepareTables()
        {
            if (_toByte != null) return;
            var to = new byte[65536];
            for (int i = 0; i < 65536; i++)
            {
                float v = Mathf.HalfToFloat((ushort)i);
                to[i] = float.IsNaN(v) ? (byte)0 : (byte)(Mathf.Sqrt(Mathf.Clamp01(v)) * 255f + 0.5f);
            }
            _toHalf = new ushort[256];
            for (int i = 0; i < 256; i++) _toHalf[i] = Mathf.FloatToHalf(i / 255f * (i / 255f));
            _toByte = to;
        }

        private static byte[] PackSurface(Vector3Int cells, ushort[] state, ushort[] paint)
        {
            int n = cells.x * cells.y * cells.z;
            if (state == null || paint == null || state.Length != n * 4 || paint.Length != n * 4) return null; // use the last one
            var raw = new byte[12 + n * 6];
            System.BitConverter.GetBytes(cells.x).CopyTo(raw, 0);
            System.BitConverter.GetBytes(cells.y).CopyTo(raw, 4);
            System.BitConverter.GetBytes(cells.z).CopyTo(raw, 8);
            for (int i = 0; i < n; i++)
            {
                raw[12 + i] = _toByte[state[i * 4]];
                raw[12 + n + i] = _toByte[state[i * 4 + 3]];
                for (int k = 0; k < 4; k++) raw[12 + n * (2 + k) + i] = _toByte[paint[i * 4 + k]];
            }
            return raw;
        }

        private static void ReadSurface(BinaryReader r, CarSurface car)
        {
            var cells = new Vector3Int(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            if (cells != car.Cells) throw new InvalidDataException("the car has changed");
            int n = cells.x * cells.y * cells.z;
            var raw = r.ReadBytes(n * 6);
            PrepareTables();
            ushort[] state = new ushort[n * 4], paint = new ushort[n * 4];
            for (int i = 0; i < n; i++)
            {
                state[i * 4] = _toHalf[raw[i]];
                state[i * 4 + 3] = _toHalf[raw[n + i]];
                for (int k = 0; k < 4; k++) paint[i * 4 + k] = _toHalf[raw[n * (2 + k) + i]];
            }
            car.Restore(state, paint);
        }

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            if (_writing is { IsCompleted: true }) Written();
            if (!IsLoading) _curtain = Mathf.MoveTowards(_curtain, 0f, Time.unscaledDeltaTime * 1.5f);
            if (Time.realtimeSinceStartup >= _nextSave && !TestDriveSession.IsDriving) Save();
        }

        // also while the town is switched off for a test drive
        private void OnQuit()
        {
            if (this != null) SaveNow();
        }

        /// <summary>Throws the saved game away and starts from the beginning.</summary>
        public void StartNewGame()
        {
            _ended = true;
            _job = null;
            try { _writing?.Wait(); } catch { }
            Delete(_path);
            Time.timeScale = 1f;
            SceneManager.LoadScene(gameObject.scene.name);
        }

        /// <summary>The one from the start of this session is kept as "….old", in case it was a mistake.</summary>
        public static void Delete(string path)
        {
            if (File.Exists(path)) { File.Copy(path, path + ".old", true); File.Delete(path); }
            if (File.Exists(path + ".before")) File.Delete(path + ".before");
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (_curtain > 0f)
            {
                GUI.depth = -100;
                var c = GUI.color;
                GUI.color = new Color(0.03f, 0.035f, 0.05f, Mathf.Clamp01(_curtain * 1.3f));
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = c;
            }
            float age = SinceSaved;
            if (age < 0f || age > 2.5f) return;
            _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerRight, fontSize = 14 };
            _style.normal.textColor = new Color(1f, 1f, 1f, 0.7f * Mathf.Clamp01((2.5f - age) / 0.8f));
            GUI.Label(new Rect(Screen.width - 220f, Screen.height - 70f, 204f, 24f), "Game saved", _style);
        }
    }
}
