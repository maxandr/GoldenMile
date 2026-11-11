# GoldenMile architecture

Overview of the systems and how they depend on each other. Decisions with their reasons are in
`Docs/Decisions/`. A one-line-per-file index of the project is in `Docs/ProjectMap.md`.

```
UI (SessionMenu) ──► Networking (IConnectionService, PlayerSpawner) ──► NGO / Multiplayer Services
                                                     ▲
Player (PlayerNetwork ─► ThirdPersonPlayer, LocalPlayerCamera ─► PlayerCamera)
```

## Networking — `Assets/Scripts/Networking/`, `GoldenMile.Networking`
- `IConnectionService` / `Connection.Service`: play (quick join or host), host, join by code, leave. Games are public sessions so quick join can find them. `UnitySessionConnection`
  (Sessions + Relay) is the only place that calls the backend; it starts the NetworkManager
  through the session and stops it on leave.
- `PlayerSpawner` (on the NetworkManager): server-side connection approval, refuses players
  beyond `Connection.MaxPlayers`, picks the spawn slot and rotation.
- Topology: client-server, the host is server + client.

## Player — `Assets/Scripts/Player/`, `GoldenMile.Player`
- Prefab `Assets/Prefabs/Player.prefab`, built by `PlayerPrefabBuilder` (GoldenMile > Build Player Prefab).
- Movement and animation are **owner-authoritative** (ADR 0001): `NetworkTransform` and
  `NetworkAnimator` in Owner mode; `ThirdPersonPlayer` runs only on the owner.
- `PlayerNetwork`: thin network layer; enables owner-only components, announces the local player.
- `LocalPlayerCamera`: points the scene's `PlayerCamera` at the local player (first person by default, V toggles an orbit view; while knocked down it orbits the ragdoll, and the player can still rotate the camera).
- Animator parameters are bools/floats only (`Speed`, `Grounded`, `VerticalSpeed`), so
  `NetworkAnimator` replicates them, including to late joiners.
- **Knockdown** (`PlayerKnockdown` + `Ragdoll`): a car moving towards the player faster than
  2 m/s that overlaps them knocks them down. The player sees cars only through
  `IKnockdownSource` (`Assets/Scripts/Gameplay/`, its `Velocity`), which `CarDriver` implements,
  so Player does not depend on Vehicles and other hazards can knock players down too. Owner-authoritative: the owner
  detects the hit against the cars as it sees them, simulates the ragdoll, keeps the root under
  the hips (so `NetworkTransform` and the camera follow the body) and, once the body is at rest,
  teleports the root to where the get-up animation starts and plays `GetUpBack` / `GetUpFront`
  (lying on the back / belly), blending from the ragdoll pose. The get-up clips are trimmed to
  the movement (`CharacterSetup.GetUpRange`) and their turn/travel is root motion that the owner
  applies to the root (`RootMotionRelay`), so the body ends on the root. `GetUpState`
  (StateMachineBehaviour on the two states) tells `PlayerKnockdown` when getting up starts
  (root motion on) and when the transition back to Locomotion is over (control returns). While
  down the ragdoll ignores the car that hit it (driving on over the body would press it into the
  road); while getting up its colliders stay on (kinematic), so cars still brake for it. The others do not simulate: they
  get `KnockdownRpc`, then the pose of the 11 bodies ~20 times a second (`PoseRpc`, unreliable),
  then `GetUpRpc`. The ragdoll (Rigidbody + Collider + CharacterJoint on the humanoid bones,
  kinematic with colliders off while animated) is built by `RagdollBuilder` from the Animator.

- **Vitals** (`PlayerVitals`): health, intoxication and bladder, each 0..1. **Server-authoritative**
  (ADR 0001: anything beyond movement goes through the server): server-write `NetworkVariable`s
  that everyone reads, sent only after a change of `sendStep` (0.002) to save traffic. Over time
  the bladder fills, intoxication wears off and health regenerates. Server API: `Damage`,
  `Drink(alcohol, volume)`, `Relieve`. A car knockdown costs health: the owner, which detects
  the hit, reports the car's speed (`ReportHit` -> `ReportHitRpc`, accepted only from the owner).
  Health at 0 does nothing yet.
