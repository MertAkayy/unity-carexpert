using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>What a <see cref="TownWalker"/> is doing in a shop: go in, take something, queue, pay, go out with it.</summary>
    public sealed class ShopVisit
    {
        private enum Step { ToDoor, ToShelf, Take, Queue, Pay, ToExit }

        private readonly Shop _shop;
        private readonly TownWalker _who;
        private Step _step;
        private Transform _place, _goal;
        private GameObject _thing;
        private Bounds _size; // of the thing, around its own pivot
        private float _time;
        private bool _onCounter, _beeped;

        public Shop Shop => _shop;
        public bool IsInside => _step != Step.ToDoor;
        public bool IsDone { get; private set; }
        public bool HasPaid => _step == Step.ToExit;
        public GameObject Thing => _thing;
        public string Doing => _step.ToString();

        public ShopVisit(Shop shop, TownWalker who, bool inside)
        {
            _shop = shop;
            _who = who;
            _step = inside ? Step.ToShelf : Step.ToDoor;
            shop.Join(who);
        }

        /// <summary>The walker gave up on the way: free the place for somebody else.</summary>
        public void Cancel()
        {
            _shop.Leave(_who);
            if (_thing != null) Object.Destroy(_thing);
        }

        /// <summary>Called while the walker stands still.</summary>
        public void Tick(float dt)
        {
            switch (_step)
            {
                case Step.ToDoor:
                    _step = Step.ToShelf;
                    break;

                case Step.ToShelf:
                    if (_place == null && (_place = _shop.TakeShelf(_who)) == null) return; // all taken: wait a moment
                    if (!Arrive(_place, dt)) return;
                    _time = 0f;
                    _step = Step.Take;
                    break;

                case Step.Take:
                    _time += dt;
                    _who.Look(Mathf.Sin(_time * 1.6f) * 25f); // look over the shelf first
                    float reach = _time - 1.8f;
                    _who.Reach = reach > 0f && reach < 1f ? 1f : 0f;
                    if (reach > 0.7f && _thing == null && (_thing = _shop.NewGoods()) != null) Measure();
                    _who.Carry = _thing != null;
                    if (reach < 1.6f) return;
                    _place = null;
                    _step = Step.Queue;
                    break;

                case Step.Queue:
                    var spot = _shop.QueuePlace(_who, out bool first);
                    if (!Arrive(spot, dt) || !first) return;
                    _time = 0f;
                    _onCounter = _beeped = false;
                    _step = Step.Pay;
                    break;

                case Step.Pay:
                    _time += dt;
                    _who.FaceTo(_shop.Till.position, dt);
                    _who.Reach = _time < 1f || _time > 3.4f ? 1f : 0f;
                    _who.Carry = false;
                    _onCounter = _time > 0.7f && _time < 3.9f;
                    if (_time > 1.2f && _time - dt <= 1.2f) _shop.Cashier.Serve(_who.transform, 1.8f);
                    if (_time > 2.1f && !_beeped) { _beeped = true; _shop.Beep(); }
                    if (_time < 4.3f) return;
                    _onCounter = false;
                    _who.Reach = 0f;
                    _who.Carry = true;
                    _shop.Leave(_who);
                    _shop.Join(_who); // still in the shop, but not in the queue
                    _step = Step.ToExit;
                    break;

                case Step.ToExit:
                    if (_who.IsAt(_shop.Door, 0.6f)) { _shop.Leave(_who); IsDone = true; }
                    else _who.GoInside(_shop.Door);
                    break;
            }
        }

        private bool Arrive(Transform place, float dt)
        {
            if (!_who.IsAt(place.position, 0.45f))
            {
                _goal = place;
                _who.GoInside(place.position);
                return false;
            }
            return _who.FaceTo(place.position + place.forward * 2f, dt);
        }

        /// <summary>The place in the queue moved up: walk on instead of finishing the old way.</summary>
        public bool GoalChanged => _step == Step.Queue && _goal != null && _shop.QueuePlace(_who, out _) != _goal;

        private void Measure()
        {
            bool any = false;
            _thing.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var r in _thing.GetComponentsInChildren<Renderer>())
            {
                if (any) _size.Encapsulate(r.bounds); else _size = r.bounds;
                any = true;
            }
        }

        /// <summary>Keeps the goods in the hand, or on the counter while they are scanned.</summary>
        public void Hold(Vector3 hand, Transform body)
        {
            if (_thing == null) return;
            Vector3 wanted;
            Quaternion turn;
            if (_onCounter)
            {
                turn = _shop.Till.rotation;
                wanted = _shop.Till.position + Vector3.up * _size.extents.y;
            }
            else
            {
                turn = body.rotation;
                // in the hand; a big thing is held in front of the body
                wanted = hand + body.forward * (0.03f + _size.extents.z * 0.6f);
            }
            wanted -= turn * _size.center;
            var t = _thing.transform;
            bool jump = (t.position - wanted).sqrMagnitude > 4f;
            // it glides from the hand to the counter and back
            float k = jump ? 1f : _step == Step.Pay ? 1f - Mathf.Exp(-14f * Time.deltaTime) : 1f;
            t.SetPositionAndRotation(Vector3.Lerp(t.position, wanted, k), Quaternion.Slerp(t.rotation, turn, k));
        }

        /// <summary>At home, or in a pocket.</summary>
        public void PutAway()
        {
            if (_thing != null) Object.Destroy(_thing);
            _thing = null;
        }
    }
}
