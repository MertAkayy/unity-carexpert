using System.Collections.Generic;
using CarExpert.Economy;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// A shop people of the town really use: they come in, take something from a shelf, queue, pay at the till and leave with it.
    /// The places are child objects; the floor people can walk on is in the shop's own <see cref="WalkMap"/>
    /// (Tools > CarExpert > Town > Scan Shops).
    /// </summary>
    public class Shop : MonoBehaviour
    {
        [Header("Places")]
        [Tooltip("On the sidewalk in front of the door.")]
        [SerializeField] private Transform door;
        [Tooltip("Where the cashier stands. The blue arrow points at the customer.")]
        [SerializeField] private Transform cashierPlace;
        [Tooltip("On the counter: the goods are put here.")]
        [SerializeField] private Transform till;
        [Tooltip("The first one is at the counter, the others wait behind it.")]
        [SerializeField] private Transform[] queue = new Transform[0];
        [Tooltip("Where people stand to take something. The blue arrow points at the shelf.")]
        [SerializeField] private Transform[] shelves = new Transform[0];

        [Header("What is in it")]
        [SerializeField] private GameObject cashier;
        [SerializeField] private GameObject[] goods = new GameObject[0];
        [Tooltip("Supplies the player can buy here (with money in the scene, see Wallet). Empty = everything.")]
        [SerializeField] private Supply[] sells = new Supply[0];
        [Tooltip("The part of the scene that is scanned for floor: the shop and the way to its door.")]
        [SerializeField] private Bounds area = new(Vector3.zero, new Vector3(10f, 4f, 10f));

        private readonly List<TownWalker> _visitors = new(), _line = new();
        private readonly Dictionary<Transform, TownWalker> _taken = new();
        private ShopCashier _cashier;
        private AudioSource _sound;
        private static AudioClip _beep;

        public WalkMap Floor { get; private set; }
        public Vector3 Door => door.position;
        public Transform Till => till;
        public ShopCashier Cashier => _cashier;
        public Bounds Area { get => area; set => area = value; }
        public bool IsOpen { get; private set; }
        /// <summary>Never more customers than there are places to queue.</summary>
        public bool HasRoom => IsOpen && _visitors.Count < queue.Length;
        public int VisitorCount => _visitors.Count;
        public int Served { get; private set; }
        public Supply[] Sells { get => sells; set => sells = value; }

        public void Setup(Transform doorPlace, Transform cashierAt, Transform tillAt, Transform[] queueAt, Transform[] shelvesAt, GameObject cashierPrefab, GameObject[] goodsPrefabs)
        {
            door = doorPlace; cashierPlace = cashierAt; till = tillAt; queue = queueAt; shelves = shelvesAt; cashier = cashierPrefab; goods = goodsPrefabs;
        }

        public void Open(TownLife town)
        {
            Floor = GetComponent<WalkMap>();
            if (Floor != null) Floor.Prepare(0);
            if (Floor == null || !Floor.IsReady || door == null || till == null || cashierPlace == null || cashier == null || queue.Length == 0 || shelves.Length == 0 || goods.Length == 0)
            {
                Debug.LogWarning($"[CarExpert] {name} stays closed: a place, the cashier or the goods are missing, or run Tools > CarExpert > Town > Scan Shops.", this);
                return;
            }
            var person = Instantiate(cashier, cashierPlace.position, cashierPlace.rotation, transform);
            person.name = "Cashier";
            _cashier = person.AddComponent<ShopCashier>();
            _cashier.Begin(town);
            if (Wallet.Current != null)
                person.AddComponent<ShopCounter>().Setup(this, sells.Length > 0 ? sells : (Supply[])System.Enum.GetValues(typeof(Supply)));
            _sound = till.gameObject.AddComponent<AudioSource>();
            _sound.spatialBlend = 1f; _sound.minDistance = 1.5f; _sound.maxDistance = 15f; _sound.volume = 0.35f; _sound.playOnAwake = false;
            IsOpen = true;
        }

        // ------------------------------------------------------------------ customers

        /// <summary>For people who are in the shop already when the game starts.</summary>
        public Vector3 StartPlace() => shelves[VisitorCount % shelves.Length].position;

        public void Join(TownWalker who) => _visitors.Add(who);

        public void Leave(TownWalker who)
        {
            _visitors.Remove(who);
            _line.Remove(who);
            Release(who);
        }

        /// <summary>A free shelf, kept for this customer until it goes to the queue.</summary>
        public Transform TakeShelf(TownWalker who)
        {
            Release(who);
            int first = Random.Range(0, shelves.Length);
            for (int i = 0; i < shelves.Length; i++)
            {
                var s = shelves[(first + i) % shelves.Length];
                if (s == null || _taken.ContainsKey(s)) continue;
                _taken[s] = who;
                return s;
            }
            return null;
        }

        private void Release(TownWalker who)
        {
            foreach (var pair in _taken)
                if (pair.Value == who) { _taken.Remove(pair.Key); return; }
        }

        /// <summary>The place in the queue that is this customer's now. It moves up when somebody in front has paid.</summary>
        public Transform QueuePlace(TownWalker who, out bool first)
        {
            Release(who);
            int i = _line.IndexOf(who);
            if (i < 0) { i = _line.Count; _line.Add(who); }
            first = i == 0;
            return queue[Mathf.Min(i, queue.Length - 1)];
        }

        public GameObject NewGoods()
        {
            var prefab = goods[Random.Range(0, goods.Length)];
            if (prefab == null) return null;
            var thing = Instantiate(prefab, transform);
            thing.name = prefab.name;
            foreach (var c in thing.GetComponentsInChildren<Collider>()) c.enabled = false;
            foreach (var b in thing.GetComponentsInChildren<Rigidbody>()) b.isKinematic = true;
            return thing;
        }

        public void Beep(bool customer = true)
        {
            if (customer) Served++;
            if (_beep == null)
            {
                const int rate = 22050;
                var wave = new float[rate / 8];
                for (int i = 0; i < wave.Length; i++)
                    wave[i] = Mathf.Sin(i * 2f * Mathf.PI * 1750f / rate) * Mathf.Min(1f, Mathf.Min(i, wave.Length - i) / 120f) * 0.6f;
                _beep = AudioClip.Create("Till beep", wave.Length, 1, rate, false);
                _beep.SetData(wave, 0);
            }
            _sound.PlayOneShot(_beep);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 1f, 1f, 0.3f);
            Gizmos.DrawWireCube(area.center, area.size);
            Mark(door, Color.white);
            Mark(cashierPlace, Color.red);
            foreach (var q in queue) Mark(q, Color.cyan);
            foreach (var s in shelves) Mark(s, Color.yellow);
            if (till != null) { Gizmos.color = Color.green; Gizmos.DrawWireSphere(till.position, 0.12f); }
        }

        private static void Mark(Transform t, Color colour)
        {
            if (t == null) return;
            Gizmos.color = colour;
            Gizmos.DrawWireSphere(t.position + Vector3.up * 0.25f, 0.25f);
            Gizmos.DrawRay(t.position + Vector3.up * 0.25f, t.forward * 0.6f);
        }
    }
}
