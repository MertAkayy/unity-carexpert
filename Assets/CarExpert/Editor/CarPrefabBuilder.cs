using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CarExpert.Inspection;
using CarExpert.Repair;
using CarExpert.Surface;
using CarExpert.Vehicle;
using UnityEditor;
using UnityEngine;

namespace CarExpert.Editor
{
    /// <summary>
    /// Turns Polygon Street Racer car presets into CarExpert cars with the same features as the sedan:
    ///  - Tools > CarExpert > Cars > Build Car Prefabs: every prefab in <see cref="SourceFolder"/> becomes
    ///    Assets/CarExpert/Vehicles/Cars/CarExpert_&lt;Car&gt;.prefab (garage) plus Drive/CarExpert_&lt;Car&gt;_Drive.prefab (test drive).
    ///  - Tools > CarExpert > Cars > Add Car Test Bay To Scene: a spot that shows the cars one at a time ([ / ] in Play mode).
    /// The source prefabs are never changed. Re-run after adding presets; existing outputs are rebuilt.
    ///
    /// Garage car: doors, hood, trunk / tailgate open (VehicleHingedPart; hinge side and direction worked out from each
    /// part's mesh), door windows go down (VehicleWindow), CarSurface (starts dirty: wash, paint, sand), demo UV paint
    /// conditions, a rust patch that moves to a random panel every Play, CarModel (name + drivable copy).
    /// Vinyl wrap / window tint (CarFilms) and wash runoff are added at runtime, as on the sedan.
    /// </summary>
    public static class CarPrefabBuilder
    {
        public const string SourceFolder = "Assets/PolygonStreetRacer/Cars";
        public const string OutputFolder = "Assets/CarExpert/Vehicles/Cars";
        public const string DriveFolder = OutputFolder + "/Drive";
        public const float StartDirt = 0.6f;

        private const float DoorAngle = 68f, HoodAngle = 60f, TrunkAngle = 70f, TailgateAngle = 80f;

        private static readonly Regex DoorRx = new(@"_Door_(LF|RF|LR|RR|L|R)$");
        private static readonly Regex BonnetRx = new(@"_Bonnet_\d+$");
        private static readonly Regex BootRx = new(@"_Boot(_\d+)?$");
        private static readonly Regex TailgateRx = new(@"_Tailgate$");
        private static readonly Regex PrefixRx = new(@"^(SM_Veh_[A-Za-z]+_\d+)_");

        // ------------------------------------------------------------------ menus

        [MenuItem("Tools/CarExpert/Cars/Build Car Prefabs", false, 0)]
        private static void BuildAllMenu()
        {
            var built = BuildAll();
            EditorUtility.DisplayDialog("CarExpert",
                built.Count == 0
                    ? $"No car prefabs found in {SourceFolder}."
                    : $"Built {built.Count} cars in {OutputFolder}.\n\nNext: Tools > CarExpert > Cars > Add Car Test Bay To Scene.",
                "OK");
            if (built.Count > 0) EditorGUIUtility.PingObject(built[0]);
        }

        public const string MainCarPath = OutputFolder + "/CarExpert_Sedan_01_B.prefab";

