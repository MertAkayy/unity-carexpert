using UnityEngine;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// Which car this is: the name shown to the player and the drivable copy used for the test drive.
    /// Put on the car root by Tools > CarExpert > Cars > Build Car Prefabs.
    /// </summary>
    [DisallowMultipleComponent]
    public class CarModel : MonoBehaviour
    {
        [SerializeField] private string displayName = "Car";
        [Tooltip("The same car set up for driving (WheelColliders, driver's eye...). Used by the test drive (T).")]
        [SerializeField] private GameObject drivePrefab;

        public string DisplayName
        {
            get => displayName;
            set => displayName = value;
        }

        public GameObject DrivePrefab
        {
            get => drivePrefab;
            set => drivePrefab = value;
        }
    }
}
