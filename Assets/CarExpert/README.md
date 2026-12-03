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
| E | Interact with the highlighted object |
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

## Notes
- Highlighting adds one extra material to each renderer while focused. On meshes with
  several submeshes, only the last submesh gets the highlight.
- The on-screen prompt uses OnGUI so it works without setup. For a styled UI, set
  `Draw Default Gui` off on `PlayerInteractor` and listen to its `FocusChanged` event.
