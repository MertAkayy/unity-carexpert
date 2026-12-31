using System.Collections.Generic;
using CarExpert.Cleanup;
using CarExpert.Core;
using CarExpert.Player;
using CarExpert.Tools;
using CarExpert.Washing;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Placement
{
    /// <summary>
    /// Moves a <see cref="PlaceableItem"/>: the item follows the player's aim over the floor or a surface, tinted green
    /// if it fits there and red if not. It never jumps to another place by itself. It fits when it touches nothing
    /// and stays inside the <see cref="GarageArea"/>. Things standing on it (a PC on a desk) move
    /// with it. E / left click puts it down (only if it fits), mouse wheel turns it, R turns it 90°, right click
    /// puts it back where it was. Added to the player automatically.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerPlacer : MonoBehaviour
    {
        [Tooltip("How far away (m) an item can be put.")]
        [SerializeField] private float reach = 4.5f;
        [Tooltip("Degrees per mouse wheel step.")]
        [SerializeField] private float rotateStep = 15f;
        [SerializeField] private Color fitColor = new(0.25f, 1f, 0.35f, 0.5f);
        [SerializeField] private Color blockedColor = new(1f, 0.2f, 0.15f, 0.6f);

        /// <summary>Surfaces flatter than this (normal.y) can hold an item.</summary>
        private const float FlatSurface = 0.7f;
        /// <summary>The fit test box is this much smaller on each side, and lifted this much off the surface it rests on.</summary>
        private const float Skin = 0.02f;
        private const float FollowSpeed = 22f; // per second: how fast it glides after the aim

        /// <summary>The player who is moving something right now (null if nobody).</summary>
        public static PlayerPlacer Active { get; private set; }

        /// <summary>A moved prop, or something standing on it (another prop, a trash bag or box).</summary>
        private sealed class Moved
        {
            public Transform T;
            public PlaceableItem Item;
            public TrashItem Trash;
            public Renderer[] Renderers;
            public Bounds LocalBounds;
            public Vector3 StartPos;
            public Quaternion StartRot;
            public MaterialPropertyBlock Block;
            /// <summary>See-through copies of the item's meshes that show the fit colour over every part of it.</summary>
            public readonly List<MeshRenderer> Ghosts = new();
        }

        private readonly List<Moved> _moved = new(); // [0] = the item, then things standing on it
        private readonly RaycastHit[] _hits = new RaycastHit[32];
        private readonly Collider[] _overlaps = new Collider[32];
        private readonly List<Vector3> _corners = new();
        private static Material _ghostMaterial;
        private static readonly int ColorId = Shader.PropertyToID("_GhostColor");

        private Camera _camera;
        private PlayerToolbelt _belt;
        private Collider _playerCollider;
        private float _yaw;
        private int _beginFrame;
        private bool _fits;
        private string _reason = "";
        private float _flashUntil;
        private Vector3 _pos, _shownPos; // where it would be put, and where it is seen on its way there
        private Quaternion _rot, _shownRot;
        private float _footprint; // m² of floor the item covers
        private GUIStyle _style;

        public PlaceableItem Item => _moved.Count > 0 ? _moved[0].Item : null;

        public static PlayerPlacer For(PlayerInteractor player) =>
            player.TryGetComponent<PlayerPlacer>(out var p) ? p : player.gameObject.AddComponent<PlayerPlacer>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Active = null;

        private void Awake()
        {
            _camera = GetComponentInChildren<Camera>();
            if (_camera == null) _camera = Camera.main;
            _belt = GetComponentInChildren<PlayerToolbelt>();
            _playerCollider = GetComponent<CharacterController>();
        }

        private void OnDisable() => Cancel();

        // ------------------------------------------------------------------ start / end

        public void Begin(PlaceableItem item)
        {
            if (Item != null || item == null || item.IsMoving || _camera == null) return;
            if (!EnsureMaterial()) return;
            if (_belt != null) _belt.Equip(-1);
            GarageArea.CoverPlacedItems();

            _moved.Clear();
            Add(item.transform, item, null);
            // (nothing stands on something that fell over)
            if (!item.IsTipped)
                for (int i = 0; i < _moved.Count; i++) AddPassengers(_moved[i]);
            if (_moved.Count > 1)
                Debug.Log($"[CarExpert] Moving {item.DisplayName} with what stands on it: " +
                          string.Join(", ", _moved.GetRange(1, _moved.Count - 1).ConvertAll(m => m.T.name)), item);
            foreach (var m in _moved)
            {
                if (m.Item != null) m.Item.SetMoving(true);
                else m.Trash.Take();
                m.Block = new MaterialPropertyBlock();
                AddGhosts(m);
            }

            _yaw = Straighten(item.IsTipped ? item.Upright : item.transform.rotation, GarageArea.YawAt(item.transform.position));
            _pos = _shownPos = item.transform.position;
            _rot = _shownRot = item.transform.rotation;
            _beginFrame = Time.frameCount;
            Active = this;
        }

        /// <summary>
        /// The smallest turn that puts something straight along the garage's walls. However crooked it stood, it starts
        /// straight and the turning steps count from there, so it can always be put along a wall.
        /// </summary>
        private static float Straighten(Quaternion rotation, float garageYaw)
        {
            // which way it faces: the one of its own axes that lies flattest (models can be imported lying down)
            Vector3 flattest = Vector3.forward;
            float least = float.MaxValue;
            foreach (var axis in new[] { Vector3.forward, Vector3.right, Vector3.up })
            {
                var a = rotation * axis;
                if (Mathf.Abs(a.y) >= least - 0.001f) continue;
                least = Mathf.Abs(a.y);
                flattest = a;
            }
            float facing = Mathf.Atan2(flattest.x, flattest.z) * Mathf.Rad2Deg - garageYaw;
            return Mathf.Round(facing / 90f) * 90f - facing;
        }

        /// <summary>
        /// A ghost copy on each mesh (an extra material slot would only cover a mesh's last part, so a sofa with
        /// three materials would barely change colour). Other renderers get the ghost as an overlay.
        /// </summary>
        private void AddGhosts(Moved m)
        {
            foreach (var r in m.Renderers)
            {
                if (r == null || !r.enabled) continue;
                if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null)
                {
                    var go = new GameObject("Placement Ghost") { hideFlags = HideFlags.DontSave, layer = r.gameObject.layer };
                    go.transform.SetParent(r.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var ghost = go.AddComponent<MeshRenderer>();
                    var mats = new Material[Mathf.Max(1, mf.sharedMesh.subMeshCount)];
                    for (int i = 0; i < mats.Length; i++) mats[i] = _ghostMaterial;
                    ghost.sharedMaterials = mats;
                    ghost.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    ghost.receiveShadows = false;
                    ghost.SetPropertyBlock(m.Block);
                    m.Ghosts.Add(ghost);
                }
                else RendererOverlays.Add(r, this, _ghostMaterial, m.Block);
            }
        }

        private void Add(Transform t, PlaceableItem item, TrashItem trash)
        {
            var renderers = item != null ? item.Renderers : t.GetComponentsInChildren<Renderer>();
            _moved.Add(new Moved
            {
                T = t, Item = item, Trash = trash, Renderers = renderers,
                LocalBounds = item != null ? item.LocalBounds : PlaceableItem.LocalBoundsOf(t, renderers),
                StartPos = t.position, StartRot = t.rotation,
            });
        }

        /// <summary>Props, trash bags and boxes standing on <paramref name="carrier"/> (on top, or on one of its shelves).</summary>
        private void AddPassengers(Moved carrier)
        {
            var cb = BoundsOf(carrier.Renderers);
            cb.Expand(new Vector3(0.05f, 0.05f, 0.05f));
            foreach (var other in PlaceableItem.All)
                if (other != null && !other.IsMoving && !IsMoved(other.transform) && StandsOn(other.transform, other.WorldBounds(), carrier.T, cb))
                    Add(other.transform, other, null);
            foreach (var trash in TrashItem.All)
                if (trash != null && !trash.IsBusy && !IsMoved(trash.transform) && StandsOn(trash.transform, trash.WorldBounds(), carrier.T, cb))
                    Add(trash.transform, null, trash);
        }

        private bool IsMoved(Transform t) => _moved.Exists(m => m.T == t);

        private bool StandsOn(Transform other, Bounds ob, Transform carrier, Bounds cb)
        {
            // above the carrier's foot, its middle over the carrier
            if (ob.min.y < cb.min.y + 0.03f || ob.min.y > cb.max.y || ob.center.x < cb.min.x || ob.center.x > cb.max.x ||
                ob.center.z < cb.min.z || ob.center.z > cb.max.z) return false;

            // the first thing below it is the carrier...
            var from = new Vector3(ob.center.x, ob.min.y + 0.05f, ob.center.z);
            int n = Physics.RaycastNonAlloc(from, Vector3.down, _hits, 0.3f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Collider below = null;
            for (int i = 0; i < n; i++)
            {
                if (_hits[i].collider.transform.IsChildOf(other)) continue;
                if (_hits[i].distance < best) { best = _hits[i].distance; below = _hits[i].collider; }
            }
            if (below != null) return below.transform.IsChildOf(carrier);

            // ...or (the ray started inside a solid collider) the carrier fills the space just under its foot
            var half = new Vector3(Mathf.Max(0.01f, ob.extents.x * 0.5f), 0.02f, Mathf.Max(0.01f, ob.extents.z * 0.5f));
            n = Physics.OverlapBoxNonAlloc(new Vector3(ob.center.x, ob.min.y - 0.01f, ob.center.z), half, _overlaps,
                Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (_overlaps[i].transform.IsChildOf(carrier)) return true;
            return false;
        }

        private static Bounds BoundsOf(Renderer[] renderers)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var r in renderers)
            {
                if (r == null || !r.enabled) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        private void Place()
        {
            Show(_pos, _rot);
            foreach (var m in _moved) if (m.Item != null) m.Item.MarkPlaced();
            End();
        }

        internal static bool Moves(Transform t) => Active != null && Active.IsMoved(t);

        /// <summary>Where something stands; for what is being moved right now, where it stood before.</summary>
        internal static void RestingPose(Transform t, out Vector3 position, out Quaternion rotation)
        {
            position = t.position;
            rotation = t.rotation;
            if (Active == null) return;
            foreach (var m in Active._moved)
                if (m.T == t) { position = m.StartPos; rotation = m.StartRot; return; }
        }

        /// <summary>Puts everything back where it was.</summary>
        public void Cancel()
        {
            if (Item == null) return;
            foreach (var m in _moved)
                if (m.T != null) m.T.SetPositionAndRotation(m.StartPos, m.StartRot);
            End();
        }

        private void End()
        {
            foreach (var m in _moved)
            {
                if (m.T == null) continue;
                foreach (var r in m.Renderers) RendererOverlays.Remove(r, this);
                foreach (var g in m.Ghosts) if (g != null) Destroy(g.gameObject);
                m.Ghosts.Clear();
                if (m.Item != null) m.Item.SetMoving(false);
                else m.Trash.Release(Vector3.zero); // settles where it stands
            }
            _moved.Clear();
            if (Active == this) Active = null;
        }

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            if (Item == null)
            {
                if (_moved.Count > 0) End(); // destroyed by something else
                return;
            }
            if (_belt != null && _belt.Current != null) { Cancel(); return; }

            bool locked = Cursor.lockState == CursorLockMode.Locked;
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            bool input = locked && Time.frameCount != _beginFrame;

            if (input && mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel > 0.01f) _yaw += rotateStep;
                else if (wheel < -0.01f) _yaw -= rotateStep;
            }
            if (input && kb != null && kb.rKey.wasPressedThisFrame) _yaw += kb.shiftKey.isPressed ? -90f : 90f;

            UpdatePose();

            if (!input) return;
            if ((mouse != null && mouse.rightButton.wasPressedThisFrame) || (kb != null && kb.qKey.wasPressedThisFrame))
            {
                Cancel();
                return;
            }
            if ((kb != null && kb.eKey.wasPressedThisFrame) || (mouse != null && mouse.leftButton.wasPressedThisFrame))
            {
                if (_fits) Place();
                else _flashUntil = Time.time + 1.2f;
            }
        }

        private void UpdatePose()
        {
            var main = _moved[0];
            // something that fell over is put down standing up
            var rot = Quaternion.AngleAxis(_yaw, Vector3.up) * (main.Item.IsTipped ? main.Item.Upright : main.StartRot);
            var scale = main.Item.transform.lossyScale;
            var lb = main.Item.LocalBounds;

            // the item's box in this rotation, around its pivot
            Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
            var m0 = Matrix4x4.TRS(Vector3.zero, rot, scale);
            for (int i = 0; i < 8; i++)
            {
                var p = m0.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, PlaceableItem.Corner(i)));
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var bottom = new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);

            _rot = rot;
            _footprint = (max.x - min.x) * (max.z - min.z);
            if (FindSpot(out var spot))
            {
                _pos = spot - bottom;
                _fits = Check(out _reason);
            }
            else
            {
                _fits = false;
                _reason = "Aim at the floor or a surface";
            }

            float t = 1f - Mathf.Exp(-FollowSpeed * Time.deltaTime);
            _shownPos = Vector3.Lerp(_shownPos, _pos, t);
            _shownRot = Quaternion.Slerp(_shownRot, _rot, t);
            Show(_shownPos, _shownRot);
            foreach (var m in _moved)
            {
                if (m.T == null) continue;
                m.Block.SetColor(ColorId, _fits ? fitColor : blockedColor);
                foreach (var g in m.Ghosts) if (g != null) g.SetPropertyBlock(m.Block);
                foreach (var r in m.Renderers) RendererOverlays.RefreshBlocks(r, this);
            }
        }

        /// <summary>Moves the item there, with whatever stands on it.</summary>
        private void Show(Vector3 position, Quaternion rotation)
        {
            var main = _moved[0];
            var delta = rotation * Quaternion.Inverse(main.StartRot);
            foreach (var m in _moved)
                if (m.T != null) m.T.SetPositionAndRotation(position + delta * (m.StartPos - main.StartPos), delta * m.StartRot);
        }

        /// <summary>
        /// The point the middle of the item's foot goes to: exactly where the player aims. Aiming at a wall, at the side of
        /// something, up or far away: the floor (or surface) right below that point, so it keeps following the aim.
        /// The aim goes through smaller loose things: a cabinet doesn't climb on a gas can, it turns red next to it.
        /// </summary>
        private bool FindSpot(out Vector3 spot)
        {
            var ray = new Ray(_camera.transform.position, _camera.transform.forward);
            var from = ray.GetPoint(reach);
            if (Raycast(ray, reach, out var hit))
            {
                if (hit.normal.y >= FlatSurface)
                {
                    spot = VisibleSurface(hit, ray.origin);
                    return true;
                }
                from = hit.point + hit.normal * 0.02f;
            }
            spot = default;
            if (!Raycast(new Ray(from, Vector3.down), 10f, out var below) || below.normal.y < FlatSurface) return false;
            spot = VisibleSurface(below, from);
            return true;
        }

        /// <summary>
        /// Where the item stands for a hit: a garage floor slab without a collider can lie above the ground the ray
        /// hit, and the item goes on the slab.
        /// </summary>
        private Vector3 VisibleSurface(RaycastHit hit, Vector3 origin)
        {
            if (!FloorSurface.Resolve(hit, origin, out var floor) || floor.Renderer == null) return hit.point;
            foreach (var m in _moved)
                if (m.T != null && floor.Renderer.transform.IsChildOf(m.T)) return hit.point;
            return floor.Point;
        }

        /// <summary>Nearest hit that isn't the player or a moved item (their colliders are off anyway).</summary>
        private bool Raycast(Ray ray, float distance, out RaycastHit hit)
        {
            hit = default;
            int n = Physics.RaycastNonAlloc(ray, _hits, distance, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (_hits[i].collider.transform.IsChildOf(transform)) continue;
                if (_hits[i].distance < best && !IsTooSmall(_hits[i].collider)) { best = _hits[i].distance; hit = _hits[i]; }
            }
            return best < float.MaxValue;
        }

        /// <summary>A loose thing that is clearly smaller than the moved item, so the item can't stand on it.</summary>
        private bool IsTooSmall(Collider c)
        {
            Bounds b;
            if (c.GetComponentInParent<PlaceableItem>() is { } item) b = item.WorldBounds();
            else if (c.GetComponentInParent<TrashItem>() is { } trash) b = trash.WorldBounds();
            else return false;
            return b.size.x * b.size.z < _footprint * 0.75f;
        }

        /// <summary>At the current pose: inside the garage and touching nothing?</summary>
        private bool Check(out string reason)
        {
            var main = _moved[0];
            var delta = _rot * Quaternion.Inverse(main.StartRot);
            _corners.Clear();
            foreach (var m in _moved)
            {
                if (m.T == null) continue;
                var mat = Matrix4x4.TRS(_pos + delta * (m.StartPos - main.StartPos), delta * m.StartRot, m.T.lossyScale);
                var lb = m.LocalBounds;
                for (int i = 0; i < 8; i++)
                    _corners.Add(mat.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, PlaceableItem.Corner(i))));
            }
            if (!GarageArea.AnyContainsAll(_corners)) { reason = "It has to stay inside the garage"; return false; }

            foreach (var m in _moved)
            {
                if (m.T == null) continue;
                var rot = delta * m.StartRot;
                var mat = Matrix4x4.TRS(_pos + delta * (m.StartPos - main.StartPos), rot, m.T.lossyScale);
                var blocked = Blocked(mat, rot, m.LocalBounds);
                if (blocked == null) continue;
                reason = blocked == _playerCollider
                    ? "Doesn't fit here: you are in the way"
                    : $"Doesn't fit here: it touches {PlaceableItem.PrettyName(blocked.name)}";
                return false;
            }
            reason = "";
            return true;
        }

        private Collider Blocked(Matrix4x4 mat, Quaternion rot, Bounds lb)
        {
            var s = mat.lossyScale;
            var half = Vector3.Scale(lb.extents, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z))) - Vector3.one * Skin;
            half = Vector3.Max(half, Vector3.one * 0.005f);
            var centre = mat.MultiplyPoint3x4(lb.center) + Vector3.up * Skin;
            int n = Physics.OverlapBoxNonAlloc(centre, half, _overlaps, rot, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = _overlaps[i];
                if (c.transform.IsChildOf(transform) && c != _playerCollider) continue; // held tools etc.
                return c;
            }
            return null;
        }

        // ------------------------------------------------------------------ look

        private static bool EnsureMaterial()
        {
            if (_ghostMaterial != null) return true;
            var shader = Resources.Load<Shader>("CarExpertPlacementGhost");
            if (shader == null)
            {
                Debug.LogWarning("[CarExpert] CarExpertPlacementGhost shader not found in a Resources folder.");
                return false;
            }
            _ghostMaterial = new Material(shader) { name = "CarExpert Placement Ghost (Runtime)" };
            return true;
        }

        private void OnGUI()
        {
            if (Item == null || Cursor.lockState != CursorLockMode.Locked) return;
            _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };

            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            Label(new Rect(cx - 350f, cy + 30f, 700f, 30f),
                $"[E]  Place {Item.DisplayName}    [Wheel / R]  Turn    [RMB]  Put back", Color.white);
            // red says it doesn't fit; why only when the player tries anyway
            if (!_fits && Time.time < _flashUntil) Label(new Rect(cx - 350f, cy + 58f, 700f, 30f), _reason, new Color(1f, 0.4f, 0.35f));
        }

        private void Label(Rect rect, string text, Color color)
        {
            _style.normal.textColor = new Color(0f, 0f, 0f, 0.75f);
            GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, _style);
            _style.normal.textColor = color;
            GUI.Label(rect, text, _style);
        }
    }
}