- **Interaction** (`PlayerInteractor`, E): anything E can use derives from `Interactable`
  (`Assets/Scripts/Gameplay/`, a NetworkBehaviour that registers itself while spawned), so Player
  does not depend on what it uses. The owner focuses the interactable in range that is closest
  to the centre of the view (`PlayerHud` shows its prompt); E sends `InteractRpc` with a
  `NetworkBehaviourReference`, and the server re-checks range and `CanInteract` before calling
  `Interact` (server-authoritative). Nothing can be used while knocked down or drinking.
- **Darts** (`PlayerDarts`, implements `Darts.IDartThrower`; `Assets/Scripts/Darts/`): a
  `Dartboard` (in-scene `Interactable` per bar, DartsBuilder) is taken with E; the server
  remembers the thrower and tells the owner, who steps up to the oche (movement locked, first
  person, zoom, eyes held still). Aim sway and the power meter depend on intoxication. The owner
  sends each throw (origin, velocity) to the server, which flies it (`DartFlight`, a plain
  ballistic arc, so every client draws the same curve), scores it (`DartboardLayout`), keeps the
  turn and the best turn in NetworkVariables (server-authoritative scoring) and broadcasts the
  throw; each client flies its own local `ThrownDart`. Darts are not networked objects.
  A dart that enters a character's collider is tested against the character's skinned mesh as
  posed now (`DartBody`, baked once per throw on the server); it sticks where it meets the
  surface (or flies on through the hull), and the server sends the nearest humanoid bone and the
  bone-local point, so every client parents its dart to that bone. A player it sticks into loses
  a little health (`IHittable`).
- **Inventory** (`PlayerInventory`, implements `Items.IItemHolder`): 5 slots. Contents are
  server-authoritative (a NetworkList of `ItemDatabase` ids, changed only by the server: pick up,
  throw, drop, leaving drops everything); the selected slot is an owner-written NetworkVariable
  (keys 1-5) so switching is instant. The selected item is shown in the right hand
  (`RightHandGrip`) on every client from the replicated state. Attack plays the item's clip on
  the upper-body Item layer (bools, replicated by NetworkAnimator); at the clip's impact/release
  time the owner sends one RPC and the server decides: Melee sweeps a capsule in front of the
  chest and strikes `IHittable`s (damage + knockdown) and pushes loose items; Throw takes the
  item out of the slot and spawns + launches its world prefab. The server rate-limits and checks
  that the action comes from near the player.
- **Impact** (`Gameplay.Impact`, `HitReaction`): every blow (cue, thrown item, dart) is one
  `Impact.Strike` on the server: the target's `IHittable` gets the `Hit` (damage, knockdown, point,
  impulse) and its `HitReaction` sends the point and impulse to every client (unreliable RPC), which
  knock the nearest humanoid bone, the bones above it to the hips and the torso away with damped
  springs added on top of the animation. Players, townsfolk and bartenders all have it. NPCs are
  `IHittable` through `NpcHits`: the server shoves them back (`NpcWander.Stagger`).
- **Hits** (`PlayerHits`, implements `Gameplay.IHittable`): blows from cues, balls and darts.
  The server applies the damage; a knockdown is sent to the owner, who goes ragdoll
  (`PlayerKnockdown.KnockDown`, the same owner-authoritative path as a car hit).
- **Drinking** (`PlayerDrinking`, implements `Drinks.IDrinker`): the server hands over a served
  `DrinkData` (`TryStartDrinking`), remembers it and tells the owner, who plays the upper-body
  Drink layer; the mug (`HeldMug`, under the left hand: the Mixamo clip drinks with the left)
  shows on every client while the layer plays, gripped by the fingers (fitted by
  PlayerPrefabBuilder on the clip's first frame). `DrinkHandIK` (on the model, the Drink layer's IK
  pass, every client) moves the left hand so the mug's rim reaches the mouth: the clip was made on
  X Bot, whose mouth is ~10 cm in front of the head bone, the Mariner's ~25 cm, so unaided the
  hand stops at his cheek. Its weight follows the animated hand height, so lifting and lowering
  stay the clip's. At the end the owner reports back and the server
  applies the drink it handed over, so a client cannot choose the numbers. A knockdown loses it.

