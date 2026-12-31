# CarExpert – Core Mechanics (fresh start)

A self-contained starting point: first-person movement, look-at highlight, and
openable car parts (doors, windows, trunk, hood). Everything lives in
`Assets/CarExpert` in its own assembly (`CarExpert.Runtime`), so it doesn't depend
on the older scripts in `Assets/Scripts`.

## Quick test

1. Open the project and wait for scripts to compile.
2. Menu **Tools > CarExpert > Build Demo Scene**.
3. Press **Play**.

| Key | Action |
|---|---|
| W A S D | Move |
| Mouse | Look |
| Shift | Sprint |
| Space | Jump |
| C / Left Ctrl | Crouch (hold) |
| E | Interact with the highlighted object; pick up / put down trash bags and boxes |
| Left click (carrying) | Throw the trash bag or box you carry |
| E on a garage prop | Move it: E / left click puts it down (green = fits), mouse wheel / R turn it, right click puts it back |
| F | UV flashlight on / off |
| 1 / 2 / 3 / 4 | Hands / Paint Gun / Washer / Orbital Sander |
| 5 / 6 / 7 | Vinyl Wrap / Heat Gun / Window Tint (added to the player automatically) |
| 9 | Dent Puller (added automatically): hold LMB on a dent, pull the mouse towards you, let go in the green |
| Left mouse (hold) | Spray with the equipped tool |
| R / Shift+R | Paint gun: next / previous color (20 colors) |
| Mouse wheel | Paint gun / washer: spray size (a ring on the car previews the area) |
| Q / Right mouse | Washer: switch Foam / Water |
| Esc / Left click | Release / capture the mouse |

## Scripts

| Script | What it does |
|---|---|
| `Player/FirstPersonController` | CharacterController movement, mouse look, sprint, jump, crouch (won't stand up under a ceiling). |
| `Player/PlayerInteractor` | Ray from the camera; highlights what you're looking at, shows `[E] Open Front Left Door`, calls `Interact()`. |
| `Core/Interactable` | Base class for anything interactable. Has `DisplayName` and the highlight toggle. |
| `Core/Highlighter` + `Resources/CarExpertOutline*.shader` | Outline-only selection (stencil mask + pixel-width outline, URP). Nested focusable interactables (e.g. a handle inside a door) are outlined separately. |
| `Vehicle/VehiclePartSwitch` | A control (e.g. door handle) that operates another part. The sedan and demo car raise/lower each window from its door handle. |
| `Vehicle/VehicleMovingPart` | Shared open/close animation, lock, "requires X open first", sounds, `onOpened` / `onClosed` events. |
| `Vehicle/VehicleHingedPart` | Doors, trunk, hood. Rotates around a hinge axis. |
| `Vehicle/VehicleWindow` | Glass that slides down/up. |
| `Core/RendererOverlays` | Layers temporary materials (outline, UV glow) on renderers and restores the originals exactly. |
| `Inspection/UVFlashlight` | Hand-held UV light (F). Drives the glow from its Spot Light's position, direction, range and angles. |
| `Inspection/PanelPaintInspection` | Paint condition + masks for one body panel. |
| `Inspection/PaintMaskRegion` | Soft 3D volume marking a local repaint or body filler area on a panel. |
| `Resources/CarExpertUVFluorescence.shader` | Additive fluorescence overlay (URP). |
| `Surface/CarSurface` + `Resources/CarSurfaceBrush.compute` + `Resources/CarExpertCarSurface.shader` | Per-car dirt / foam / wetness / sprayed paint. |
| `Tools/PlayerToolbelt`, `SprayTool`, `PaintSprayGun`, `CarWasher` | Number-key toolbelt and the spray tools. |
| `Tools/OrbitalSander`, `Repair/RustRepairSpot`, `Resources/CarExpertRustRepair.shader` | Rust repair: sand → bare metal → paint. |
| `Customization/CarFilms`, `Tools/VinylWrapTool`, `HeatGun`, `WindowTintTool`, `ExtraToolsBootstrap` | Vinyl wrap films (with air bubbles), heat gun, window tint. |
| `Dents/CarDents`, `Tools/DentPullerTool`, `Resources/CarExpertDent.shader` | Dents in the panels and the suction cup that pulls them out. |
| `Cleanup/AbandonedGarage`, `RoomGrime` + `Resources/CarExpertGrime.shader` | Dirty, messy garage at the start of Play, with a checklist. |
| `Placement/GarageArea`, `PlaceableItem`, `PlayerPlacer` + `Resources/CarExpertPlacementGhost.shader` | Moving garage props inside the garage with a green / red fit preview. |
| `Driving/*` | Test drive: `VehicleDriveController` (WheelCollider physics, automatic P/R/N/D), `VehicleDriveInput`, `SteeringWheelAnimator`, `DashboardGauges`, `DriverCamera`, `TestDriveHud`, `TestDriveSession` / `TestDriveLauncher` (garage ↔ test drive). |

## More cars (Polygon Street Racer presets)

Every car preset in `Assets/PolygonStreetRacer/Cars` can become a CarExpert car with the sedan's features.

1. **Tools > CarExpert > Cars > Build Car Prefabs**. For each preset it saves
   `Vehicles/Cars/CarExpert_<Car>.prefab` (garage) and `Vehicles/Cars/Drive/CarExpert_<Car>_Drive.prefab` (test drive).
   The presets themselves are not changed. Run it again after adding presets.
   Muscle 03 is built twice: `CarExpert_Muscle_03` (no front bumper or spoiler, extra headlights) and
   `CarExpert_Muscle_03_01` (with the front bumper and spoiler). Extra cars like this are listed in `Variants` in
   `Editor/CarPrefabBuilder.cs`, with their edits in `RemovedParts`.
   The body gets one collider with its exact shape instead of the preset's two solid blocks, so there is no need to
   change the mesh colliders by hand after a build.
2. **Tools > CarExpert > Cars > Add Car Test Bay To Scene** puts a *Car Test Bay* where the Scene view looks (blue box =
   car size, the line points to the front). Move it to a free spot and save the scene.
3. Press Play. The bay shows one car at a time; **[** and **]** switch to the previous / next car. The label at the top
   shows which car it is. Each new car starts fresh.

Each car gets:
- doors, hood and trunk (the Ute: tailgate) that open with **E**. The hinge side and direction come from each
  part's mesh, so check them on every car.
- door windows that go down with **E**: aim at the glass. These cars have no separate door handles.
- `CarSurface` starting dirty (0.6): wash, paint gun, sander.
- UV paint demo: a local repaint on the front left door, a full repaint on the right door, and body filler on the
  trunk or tailgate.
- a rust patch that moves to a random door, hood or trunk every Play.
- vinyl wrap, heat gun and window tint (added at runtime, as on the sedan).
- **T** test drive in the same car: `CarModel` points at its drive prefab, which replaces the sedan on the test track.
  Steering wheel, gauges (when the car has two dials) and the driver's eye are set up from the car's own parts.
- a factory body colour (`CarBodyColor`): in the test bay press **K** for a colour picker, or tick *Use Custom Color*
  on the car in the Inspector. The colour replaces the top half of the car's texture (the pack's body-colour area) in
  a copy made for that car only; lights, trim and plates keep their colours, and no texture files are changed.
  The test drive car gets the same colour.

