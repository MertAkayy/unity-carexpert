using CarExpert.Player;
using CarExpert.Surface;
using CarExpert.Vehicle;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace CarExpert.Driving
{
    /// <summary>
    /// Garage side of the test drive: look at a car (within reach) and press T to take it for a test drive.
    /// Added to the first-person player automatically, so existing garage scenes need no changes.
    /// </summary>
    public class TestDriveLauncher : MonoBehaviour
    {
        [SerializeField] private float reach = 4f;
        [SerializeField] private Key key = Key.T;

        private Camera _cam;
        private bool _aimingAtCar;
        private float _messageUntil;
        private GUIStyle _style;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        private void Update()
        {
            if (_cam == null) _cam = GetComponentInChildren<Camera>();
            _aimingAtCar = _cam != null && Cursor.lockState == CursorLockMode.Locked && LookingAtCar();

            var kb = Keyboard.current;
            if (_aimingAtCar && kb != null && kb[key].wasPressedThisFrame)
            {
                TestDriveSession.EnterFromGarage(gameObject.scene, _carRoot);
                if (TestDriveSession.LastError != null) _messageUntil = Time.unscaledTime + 5f;
            }
        }

        private Transform _carRoot;

        private bool LookingAtCar()
        {
            _carRoot = null;
            var ray = new Ray(_cam.transform.position, _cam.transform.forward);
            int n = Physics.RaycastNonAlloc(ray, _hits, reach, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Transform hitT = null;
            for (int i = 0; i < n; i++)
            {
                if (_hits[i].collider.transform.IsChildOf(transform)) continue; // the player itself
                if (_hits[i].distance < best) { best = _hits[i].distance; hitT = _hits[i].collider.transform; }
            }
            if (hitT == null) return false;
            for (var t = hitT; t != null; t = t.parent)
                if (t.GetComponent<CarSurface>() != null || t.GetComponentInChildren<VehicleWindow>(true) != null) // a car without door glass (roadster) has only the surface
                {
                    var model = hitT.GetComponentInParent<CarModel>();
                    var films = hitT.GetComponentInParent<Customization.CarFilms>();
                    _carRoot = model != null ? model.transform : films != null ? films.transform : t;
                    return true;
                }
            return false;
        }

        private void OnGUI()
        {
            bool error = Time.unscaledTime < _messageUntil && TestDriveSession.LastError != null;
            if (!_aimingAtCar && !error) return;
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _style.normal.textColor = error ? new Color(1f, 0.55f, 0.4f) : Color.white;
            var model = _carRoot != null ? _carRoot.GetComponentInParent<CarModel>() : null;
            string carName = model != null ? model.DisplayName : "sedan";
            string text = error ? TestDriveSession.LastError : $"[{key}] Take this {carName} for a test drive";
            var r = new Rect(Screen.width * 0.5f - 260f, Screen.height * 0.5f + 70f, 520f, error ? 44f : 26f);
            var prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.4f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
            GUI.Label(r, text, _style);
        }

        // ---------------------------------------------------------------- auto-attach to the player

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            AttachToPlayers();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AttachToPlayers();

        private static void AttachToPlayers()
        {
            foreach (var p in FindObjectsByType<FirstPersonController>(FindObjectsSortMode.None))
                if (p.GetComponent<TestDriveLauncher>() == null) p.gameObject.AddComponent<TestDriveLauncher>();
        }
    }
}
