# 0002. Event-driven input through Input Actions

## Context
Key presses were polled every frame in `Update`, straight from devices
(`Keyboard.current.gKey.wasPressedThisFrame`, `Mouse.current.leftButton...`) or from actions
(`jump.WasPressedThisFrame()`). Keys were hard-coded in scripts, invisible in the actions asset,
not rebindable, keyboard-only, and every new cheat or hotkey added more polling code.

## Decision
- Every key or button the game reacts to is an action in [Assets/InputSystem_Actions.inputactions](../../Assets/InputSystem_Actions.inputactions)
  (the project-wide actions): `Player` (movement, Interact, Jump...), `Camera` (ToggleView,
  ReleaseCursor, LockCursor; its own map because [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) disables `Player` while the
  body can't move), `Cheats` (ToggleDrunkVision G, InstantDrink T, TimeScale wheel,
  TimeScaleReset wheel click), `Hud`, `Minigame` (NextMinigame, Hit, Aim), `UI`.
- Code reacts to presses through callbacks: subscribe to `performed` (or `started`, e.g. for an
  action with a Hold interaction where a tap must count) in `OnEnable`/ `OnNetworkSpawn` (owner
  only), unsubscribe in `OnDisable`/ `OnNetworkDespawn`. If the press has to be handled inside the
  frame's simulation (jump only when grounded), the callback sets a flag that `Update` consumes.
- Scripts with an `InputActionAsset` field use it; scripts that create themselves at runtime
  ([DrunkVision](../../Assets/Scripts/Player/DrunkVision.cs), [SoloTimeScale](../../Assets/Scripts/Gameplay/SoloTimeScale.cs)) or have none use `InputSystem.actions` (project-wide asset).
- Not allowed: `Keyboard.current`, `Mouse.current`, `Gamepad.current`, `wasPressedThisFrame`/
  `WasPressedThisFrame()`/ `WasReleasedThisFrame()` polling. Continuous values may still be read
  every frame: `Move`/ `Look` through `ReadValue`, holding `Sprint` through `IsPressed()`.

## Consequences
- All bindings are in one place, visible and rebindable; gamepad bindings can be added without code.
- Cheats are one map that can be disabled as a whole (e.g. in release builds).
- Callbacks run in the Input System update (before `Update` by default), so they must only set
  state, not depend on frame order.
- 2026-11-11: actions needed even when the body is not controlled (`Look`, ToggleView, ReleaseCursor,
  LockCursor) live in the `Camera` map, not `Player`; [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) disables the `Player` map.
  Add any new camera action to `Camera`.

## Rejected
- Polling actions with `WasPressedThisFrame()`: still per-frame polling code in every script.
- `PlayerInput` component with SendMessages / UnityEvents: string-based or inspector wiring that
  is hard to follow and to build from editor scripts.