## Items — `Assets/Scripts/Items/`, `GoldenMile.Items`
- `ItemData` (ScriptableObject in `Assets/Data/Items/`): name, HUD colour, use (Melee / Throw),
  world prefab, held prefab, damage, reach, throw speed, and the swing/throw timings taken from
  the Mixamo clips (`CharacterSetup` constants). `ItemDatabase`: all items; the id is the index.
- `ItemPickup` (Interactable, E "Pick up ..."): an item in the world. Rigidbody + NetworkRigidbody +
  NetworkTransform with server authority, so only the server simulates it. Items placed at start
  rest kinematic until something hits them (racked balls stay put). A thrown item sweeps its path
  every physics step on the server and strikes the first `IHittable` while faster than 5 m/s
  (a CharacterController reports no rigidbody collisions).
- `ItemSpawnPoint` (scene marker) + `ItemSpawner` (on the NetworkManager): the server spawns
  every point's world prefab when it starts. TownSceneBuilder puts a point in place of every pool
  ball and cue of the bar modules (the static ones are deactivated as prefab overrides).
- Built by `ItemPrefabBuilder` (GoldenMile > Build Item Prefabs) from the town meshes: the
  pool cue and the 11 ball colours. A new item is a mesh, an entry in the builder and an
  `ItemData`; the inventory, HUD and hits need no change.

## Drinks and the bar — `Assets/Scripts/Drinks/`, `GoldenMile.Drinks`
- `DrinkData`: a kind of drink (ScriptableObject in `Assets/Data/Drinks/`, `Beer.asset`).
- `Bartender` (Interactable, E: "Order Beer"): an in-scene placed NetworkObject, one per bar
  (TownSceneBuilder; it computes the `GlobalObjectIdHash` after saving the scene). The
  server spawns `drinkPrefab` at `ServeSpot` on the counter; one drink at a time (replicated
  `serving` flag), the next once it has been drunk.
- `DrinkPickup` (Interactable, E: "Drink Beer"): the served mug,
  `Assets/Prefabs/Drinks/BeerMug.prefab` (`DrinkPrefabBuilder`, mesh of the town's `BeerMug_01`,
  in the network prefab list, no NetworkTransform). E hands its `DrinkData` to the player's
  `IDrinker` and despawns it.

## Townsfolk NPCs — `Assets/Scripts/Npc/`, `GoldenMile.Npc`
- Six wandering characters (`CharacterSetup.Townsfolk`: Elder, Grandma, OfficerDonut,
  PoliceOfficer, Skater, Streetwise), prefabs in `Assets/Prefabs/Townsfolk/` built by `NpcPrefabBuilder`
  (GoldenMile > Build NPC Prefabs) and registered in `DefaultNetworkPrefabs.asset`.
- After adding a character, GoldenMile > Refresh Town NPC Rosters rebuilds the prefabs and
  updates the directors in saved town scenes without regenerating geometry. Save scene edits first.
- **Server-authoritative**: `NpcSpawner` (on the NetworkManager) builds the NavMesh from the
  town's colliders at runtime when the server starts and marks the sidewalks and zebra crossings as
  the `Sidewalk` area (`TownPlan.PedestrianAreas()`, `Pedestrians`). `NpcWander` runs the
  `NavMeshAgent` on the server only, masked to that area; clients see `NetworkTransform` /
  `NetworkAnimator` in Server mode.
- **Coming and going** (ADR 0007): `TownsfolkDirector` keeps ~16 townsfolk round each player
  (out of house doors 15-80 m away, dropped beyond 130 m from everyone); `TownEntrances` lists the
  doors (every `HouseDoor`, else the house lots; bars, hospital, prison). Each `Townsperson` comes
  out of a door, runs one errand (stroll then another house / bar / hospital or prison) and goes in;
  `NpcWander` in `Directed` mode walks the legs. Only its `Doorway` phase is replicated; every
  machine swings its own `HouseDoor` from it.
- They share `Mariner.controller` (only `Speed` changes); the walk clip is retimed per
  character from its walking speed and `Animator.humanScale`.
- Models: Meshy T-pose models rigged by `Art/Blender/rig_meshy_character.py` (measures the
  joints from the mesh, automatic weights), re-exported with `export_character_fbx.py`.

### Anti-alcohol patrol ("Grannies Against Booze")
- `PatrolGrandma.prefab` (`GrandmaPatrolBuilder`, GoldenMile > Build Patrol Grandma): the Grandma
  model without her bag, with a cane (`CaneGrip`), a "no alcohol" badge and armband. `NpcSpawner`
  spawns `squadCount` squads of `squadSize` (3 × 4) after the townsfolk.
