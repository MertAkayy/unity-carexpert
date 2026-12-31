using System.Collections.Generic;
using CarExpert.Cleanup;
using CarExpert.Driving;
using CarExpert.Player;
using CarExpert.Repair;
using CarExpert.Town;
using UnityEngine;

namespace CarExpert.Hud
{
    /// <summary>
    /// A few small tasks for every day, new ones each morning at 6:00. They wait until the abandoned garage is clean.
    /// Only things the scene has are asked for.
    /// </summary>
    public class DayTasks : MonoBehaviour, ITaskList
    {
        [Range(1, 4)] [SerializeField] private int perDay = 3;

        private class Task
        {
            public string Text;
            public Shop Shop;       // go in there
            public bool Rust, Drive;
            public bool Done;
        }

        /// <summary>A task of the day is done.</summary>
        public static event System.Action<string> TaskDone;

        private readonly List<Task> _today = new();
        private RustRepairSpot[] _rust;
        private Shop[] _shops;
        private AbandonedGarage _garage;
        private Transform _player;
        private int _morning = -1, _repaired;
        private bool _drove;
        private float _next;

        public string TaskTitle => "Today";
        public int TaskOrder => 10;

        private void OnEnable()
        {
            TaskBoard.Add(this);
            // the town is switched off during a test drive, and comes back while it still counts as driving
            if (TestDriveSession.IsDriving) _drove = true;
        }

        private void OnDisable() => TaskBoard.Remove(this);

        private void Start()
        {
            _rust = FindObjectsByType<RustRepairSpot>(FindObjectsSortMode.InstanceID);
            _shops = FindObjectsByType<Shop>(FindObjectsSortMode.InstanceID);
            _garage = FindFirstObjectByType<AbandonedGarage>();
            var player = FindFirstObjectByType<FirstPersonController>();
            if (player != null) _player = player.transform;
        }

        private bool IsWaiting => _garage != null && _garage.isActiveAndEnabled && _garage.HasStarted && !_garage.IsDone;

        private int Repaired()
        {
            int n = 0;
            foreach (var r in _rust) if (r != null && r.CurrentStage == RustRepairSpot.Stage.Repaired) n++;
            return n;
        }

        private void Update()
        {
            if (Time.time < _next || _rust == null) return;
            _next = Time.time + 0.25f;
            if (IsWaiting) { _drove = false; return; }
            var day = DayCycle.Current;
            int morning = day == null ? 1 : day.Hour >= DayCycle.Sunrise ? day.Day : day.Day - 1;
            if (morning != _morning) { _morning = morning; NewDay(); }

            foreach (var t in _today)
            {
                if (t.Done) continue;
                if (t.Shop != null && _player != null && t.Shop.Area.Contains(_player.position + Vector3.up * 0.5f)) Finish(t);
                if (t.Rust && Repaired() > _repaired) Finish(t);
                if (t.Drive && _drove) Finish(t);
            }
            _drove = false;
        }

        private static void Finish(Task t)
        {
            t.Done = true;
            TaskDone?.Invoke(t.Text);
        }

        internal void Save(System.IO.BinaryWriter w)
        {
            w.Write(_morning);
            w.Write(_repaired);
            w.Write(_today.Count);
            foreach (var t in _today)
            {
                w.Write(t.Text);
                w.Write(t.Shop != null ? t.Shop.name : "");
                w.Write(t.Rust);
                w.Write(t.Drive);
                w.Write(t.Done);
            }
        }

        internal void Load(System.IO.BinaryReader r)
        {
            _today.Clear();
            _morning = r.ReadInt32();
            _repaired = r.ReadInt32();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                string text = r.ReadString(), shop = r.ReadString();
                _today.Add(new Task { Text = text, Shop = shop == "" ? null : System.Array.Find(_shops, s => s.name == shop), Rust = r.ReadBoolean(), Drive = r.ReadBoolean(), Done = r.ReadBoolean() });
            }
        }

        private void NewDay()
        {
            _today.Clear();
            _repaired = Repaired();
            var all = new List<Task>();
            if (_repaired < _rust.Length) all.Add(new Task { Text = "Repair a rust spot", Rust = true });
            foreach (var s in _shops) all.Add(new Task { Text = "Go to " + s.name, Shop = s });
            if (TestDriveSession.CanEnter) all.Add(new Task { Text = "Take a car for a test drive", Drive = true });
            for (int i = 0; i < Mathf.Min(perDay, all.Count); i++) _today.Add(all[(Mathf.Max(0, _morning - 1) + i) % all.Count]);
        }

        public void GetTasks(List<TaskLine> lines)
        {
            if (IsWaiting) return;
            foreach (var t in _today) lines.Add(new TaskLine(t.Text, t.Done));
        }
    }
}
