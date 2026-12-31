using System.Collections.Generic;
using CarExpert.Placement;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// Turns the lights on when it gets dark (<see cref="DayCycle"/>): the street lamps, the vehicles of the town and a lamp
    /// in the garage. It finds them by itself. Far away lamps still glow, but don't light the street.
    /// </summary>
    public class TownLights : MonoBehaviour
    {
        [SerializeField] private Color lampColor = new(1f, 0.8f, 0.52f);
        [SerializeField] private Color carColor = new(1f, 0.95f, 0.84f);
        [Range(0f, 3f)] [SerializeField] private float lampStrength = 1f;
        [Range(0f, 3f)] [SerializeField] private float carStrength = 1f;
        [Range(0f, 3f)] [SerializeField] private float garageStrength = 1f;
        [Tooltip("Lamps farther away than this don't light the street.")]
        [SerializeField] private float distance = 75f;

        private class Lamp
        {
            public Light Light;
            public float Power, OnAt, Level;
            public bool Always;            // not switched off far away
        }

        private readonly List<Lamp> _lamps = new();
        private readonly Dictionary<Material, Material> _copies = new();
        private readonly List<Material> _shared = new();
        private bool _ready;
        private Camera _camera;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor"), EmissionMap = Shader.PropertyToID("_EmissionMap");

        public int Count => _lamps.Count;
        public int Shining { get; private set; }

        private void OnDestroy()
        {
            foreach (var m in _copies.Values) if (m != null) Destroy(m);
        }

        // not in Start: the town makes its vehicles there
        private void Find()
        {
            _ready = true;
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.InstanceID))
            {
                bool high = r.name.Contains("Streetlamp_01"), low = r.name.Contains("Streetlamp_02");
                if (!high && !low && !r.name.Contains("SecurityLight") && !r.name.Contains("Outdoor_Light")) continue;
                Glow(r);
                if (!high && !low) continue;
                var b = r.localBounds;
                var at = high ? new Vector3(b.center.x, b.max.y * 0.9f, b.max.z - 0.22f) : new Vector3(b.center.x, b.max.y * 0.84f, b.center.z);
                var l = Make(high ? LightType.Spot : LightType.Point, r.transform, r.transform.TransformPoint(at), lampColor, high ? 12f : 9f);
                l.transform.rotation = Quaternion.LookRotation(Vector3.down);
                l.spotAngle = 140f;
                l.innerSpotAngle = 60f;
                Add(l, (high ? 16f : 4.5f) * lampStrength);
            }

            foreach (var car in FindObjectsByType<TownVehicle>(FindObjectsSortMode.InstanceID))
            {
                foreach (var r in car.GetComponentsInChildren<MeshRenderer>()) Glow(r);
                Vector3 nose = car.Centre + car.transform.forward * (car.HalfLength + 0.05f) + Vector3.up * 0.75f;
                var l = Make(LightType.Spot, car.transform, nose, carColor, 18f);
                l.transform.rotation = car.transform.rotation * Quaternion.Euler(9f, 0f, 0f);
                l.spotAngle = 80f;
                l.innerSpotAngle = 35f;
                Add(l, 14f * carStrength);
            }

            foreach (var area in GarageArea.All)
            {
                // under the ceiling, or where it would be
                Vector3 c = area.transform.position;
                Vector3 from = c - Vector3.up * (area.Size.y * 0.5f - 1.2f);
                float up = Physics.Raycast(from, Vector3.up, out var hit, 8f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y - 0.45f : from.y + 1.6f;
                bool wide = area.Size.x > area.Size.z;
                for (int side = -1; side <= 1; side += 2)
                {
                    var p = new Vector3(c.x, up, c.z) + (wide ? Vector3.right * area.Size.x : Vector3.forward * area.Size.z) * (side * 0.22f);
                    Add(Make(LightType.Point, transform, p, new Color(1f, 0.93f, 0.82f), 11f), 5f * garageStrength, true);
                }
            }
        }

        private static Light Make(LightType type, Transform parent, Vector3 at, Color color, float range)
        {
            var l = new GameObject("Light").AddComponent<Light>();
            l.transform.SetParent(parent, true);
            l.transform.position = at;
            l.type = type;
            l.color = color;
            l.range = range;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        private void Add(Light light, float power, bool always = false) =>
            _lamps.Add(new Lamp { Light = light, Power = power, Always = always, OnAt = Random.Range(0.35f, 0.6f) });

        /// <summary>The bulb is a spot of the texture that can glow, but the pack leaves that off. Works on a copy of the material.</summary>
        private void Glow(Renderer r)
        {
            r.GetSharedMaterials(_shared);
            bool changed = false;
            for (int i = 0; i < _shared.Count; i++)
            {
                var m = _shared[i];
                if (m == null || !m.HasProperty(EmissionMap) || m.GetTexture(EmissionMap) == null || m.IsKeywordEnabled("_EMISSION")) continue;
                if (!_copies.TryGetValue(m, out var copy))
                {
                    copy = new Material(m) { name = m.name + " (night)" };
                    // without the fine grain: this kind of the shader is in use anyway, so a build has it
                    copy.DisableKeyword("_DETAIL_MULX2");
                    copy.EnableKeyword("_EMISSION");
                    copy.SetColor(Emission, Color.black);
                    _copies[m] = copy;
                }
                _shared[i] = copy;
                changed = true;
            }
            if (changed) r.SetSharedMaterials(_shared);
        }

        private void LateUpdate()
        {
            var day = DayCycle.Current;
            if (day == null) return;
            if (!_ready) Find();
            if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
            Vector3 eye = _camera != null ? _camera.transform.position : Vector3.zero;

            float bulbs = Mathf.Clamp01((day.Darkness - 0.4f) * 8f);
            foreach (var m in _copies.Values) m.SetColor(Emission, lampColor * (bulbs * 3f));

            Shining = 0;
            foreach (var lamp in _lamps)
            {
                if (lamp.Light == null) continue;
                lamp.Level = Mathf.MoveTowards(lamp.Level, day.Darkness > lamp.OnAt ? 1f : 0f, Time.deltaTime * 2.5f);
                float near = lamp.Always ? 1f : Mathf.Clamp01((distance - Vector3.Distance(eye, lamp.Light.transform.position)) / 15f);
                float power = lamp.Level * near;
                lamp.Light.enabled = power > 0.01f;
                lamp.Light.intensity = lamp.Power * power;
                if (lamp.Light.enabled) Shining++;
            }
        }
    }
}