- **Server-authoritative**: `PatrolSquad` (plain server data) is shared by its members
  (`GrandmaPatrol`); the first member leads and ticks it. Patrol: the leader walks to far random
  points, the others keep a column behind her. Every 0.25 s each granny looks for an
  `IIntoxicated` (the player's `PlayerVitals`, via the `Intoxicated.All` registry, so Npc does not
  reference Player) at ≥ 40% within 14 m and in sight; the squad then shakes fists
  (`Alerted`), runs (`chaseSpeed`), surrounds and beats them (`Swinging`, the blow lands through
  `Impact.Strike` at the clip's impact time; every 4th blow of the squad knocks down; nobody is hit
  while lying down). They let go below 30%, beyond 32 m or after 70 s. Hitting a granny
  (`IHittable`, `Hit.attacker`) sets the squad on you whatever your intoxication. The target gets
  `GameMessages` lines over an RPC.
- Animator `PatrolGrandma.controller` (`CharacterSetup.BuildPatrolController`): Speed in m/s over
  GrandmaIdle / GrandmaWalk (shuffle) / Walk / Run, each retimed for her `humanScale`; upper-body
  layer `Cane` with ShakeFist and CaneStrike.

## Input
- Event-driven only (ADR 0002): every key is an action in `Assets/InputSystem_Actions.inputactions`
  (maps `Player`, `Camera`, `Cheats`, `UI`); scripts subscribe to `performed`/`started` and
  unsubscribe on disable/despawn. No `Keyboard.current` / `Mouse.current` / `WasPressedThisFrame`
  polling; only continuous values (`Move`, `Look`, holding `Sprint`) are read every frame.
  `Look` and the camera buttons live in the `Camera` map, not `Player`, because `ThirdPersonPlayer`
  disables the `Player` map whenever the body is not controlled (knocked down, getting up, abducted).

## UI — `Assets/Scripts/UI/`, `GoldenMile.UI`
- `SessionMenu`: temporary IMGUI menu with one Play button (`IConnectionService.PlayAsync`: quick-join any open game, or host a new open one; no join code); reads state and calls `Connection.Service` only.
- `TownMap`: temporary IMGUI map on the NetworkManager, M (`Hud/ToggleMap`) toggles it. Drawn
  from the plan in `TownLayout.Current` (`TownMapTexture.Render`, north = +Z up): streets,
  buildings, bars in amber with `Assets/Art/UI/Icons/Bar_Icon.png`, player arrows (local one
  blue). Works for any built or generated town, because it reads only the plan.
- `PlayerHud`: temporary IMGUI HUD on the NetworkManager, the local player's three vitals bars
  (bottom left), the five inventory slots (bottom centre; the one in the hand framed) with a
  crosshair dot while an item is held, and the darts view; reads `PlayerNetwork.Local`'s
  components only.

## Town — `Assets/Scripts/Town/`, `GoldenMile.Town` (ADR 0002)
- Plan → kit → assembly, so locations can later be generated per game from a seed.
- `TownPlan`: data only (streets, junctions, plots, props, walls, spawn).
  `TownPlanner.Plan(settings, seed)`: grid of avenues (X) with dead ends closed by end blocks,
  cross streets (Z); blocks of two plot rows back to back, one row outside the outer avenues;
  bars far apart; everything random comes from `System.Random(seed)`.
- `TownKit` (`Assets/Prefabs/Town/TownKit.asset`, built by `TownKitBuilder` from `Town.fbx`):
  module prefabs facing +Z with the pivot on the building line, lights included.
- `TownAssembler.Build(plan, kit)`: instantiates the modules and generates the street, ground
  and wall meshes; editor- and runtime-safe.
