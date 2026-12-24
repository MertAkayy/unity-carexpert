using System.Collections.Generic;
using CarExpert.Vehicle;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CarExpert.Driving
{
    /// <summary>
    /// Switches between the garage and the test drive.
    ///
    /// The test drive scene is loaded ADDITIVELY and the garage scene is only switched off (its root objects
    /// deactivated), so everything in the garage - paint, dirt, rust progress, opened doors, player position -
    /// is exactly as you left it when you come back.
    /// If the test drive scene was opened on its own, "back to the garage" simply loads the garage scene.
    /// </summary>
    public static class TestDriveSession
    {
        public const string TestDriveSceneName = "TestDriveScene";
        public const string DefaultGarageSceneName = "CarExpertDemo";

        private static Scene _garage;
        private static Transform _sourceCar;
        private static readonly List<GameObject> _deactivated = new();
        private static bool _busy;

        public static bool IsDriving { get; private set; }
        public static bool CanEnter => Application.CanStreamedLevelBeLoaded(TestDriveSceneName);
        public static string LastError { get; private set; }

        /// <summary>Leave the garage (kept in memory, paused) and start the test drive.</summary>
        public static void EnterFromGarage(Scene garage, Transform sourceCar = null)
        {
            _sourceCar = sourceCar;
            if (_busy || IsDriving) return;
            if (!CanEnter)
            {
                LastError = $"'{TestDriveSceneName}' is not in the build settings. Run Tools > CarExpert > Test Drive > Build Test Drive Scene.";
                Debug.LogWarning("[CarExpert] " + LastError);
                return;
            }
            LastError = null;
            _busy = true;
            _garage = garage;

            // Switch the garage off first (its camera, player and audio listener go quiet).
            _deactivated.Clear();
            foreach (var go in garage.GetRootGameObjects())
                if (go.activeSelf) { go.SetActive(false); _deactivated.Add(go); }

            var op = SceneManager.LoadSceneAsync(TestDriveSceneName, LoadSceneMode.Additive);
            op.completed += _ =>
            {
                var test = SceneManager.GetSceneByName(TestDriveSceneName);
                if (test.IsValid()) SceneManager.SetActiveScene(test); // its lighting / skybox
                SwapInSourceCarModel(test);
                CopyLookToTestCar(test);
                IsDriving = true;
                _busy = false;
            };
        }

        /// <summary>End the test drive and go back to the garage.</summary>
        public static void ReturnToGarage()
        {
            if (_busy) return;
            _busy = true;

            if (_garage.IsValid() && _garage.isLoaded)
            {
                foreach (var go in _deactivated) if (go != null) go.SetActive(true);
                _deactivated.Clear();
                SceneManager.SetActiveScene(_garage);
                var test = SceneManager.GetSceneByName(TestDriveSceneName);
                if (test.IsValid() && test.isLoaded)
                {
                    var op = SceneManager.UnloadSceneAsync(test);
                    if (op != null) op.completed += _ => Done();
                    else Done();
                }
                else Done();
            }
            else
            {
                // Test drive scene was started directly: load the garage normally.
                SceneManager.LoadScene(DefaultGarageSceneName, LoadSceneMode.Single);
                Done();
            }

            static void Done()
            {
                IsDriving = false;
                _busy = false;
                _garage = default;
            }
        }

        /// <summary>
        /// The test drive scene comes with the sedan. A garage car with its own drivable copy (<see cref="CarModel"/>)
        /// replaces it, in the same spot, and the driver camera and HUD follow the new car.
        /// </summary>
        private static void SwapInSourceCarModel(Scene test)
        {
            if (_sourceCar == null || !test.IsValid()) return;
            var model = _sourceCar.GetComponent<CarModel>();
            if (model == null || model.DrivePrefab == null) return;

            VehicleDriveController old = null;
            foreach (var root in test.GetRootGameObjects())
            {
                old = root.GetComponentInChildren<VehicleDriveController>(true);
                if (old != null) break;
            }
            if (old == null) return;

            var pose = old.transform;
            var car = Object.Instantiate(model.DrivePrefab, pose.position, pose.rotation);
            car.name = model.DisplayName + " (Test Drive)";
            SceneManager.MoveGameObjectToScene(car, test);
            old.gameObject.SetActive(false);
            Object.Destroy(old.gameObject);

            var controller = car.GetComponent<VehicleDriveController>();
            var eye = car.transform.Find("Driver Eye");
            foreach (var root in test.GetRootGameObjects())
            {
                foreach (var cam in root.GetComponentsInChildren<DriverCamera>(true))
                {
                    cam.Configure(controller, eye);
                    if (eye != null) cam.transform.SetPositionAndRotation(eye.position, eye.rotation);
                }
                foreach (var hud in root.GetComponentsInChildren<TestDriveHud>(true)) hud.Configure(controller);
            }
        }

        /// <summary>The test car gets the garage car's vinyl wraps (with their bubbles), window tint and dents.</summary>
        private static void CopyLookToTestCar(Scene test)
        {
            if (_sourceCar == null || !test.IsValid()) return;
            var films = _sourceCar.GetComponent<Customization.CarFilms>();
            var body = _sourceCar.GetComponent<CarBodyColor>();
            var dents = _sourceCar.GetComponent<Dents.CarDents>();
            if (films == null && body == null && dents == null) return;
            foreach (var root in test.GetRootGameObjects())
            {
                var car = root.GetComponentInChildren<VehicleDriveController>(); // active only: skips a swapped-out car
                if (car == null) continue;
                if (films != null)
                {
                    var target = car.GetComponent<Customization.CarFilms>();
                    if (target == null) target = car.gameObject.AddComponent<Customization.CarFilms>();
                    films.CopyTo(target);
                }
                if (body != null)
                {
                    var target = car.GetComponent<CarBodyColor>();
                    if (target == null) target = car.gameObject.AddComponent<CarBodyColor>();
                    body.CopyTo(target);
                }
                if (dents != null)
                {
                    var target = car.GetComponent<Dents.CarDents>();
                    if (target == null) target = car.gameObject.AddComponent<Dents.CarDents>();
                    dents.CopyTo(target);
                }
                break;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _garage = default;
            _sourceCar = null;
            _deactivated.Clear();
            _busy = false;
            IsDriving = false;
            LastError = null;
        }
    }
}