### Poly Universal Pack cars

**Tools > CarExpert > Cars > Build Poly Universal Cars** builds the polyperfect Poly Universal Pack city cars listed in
`Cars` in `Editor/UniversalCarBuilder.cs` (Modern, Sport, Roadster Cabrio, Pickup; the pack's Taxi, Police, Cargo Van,
Ambulance, Firetruck and School Bus build too if added there) as `Vehicles/Cars/CarExpert_Universal_<Car>.prefab`,
with the same features as the Polygon cars. The pack's cars are put together differently, so the builder first:
- splits the window glass and the lights out of the door, trunk and body meshes into child objects (`_Door_LF_Glass`,
  `_Body_Glass`, `_Body_Lights`), so the windows go down and can be tinted, and paint stays off them;
- renames the parts to the Polygon names (`_Body`, `_Door_LF`, `_Boot`, `_Wheel_fl`, `_SteeringW`...), working out the
  side and front / rear from where each part is (some of the pack's names are wrong);
- moves the pivots of the side doors (front edge), trunk (top front edge), pickup tailgate (bottom edge) and wheels
  (middle). Sliding, folding and rear doors stay shut (vans, ambulance, bus). Parts that stay shut are named `_Body_...`, so they still take paint,
  dirt and wash;
- marks the faces that show the body colour (in the mesh's UV3), so paint, sanding, rust and vinyl go exactly there,
  like the body-colour area of the Polygon cars' texture. The body colour is the part of the pack's texture that changes
  between its colour variants (`atlas-universal-albedo-a`, `-b`...), so black trim, chrome and the interior stay as they are.
The custom body colour (**K** in the test bay, `CarBodyColor`) works too: it recolours every texel with the body
colour in a copy of the car's texture (`Match Body Color`, with the UV of a body face the builder found).
The changed meshes are saved in `Vehicles/Cars/Meshes/Universal_<Car>_Meshes.asset`; the pack is not changed.
Of the pack's cars only the roadster has a separate hood (the pack calls it a trunk), with a luggage space below it. Modern, Sport and Pickup get theirs from our own models in
`polyperfect/Poly Universal Pack/- Meshes/Cars/with-hood` (`car-modern.fbx`, `car-sport-modern.fbx`, `car-pickup-modern.fbx`):
the pack's model with the hood separated from the body in Blender. The builder takes only the body and the hood from them and adds
an underside to the hood. To give another car a hood, put a model named like the car there and build again. Under the
hood it makes a dark engine bay from the hood's outline and puts the Polygon Sedan's engine in it (so build the Polygon cars
first), with a radiator and a battery from the Polygon pack. They are only for looks. These cars have no dashboard dials; the roadster has no door windows.

## Cleaning up trash

Look at a trash bag or cardboard box and press **E** to pick it up. Carry it to the skip, look at the skip and press **E**:
it drops in and disappears. **Left click** throws it where you look: thrown into the skip's opening, it disappears too.
**E** anywhere else puts it down, and taking a tool puts it down too.

**Setup.** Select bags and boxes (in the Hierarchy or as prefabs in the Project window) and choose
*Tools > CarExpert > Cleanup > Make Trash Item*; select the skip and choose *Make Skip* (also in the right-click menus).
- For an asset-pack prefab this saves a prefab variant in `Assets/CarExpert/Prefabs/Cleanup/` with the components, and
  switches the selected scene objects to it. The asset pack itself is not changed. Place new trash from those variants.
- Trash items get `TrashItem`, a kinematic `Rigidbody` (they stay as placed until picked up) and convex colliders.
- Skips get `TrashSkip`, a kinematic `Rigidbody` and a child trigger box *Opening*: its top is just above the rim and its
  bottom is where items disappear. The size is a guess for unknown models; adjust the box in the prefab.
- Child meshes with *lid* in the name are listed as *Lids* on `TrashSkip`: they swing open while the player carries
  trash within 4 m, and close again. Models without colliders (like `dumpster-lids.fbx`) get a box collider.
- Static is turned off, so the objects can move.

## Moving garage props

The furniture and other loose props in the garage can be moved around inside it.

1. Select the garage building and use **Tools > CarExpert > Garage > Add Garage Area**. A cyan box sized to the building
   appears: change its *Size* (and turn it) so it covers the inside of the garage. Moved props have to stay completely
   inside it (several areas can be used for an odd-shaped garage).
2. **Tools > CarExpert > Garage > Make Garage Props Movable...** lists the loose props inside the area (not cars, trash,
   skips, doors or the building). Flat floor pieces, things poking out of the area and things hanging up high start
   unticked. Click a name to select it, tick what the player may move and press *Make Movable*. This adds
   `Placement/PlaceableItem`, gives each visible mesh a collider of the same shape (the asset packs' `_Convex`
   colliders are one solid block around a whole shelf unit or workbench, so nothing could stand on its shelves) and
   unticks Static (batched meshes can't move). Props marked earlier get the same colliders when Play starts.
   Save the scene.
3. In Play mode, aim at a prop and press **E**. It follows your aim over the floor or the surface you aim at, tinted
   **green** if it fits there and **red** if it touches something or would leave the garage. It never jumps to a wall or to
   another place by itself. It is turned straight along the garage's walls when picked up, however crooked it stood.
   **E** or left click puts it down (only when green), mouse wheel turns it 15°, **R** /
   **Shift+R** 90°, right click or **Q** puts it back where it was. Everything standing on it moves with it: the articles on a shelf unit's shelves, the
   tools on a workbench, a PC on a desk, trash bags and boxes too (and things standing on those).
   Big things ignore smaller loose ones under the crosshair: a cabinet stays on the floor and turns red next to a gas can.
   Pressing **E** while it's red says what is in the way.

If a prop that is already in the garage sticks out of the Garage Area, the area grows over it when Play starts (the
Console says so), so it can always be put back where it was; make the area fit the garage to fix it for good.
Baked lighting and shadows don't move with a prop. Trash bags and boxes keep their own pick up / throw rules.

## Abandoned garage (dirty, messy start)

Play starts in an abandoned garage: filthy walls, floor and ceiling, props lying around, trash bags and boxes everywhere.
A checklist at the top left shows what is left:
- **Wash the floor / walls:** washer (**3**) in **WATER** mode (**Q**). Foam does nothing here. Mouse wheel = bigger jet.
  Small leftover spots fade away by themselves; bigger dirty patches stay until they are washed. The ceiling doesn't count; it becomes clean when the whole list is done.
- **Put things in place:** **E** picks a prop up, and one that fell over stands up again. It counts wherever you put it down.
- **Trash into the skip:** only the trash that was added inside the garage counts.

The paint roller doesn't paint a dirty wall: wash it first.

**Setup:** with a *Garage Area* and movable props in the scene, use **Tools > CarExpert > Garage > Start With Abandoned Garage**
and save the scene. It adds `AbandonedGarage` to the Garage Area. Untick that component to start tidy.
- The mess is made when Play starts, a different one every time (**Seed** = always the same one). The scene itself keeps its
  tidy layout, so place the props where they belong. Trash is copied from the trash items already in the scene.
- Furniture stays near its place; if there is no room to push it about it stays where it is. Tool boards on a wall stay too.
- **Building** empty = the big pieces with colliders in the Garage Area get dirty. Only what can be seen from inside does.
- `Cleanup/RoomGrime` keeps the dirt in a 3D grid in front of the surfaces, `Resources/CarExpertGrime.shader` draws it over
  the building's own materials (they are not changed).

## Town life (people and traffic)

`TownLife` puts random people on the sidewalks and random vehicles on the roads each time the game starts. In the
BobTown scene it is the object **Town Life**: set how many (`People Count`, `Vehicle Count`) and which prefabs there.

- **People** walk to random places over the sidewalks, look before they cross at a crossing, step aside for each other
  and look at the player when close. Any humanoid character works; no animation files are needed (`PersonPose` moves
  the bones).
- **Vehicles** drive on the right, take a random road at each junction (one vehicle at a time, first come, first served)
  and brake for vehicles, people, the player and things on the road. Any vehicle works whose wheels are separate
  objects with "wheel" in the name. Long ones (over 6.4 m) stay on roads that form a loop.
- **Drivers** sit behind the steering wheel of the model (an object with `SteeringW` or `Steering_Wheel` in its name; without
  one the vehicle drives empty). They hold and turn the wheel and look at the player when close. `Drivers` on *Town Life* is
  who can drive. Windows (objects with `Glass` in their name) get clearer glass while playing, so you can see them.
- **Bus**: a vehicle prefab with a `PassengerSeats` component is a bus. People from the `People` list sit on its seats. Fill in
  `Places` (top of the cushion and where they face), `Full` (how many are taken) and the two doors; select the prefab to see
  them. Parts with `Door` in their name open at a stop.
- **Bus stops**: put bus stop signs (an object with `BusStop` in its name) next to a road that is part of a loop, on the side
  the bus drives, 24 m after a junction and 15 m before the next one. Then run **Tools > CarExpert > Town > Add Bus Stops**.
  The bus visits them in turn: people get off in the middle, those who wait get on at the front. `Riding` on *Town Life* is
  how often people take the bus.
- **Roads**: the `RoadNode` objects below *Town Life > Roads* are the junctions, bends and road ends (yellow in the Scene
  view). Move them, or add one and link it, to change where vehicles drive. A road end needs about 5 m of road around it.
- **Sidewalks**: after changing sidewalks, or things on them, run **Tools > CarExpert > Town > Scan Sidewalks** and save.
  It uses objects with `Sidewalk` and `Road_Crossing` in their name. Select *Town Life* to see the result.

### Day and night, clock and tasks
`Tools > CarExpert > Town > Add Day, Night and HUD` puts the object "Day and HUD" in the scene:
- **Day Cycle**: the time. `Start Hour`, `Day Minutes` (6:00 to 20:00) and `Night Minutes`, `Moon Light`, `Night Brightness`. It moves the
  scene's Directional Light and works on copies, so the scene keeps its look. `DayCycle.Current.Hour / Day / Darkness / SetTime(...)`.
- **Town Lights**: street lamps (found by name: Streetlamp), headlights of the town's vehicles and two lamps in the Garage Area
  switch on when it gets dark.
- **Game Hud**: clock with the day (top right), tasks (top left, `Tab` hides them), "Day 2" in the morning. `Size` makes it bigger.
- **Day Tasks**: a few tasks for every day, after the garage is clean: repair rust, go to a shop, a test drive.

Own tasks: implement `ITaskList` and call `TaskBoard.Add(this)`; the widget shows the first list that isn't finished.
The time stands still during a test drive.

### Border

*Town Border* is an invisible wall at the foot of the mountains, so the player can't climb out and see the empty side. Walking
against it shows one of its `Lines`. After moving mountains, run **Tools > CarExpert > Town > Make Border** and save: it looks
outwards from the roads for objects with `Mountain` in their name. Select it to see the wall in red.

### Shops

A `Shop` has a cashier and real customers. Some of the walking people go in, take something from a shelf, queue, put it on
the counter, wait for the beep and leave with it in their hand. `Shopping` on *Town Life* sets how often people go.

- **Places** are empty child objects: *Door* (on the sidewalk), *Cashier Place*, *Till* (on the counter), *Queue* (the
  first one is at the counter; there are never more customers than queue places) and one place in front of each shelf. The
  blue arrow of a place points where the person looks.
- **Cashier** is any humanoid character, **Goods** are the things people buy. Don't put the cashier's character in the
  people of *Town Life* too, or you meet a twin.
- After moving shelves or places, run **Tools > CarExpert > Town > Scan Shops** and save. `Area` is the box that is scanned:
  it must hold the shop and the way to the *Door*.

### Money and supplies

`Tools > CarExpert > Town > Add Money and Saving` puts the object "Money and Saving" in the scene (`Wallet`, `SaveGame`,
`PauseMenu`). **Without a Wallet everything is free**, like in the demo scenes.

- **Work pays** (amounts on the *Wallet*): a prop put in place $2, trash in the skip $3, clean floor $40, clean walls $60, the
  whole garage $100, a rust spot $60 (once per spot), a dent $20, a task of the day $15.
- **Tools use supplies**, sold by the cashiers (look at one, `E`, then click or press a number):

| Supply | Price | One pack lasts | Shop |
|---|---:|---|---|
| Car paint | $20 | 45 s of spraying | Bob Hardware |
| Sandpaper | $8 | 60 s of sanding | Bob Hardware |
| Wall paint | $15 | 12 m² | Bob Hardware |
| Car shampoo | $6 | 60 s of foam | Bob Service Stop |
| Vinyl film | $30 | 5 panels | Bob Service Stop |
| Tint film | $15 | 4 windows | Bob Service Stop |

  Water, heat gun and dent puller are free. Prices and sizes are in `Supplies.cs`; `Sells` on a *Shop* is what it offers.
- `Free Supplies` on the *Wallet*: the tools never run out, for trying things out.
- From code: `Wallet.Current.Earn(20, "Tip")`, `Spend(...)`, `Supplies.Use(Supply.CarPaint, seconds)`.

### Saving

The game saves by itself every minute and when it closes, and goes on there the next time. `Esc` opens the pause menu:
continue, save, new game, save and quit.

- Saved: money, supplies, day and time, tasks, where the player stands, the garage (dirt, props, trash), painted walls, and
  every car's dirt, paint, rust, dents, films and colour. Not saved: people and traffic, open doors, foam, puddles.
- **In the editor Play also goes on from the saved game.** For a fresh start: `Tools > CarExpert > Town > Delete Saved Game`, or
  switch off `Continue Saved Game` on *Save Game*. The editor and a build have separate saved games.
- Files: `SavedGames/<scene>.save` in `Application.persistentDataPath`, with `.before` = an older one, used if the file is damaged.
- After adding or renaming props or cars in the scene, an old saved game still loads; the new things are as in the scene.

### Building the game

Movable props get their exact shape for touching when the game is built (`BuildPreparer`, automatic), because a build can't
read the models of the asset packs. The first scene in *Build Profiles* is the one that starts.

## UV paint inspection

Turn the UV flashlight on with **F** and sweep it over the car. Repaired paint fluoresces
purple/blue, only inside the beam. Factory paint stays unchanged.

| Condition | Glows | Default strength |
|---|---|---:|
| Factory Paint | nothing | 0 |
| Local Repaint | only its Repaint mask regions | 0.45 |
| Full Repaint | the whole panel | 0.75 |
| Body Filler + Repaint | filler regions strongest (bluer), plus the repaint around them | 1.5 (filler) |

The demo sedan (Create Sedan Prefab) is set up as: Hood = Factory, Front Left Door = Local Repaint,
Front Right Fender = Full Repaint, Rear Left Door = Body Filler + Repaint. Every other panel is Factory.

### How it works
- The flashlight sends its beam (world position, direction, range, spot angles, intensity) to shaders as globals every frame.
- While it's on, each non-factory panel gets one extra **shared** material (`CarExpert/UVFluorescence`) layered on top of its own.
  Per-panel data (condition strengths, mask regions) goes in a MaterialPropertyBlock, so no materials are instanced and nothing is
  allocated per frame. When the light turns off, the extra material is removed and the panel is exactly as before.
- Cone edges fade smoothly (inner → outer spot angle), brightness falls off with range, and surfaces facing away from the beam glow less.

### Setting up a panel
1. Select the panel's GameObject (the one with the MeshRenderer, e.g. a door) → **Add Component → Panel Paint Inspection**.
2. Set **Panel Id** (for game logic / reports) and **Condition**.
3. **Local Repaint** or **Body Filler + Repaint**: right-click the panel → **CarExpert → Add Repaint Mask Region** / **Add Body Filler Mask Region**.
   Move, rotate and scale the new child over the area. Its scale is the region's size; the purple/blue gizmo shows it.
   **Softness** controls the soft edge. Up to 8 regions per panel.
4. **Body Filler + Repaint**: **Filler Repaint Whole Panel** on = whole panel repainted around the filler; off = only the Repaint regions.
5. Optional: **Intensity Multiplier** fine-tunes a single panel. Global colours and strengths are on the flashlight (**Settings**).

Texture masks (UV0, red channel) are also supported, but only on meshes with a real UV unwrap. The Polygon Street Racer
sedan's faces all map to single swatches of a colour atlas, so use mask regions on it.

Other tools:
- **Tools > CarExpert > UV Inspection > Add UV Flashlight To Player**: adds the flashlight to the player in the open scene.
- **Tools > CarExpert > UV Inspection > Apply Demo Paint Conditions (Selected Sedan)**: applies the demo setup to a selected sedan.

From code: `panel.Condition = PaintCondition.FullRepaint;`, `panel.IsRepaired`, `UVInspection.RegisteredPanels`, `flashlight.SetOn(true)`.

## Using a real car model

**Doors / trunk / hood**
1. The part's **pivot must sit on the hinge**. If your model's pivot is somewhere else:
   create an empty GameObject at the hinge, then drag the door mesh under it.
2. Add `VehicleHingedPart` to the pivot object (the one at the hinge).
3. Set **Hinge Axis**: doors `(0,1,0)`, trunk/hood `(1,0,0)`. **Open Angle**: e.g. 70 for doors, 75 for the trunk, -60 for the hood.
   Select it to see the swing arc in the Scene view. If it swings the wrong way, flip the sign.
4. Make sure the mesh (or a child) has a **Collider**, otherwise the player's ray can't hit it.

**Windows**
1. Make the glass a **child of its door** so it swings with the door.
2. Add `VehicleWindow` + a Collider to the glass.
3. Set **Lower Direction** (usually `(0,-1,0)`) and **Travel Distance** (~0.4 m).

**Optional**
- `Is Locked`: the part can't be opened (the prompt shows "Locked").
- `Requires Open`: e.g. drag the hood here on an oil-cap part so it only works with the hood open.
- `Audio Source` + `Open Clip` / `Close Clip` for sounds.
- `onOpened` / `onClosed` UnityEvents, e.g. to turn on the interior light when a door opens.

From code: `part.Open()`, `part.Close()`, `part.Toggle()`, `part.SetOpenImmediate(true)`, `part.IsOpen`.

## Adding new interactables

```csharp
using CarExpert.Core;
using CarExpert.Player;

public class Horn : Interactable
{
    [SerializeField] AudioSource source;
    public override string GetPrompt() => $"Use {DisplayName}";
    public override void Interact(PlayerInteractor interactor) => source.Play();
}
```

## Paint gun and car washer

The demo scene has a second sedan, **Sedan_WashPaintTest**, to the right of the first one. It starts dirty.
Only cars with a **Car Surface** component react to the paint gun and washer. Each car keeps its own state.
In the demo scene every sedan has one: the wash test sedan starts dirty, the others start clean (**Start Dirt** = 0) but can be painted.
For an existing scene, **Tools > CarExpert > Wash & Paint > Make All Sedans Paintable (Clean)** adds a clean Car Surface to every sedan that lacks one.

- **Paint Gun (2)**: hold LMB to spray; paint builds up the longer you hold. 20 colors: **R** / **Shift+R**.
  **Mouse wheel** makes the spray bigger or smaller (paint gun and washer); a ring on the car shows the area it will cover
  before you spray (paint color for the gun, white for foam, blue for water).
  The first one, **Factory Charcoal** rgb(53, 56, 60), is the sedan's original color. Use your own list via **Custom Palette** on the gun. Only body panels take paint (not glass, lights or tyres), and fresh paint covers dirt.
- **Washer (3)**: **Q** or RMB switches mode.
  - **Foam** covers the car in foam, which loosens dirt (it removes very little on its own).
  - **Water** rinses foam away and removes dirt. Where you foamed first, the dirt leaves
    together with the foam: once the foam is rinsed off, that spot is fully clean. Without foam it cleans slowly.
    It leaves the car wet.
- Wet surfaces look darker and glossy, then dry over ~25 s. Untouched foam slowly settles, but the dirt under it
  stays loosened until you rinse it.
- **Under the UV light** (F), sprayed paint counts as a repaint and glows with the repaint color.
  The glow scales with paint coverage, so thin coats glow less. Dirt or foam on top blocks it.
  Strength: **Sprayed Paint** in the flashlight's Settings.

### How it works
- `CarSurface` (on the car root) creates two small 3D textures that cover the car (~3 cm cells):
  dirt / foam / wetness, and paint color / coverage. A compute shader (`CarSurfaceBrush.compute`) sprays into them.
  This works on atlas-UV cars, where a texture painted onto the car's UVs can't hold paint or dirt.
- A shared overlay material (`CarExpert/CarSurface`) is layered on the car's renderers via `RendererOverlays` and draws
  paint, dirt, a wet sheen and foam on top. The car's own materials and textures are never modified.
- Doors, hood and trunk keep their paint and dirt when opened, because each part samples the volume in its closed pose.

### Dirty wash water on the floor
- Rinsing a dirty car sends brown water to the floor: a moment later it drips off under the car and slowly spreads
  outwards as a muddy puddle with uneven edges. Rinsing a spot that's already clean only sends clear water, and foam sends less water.
- Spray the floor with the washer in **WATER** mode to clean it. The jet washes the dirt away and leaves a clean wet film that dries in about 20 s.
  The size ring also shows on the dirty water. It also works on a floor slab without a collider that lies on the
  ground (an imported garage, for example): the water shows on the slab you see (`Washing/FloorSurface`).
- Muddy puddles take minutes to dry, and the dried mud stays as a stain until it's washed away.
- `WashRunoff` is added to the car automatically. It keeps a rough copy of how dirty each part still is,
  so the water's colour follows the actual washing. `DirtyWaterFloor` simulates the water on a grid a few metres
  around the car and draws it with an overlay (`CarExpert/DirtyWater`), so the floor's material isn't changed. No scene setup is needed.

### Setup on another car
- **Tools > CarExpert > Wash & Paint > Add Test Sedan To Scene**: adds the test sedan to the open scene.
- **Tools > CarExpert > Wash & Paint > Add Tools To Player**: adds the toolbelt, paint gun and washer to the player.
- **Tools > CarExpert > Wash & Paint > Add Car Surface To Selected Car**: adds `CarSurface` to any car root.
  Its **Renderers** name patterns pick which parts get dirt and which can be painted. Its **Start Dirt** sets how dirty the car starts.
- `carSurface.ResetSurface()` (or the component's context menu) makes the car dirty again and removes sprayed paint.

Notes: needs compute shader support (any DX11+ GPU). Thin panels share cells, so the inside of a door gets the same paint or dirt as its outside.

## Rust repair

Loop: **rusty panel → sand (4) → bare metal → paint (2) → repaired**.

Test car: **Sedan_RustRepairTest**, a clean sedan (no dirt) left of the UV demo sedan, with a rust patch on a **random panel** (a door, the hood or the trunk) at a random spot, re-rolled every Play.
Add it to the open scene with **Tools > CarExpert > Rust Repair > Add Clean Rust Test Sedan To Scene**, which also gives
the player any missing tools. **Build Demo Scene** includes it.

1. Equip the **Orbital Sander (4)**, go up close and hold **LMB** on the rust. The sander moves onto the contact point.
   Rust fades gradually under the pad and reveals bare metal with sanding swirls. Only the rusty area responds.
2. When the rust is gone (bar reaches 100%), equip the **Paint Gun (2)** and spray the bare metal.
   The patch takes the selected gun color (pick **Factory Charcoal** to match the car), and the metal disappears.
   Until the rust is gone the gun does nothing there.
3. Full coverage = **repaired**. Under the UV light the fresh paint glows like any repaint.

The sander works **anywhere on the body** too. Under the pad it takes off, in order: dirt, sprayed paint, then the
factory paint, down to **bare grey metal** (with a primer-grey feathered edge). Paint it again with the Paint Gun (2).
On a painted or repaired rust patch it strips the new paint back to bare metal, ready to repaint in any color.
Tune the speeds with **Paint Strip Rate** and **Metal Expose Rate** on the Orbital Sander.

A progress bar under the crosshair shows sanding / painting progress while you aim at the patch.

### Adding rust to another panel
- Select the panel (the GameObject with the MeshRenderer), then right-click → **CarExpert → Add Rust Repair Spot**.
  It's placed at the panel's center, facing the way the Scene view camera looks.
- Move and scale it like a decal. Its X/Y size is the patch size, and its **+Z must point into the panel** (the gizmo line shows +Z).
- Set **Display Name** (shown in the progress bar). No color setup is needed: painting reveals the panel's own material.
- **Random Placement Every Play** (on by default) moves the patch to a random panel matching **Decayable Part Pattern**
  (doors, hood, trunk) at a random spot where the whole patch fits; panels without a patch are preferred.
- The rust gets a **new random shape and size every Play** (turn off **New Shape Every Play** to use the fixed **Seed**).
  In Play mode, the component's context menu **Reset Rust (New Shape)** re-rolls it instantly. **Coverage** and **Edge Noise** shape the patch.
- Optional: `onRustRemoved` / `onRepaired` events and `ResetRust()` are available for game logic.
- **Tools > CarExpert > Rust Repair > Add Rust Spot To Test Sedan**: adds the demo patch to `Sedan_WashPaintTest`.
- **Tools > CarExpert > Wash & Paint > Add Tools To Player** now adds only the missing tools, including the sander.

How it works: each spot keeps a small mask texture (rust left / paint / area, ~300 px per meter) on the CPU,
so progress is exact. A shared overlay (`CarExpert/RustRepair`) projects it onto the panel like a decal, only on faces
looking out of the panel. The panel's own material is never changed.

## Dent pulling

Every car with a `CarSurface` gets 3-5 dents in its doors, hood and trunk, in new places every Play (no scene changes).
No two look the same: smooth hollows with irregular, stretched outlines, a deepest point off to one side, different depths.
The metal around a dent stays flat.

1. Take the **Dent Puller (9)**. Every dent left on the car you look at has a small orange mark (faint = on the other side).
2. Aim at a dent and **hold LMB**: the cup sticks on (and wipes its spot clean).
3. **Pull the mouse towards you.** The tension meter rises and the metal comes out a little, but it keeps pulling back.
4. **Let go while the needle is in the bright green** and the whole dent pops out in one pull. Around the green the metal fights
   and the needle shakes in and out of it, so wait for the right moment. Big, deep dents have the green higher up.
   The **darker green** above and below it takes out only half of the dent, so it needs another pull.
   Miss both and nothing changes: try again. At the top of the meter the cup slips off.
   *Vibration*, *Green Size*, *Dark Green Size* and *Dark Green Amount* on `DentPullerTool` make it harder or easier.

- Put `CarDents` on a car yourself to change the number, size, stretch and depth of its dents (*Count* 0, 0 = none). Its context menu
  *New Dents* makes new ones in Play mode. The speeds and zone sizes are on `DentPullerTool`.
- The test drive car gets the same dents that are left on the garage car.
- How it works: `CarExpertDent.shader` is an overlay that works out how the light would change if the panel were pushed
  in there, and darkens / brightens whatever is on it (paint, rust, vinyl, dirt). The car's meshes are not changed.
  The sounds are made in code.

## Vinyl wrap and window tint

The player gets three more tools automatically when Play starts (no scene changes): **Vinyl Wrap (5)**, **Heat Gun (6)**
and **Window Tint (7)**.

- **Vinyl Wrap (5):** **R / Shift+R** picks a film (12: gloss / matte / satin colours, carbon fiber, woodland camo,
  brushed aluminium, mirror and gold chrome, purple-green colour shift). Aim at a body panel (door, hood, trunk, roof,
  fender, bumper, body) and **hold LMB**: the film spreads out from where you aim until it covers the panel. Let go
  early and it comes off. **Hold RMB** to peel a finished film; the paint underneath is exactly as it was.
  Wrapped panels can't be painted or sanded (peel first), but they still get dirty, foamed and washed. A rusty panel
  must be repaired before wrapping.
- **Air bubbles:** fresh film traps 14-24 flat, pale blisters with crisp edges (lens and teardrop shapes). They only form where
  the film shows and the player can reach them from outside the car (no door shuts, cabin or underside). **Heat Gun (6):**
  hold LMB over them and they shrink away (mouse wheel = size of the hot spot, orange ring preview); every bubble still
  left on the car you aim at gets a small orange mark. It also dries a wet car.
- **Window Tint (7):** **R / Shift+R** picks the darkness (70 / 50 / 35 / 20 / 5% light). Aim at any window, windscreen
  included, and **hold LMB** to tint it; **hold RMB** to peel. Tinted door glass keeps its tint when the window is lowered.
- **Test drive:** the sedan you take for a test drive (T) carries its wraps, bubbles and tint, so you see the tint from
  the driver's seat and the wrapped hood through the windscreen.

How it works: `Customization/CarFilms` (added to every car) keeps the films per part and draws them with overlays:
`CarExpertVinylWrap.shader` (projected in car space, exterior skin only, bubbles as up to 32 domes per panel) and
`CarExpertWindowTint.shader` (multiplies what's seen through the glass). Under a film, `CarSurface` hides its sprayed
paint and bare metal, and the UV inspection glow is switched off for that panel.

## Test drive

Take the garage sedan for a drive on a ~2 km test track, from the driver's seat.

**Setup (once):** **Tools > CarExpert > Test Drive > Build Test Drive Scene**. It creates
`Scenes/TestDriveScene.unity` (track, roadside, the same `CarExpert_Sedan` prefab set up for driving) and adds both
scenes to the build settings. Re-run it after changing the sedan prefab.

**In the garage:** look at any sedan (within ~4 m) and press **T**. The garage is kept in memory (switched off, not
unloaded), so paint, dirt, rust progress, open doors and your position are exactly as you left them when you come back.
You can also open `TestDriveScene` and press Play directly; leaving then loads the garage scene.

| Key | Action |
|---|---|
| W / ↑ | Accelerate (selects D from P / N / R when stopped) |
| S / ↓ | Brake; hold at a standstill to select R, then reverse |
| A D / ← → | Steer (gradual, less lock at speed) |
| Space | Handbrake (rear wheels) |
| N / P | Neutral / Park (park only when stopped) |
| Right mouse | Look around (eases back to the road) |
| H | Hide / show the controls panel |
| T / Esc | Back to the garage |

- **Camera:** fixed at the driver's eye point (`Driver Eye` on the car), so the dashboard never swims; subtle head
  sway with acceleration, braking and cornering, plus a light road vibration that grows with speed (`DriverCamera`).
- **Steering wheel:** turns about its real column axis, found from the wheel mesh by the builder (cyan gizmo on
  `SteeringWheelAnimator`). Angle = front wheel angle × steering ratio (14), smoothed, and it re-centres when released.
- **Gauges:** the left dial shows RPM and the right dial shows speed (`DashboardGauges`).
- **Car:** front-wheel drive, ~1300 kg, top speed 130 km/h (reverse 25), automatic gearbox (gear number shown in D).
  Tune on `VehicleDriveController`.

## Wall painting

Equip the **Paint Roller** (key **8**) and aim at a wall up close (2 m, like the sander).

- **Hold LMB on the wall and move the mouse**. The roller is pressed flat onto the wall and rolls along
  it; everything under it is painted at once with thick, wet paint, so rolling leaves a continuous band
  as wide as the roller. The paint has blobby, uneven edges, a raised rim and the roller's stippled
  texture. Strokes side by side cover the wall. The wall takes one coat only: going over paint with the
  same colour changes nothing (it never gets darker), and another colour simply replaces it.
  Fresh paint is glossy and dries to a satin finish in about 30 seconds; the colour stays the same.
- **Splashes:** putting the roller on the wall flings a few drops of paint off it, and rolling fast
  throws more. They land on the wall around the roller as round splats.
- **Drips:** when you lift the roller off, a few drips run down from the bottom edge of the stroke and
  end in a small bead (upright walls only; tune on `PaintableWall`).
- **C** opens the colour picker, laid out like Unity's editor Color Picker:
  - eyedropper
  - new and original colour bar (click the original half to go back to it)
  - saturation/value box with a hue strip
  - RGB 0-255 / RGB 0-1.0 / HSV sliders with number fields
  - alpha (paint strength)
  - hexadecimal field
  - swatches (**+** saves the current colour; right-click a saved swatch to remove it)

  Close it with **C**, **Esc** or **×**.
- The **mouse wheel** changes the roller length (10–45 cm, 23 cm to start). The roller model resizes to match.

The demo scene has a 14 m plaster wall, `Paintable Wall`, behind the sedans. Any other wall works too: add
`PaintableWall` to it. Big vertical surfaces that aren't cars also get one automatically the first time the
roller touches them. Paint is drawn as an overlay, so the wall's own material is never changed. Any mesh
shape and collider works, including a whole room in one mesh: put `PaintableWall` on the object that has the
Mesh Renderer and the collider. Each flat face you touch gets its own paint layer (up to 32 per object).

## Notes
- Highlighting and UV glow add extra materials to a renderer while active. On meshes with
  several submeshes, only the last submesh gets them.
- UV mask regions use the panel's object space. Don't mark car panels as **Static**: static batching
  merges meshes into world space and breaks the masks.
- The on-screen prompt uses OnGUI so it works without setup. For a styled UI, set
  `Draw Default Gui` off on `PlayerInteractor` and listen to its `FocusChanged` event.
