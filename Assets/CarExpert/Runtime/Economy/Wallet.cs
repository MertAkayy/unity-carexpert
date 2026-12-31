using System.Collections.Generic;
using System.IO;
using CarExpert.Cleanup;
using CarExpert.Dents;
using CarExpert.Hud;
using CarExpert.Repair;
using CarExpert.Town;
using UnityEngine;

namespace CarExpert.Economy
{
    /// <summary>
    /// The player's money and supplies. Work pays: cleaning up the garage, repairing rust, pulling dents, the tasks of the
    /// day. The money goes into supplies for the tools, sold by the cashiers in town (<see cref="ShopCounter"/>).
    /// Tools > CarExpert > Town > Add Money and Saving puts it in a scene; without it everything is free.
    /// </summary>
    [DefaultExecutionOrder(-900)]
    public class Wallet : MonoBehaviour
    {
        [Header("Start")]
        [Min(0)] [SerializeField] private int startMoney = 50;
        [Tooltip("Packs of every supply at the start.")]
        [Min(0f)] [SerializeField] private float startPacks = 1f;
        [Tooltip("For trying things out: the tools never run out.")]
        [SerializeField] private bool freeSupplies;

        [Header("What work pays")]
        [Min(0)] [SerializeField] private int propInPlace = 2;
        [Min(0)] [SerializeField] private int trashInSkip = 3;
        [Min(0)] [SerializeField] private int cleanFloor = 40;
        [Min(0)] [SerializeField] private int cleanWalls = 60;
        [Tooltip("When the whole garage is done.")]
        [Min(0)] [SerializeField] private int garageDone = 100;
        [Min(0)] [SerializeField] private int rustRepaired = 60;
        [Min(0)] [SerializeField] private int dentPulled = 20;
        [Min(0)] [SerializeField] private int dayTask = 15;

        /// <summary>A change of the money, for the widget.</summary>
        public struct Entry { public int Amount; public string What; public float Time; }

        private readonly List<Entry> _recent = new();
        private float[] _packs;

        public static Wallet Current { get; private set; }
        public int Money { get; private set; }
        public bool FreeSupplies { get => freeSupplies; set => freeSupplies = value; }
        /// <summary>The last few changes, the newest at the end.</summary>
        public IReadOnlyList<Entry> Recent => _recent;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Current = null;

        private void Awake()
        {
            Money = startMoney;
            _packs = new float[Supplies.Count];
            for (int i = 0; i < _packs.Length; i++) _packs[i] = startPacks;
        }

        private void OnEnable()
        {
            Current = this;
            AbandonedGarage.Progress += OnGarage;
            RustRepairSpot.FirstRepaired += OnRust;
            CarDents.Pulled += OnDent;
            DayTasks.TaskDone += OnTask;
        }

        private void OnDisable()
        {
            if (Current == this) Current = null;
            AbandonedGarage.Progress -= OnGarage;
            RustRepairSpot.FirstRepaired -= OnRust;
            CarDents.Pulled -= OnDent;
            DayTasks.TaskDone -= OnTask;
        }

        private void OnGarage(AbandonedGarage.Step step, int count)
        {
            switch (step)
            {
                case AbandonedGarage.Step.Prop: Earn(propInPlace * count, "Put in place"); break;
                case AbandonedGarage.Step.Trash: Earn(trashInSkip * count, "Trash"); break;
                case AbandonedGarage.Step.Floor: Earn(cleanFloor, "Clean floor"); break;
                case AbandonedGarage.Step.Walls: Earn(cleanWalls, "Clean walls"); break;
                case AbandonedGarage.Step.All: Earn(garageDone, "Garage ready"); break;
            }
        }

        private void OnRust(RustRepairSpot spot) => Earn(rustRepaired, "Rust repaired");
        private void OnDent(CarDents car) => Earn(dentPulled, "Dent pulled");
        private void OnTask(string task) => Earn(dayTask, "Task done");

        public void Earn(int amount, string what)
        {
            if (amount <= 0) return;
            Money += amount;
            Note(amount, what);
        }

        /// <summary>False (and nothing happens) if there isn't enough money.</summary>
        public bool Spend(int amount, string what)
        {
            if (amount < 0 || amount > Money) return false;
            Money -= amount;
            if (amount > 0) Note(-amount, what);
            return true;
        }

        public bool Buy(Supply s)
        {
            if (!Spend(Supplies.Of(s).Price, Supplies.Of(s).Name)) return false;
            AddPacks(s, 1f);
            return true;
        }

        public float Packs(Supply s) => _packs[(int)s];

        public void AddPacks(Supply s, float packs)
        {
            float left = _packs[(int)s] + packs;
            _packs[(int)s] = left < 0.001f ? 0f : left; // no crumbs
        }

        private void Note(int amount, string what)
        {
            float now = Time.unscaledTime;
            // the same thing again shortly after: one line that counts up
            if (_recent.Count > 0 && _recent[^1].What == what && now - _recent[^1].Time < 2.5f)
            {
                amount += _recent[^1].Amount;
                _recent.RemoveAt(_recent.Count - 1);
            }
            _recent.Add(new Entry { Amount = amount, What = what, Time = now });
            if (_recent.Count > 4) _recent.RemoveAt(0);
        }

        // ------------------------------------------------------------------ saved game

        internal void Save(BinaryWriter w)
        {
            w.Write(Money);
            w.Write(_packs.Length);
            foreach (float p in _packs) w.Write(p);
        }

        internal void Load(BinaryReader r)
        {
            Money = r.ReadInt32();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                float p = r.ReadSingle();
                if (i < _packs.Length) _packs[i] = p;
            }
            _recent.Clear();
        }
    }
}
