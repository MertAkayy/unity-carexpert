using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// Somebody at the wheel of a <see cref="TownVehicle"/>: sits behind the steering wheel of the model, keeps both hands on
    /// it while it turns, looks where the car goes, and at the player when close. Only the upper body is really there;
    /// the lower legs would stick through the floor of low cars.
    /// </summary>
    public class TownDriver : MonoBehaviour
    {
        private const float InCarLight = 1.9f;

        private TownVehicle _car;
        private TownLife _town;
        private Transform _hips, _spine, _head;
        private readonly Transform[] _upper = new Transform[2], _lower = new Transform[2], _hand = new Transform[2];
        private Quaternion _headRest, _spineRest;   // relative to the vehicle
        private Quaternion _wheelRest;
        private Transform _wheel;
        private Vector3 _wheelCentre, _wheelAxis;   // in the vehicle
        private float _wheelRadius, _look, _turn, _phase;
        private Renderer[] _renderers;

        /// <summary>Finds the steering wheel of a vehicle model and puts a person behind it. The vehicle must stand unturned.</summary>
        public static TownDriver Seat(TownLife town, TownVehicle car, GameObject person, float roof)
        {
            Transform wheel = null;
            foreach (var t in car.GetComponentsInChildren<Transform>()) if (IsSteeringWheel(t)) { wheel = t; break; }
            if (wheel == null || person == null) return null;
            var driver = Instantiate(person, car.transform).AddComponent<TownDriver>();
            driver.name = "Driver";
            if (driver.Begin(town, car, wheel, roof)) return driver;
            Destroy(driver.gameObject);
            return null;
        }

        public static bool IsSteeringWheel(Transform t) =>
            (t.name.Contains("SteeringW") || t.name.Contains("Steering_Wheel")) && t.GetComponentInChildren<MeshFilter>() != null;

        private bool Begin(TownLife town, TownVehicle car, Transform wheel, float roof)
        {
            _town = town; _car = car; _wheel = wheel;
            var animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return false;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            _renderers = GetComponentsInChildren<Renderer>();
            _phase = Random.value * 50f;

            // the steering wheel: a flat ring, its thinnest side is the axis
            var body = car.transform;
            var filter = wheel.GetComponentInChildren<MeshFilter>();
            var ring = filter.sharedMesh.bounds;
            Vector3 size = Vector3.Scale(ring.size, Abs(filter.transform.lossyScale));
            int thin = size.x < size.y ? (size.x < size.z ? 0 : 2) : (size.y < size.z ? 1 : 2);
            Vector3 axis = Vector3.zero;
            axis[thin] = 1f;
            axis = body.InverseTransformDirection(filter.transform.TransformDirection(axis));
            _wheelAxis = axis.z > 0f ? -axis : axis; // towards the driver
            _wheelCentre = body.InverseTransformPoint(filter.transform.TransformPoint(ring.center));
            size[thin] = 0f;
            _wheelRadius = Mathf.Clamp(Mathf.Max(size.x, size.y, size.z) * 0.5f, 0.12f, 0.35f) * 0.92f;
            _wheelRest = Quaternion.Inverse(body.rotation) * wheel.rotation;

            // sit down
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            _head = animator.GetBoneTransform(HumanBodyBones.Head);
            for (int i = 0; i < 2; i++)
            {
                _upper[i] = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                _lower[i] = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                _hand[i] = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                if (_upper[i] == null || _lower[i] == null || _hand[i] == null) return false;
            }
            if (_hips == null || _spine == null || _head == null) return false;
            float top = 0f;
            foreach (var r in _renderers) if (r.enabled) top = Mathf.Max(top, r.bounds.max.y - _hips.position.y);
            animator.enabled = false;

            // not through the roof: lower in the seat, and a little smaller if that isn't enough
            float seat = _wheelCentre.y - (roof > 9f ? 0.36f : 0.27f); // in an open car the head stays behind the windscreen
            float fits = roof - 0.06f - top * 0.97f;
            float scale = 1f;
            if (fits < seat)
            {
                float lowest = seat - 0.14f;
                if (fits < lowest) scale = Mathf.Clamp((roof - 0.06f - lowest) / (top * 0.97f), 0.78f, 1f);
                seat = Mathf.Max(fits, lowest);
            }
            transform.localScale *= scale;
            Vector3 place = new(_wheelCentre.x, seat, _wheelCentre.z - 0.5f * Mathf.Lerp(1f, scale, 0.5f));
            transform.position += body.TransformPoint(place) - _hips.position;

            for (int i = 0; i < 2; i++)
            {
                var thigh = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                var shin = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                if (thigh == null || shin == null) continue;
                Aim(thigh, shin, body.TransformDirection(new Vector3(i == 0 ? -0.12f : 0.12f, 0.02f, 1f)));
                shin.localScale = Vector3.one * 0.001f;
            }
            _spine.rotation = Quaternion.AngleAxis(-6f, body.right) * _spine.rotation; // leans back a little
            _spineRest = Quaternion.Inverse(body.rotation) * _spine.rotation;
            _headRest = Quaternion.Inverse(body.rotation) * Quaternion.AngleAxis(6f, body.right) * _head.rotation;
            Steer(0f);
            if (roof < 9f) Brighten(_renderers);
            return true;
        }

        /// <summary>It is dark under a roof: without this you only see a shadow through the window.</summary>
        internal static void Brighten(Renderer[] renderers)
        {
            var light = new MaterialPropertyBlock();
            foreach (var r in renderers)
            {
                if (r.sharedMaterial == null) continue;
                foreach (var id in new[] { "_BaseColor", "_Color" })
                    if (r.sharedMaterial.HasProperty(id)) light.SetColor(id, r.sharedMaterial.GetColor(id) * InCarLight);
                r.SetPropertyBlock(light);
            }
        }

        private static Vector3 Abs(Vector3 v) => new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        internal static void Aim(Transform bone, Transform child, Vector3 to) =>
            bone.rotation = Quaternion.FromToRotation(child.position - bone.position, to) * bone.rotation;

        private void LateUpdate()
        {
            if (_car == null) return;
            bool seen = false;
            foreach (var r in _renderers) if (r != null && r.isVisible) { seen = true; break; }
            if (!seen) return;
            float dt = Time.deltaTime;
            var body = _car.transform;
            _turn = Mathf.Lerp(_turn, _car.Steering * 3.2f, 1f - Mathf.Exp(-8f * dt));

            Vector3 d = body.InverseTransformPoint(_town.PlayerPosition) - body.InverseTransformPoint(_head.position);
            float angle = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            d.y = 0f;
            float wanted = d.magnitude < 9f && Mathf.Abs(angle) < 95f ? Mathf.Clamp(angle, -70f, 70f)
                : Mathf.Clamp(_car.Steering * 1.3f, -45f, 45f) + Mathf.PerlinNoise(Time.time * 0.3f, _phase) * 24f - 12f;
            _look = Mathf.Lerp(_look, wanted, 1f - Mathf.Exp(-4f * dt));
            Steer(_turn);
        }

        /// <summary>Turns the steering wheel; the hands go with it as far as arms can.</summary>
        private void Steer(float degrees)
        {
            var body = _car.transform;
            _wheel.rotation = body.rotation * Quaternion.AngleAxis(-degrees, _wheelAxis) * _wheelRest;
            _spine.rotation = body.rotation * Quaternion.AngleAxis(_look * 0.15f, Vector3.up) * _spineRest;
            _head.rotation = body.rotation * Quaternion.AngleAxis(_look, Vector3.up) * _headRest;

            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, _wheelAxis).normalized;
            for (int i = 0; i < 2; i++)
            {
                float at = (i == 0 ? -68f : 68f) + Mathf.Clamp(degrees, -50f, 50f); // a quarter to three
                Vector3 rim = _wheelCentre + Quaternion.AngleAxis(-at, _wheelAxis) * up * _wheelRadius + _wheelAxis * 0.03f;
                Reach(_upper[i], _lower[i], _hand[i], body.TransformPoint(rim), body.TransformDirection(new Vector3(i == 0 ? -0.55f : 0.55f, -1f, -0.2f)));
            }
        }

        /// <summary>Two bones and a target: the elbow bends to where <paramref name="elbow"/> points.</summary>
        internal static void Reach(Transform upper, Transform lower, Transform hand, Vector3 target, Vector3 elbow)
        {
            float a = (lower.position - upper.position).magnitude, b = (hand.position - lower.position).magnitude;
            Vector3 to = target - upper.position;
            // the wrist is a little before the rim, so the fingers are on it
            to -= to.normalized * 0.07f;
            float reach = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + 0.01f, (a + b) * 0.995f);
            Vector3 dir = to.normalized, side = Vector3.ProjectOnPlane(elbow, dir).normalized;
            float cos = Mathf.Clamp((a * a + reach * reach - b * b) / (2f * a * reach), -1f, 1f);
            Aim(upper, lower, dir * cos + side * Mathf.Sqrt(1f - cos * cos));
            Aim(lower, hand, upper.position + dir * reach - lower.position);
        }
    }
}