        /// <summary>
        /// Swaps the original sedan (CarExpert_Sedan) in the open scene for Sedan 01 B: same place and heading, wheels
        /// on the same ground. Undoable; save the scene afterwards.
        /// </summary>
        [MenuItem("Tools/CarExpert/Cars/Replace Original Sedan With Sedan 01 B", false, 2)]
        private static void ReplaceOriginalSedanMenu()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MainCarPath);
            if (prefab == null)
            {
                EditorUtility.DisplayDialog("CarExpert", $"{MainCarPath} not found.\nRun Tools > CarExpert > Cars > Build Car Prefabs first.", "OK");
                return;
            }

            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var old = new List<GameObject>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    var go = t.gameObject;
                    bool fromPrefab = PrefabUtility.IsOutermostPrefabInstanceRoot(go)
                                      && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go) == SedanPrefabBuilder.OutputPath;
                    bool unpacked = go.name == "CarExpert_Sedan" && !PrefabUtility.IsPartOfPrefabInstance(go);
                    if ((fromPrefab || unpacked) && !old.Any(o => t.IsChildOf(o.transform))) old.Add(go);
                }
            if (old.Count == 0)
            {
                EditorUtility.DisplayDialog("CarExpert", $"No original sedan (CarExpert_Sedan) in the scene \"{scene.name}\".", "OK");
                return;
            }

            Undo.SetCurrentGroupName("Replace Original Sedan");
            int group = Undo.GetCurrentGroup();
            GameObject last = null;
            foreach (var car in old)
            {
                var t = car.transform;
                var replacement = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                Undo.RegisterCreatedObjectUndo(replacement, "Replace Original Sedan");
                if (t.parent != null) replacement.transform.SetParent(t.parent, false);
                replacement.transform.SetPositionAndRotation(t.position, t.rotation);
                replacement.transform.SetSiblingIndex(t.GetSiblingIndex());
                // wheels on the same ground: line up the lowest points of the two cars
                if (RendererBottom(car, out float oldBottom) && RendererBottom(replacement, out float newBottom))
                    replacement.transform.position += Vector3.up * (oldBottom - newBottom);
                Undo.DestroyObjectImmediate(car);
                last = replacement;
            }
            Undo.CollapseUndoOperations(group);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = last;
            EditorUtility.DisplayDialog("CarExpert",
                $"Replaced {old.Count} original sedan(s) with Sedan 01 B. Check its place, then save the scene (Ctrl+S).", "OK");
        }

        private static bool RendererBottom(GameObject car, out float bottom)
        {
            bottom = float.MaxValue;
            foreach (var r in car.GetComponentsInChildren<Renderer>())
                if (r.enabled && r.gameObject.activeInHierarchy && !(r is ParticleSystemRenderer))
                    bottom = Mathf.Min(bottom, r.bounds.min.y);
            return bottom < float.MaxValue;
        }

        [MenuItem("Tools/CarExpert/Cars/Add Car Test Bay To Scene", false, 1)]
        private static void AddTestBayMenu()
        {
            var cars = LoadBuiltCars();
            if (cars.Count == 0)
            {
                cars = BuildAll();
                if (cars.Count == 0)
                {
                    EditorUtility.DisplayDialog("CarExpert", $"No car prefabs found in {SourceFolder}.", "OK");
                    return;
                }
            }

            var bay = Object.FindFirstObjectByType<CarTestBay>();
            if (bay == null)
            {
                var go = new GameObject("Car Test Bay");
                Undo.RegisterCreatedObjectUndo(go, "Add Car Test Bay");
                go.transform.position = GroundPointInView();
                bay = go.AddComponent<CarTestBay>();
            }
            else Undo.RecordObject(bay, "Update Car Test Bay");
            bay.Cars = cars.ToArray();
            EditorUtility.SetDirty(bay);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(bay.gameObject.scene);
            Selection.activeGameObject = bay.gameObject;
            SceneView.lastActiveSceneView?.FrameSelected();
            Debug.Log($"[CarExpert] Car Test Bay has {cars.Count} cars. Move it to a free spot (the blue box is the car's size, the line points to its front).", bay);
        }

        // ------------------------------------------------------------------ build

        public static List<GameObject> BuildAll()
        {
            var built = new List<GameObject>();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { SourceFolder });
            var paths = guids.Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(p => p).ToList();
            var usedNames = new HashSet<string>();
            try
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("CarExpert", $"Building {Path.GetFileNameWithoutExtension(paths[i])}", (float)i / paths.Count);
                    var source = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
                    if (source == null) continue;
                    var prefab = Build(source, usedNames);
                    if (prefab == null) continue;
                    built.Add(prefab);
                    // extra cars built from the same preset with their own edits
                    if (Variants.TryGetValue(prefab.name.Substring("CarExpert_".Length), out var variants))
                        foreach (var variant in variants)
                        {
                            var extra = Build(source, usedNames, variant);
                            if (extra != null) built.Add(extra);
                        }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            AssetDatabase.SaveAssets();
            return built;
        }

        private static List<GameObject> LoadBuiltCars() =>
            AssetDatabase.FindAssets("t:Prefab", new[] { OutputFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.StartsWith(DriveFolder + "/"))
                .OrderBy(p => p)
                .Select(AssetDatabase.LoadAssetAtPath<GameObject>)
                .Where(g => g != null && g.GetComponent<CarModel>() != null)
                .ToList();

        /// <summary>
        /// Builds the garage and drive prefabs for one preset. Returns the garage prefab. <paramref name="variant"/>
        /// names an extra car built from the same preset (see <see cref="Variants"/>).
        /// </summary>
        public static GameObject Build(GameObject source, HashSet<string> usedNames, string variant = null)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            instance.transform.localScale = Vector3.one;

            var prefix = instance.GetComponentsInChildren<Transform>(true)
                .Select(t => PrefixRx.Match(t.name)).FirstOrDefault(m => m.Success)?.Groups[1].Value;
            if (prefix == null)
            {
                Debug.LogWarning($"[CarExpert] {source.name}: no SM_Veh_<Type>_01_ parts found; skipped.");
                Object.DestroyImmediate(instance);
                return null;
            }

            (string fileName, string displayName) = variant == null
                ? Names(source.name, usedNames)
                : (variant, variant.Replace('_', ' '));
            usedNames.Add(fileName);
            var car = new GameObject("CarExpert_" + fileName);
            try
            {
                // The preset's root is the body mesh: keep it as a child "<prefix>_Body" and move the parts next to it.
                foreach (var child in instance.transform.Cast<Transform>().ToList())
                    child.SetParent(car.transform, true);
                instance.name = prefix + "_Body";
                instance.transform.SetParent(car.transform, false);
                instance.transform.SetAsFirstSibling();

                return SaveCar(car, instance, prefix, fileName, displayName);
            }
            finally
            {
                Object.DestroyImmediate(car);
                if (instance != null) Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        /// Turns a prepared car (at the origin, parts named <c>&lt;prefix&gt;_Door_LF</c>, <c>_Bonnet_01</c>, <c>_Boot</c>,
        /// <c>_Wheel_fl</c>... as in the Polygon presets, <paramref name="body"/> = the body shell) into the garage
        /// and drive prefabs. Returns the garage prefab. The caller destroys <paramref name="car"/>.
        /// </summary>
        public static GameObject SaveCar(GameObject car, GameObject body, string prefix, string fileName, string displayName,
            System.Action<GameObject> afterSetup = null)
        {
            ApplyCarEdits(car, fileName);
            UseExactBodyCollider(body);
            SetupGarageCar(car, prefix, displayName);
            afterSetup?.Invoke(car);

            Directory.CreateDirectory(DriveFolder);
            string path = $"{OutputFolder}/CarExpert_{fileName}.prefab";
            string drivePath = $"{DriveFolder}/CarExpert_{fileName}_Drive.prefab";

            // drivable copy first, so the garage car can point at it
            var drive = Object.Instantiate(car);
            drive.name = car.name + "_Drive";
            GameObject drivePrefab;
            try
            {
                StripForDriving(drive);
                TestDriveSceneBuilder.MakeDrivable(drive);
                drivePrefab = PrefabUtility.SaveAsPrefabAsset(drive, drivePath);
            }
            finally
            {
                Object.DestroyImmediate(drive);
            }

            car.GetComponent<CarModel>().DrivePrefab = drivePrefab;
            var prefab = PrefabUtility.SaveAsPrefabAsset(car, path, out bool ok);
            if (!ok) Debug.LogError($"[CarExpert] Failed to save {path}");
            else Debug.Log($"[CarExpert] {displayName}: {path}", prefab);
            return prefab;
        }

        /// <summary>"SM_Veh_Muscle_Preset_02" → ("Muscle_02", "Muscle 02"); duplicates get B, C...</summary>
        private static (string file, string display) Names(string sourceName, HashSet<string> used)
        {
            string n = Regex.Replace(sourceName, @"\s*\(\d+\)$", "");
            n = Regex.Replace(n, @"\s+\d+$", "");
            n = n.Replace("SM_Veh_", "").Replace("_Preset", "").Trim();
            string file = n, letter = "";
            for (char c = 'B'; used.Contains(file); c++) { letter = c.ToString(); file = $"{n}_{letter}"; }
            used.Add(file);
            string display = n.Replace('_', ' ') + (letter.Length > 0 ? " " + letter : "");
            return (file, display);
        }

        // ------------------------------------------------------------------ per-car edits
        // Hand edits made to the built prefabs (extra plates, antennas, badges, stickers, a spoiler...), redone on
        // every build so they aren't lost. Applied before the garage setup, so hinges, colliders and paint see the
        // edited car. Paths are relative to the car root, as in the built prefab.

        /// <summary>Plain grey tyre material (replaces the race-vinyl colour some presets put on their tyres).</summary>
        private const string TyreMaterialGuid = "628d5bf286530f54db65f014273a35c6";   // Mat.mat
        private const string SedanBonnet01MeshGuid = "6453ff66886f44e4da00e6b64c740f29"; // SM_Veh_Sedan_01_Bonnet_01.fbx

        /// <summary>Extra cars built from the same preset as a car, each with its own edits below.</summary>
        private static readonly Dictionary<string, string[]> Variants = new()
        {
            ["Muscle_03"] = new[] { "Muscle_03_01" },
        };

        private static readonly Dictionary<string, string[]> RemovedParts = new()
        {
            ["Exotic_01"] = new[] { "Attachments_Group/SM_Veh_Attach_Number_Plate_06 (1)", "Attachments_Group/SM_Veh_Attach_Number_Plate_06 (2)" },
            ["Hatch_01"] = new[]
            {
                "Attachments_Group/SM_Veh_Attach_Number_Plate_01 (1)", "Attachments_Group/SM_Veh_Attach_Number_Plate_01 (2)",
                "SM_Veh_Attach_Antenna_04", "SM_Veh_Attach_Badge_03", "SM_Veh_Attach_Light_Safety_01",
            },
            ["Muscle_01"] = new[] { "Attachment_Group/SM_Veh_Attach_Number_Plate_05 (1)", "Attachment_Group/SM_Veh_Attach_Number_Plate_05 (2)" },
            ["Muscle_03"] = new[]
            {
                "Attachment_Group/SM_Veh_Attach_Number_Plate_08 (2)", "SM_Veh_Muscle_01_Front_Bumper_03",
                "SM_Veh_Muscle_01_Spoiler_03", "SM_Veh_Muscle_01_Windscreen_Sticker_01",
            },
            // Muscle 03 kept with its front bumper and spoiler
            ["Muscle_03_01"] = new[] { "Attachment_Group/SM_Veh_Attach_Number_Plate_08 (2)", "SM_Veh_Muscle_01_Windscreen_Sticker_01" },
            ["Sedan_01"] = new[] { "Attachment_Group/SM_Veh_Attach_Number_Plate_01 (1)", "Attachment_Group/SM_Veh_Attach_Number_Plate_01 (2)" },
            ["Sedan_04"] = new[] { "SM_Veh_Sedan_01_Bonnet_04/SM_Veh_Attach_Scifi_Part_01" },
            ["Sports_01"] = new[] { "SM_Veh_Sports_01_Rear_Bumper_01/SM_Veh_Attach_Number_Plate_02 (2)" },
            ["Sports_02"] = new[] { "SM_Veh_Sports_01_Boot_01/SM_Veh_Sports_01_Spoiler_02" },
            ["Ute_01"] = new[] { "SM_Veh_Attach_Antenna_01", "SM_Veh_Attach_Antenna_04", "SM_Veh_Attach_Light_Safety_01" },
            ["Ute_03"] = new[] { "SM_Veh_Attach_Antenna_04", "SM_Veh_Ute_01_Ligh_Covers_01_Front" },
        };

        /// <summary>Cars whose tyres get the plain tyre material: wheel name prefix.</summary>
        private static readonly Dictionary<string, string> TyreMaterialWheels = new()
        {
            ["Sports_02"] = "SM_Veh_Attach_Wheel_01",
            ["Ute_02"] = "SM_Veh_Attach_Wheel_25",
        };

        private static void ApplyCarEdits(GameObject car, string fileName)
        {
            var t = car.transform;
            if (RemovedParts.TryGetValue(fileName, out var remove))
                foreach (var path in remove)
                {
                    var part = t.Find(path);
                    if (part != null) Object.DestroyImmediate(part.gameObject);
                    else Debug.LogWarning($"[CarExpert] {fileName}: part to remove not found: {path}");
                }

            if (TyreMaterialWheels.TryGetValue(fileName, out var wheelPrefix))
            {
                var tyreMat = LoadByGuid<Material>(TyreMaterialGuid);
                if (tyreMat == null) Debug.LogWarning($"[CarExpert] {fileName}: tyre material (Mat.mat, guid {TyreMaterialGuid}) not found; tyres left as they are.");
                else
                    foreach (Transform wheel in t)
                        if (wheel.name.StartsWith(wheelPrefix))
                            foreach (var r in wheel.GetComponentsInChildren<MeshRenderer>(true))
                                if (r.name.Contains("Tyre")) r.sharedMaterial = tyreMat;
            }

            switch (fileName)
            {
                case "Sedan_04":
                {
                    // the plain Sedan 01 bonnet instead of the sci-fi one
                    var bonnet = t.Find("SM_Veh_Sedan_01_Bonnet_04");
                    var mesh = LoadByGuid<Mesh>(SedanBonnet01MeshGuid);
                    if (bonnet != null && mesh != null && bonnet.TryGetComponent<MeshFilter>(out var mf)) mf.sharedMesh = mesh;
                    else Debug.LogWarning("[CarExpert] Sedan_04: bonnet or SM_Veh_Sedan_01_Bonnet_01 mesh not found.");
                    break;
                }
                case "Muscle_03":
                    // headlights in place of the removed front bumper's light covers
                    AddCylinder(t, "Cylinder", new Vector3(0.84f, 0.736f, 2.536f));
                    AddCylinder(t, "Cylinder (1)", new Vector3(-0.84f, 0.736f, 2.536f));
                    break;
            }
        }

        /// <summary>
        /// The presets put two solid convex blocks (front and rear half) on the body, which fill the cabin, the engine
        /// bay and the trunk. Every car gets one collider with the body's exact shape instead. Bumpers and tyres keep
        /// theirs; the drive copy replaces all colliders with its own box.
        /// </summary>
        private static void UseExactBodyCollider(GameObject body)
        {
            if (!body.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null)
            {
                Debug.LogWarning($"[CarExpert] {body.name}: no body mesh; colliders left as they are.");
                return;
            }
            foreach (var c in body.GetComponents<Collider>()) Object.DestroyImmediate(c);
            var exact = body.AddComponent<MeshCollider>();
            exact.convex = false;
            exact.sharedMesh = mf.sharedMesh;
        }

        private static void AddCylinder(Transform parent, string name, Vector3 localPosition)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = Vector3.one * 0.15f;
        }

        private static T LoadByGuid<T>(string guid) where T : Object
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<T>(path);
        }

        // ------------------------------------------------------------------ garage car

        private static void SetupGarageCar(GameObject car, string prefix, string displayName)
        {
            var t = car.transform;
            var all = t.GetComponentsInChildren<Transform>(true);

            var audio = car.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;

            var model = car.AddComponent<CarModel>();
            model.DisplayName = displayName;

            // ---- doors, hood, trunk / tailgate
            var doors = all.Where(x => DoorRx.IsMatch(x.name) && x.GetComponent<MeshFilter>() != null).ToList();
            bool fourDoor = doors.Count > 2;
            foreach (var door in doors)
            {
                string code = DoorRx.Match(door.name).Groups[1].Value;
                bool left = door.localPosition.x < 0f; // by position: some presets turn a door around
                string label = code switch
                {
                    "LF" => "Front Left", "RF" => "Front Right", "LR" => "Rear Left", "RR" => "Rear Right",
                    "L" => fourDoor ? "Front Left" : "Left", _ => fourDoor ? "Front Right" : "Right",
                };
                // hinged at the front edge (mesh behind the pivot) unless the mesh lies in front of it
                bool frontHinge = CarOffset(door).z <= 0f;
                float angle = (left ? DoorAngle : -DoorAngle) * (frontHinge ? 1f : -1f);
                var part = Hinged(door, $"{label} Door", Vector3.up, angle, audio);
                SetupWindow(part, label, audio);
            }

            foreach (var hood in all.Where(x => BonnetRx.IsMatch(x.name)))
                // the edge away from the hinge lifts: front edge if the mesh lies in front of the pivot
                Hinged(hood, "Hood", Vector3.right, CarOffset(hood).z >= 0f ? -HoodAngle : HoodAngle, audio);

            foreach (var boot in all.Where(x => BootRx.IsMatch(x.name)))
                Hinged(boot, "Trunk", Vector3.right, CarOffset(boot).z <= 0f ? TrunkAngle : -TrunkAngle, audio);

            foreach (var gate in all.Where(x => TailgateRx.IsMatch(x.name)))
                // hinged at the bottom (mesh above the pivot): the top swings back and down
                Hinged(gate, "Tailgate", Vector3.right, CarOffset(gate).y >= 0f ? -TailgateAngle : TrunkAngle, audio);

            // ---- factory body colour (off = the texture's own colour; [K] in the test bay)
            car.AddComponent<CarBodyColor>();

            // ---- wash, paint, sanding
            var surface = car.AddComponent<CarSurface>();
            var so = new SerializedObject(surface);
            so.FindProperty("startDirt").floatValue = StartDirt;
            so.ApplyModifiedPropertiesWithoutUndo();

            // ---- UV inspection demo: hood factory, a local repaint on a left door, a full repaint on a right door,
            //      body filler on the trunk / tailgate
            var bonnet = all.FirstOrDefault(x => BonnetRx.IsMatch(x.name));
            if (bonnet != null) Panel(bonnet, "hood", PaintCondition.FactoryPaint);
            var leftDoor = doors.Where(d => d.localPosition.x < 0f).OrderByDescending(d => d.localPosition.z).FirstOrDefault();
            if (leftDoor != null)
            {
                var b = MeshBounds(leftDoor);
                Region(Panel(leftDoor, "door_left", PaintCondition.LocalRepaint), "UV_LocalRepaint", PaintMaskKind.Repaint,
                    b.center + Vector3.down * (b.size.y * 0.12f),
                    new Vector3(Mathf.Max(0.7f, b.size.x * 2f), b.size.y * 0.45f, b.size.z * 0.5f), 0.45f);
            }
            var rightDoor = doors.Where(d => d.localPosition.x > 0f).OrderByDescending(d => d.localPosition.z).FirstOrDefault();
            if (rightDoor != null) Panel(rightDoor, "door_right", PaintCondition.FullRepaint);
            var rear = all.FirstOrDefault(x => BootRx.IsMatch(x.name)) ?? all.FirstOrDefault(x => TailgateRx.IsMatch(x.name));
            if (rear != null)
                Region(Panel(rear, "trunk", PaintCondition.BodyFillerAndRepaint), "UV_BodyFiller", PaintMaskKind.BodyFiller,
                    MeshBounds(rear).center, Vector3.one * 0.45f, 0.5f);

            // ---- rust: starts on a right door, moves to a random door / hood / trunk every Play
            var rustPanel = rightDoor ?? leftDoor ?? bonnet;
            if (rustPanel != null)
            {
                var go = new GameObject("Rust Repair Spot");
                go.transform.SetParent(rustPanel, false);
                go.transform.localPosition = MeshBounds(rustPanel).center;
                go.transform.rotation = Quaternion.LookRotation(rustPanel.localPosition.x > 0f ? Vector3.left : Vector3.right, Vector3.up); // +Z into the car
                go.transform.localScale = new Vector3(0.5f, 0.34f, 0.5f);
                var spot = go.AddComponent<RustRepairSpot>();
                var rso = new SerializedObject(spot);
                rso.FindProperty("displayName").stringValue = "Rust";
                rso.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static VehicleHingedPart Hinged(Transform t, string label, Vector3 axis, float angle, AudioSource audio)
        {
            EnsureCollider(t.gameObject);
            var part = t.gameObject.AddComponent<VehicleHingedPart>();
            part.DisplayName = label;
            part.HingeAxis = t.InverseTransformDirection(axis).normalized; // axis given in car space
            part.OpenAngle = angle;
            SetObject(part, "audioSource", audio);
            return part;
        }

        /// <summary>The door's biggest glass slides down into the door; small fixed quarter glasses stay.</summary>
        private static void SetupWindow(VehicleHingedPart door, string label, AudioSource audio)
        {
            var glass = door.GetComponentsInChildren<MeshFilter>(true)
                .Where(mf => mf.transform != door.transform && mf.name.Contains("_Glass") && mf.sharedMesh != null)
                .OrderByDescending(mf => { var s = mf.sharedMesh.bounds.size; return s.y * Mathf.Max(s.x, s.z); })
                .FirstOrDefault();
            if (glass == null)
            {
                Debug.LogWarning($"[CarExpert] {door.name}: no door glass found; no window.");
                return;
            }
            EnsureCollider(glass.gameObject);
            var window = glass.gameObject.AddComponent<VehicleWindow>();
            window.DisplayName = $"{label} Window";
            window.LowerDirection = Vector3.down;
            float height = Vector3.Scale(glass.sharedMesh.bounds.size, glass.transform.lossyScale).y;
            window.TravelDistance = Mathf.Clamp(height * 0.95f, 0.2f, 0.45f);
            // the lowered glass is cut off at the sill, so it can't be seen through the door card
            glass.gameObject.AddComponent<WindowSillClip>().Bake(glass.sharedMesh, -window.LowerDirection);
            SetObject(window, "audioSource", audio);
        }

        private static PanelPaintInspection Panel(Transform t, string id, PaintCondition condition)
        {
            var panel = t.gameObject.AddComponent<PanelPaintInspection>();
            panel.PanelId = id;
            panel.Condition = condition;
            return panel;
        }

        private static void Region(PanelPaintInspection panel, string name, PaintMaskKind kind, Vector3 localPos, Vector3 size, float softness)
        {
            var go = new GameObject(name);
            go.transform.SetParent(panel.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            var region = go.AddComponent<PaintMaskRegion>();
            region.Kind = kind;
            region.Shape = PaintMaskShape.Ellipsoid;
            region.Softness = softness;
        }

        // ------------------------------------------------------------------ drive copy

        /// <summary>Garage-only state doesn't go on the test drive (as with the sedan).</summary>
        private static void StripForDriving(GameObject car)
        {
            foreach (var c in car.GetComponentsInChildren<RustRepairSpot>(true)) Object.DestroyImmediate(c.gameObject);
            foreach (var c in car.GetComponentsInChildren<CarSurface>(true)) Object.DestroyImmediate(c);
            var model = car.GetComponent<CarModel>();
            if (model != null) model.DrivePrefab = null;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// From the part's pivot to the middle of its mesh, in car space (the car is at the origin while building).
        /// Parts can be rotated (the Exotic's right door is turned 180°), so hinge directions are worked out here.
        /// </summary>
        private static Vector3 CarOffset(Transform t) => t.TransformPoint(MeshBounds(t).center) - t.position;

        /// <summary>Bounds of a part's mesh in its own local space.</summary>
        private static Bounds MeshBounds(Transform t)
        {
            var mf = t.GetComponent<MeshFilter>();
            return mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one * 0.5f);
        }

        private static void EnsureCollider(GameObject go)
        {
            if (go.GetComponent<Collider>() != null) return;
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
        }

        private static void SetObject(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Vector3 GroundPointInView()
        {
            var view = SceneView.lastActiveSceneView;
            Vector3 p = view != null ? view.pivot : Vector3.zero;
            if (Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out var hit, 60f)) p = hit.point;
            else p.y = 0f;
            return p;
        }
    }
}