- `TownLayout` (on the scene's `Town` root): keeps the plan at runtime (`TownLayout.Current.Plan`)
  for the map and anything else that needs the layout; a runtime generator calls `Set(plan)`.
- Now: fixed seed (`TownSceneBuilder.Seed`), 6 avenues × 4 segments × 5 plots per row, 16 bars,
  baked into the scene in the editor.
- The spawn bar alone uses bar variant 1 (Irish pub); the others use the base bar.
  `TownKitBuilder` builds `Bar` and `IrishBar` prefabs from the same Blender module: `IrishPub_*`
  objects (`Art/Blender/irish_pub.py`: chairs, stools, booths, fireplace, carpets, green panelling,
  bulb and ivy garlands) are kept only in `IrishBar`, which loses what they replace
  (`ReplacedInIrishBar`) and has dimmer, warmer interior lights. The map marks variant 1 with a
  small green badge edged in gold over the standard bar icon.

### Spline walls — `Assets/Scripts/Town/Walls/`, `GoldenMile.Town.Walls` (ADR 0005)
- `SplineWall` (hand tool; only it and its editor use `com.unity.splines`) → `WallPath` (plain
  polyline, runs, mitres) → `WallMesher` (runtime-safe, deterministic: sweeps body and mouldings,
  places `WallKit` sections per bay) → mesh, collision mesh, lamps, door places.
- Generated towns build their houses with it (`TownHouse`). Doors open (ADR 0007): the face is
  cut over each door bay, a kit vestibule stands behind it, and `HouseDoor` (an unsaved child, not
  networked) swings the leaf; the collision face stays whole, so players cannot go in.

## Scene
- `Assets/Scenes/Town.unity` is generated by `TownSceneBuilder` (GoldenMile > Build Town Scene):
  the assembled town (meshes saved in `Assets/Art/Town/Generated/`), a bartender in every bar,
  atmosphere, camera, spawn point, NetworkManager (+ UnityTransport, PlayerSpawner,
  SessionMenu, PlayerHud, TownsfolkDirector, NpcSpawner, TrafficSpawner). No player is placed in the scene;
  players are spawned by the NetworkManager.

## Vehicles — `Assets/Scripts/Vehicles/`, `GoldenMile.Vehicles`
- Cars drive in the right-hand lane of every street (ADR 0004). `TrafficNetwork` computes the lanes
  from `TownPlan`: a `TrafficLane` each way on every street (2 m right of the centre line, from stop
  line to stop line), connectors through every junction and a turnaround at every dead end. Nothing
  is baked or authored, so it follows whatever town the seed generates.
- `TrafficZone` (one per junction or dead end) gives right of way: first come, first served;
  connectors run together only if they stay 2.6 m apart (computed from the geometry). A car enters
  only with room on its way out, so a junction is never blocked by a queue beyond it.
- **Server-authoritative**, like the NPCs: `TrafficSpawner` (on the NetworkManager) builds the
  network and spawns `carCount` cars at free spots on it when the server starts. `CarDriver` follows
  its route (pure pursuit about the rear axle, limited steering angle, never sideways, speed from
  the curve), picks a way at each junction, keeps its distance through the lanes (not physics),
  brakes for people ahead (box casts along the route), turns round at a dead end in three legs and
  passes on the left whoever has been standing in the lane. Clients see `NetworkTransform` in
  Server mode.
- `CarWheels` runs on every instance: it spins the wheels and steers the front ones from the
  car's actual movement each frame, so wheel motion needs no network data.
- Prefabs in `Assets/Prefabs/Vehicles/`, built by `VehiclePrefabBuilder` (GoldenMile > Build
  Vehicle Prefabs), registered in `DefaultNetworkPrefabs.asset`. Models: Meshy cars prepared by
  `Art/Blender/prepare_meshy_vehicle.py` (mesh cleanup + hole filling, wheels split off with
  their pivot on the axle), imported by `VehicleSetup` (list `VehicleSetup.Vehicles`).

## Flying saucer — `Assets/Scripts/Ufo/`, `GoldenMile.Ufo` (ADR 0008)
- Depends only on Gameplay: victims are `IAbductable` (`Gameplay/Abduction.cs`), implemented by
  `PlayerAbduction` (Player) and `NpcAbduction` (Npc); neither references Ufo.
- `UfoDirector` (server, NetworkManager) sends one `UfoSaucer` at a time. The saucer is
  server-driven (state byte + victim reference replicated); `UfoVisuals` draws the hull and beam on
  every machine; `UfoRescue` is the E interaction that pulls a victim out of the beam.
- The server only tells a victim who carries it and since when (`Abduction`); the machine that
  owns the victim's movement (the owner for a player, the server for an NPC) moves the body.
