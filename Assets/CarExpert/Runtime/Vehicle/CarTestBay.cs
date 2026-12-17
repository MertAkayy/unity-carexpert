using CarExpert.Customization;
using CarExpert.Driving;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// A parking spot that shows one car at a time from a list, to try every car with every tool.
    /// [ and ] switch to the previous / next car; the old one is removed and the new one starts fresh
    /// (dirty, new rust patch, doors shut). Added with Tools > CarExpert > Cars > Add Car Test Bay To Scene.
    /// </summary>
    public class CarTestBay : MonoBehaviour
    {
        [SerializeField] private GameObject[] cars = new GameObject[0];
        [SerializeField] private int startIndex;
        [SerializeField] private Key previousKey = Key.LeftBracket;
        [SerializeField] private Key nextKey = Key.RightBracket;
        [SerializeField] private bool showLabel = true;

        private GameObject _current;
        private int _index;
        private GUIStyle _style;

        public GameObject[] Cars
        {
            get => cars;
            set => cars = value;
        }

        public GameObject Current => _current;
        public int Index => _index;

        private void Start()
        {
            if (cars.Length > 0) Show(startIndex);
        }

        private void Update()
        {
            if (cars.Length == 0 || TestDriveSession.IsDriving) return;
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb[nextKey].wasPressedThisFrame) Show(_index + 1);
            else if (kb[previousKey].wasPressedThisFrame) Show(_index - 1);
        }

        /// <summary>Removes the car in the bay and puts car number <paramref name="index"/> there (wraps around).</summary>
        public void Show(int index)
        {
            if (cars.Length == 0) return;
            _index = ((index % cars.Length) + cars.Length) % cars.Length;
            if (_current != null)
            {
                _current.SetActive(false);
                Destroy(_current);
            }
            var prefab = cars[_index];
            if (prefab == null) return;
            _current = Instantiate(prefab, transform.position, transform.rotation); // a scene root, like any other car
            _current.name = prefab.name;
            // cars placed in the scene get this when the scene loads; a car spawned later needs it now (doors shut)
            if (_current.GetComponentInChildren<VehicleWindow>(true) != null && _current.GetComponent<CarFilms>() == null)
                _current.AddComponent<CarFilms>();
        }

        private void OnGUI()
        {
            if (!showLabel || cars.Length == 0 || TestDriveSession.IsDriving) return;
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter };
            var model = _current != null ? _current.GetComponent<CarModel>() : null;
            string carName = model != null ? model.DisplayName : _current != null ? _current.name : "-";
            string text = $"Test car {_index + 1}/{cars.Length}: {carName}     [{KeyName(previousKey)}] previous   [{KeyName(nextKey)}] next";
            var r = new Rect(Screen.width * 0.5f - 300f, 10f, 600f, 26f);
            var prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
            GUI.Label(r, text, _style);
        }

        private static string KeyName(Key k) => k switch { Key.LeftBracket => "[", Key.RightBracket => "]", _ => k.ToString() };

        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.8f);
            Gizmos.DrawWireCube(new Vector3(0f, 0.75f, 0f), new Vector3(2.1f, 1.5f, 4.8f));
            Gizmos.DrawLine(new Vector3(0f, 0.05f, 2.4f), new Vector3(0f, 0.05f, 3.2f)); // front
        }
    }
}
