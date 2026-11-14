# GoldenMile architecture

Overview of the systems and how they depend on each other. Decisions with their reasons are in
[Docs/Decisions/](Decisions/). Start with the [project map](ProjectMap.md); use the [runtime catalog](Reference/Runtime.md) for a one-line-per-file index.

```
UI (SessionMenu) ──► Networking (IConnectionService, PlayerSpawner) ──► NGO / Multiplayer Services
                                                     ▲
Player (PlayerNetwork ─► ThirdPersonPlayer, LocalPlayerCamera ─► PlayerCamera)
```

## Networking
- [IConnectionService](../Assets/Scripts/Networking/IConnectionService.cs)/ `Connection.Service`: play (quick join or host), host, join by code, leave. Games are public sessions so quick join can find them. [UnitySessionConnection](../Assets/Scripts/Networking/UnitySessionConnection.cs)
  (Sessions + Relay) is the only place that calls the backend; it starts the NetworkManager
  through the session and stops it on leave.
- [PlayerSpawner](../Assets/Scripts/Networking/PlayerSpawner.cs) (on the NetworkManager): server-side connection approval, refuses players
  beyond `Connection.MaxPlayers`, picks the spawn slot and rotation.
- Topology: client-server, the host is server + client.

## Player
- Prefab [Assets/Prefabs/Player.prefab](../Assets/Prefabs/Player.prefab), built by [PlayerPrefabBuilder](../Assets/Editor/PlayerPrefabBuilder.cs) (GoldenMile > Build Player Prefab).
- Movement and animation are **owner-authoritative** (ADR 0001): `NetworkTransform` and
  `NetworkAnimator` in Owner mode; [ThirdPersonPlayer](../Assets/Scripts/Player/ThirdPersonPlayer.cs) runs only on the owner.
- [PlayerNetwork](../Assets/Scripts/Player/PlayerNetwork.cs): thin network layer; enables owner-only components, announces the local player.
- [LocalPlayerCamera](../Assets/Scripts/Player/LocalPlayerCamera.cs): points the scene's [PlayerCamera](../Assets/Scripts/Player/PlayerCamera.cs) at the local player (first person by default, B toggles an orbit view; while knocked down it orbits the ragdoll, and the player can still rotate the camera).
- Animator parameters are bools/floats only (`Speed`, `Grounded`, `VerticalSpeed`), so
  `NetworkAnimator` replicates them, including to late joiners.
- **Knockdown** ([PlayerKnockdown](../Assets/Scripts/Player/PlayerKnockdown.cs) + [Ragdoll](../Assets/Scripts/Gameplay/Ragdoll.cs)): a car moving towards the player faster than
  2 m/s that overlaps them knocks them down. The player sees cars only through
  [IKnockdownSource](../Assets/Scripts/Gameplay/IKnockdownSource.cs) ([Assets/Scripts/Gameplay/](../Assets/Scripts/Gameplay/), its `Velocity`), which [CarDriver](../Assets/Scripts/Vehicles/CarDriver.cs) implements,
  so Player does not depend on Vehicles and other hazards can knock players down too. Owner-authoritative: the owner
  detects the hit against the cars as it sees them, simulates the ragdoll, keeps the root under
  the hips (so `NetworkTransform` and the camera follow the body) and, once the body is at rest,
  teleports the root to where the get-up animation starts and plays `GetUpBack`/ `GetUpFront`
  (lying on the back / belly), blending from the ragdoll pose. The get-up clips are trimmed to
  the movement (`CharacterSetup.GetUpRange`) and their turn/travel is root motion that the owner
  applies to the root ([RootMotionRelay](../Assets/Scripts/Gameplay/RootMotionRelay.cs)), so the body ends on the root. [GetUpState](../Assets/Scripts/Player/GetUpState.cs)
  (StateMachineBehaviour on the two states) tells [PlayerKnockdown](../Assets/Scripts/Player/PlayerKnockdown.cs) when getting up starts
  (root motion on) and when the transition back to Locomotion is over (control returns). While
  down the ragdoll ignores the car that hit it (driving on over the body would press it into the
  road); while getting up its colliders stay on (kinematic), so cars still brake for it. The others do not simulate: they
  get `KnockdownRpc`, then the pose of the 11 bodies ~20 times a second (`PoseRpc`, unreliable),
  then `GetUpRpc`. The ragdoll (Rigidbody + Collider + CharacterJoint on the humanoid bones,
  kinematic with colliders off while animated) is built by [RagdollBuilder](../Assets/Editor/RagdollBuilder.cs) from the Animator.

- **Vitals** ([PlayerVitals](../Assets/Scripts/Player/PlayerVitals.cs)): health, intoxication and bladder, each 0..1. **Server-authoritative**
  (ADR 0001: anything beyond movement goes through the server): server-write `NetworkVariable`s
  that everyone reads, sent only after a change of `sendStep` (0.002) to save traffic. Over time
  the bladder fills, intoxication wears off and health regenerates. Server API: `Damage`,
  `Drink(alcohol, volume)`, `Relieve`. A car knockdown costs health: the owner, which detects
  the hit, reports the car's speed (`ReportHit` -> `ReportHitRpc`, accepted only from the owner).
  Health at 0 does nothing yet.
- **Interaction** ([PlayerInteractor](../Assets/Scripts/Player/PlayerInteractor.cs), E): anything E can use derives from [Interactable](../Assets/Scripts/Gameplay/Interactable.cs)
  ([Assets/Scripts/Gameplay/](../Assets/Scripts/Gameplay/), a NetworkBehaviour that registers itself while spawned), so Player
  does not depend on what it uses. The owner focuses the interactable in range that is closest
  to the centre of the view ([PlayerHud](../Assets/Scripts/UI/PlayerHud.cs) shows its prompt); E sends `InteractRpc` with a
  `NetworkBehaviourReference`, and the server re-checks range and `CanInteract` before calling
  `Interact` (server-authoritative). Nothing can be used while knocked down or drinking.
- **Darts** ([PlayerDarts](../Assets/Scripts/Player/PlayerDarts.cs), implements `Darts.IDartThrower`; [Assets/Scripts/Darts/](../Assets/Scripts/Darts/)): a
  [Dartboard](../Assets/Scripts/Darts/Dartboard.cs) (in-scene [Interactable](../Assets/Scripts/Gameplay/Interactable.cs) per bar, DartsBuilder) is taken with E; the server
  remembers the thrower and tells the owner, who steps up to the oche (movement locked, first
  person, zoom, eyes held still). Aim sway and the power meter depend on intoxication. The owner
  sends each throw (origin, velocity) to the server, which flies it ([DartFlight](../Assets/Scripts/Darts/DartFlight.cs), a plain
  ballistic arc, so every client draws the same curve), scores it ([DartboardLayout](../Assets/Scripts/Darts/DartboardLayout.cs)), keeps the
  turn and the best turn in NetworkVariables (server-authoritative scoring) and broadcasts the
  throw; each client flies its own local [ThrownDart](../Assets/Scripts/Darts/ThrownDart.cs). Darts are not networked objects.
  A dart that enters a character's collider is tested against the character's skinned mesh as
  posed now ([DartBody](../Assets/Scripts/Darts/DartBody.cs), baked once per throw on the server); it sticks where it meets the
  surface (or flies on through the hull), and the server sends the nearest humanoid bone and the
  bone-local point, so every client follows that bone’s position and rotation without parenting. A player it sticks into loses
  a little health ([IHittable](../Assets/Scripts/Gameplay/IHittable.cs)).
- **Inventory** ([PlayerInventory](../Assets/Scripts/Player/PlayerInventory.cs), implements `Items.IItemHolder`): 5 slots. Contents are
  server-authoritative (a NetworkList of [ItemDatabase](../Assets/Scripts/Items/ItemDatabase.cs) ids, changed only by the server: pick up,
  throw, drop, leaving drops everything); the selected slot is an owner-written NetworkVariable
  (keys 1-5) so switching is instant. The selected item is shown in the right hand
  (`RightHandGrip`) on every client from the replicated state. Attack plays the item's clip on
  the upper-body Item layer (bools, replicated by NetworkAnimator); at the clip's impact/release
  time the owner sends one RPC and the server decides: Melee sweeps a capsule in front of the
  chest and strikes [IHittable](../Assets/Scripts/Gameplay/IHittable.cs)s (damage + knockdown) and pushes loose items; Throw takes the
  item out of the slot and spawns + launches its world prefab. The server rate-limits and checks
  that the action comes from near the player.
- **Impact** (`Gameplay.Impact`, [HitReaction](../Assets/Scripts/Gameplay/HitReaction.cs)): every blow (cue, thrown item, dart) is one
  `Impact.Strike` on the server: the target's [IHittable](../Assets/Scripts/Gameplay/IHittable.cs) gets the `Hit` (damage, knockdown, point,
  impulse) and its [HitReaction](../Assets/Scripts/Gameplay/HitReaction.cs) sends the point and impulse to every client (unreliable RPC), which
  knock the nearest humanoid bone, the bones above it to the hips and the torso away with damped
  springs added on top of the animation. Players, townsfolk and bartenders all have it. NPCs are
  [IHittable](../Assets/Scripts/Gameplay/IHittable.cs) through [NpcHits](../Assets/Scripts/Npc/NpcHits.cs): the server shoves them back (`NpcWander.Stagger`).
- **Hits** ([PlayerHits](../Assets/Scripts/Player/PlayerHits.cs), implements `Gameplay.IHittable`): blows from cues, balls and darts.
  The server applies the damage; a knockdown is sent to the owner, who goes ragdoll
  (`PlayerKnockdown.KnockDown`, the same owner-authoritative path as a car hit).
- **Drinking** ([PlayerDrinking](../Assets/Scripts/Player/PlayerDrinking.cs), implements `Drinks.IDrinker`): the server hands over a served
  [DrinkData](../Assets/Scripts/Drinks/DrinkData.cs) (`TryStartDrinking`), remembers it and tells the owner, who plays the upper-body
  Drink layer; the mug (`HeldMug`, under the left hand: the Mixamo clip drinks with the left)
  shows on every client while the layer plays, gripped by the fingers (fitted by
  PlayerPrefabBuilder on the clip's first frame). [DrinkHandIK](../Assets/Scripts/Player/DrinkHandIK.cs) (on the model, the Drink layer's IK
  pass, every client) moves the left hand so the mug's rim reaches the mouth: the clip was made on
  X Bot, whose mouth is ~10 cm in front of the head bone, the Mariner's ~25 cm, so unaided the
  hand stops at his cheek. Its weight follows the animated hand height, so lifting and lowering
  stay the clip's. At the end the owner reports back and the server
  applies the drink it handed over, so a client cannot choose the numbers. A knockdown loses it.
- **Water respawn** ([PlayerWaterRespawn](../Assets/Scripts/Player/PlayerWaterRespawn.cs), owner only): in a town with an island bar it
  reads the course from `TownLayout.Current.Plan` and teleports its own player out of the basin (owner-authoritative
  movement). Player depends on Town for that plan; Town never references Player. Details: [Town](Systems/Town.md#island-bar-generated-towns).

## Items — [Assets/Scripts/Items/](../Assets/Scripts/Items/), `GoldenMile.Items`
- [ItemData](../Assets/Scripts/Items/ItemData.cs) (ScriptableObject in [Assets/Data/Items/](../Assets/Data/Items/)): name, HUD colour, use (Melee / Throw),
  world prefab, held prefab, damage, reach, throw speed, and the swing/throw timings taken from
  the Mixamo clips ([CharacterSetup](../Assets/Editor/CharacterSetup.cs) constants). [ItemDatabase](../Assets/Scripts/Items/ItemDatabase.cs): all items; the id is the index.
- [ItemPickup](../Assets/Scripts/Items/ItemPickup.cs) (Interactable, E "Pick up ..."): an item in the world. Rigidbody + NetworkRigidbody +
  NetworkTransform with server authority, so only the server simulates it. Items placed at start
  rest kinematic until something hits them (racked balls stay put). A thrown item sweeps its path
  every physics step on the server and strikes the first [IHittable](../Assets/Scripts/Gameplay/IHittable.cs) while faster than 5 m/s
  (a CharacterController reports no rigidbody collisions).
- [ItemSpawnPoint](../Assets/Scripts/Items/ItemSpawnPoint.cs) (scene marker) + [ItemSpawner](../Assets/Scripts/Items/ItemSpawner.cs) (on the NetworkManager): the server spawns
  every point's world prefab when it starts. TownSceneBuilder puts a point in place of every pool
  ball and cue of the bar modules (the static ones are deactivated as prefab overrides).
- Built by [ItemPrefabBuilder](../Assets/Editor/ItemPrefabBuilder.cs) (GoldenMile > Build Item Prefabs) from the town meshes: the
  pool cue and the 11 ball colours. A new item is a mesh, an entry in the builder and an
  [ItemData](../Assets/Scripts/Items/ItemData.cs); the inventory, HUD and hits need no change.

## Drinks and the bar — [Assets/Scripts/Drinks/](../Assets/Scripts/Drinks/), `GoldenMile.Drinks`
- [DrinkData](../Assets/Scripts/Drinks/DrinkData.cs): a kind of drink (ScriptableObject in [Assets/Data/Drinks/](../Assets/Data/Drinks/), `Beer.asset`).
- [Bartender](../Assets/Scripts/Drinks/Bartender.cs) (Interactable, E: "Order Beer"): an in-scene placed NetworkObject, one per bar
  (TownSceneBuilder; it computes the `GlobalObjectIdHash` after saving the scene). The
  server spawns `drinkPrefab` at `ServeSpot` on the counter; one drink at a time (replicated
  `serving` flag), the next once it has been drunk.
- [DrinkPickup](../Assets/Scripts/Drinks/DrinkPickup.cs) (Interactable, E: "Drink Beer"): the served mug,
  [Assets/Prefabs/Drinks/BeerMug.prefab](../Assets/Prefabs/Drinks/BeerMug.prefab) ([DrinkPrefabBuilder](../Assets/Editor/DrinkPrefabBuilder.cs), mesh of the town's `BeerMug_01`,
  in the network prefab list, no NetworkTransform). E hands its [DrinkData](../Assets/Scripts/Drinks/DrinkData.cs) to the player's
  [IDrinker](../Assets/Scripts/Drinks/IDrinker.cs) and despawns it.

## Townsfolk NPCs — [Assets/Scripts/Npc/](../Assets/Scripts/Npc/), `GoldenMile.Npc`
- Four townsfolk models (`CharacterSetup.Townsfolk`: Elder, Grandma, Skater, Streetwise), prefabs in [Assets/Prefabs/Townsfolk/](../Assets/Prefabs/Townsfolk/) built by [NpcPrefabBuilder](../Assets/Editor/NpcPrefabBuilder.cs)
  (GoldenMile > Build NPC Prefabs) and registered in `DefaultNetworkPrefabs.asset`.
- After adding a character, GoldenMile > Refresh Town NPC Rosters rebuilds the prefabs and
  updates the directors in saved town scenes without regenerating geometry. Save scene edits first.
- **Server-authoritative**: [NpcSpawner](../Assets/Scripts/Npc/NpcSpawner.cs) (on the NetworkManager) builds the NavMesh from the
  town's colliders at runtime when the server starts and marks the sidewalks and zebra crossings as
  the `Sidewalk` area (`TownPlan.PedestrianAreas()`, [Pedestrians](../Assets/Scripts/Npc/Pedestrians.cs)). [NpcWander](../Assets/Scripts/Npc/NpcWander.cs) runs the
  `NavMeshAgent` on the server only, masked to that area; clients see `NetworkTransform`/
  `NetworkAnimator` in Server mode.
- **Coming and going** (ADR 0007): [TownsfolkDirector](../Assets/Scripts/Npc/TownsfolkDirector.cs) keeps ~16 townsfolk round each player
  (out of house doors 15-80 m away, dropped beyond 130 m from everyone: the "life zone" of [PlayerPresence](../Assets/Scripts/Gameplay/PlayerPresence.cs); it also seats 2-3 townsfolk in every bar near a player, ADR 0007 addendum); [TownEntrances](../Assets/Scripts/Npc/TownEntrances.cs) lists the
  doors (every [HouseDoor](../Assets/Scripts/Town/Walls/HouseDoor.cs), else the house lots; bars, hospital, prison). Each [Townsperson](../Assets/Scripts/Npc/Townsperson.cs) comes
  out of a door, runs one errand (stroll then another house / bar / hospital or prison) and goes in;
  [NpcWander](../Assets/Scripts/Npc/NpcWander.cs) in `Directed` mode walks the legs. Only its `Doorway` phase is replicated; every
  machine swings its own [HouseDoor](../Assets/Scripts/Town/Walls/HouseDoor.cs) from it.
- They share `Mariner.controller` (only `Speed` changes); the walk clip is retimed per
  character from its walking speed and `Animator.humanScale`.
- Models: Meshy T-pose models rigged by [Art/Blender/rig_meshy_character.py](../Art/Blender/rig_meshy_character.py) (measures the
  joints from the mesh, automatic weights), re-exported with [export_character_fbx.py](../Art/Blender/export_character_fbx.py).

### Anti-alcohol patrol ("Grannies Against Booze")
- `PatrolGrandma.prefab` ([GrandmaPatrolBuilder](../Assets/Editor/GrandmaPatrolBuilder.cs), GoldenMile > Build Patrol Grandma): the Grandma
  model without her bag, with a cane ([CaneGrip](../Assets/Scripts/Npc/CaneGrip.cs)), a "no alcohol" badge and armband. Squads of `squadSize`
  appear near the players as a game event ([PatrolEvent](../Assets/Scripts/Npc/PatrolEvent.cs), see "Game events" below), not at server start.
- **Server-authoritative**: [PatrolSquad](../Assets/Scripts/Npc/PatrolSquad.cs) (plain server data) is shared by its members
  ([GrandmaPatrol](../Assets/Scripts/Npc/GrandmaPatrol.cs)); the first member leads and ticks it. Patrol: the leader walks to far random
  points, the others keep a column behind her. Every 0.25 s each granny looks for an
  [IIntoxicated](../Assets/Scripts/Gameplay/IIntoxicated.cs) (the player's [PlayerVitals](../Assets/Scripts/Player/PlayerVitals.cs), via the `Intoxicated.All` registry, so Npc does not
  reference Player) at ≥ 40% within 14 m and in sight; the squad then shakes fists
  (`Alerted`), runs (`chaseSpeed`), surrounds and beats them (`Swinging`, the blow lands through
  `Impact.Strike` at the clip's impact time; every 4th blow of the squad knocks down; nobody is hit
  while lying down). They let go below 30%, beyond 32 m or after 70 s. Hitting a granny
  ([IHittable](../Assets/Scripts/Gameplay/IHittable.cs), `Hit.attacker`) sets the squad on you whatever your intoxication. The target gets
  [GameMessages](../Assets/Scripts/Gameplay/GameMessages.cs) lines over an RPC.
- Animator `PatrolGrandma.controller` (`CharacterSetup.BuildPatrolController`): Speed in m/s over
  GrandmaIdle / GrandmaWalk (shuffle) / Walk / Run, each retimed for her `humanScale`; upper-body
  layer `Cane` with ShakeFist and CaneStrike.

### Police
- Two models (`CharacterSetup.Police`: OfficerDonut, PoliceOfficer; `CharacterSetup.NpcModels` is both lists), prefabs in
  [Assets/Prefabs/Police/](../Assets/Prefabs/Police/) built by [PoliceBuilder](../Assets/Editor/PoliceBuilder.cs). Neither townsfolk nor bar patrons.
- [PolicePatrol](../Assets/Scripts/Npc/PolicePatrol.cs) is a role marker over [NpcWander](../Assets/Scripts/Npc/NpcWander.cs) (free wander across the whole town,
  pauses 1-4 s). Not a `Townsperson` (the director does not touch them), no `NpcAbduction` (the saucer leaves them be), no
  [IIntoxicated](../Assets/Scripts/Gameplay/IIntoxicated.cs) dependency. Officers appear near the players as a game event
  ([PoliceEvent](../Assets/Scripts/Npc/PoliceEvent.cs)). Server-authoritative like the townsfolk. Behaviour: [Docs/Systems/Gameplay.md](Systems/Gameplay.md#police).
- Law (ADR [0012](Decisions/0012-police-fines-and-jail.md)): officers fine or arrest players through
  `Gameplay.ILawbreaker` (`Lawbreakers.All`, [PlayerLaw](../Assets/Scripts/Player/PlayerLaw.cs)); fights reach them as the
  server event `Gameplay.Impact.Struck`. Prisons ([Prison](../Assets/Scripts/Npc/Prison.cs),
  [PrisonDesk](../Assets/Scripts/Npc/PrisonDesk.cs)) are in-scene, added per prison by the scene builder. The jail
  state is server-authoritative; the teleport into and out of the yard is done by the owner.

## Input
- Event-driven only (ADR 0002): every key is an action in [Assets/InputSystem_Actions.inputactions](../Assets/InputSystem_Actions.inputactions)
  (maps `Player`, `Camera`, `Hud`, `Cheats`, `Minigame`, `UI`); scripts subscribe to `performed`/`started` and
  unsubscribe on disable/despawn. No `Keyboard.current`/ `Mouse.current`/ `WasPressedThisFrame`
  polling; only continuous values (`Move`, `Look`, holding `Sprint`) are read every frame.
  `Look` and the camera buttons live in the `Camera` map, not `Player`, because [ThirdPersonPlayer](../Assets/Scripts/Player/ThirdPersonPlayer.cs)
  disables the `Player` map whenever the body is not controlled (knocked down, getting up, abducted).
- An overlay that shares bindings with the player (the minigame hud: left mouse / gamepad south,
  mouse look) takes them through [InputCapture](../Assets/Scripts/Player/InputCapture.cs); the
  Attack, Jump and look handlers check its flags, so Player does not depend on UI.

## UI
- [SessionMenu](../Assets/Scripts/UI/SessionMenu.cs): temporary IMGUI menu with one Play button (`IConnectionService.PlayAsync`: quick-join any open game, or host a new open one; no join code); reads state and calls `Connection.Service` only.
- [TownMap](../Assets/Scripts/UI/TownMap.cs): temporary IMGUI map on the NetworkManager, M (`Hud/ToggleMap`) toggles it. Drawn
  from the plan in `TownLayout.Current` (`TownMapTexture.Render`, north = +Z up): streets,
  buildings, bars in amber with [Assets/Art/UI/Icons/Bar_Icon.png](../Assets/Art/UI/Icons/Bar_Icon.png), player arrows (local one
  blue). Works for any built or generated town, because it reads only the plan.
- [PlayerHud](../Assets/Scripts/UI/PlayerHud.cs): temporary IMGUI HUD on the NetworkManager, the local player's three vitals bars
  (bottom left), the five inventory slots (bottom centre; the one in the hand framed) with a
  crosshair dot while an item is held, and the darts view; reads `PlayerNetwork.Local`'s
  components only.
- [MinigameHud](../Assets/Scripts/UI/MinigameHud.cs): temporary IMGUI host of the one-button minigames
  (rules are Unity-free [IMinigame](../Assets/Scripts/Minigames/IMinigame.cs) classes, each drawn by a
  [MinigameView](../Assets/Scripts/UI/MinigameView.cs)); creates itself, local only, not tied to
  gameplay yet (`MinigameHud.Finished` reports the result). Screen-space UI that should swim and double
  like the drunk view maps its position through `DrunkVision.WarpScreenPoint` / `ScreenScale` / `DoubleAmount`.

## Town — [Assets/Scripts/Town/](../Assets/Scripts/Town/), `GoldenMile.Town` (ADR 0009)
- Plan → kit → assembly, so locations can later be generated per game from a seed.
- [TownPlan](../Assets/Scripts/Town/TownPlan.cs): data only (streets, junctions, plots, props, walls, spawn).
  `TownPlanner.Plan(settings, seed)`: grid of avenues (X) with dead ends closed by end blocks,
  cross streets (Z); blocks of two plot rows back to back, one row outside the outer avenues;
  bars far apart; everything random comes from `System.Random(seed)`.
- [TownKit](../Assets/Scripts/Town/TownKit.cs) ([Assets/Prefabs/Town/TownKit.asset](../Assets/Prefabs/Town/TownKit.asset), built by [TownKitBuilder](../Assets/Editor/TownKitBuilder.cs) from `Town.fbx`):
  module prefabs facing +Z with the pivot on the building line, lights included.
- `TownAssembler.Build(plan, kit)`: instantiates the modules and generates the street, ground
  and wall meshes; editor- and runtime-safe.
- Generated towns may hold one island bar (ADR 0010): `TownPlan.island` ([IslandPlan](../Assets/Scripts/Town/IslandPlan.cs)), designed by
  [IslandCourse](../Assets/Scripts/Town/IslandCourse.cs) and built by [IslandAssembler](../Assets/Scripts/Town/IslandAssembler.cs), both runtime code like the planners.
- [TownLayout](../Assets/Scripts/Town/TownLayout.cs) (on the scene's `Town` root): keeps the plan at runtime (`TownLayout.Current.Plan`)
  for the map and anything else that needs the layout; a runtime generator calls `Set(plan)`.
- Now: fixed seed (`TownSceneBuilder.Seed`), 6 avenues × 4 segments × 5 plots per row, 16 bars,
  baked into the scene in the editor.
- The spawn bar alone uses bar variant 1 (Irish pub); the others use the base bar.
  [TownKitBuilder](../Assets/Editor/TownKitBuilder.cs) builds `Bar` and `IrishBar` prefabs from the same Blender module: `IrishPub_*`
  objects ([Art/Blender/irish_pub.py](../Art/Blender/irish_pub.py): chairs, stools, booths, fireplace, carpets, green panelling,
  bulb and ivy garlands) are kept only in `IrishBar`, which loses what they replace
  (`ReplacedInIrishBar`) and has dimmer, warmer interior lights. The map marks variant 1 with a
  small green badge edged in gold over the standard bar icon.

### Spline walls — [Assets/Scripts/Town/Walls/](../Assets/Scripts/Town/Walls/), `GoldenMile.Town.Walls` (ADR 0005)
- [SplineWall](../Assets/Scripts/Town/Walls/SplineWall.cs) (hand tool; only it and its editor use `com.unity.splines`) → [WallPath](../Assets/Scripts/Town/Walls/WallPath.cs) (plain
  polyline, runs, mitres) → [WallMesher](../Assets/Scripts/Town/Walls/WallMesher.cs) (runtime-safe, deterministic: sweeps body and mouldings,
  places [WallKit](../Assets/Scripts/Town/Walls/WallKit.cs) sections per bay) → mesh, collision mesh, lamps, door places.
- Generated towns build their houses with it ([TownHouse](../Assets/Scripts/Town/TownHouse.cs)). Doors open (ADR 0007): the face is
  cut over each door bay, a kit vestibule stands behind it, and [HouseDoor](../Assets/Scripts/Town/Walls/HouseDoor.cs) (an unsaved child, not
  networked) swings the leaf; the collision face stays whole, so players cannot go in.

## Scene
- [Assets/Scenes/Town.unity](../Assets/Scenes/Town.unity) is generated by [TownSceneBuilder](../Assets/Editor/TownSceneBuilder.cs) (GoldenMile > Build Town Scene):
  the assembled town (meshes saved in [Assets/Art/Town/Generated/](../Assets/Art/Town/Generated/)), a bartender in every bar,
  atmosphere, camera, spawn point, NetworkManager (+ UnityTransport, PlayerSpawner,
  SessionMenu, PlayerHud, TownsfolkDirector, NpcSpawner, TrafficSpawner). No player is placed in the scene;
  players are spawned by the NetworkManager.

## Vehicles
- Cars drive in the right-hand lane of every street (ADR 0004). [TrafficNetwork](../Assets/Scripts/Vehicles/TrafficNetwork.cs) computes the lanes
  from [TownPlan](../Assets/Scripts/Town/TownPlan.cs): a `TrafficLane` each way on every street (2 m right of the centre line, from stop
  line to stop line), connectors through every junction and a turnaround at every dead end. Nothing
  is baked or authored, so it follows whatever town the seed generates.
- `TrafficZone` (one per junction or dead end) gives right of way: first come, first served;
  connectors run together only if they stay 2.6 m apart (computed from the geometry). A car enters
  only with room on its way out, so a junction is never blocked by a queue beyond it.
- **Server-authoritative**, like the NPCs: [TrafficSpawner](../Assets/Scripts/Vehicles/TrafficSpawner.cs) (on the NetworkManager) builds the
  network once at server start and keeps cars only in the life zone round the players (`carsPerPlayer` each, at most `carCount`; spawned out of sight 55-110 m away, removed beyond 130 m). [CarDriver](../Assets/Scripts/Vehicles/CarDriver.cs) follows
  its route (pure pursuit about the rear axle, limited steering angle, never sideways, speed from
  the curve), picks a way at each junction, keeps its distance through the lanes (not physics),
  brakes for people ahead (box casts along the route), turns round at a dead end in three legs and
  passes on the left whoever has been standing in the lane. Clients see `NetworkTransform` in
  Server mode.
- [CarWheels](../Assets/Scripts/Vehicles/CarWheels.cs) runs on every instance: it spins the wheels and steers the front ones from the
  car's actual movement each frame, so wheel motion needs no network data.
- Prefabs in [Assets/Prefabs/Vehicles/](../Assets/Prefabs/Vehicles/), built by [VehiclePrefabBuilder](../Assets/Editor/VehiclePrefabBuilder.cs) (GoldenMile > Build
  Vehicle Prefabs), registered in `DefaultNetworkPrefabs.asset`. Models: Meshy cars prepared by
  [Art/Blender/prepare_meshy_vehicle.py](../Art/Blender/prepare_meshy_vehicle.py) (mesh cleanup + hole filling, wheels split off with
  their pivot on the axle), imported by [VehicleSetup](../Assets/Editor/VehicleSetup.cs) (list `VehicleSetup.Vehicles`).

## Game events — [Assets/Scripts/Events/](../Assets/Scripts/Events/), `GoldenMile.Events` (ADR 0011)
- [GameEventDirector](../Assets/Scripts/Events/GameEventDirector.cs) (server, NetworkManager) paces everything that turns up near the players now and then: it finds
  the `Gameplay.IGameEvent` components on its object ([PatrolEvent](../Assets/Scripts/Npc/PatrolEvent.cs), [PoliceEvent](../Assets/Scripts/Npc/PoliceEvent.cs), [UfoDirector](../Assets/Scripts/Ufo/UfoDirector.cs)),
  picks an eligible one by weight and calls `TryStart()`. Each event owns and removes what it spawned (out of the life zone of
  [PlayerPresence](../Assets/Scripts/Gameplay/PlayerPresence.cs)). Depends only on Gameplay.

## Flying saucer — [Assets/Scripts/Ufo/](../Assets/Scripts/Ufo/), `GoldenMile.Ufo` (ADR 0008)
- Depends only on Gameplay: victims are `IAbductable` (`Gameplay/Abduction.cs`), implemented by
  [PlayerAbduction](../Assets/Scripts/Player/PlayerAbduction.cs) (Player) and [NpcAbduction](../Assets/Scripts/Npc/NpcAbduction.cs) (Npc); neither references Ufo.
- [UfoDirector](../Assets/Scripts/Ufo/UfoDirector.cs) (server, NetworkManager) is a game event ([IGameEvent](../Assets/Scripts/Gameplay/IGameEvent.cs), paced by the
  GameEventDirector) that sends one [UfoSaucer](../Assets/Scripts/Ufo/UfoSaucer.cs) at a time. The saucer is
  server-driven (state byte + victim reference replicated); [UfoVisuals](../Assets/Scripts/Ufo/UfoVisuals.cs) draws the hull and beam on
  every machine; [UfoRescue](../Assets/Scripts/Ufo/UfoRescue.cs) is the E interaction that pulls a victim out of the beam.
- The server only tells a victim who carries it and since when ([Abduction](../Assets/Scripts/Gameplay/Abduction.cs)); the machine that
  owns the victim's movement (the owner for a player, the server for an NPC) moves the body.

## AI players — [Assets/Scripts/Bots/](../Assets/Scripts/Bots/), `GoldenMile.Bots` (ADR 0013)
- A bot is the player prefab spawned and owned by the server ([BotDirector](../Assets/Scripts/Bots/BotDirector.cs)),
  marked with `PlayerNetwork.ServerMakeBot` before the spawn and driven by [PlayerBot](../Assets/Scripts/Bots/PlayerBot.cs)
  (server only, a plain MonoBehaviour) through `ThirdPersonPlayer.Driver` (`IMovementDriver`) and the owner entry points
  `PlayerInteractor.TryInteract`, `PlayerInventory.TryUse/SelectSlot`, `PlayerDarts.ThrowAt/StopPlaying`,
  `PlayerPee.SetPeeing`. The owner-side simulation runs on the host as for the host's own player.
- **Rule for player code**: input, the camera, HUD messages, screen effects and cheats are for `IsLocalHuman`
  (`PlayerControl.IsLocalHuman()`: owned and not a bot), not `IsOwner`; owner-only components that read input implement
  `IHumanOnly`. Players are told apart by `PlayerNetwork.PlayerId` ([PlayerIds](../Assets/Scripts/Gameplay/PlayerIds.cs)),
  never by `OwnerClientId`; an RPC to one player's client skips bot ids.
- Bots are not connected clients: no place in `Connection.MaxPlayers`, not in `PlayerPresence`, nothing kept by `PlayerPersistence`.

## Dependency rules
When changing these boundaries, verify [Assets/Scripts](../Assets/Scripts/) (no namespace of Vehicles or Ufo is
used outside its own folder; no `UnityEditor` in the Town planners/assemblers, including `IslandCourse` and `IslandAssembler`).

| Who                                                                       | Sees                                   | Only through                                                                                                                                                                                       | Never references                                       |
| ------------------------------------------------------------------------- | -------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------ |
| Player ([PlayerKnockdown](../Assets/Scripts/Player/PlayerKnockdown.cs))                                                | cars and other hazards that knock down | `Gameplay.IKnockdownSource` (`Velocity`), found with GetComponentInParent from the overlapped collider; [CarDriver](../Assets/Scripts/Vehicles/CarDriver.cs) implements it                                                                  | `GoldenMile.Vehicles`                                  |
| Npc ([GrandmaPatrol](../Assets/Scripts/Npc/GrandmaPatrol.cs), [Hooligan](../Assets/Scripts/Npc/Hooligan.cs))                                                   | players' drunkenness                   | `Gameplay.IIntoxicated`, live ones in the `Gameplay.Intoxicated.All` registry; [PlayerVitals](../Assets/Scripts/Player/PlayerVitals.cs) implements it                                                                                        | `GoldenMile.Player`                                    |
| Ufo ([UfoSaucer](../Assets/Scripts/Ufo/UfoSaucer.cs), [UfoRescue](../Assets/Scripts/Ufo/UfoRescue.cs))                                            | abduction victims and rescuers         | `Gameplay.IAbductable` (`Abductables.All`), `Gameplay.IRescuer`; [PlayerAbduction](../Assets/Scripts/Player/PlayerAbduction.cs) and [NpcAbduction](../Assets/Scripts/Npc/NpcAbduction.cs) implement them                                                                               | `GoldenMile.Player`, `GoldenMile.Npc`                  |
| Player, Npc                                                               | the flying saucer                      | nothing: the saucer tells victims who carries them via `Gameplay.Abduction`                                                                                                                        | `GoldenMile.Ufo`                                       |
| Player ([PlayerInteractor](../Assets/Scripts/Player/PlayerInteractor.cs))                                               | everything usable with E               | abstract `Gameplay.Interactable` (NetworkBehaviour, registers in `Interactable.All`); [Bartender](../Assets/Scripts/Drinks/Bartender.cs), [DrinkPickup](../Assets/Scripts/Drinks/DrinkPickup.cs), [Dartboard](../Assets/Scripts/Darts/Dartboard.cs), [ItemPickup](../Assets/Scripts/Items/ItemPickup.cs), [TrashBin](../Assets/Scripts/Items/TrashBin.cs), [CanRecycler](../Assets/Scripts/Items/CanRecycler.cs), [UfoRescue](../Assets/Scripts/Ufo/UfoRescue.cs) derive from it | the concrete interactables                             |
| Hitters (cue, thrown item, dart, patrol cane, hooligan stick)                            | characters that can be struck          | `Gameplay.IHittable` + `Hit`, called only via `Gameplay.Impact.Strike` (server); [PlayerHits](../Assets/Scripts/Player/PlayerHits.cs), [NpcHits](../Assets/Scripts/Npc/NpcHits.cs), [BarPatron](../Assets/Scripts/Npc/BarPatron.cs), [GrandmaPatrol](../Assets/Scripts/Npc/GrandmaPatrol.cs), [Hooligan](../Assets/Scripts/Npc/Hooligan.cs) implement it; flinch is [HitReaction](../Assets/Scripts/Gameplay/HitReaction.cs)                       | `GoldenMile.Player`, `GoldenMile.Npc` from Items/Darts |
| Items ([ItemPickup](../Assets/Scripts/Items/ItemPickup.cs), [TrashBin](../Assets/Scripts/Items/TrashBin.cs), [CanRecycler](../Assets/Scripts/Items/CanRecycler.cs))                           | whoever carries items                  | `Items.IItemHolder`; [PlayerInventory](../Assets/Scripts/Player/PlayerInventory.cs) implements it                                                                                                                                               | `GoldenMile.Player`                                    |
| Drinks ([DrinkPickup](../Assets/Scripts/Drinks/DrinkPickup.cs))                                                    | whoever drinks                         | `Drinks.IDrinker`; [PlayerDrinking](../Assets/Scripts/Player/PlayerDrinking.cs) implements it                                                                                                                                                  | `GoldenMile.Player`                                    |
| Darts ([Dartboard](../Assets/Scripts/Darts/Dartboard.cs))                                                       | whoever plays                          | `Darts.IDartThrower`; [PlayerDarts](../Assets/Scripts/Player/PlayerDarts.cs) implements it                                                                                                                                                  | `GoldenMile.Player`                                    |
| Npc ([PolicePatrol](../Assets/Scripts/Npc/PolicePatrol.cs), [PrisonDesk](../Assets/Scripts/Npc/PrisonDesk.cs))                                  | players to fine, jail and bail out     | `Gameplay.ILawbreaker` (`Gameplay.Lawbreakers.All`); [PlayerLaw](../Assets/Scripts/Player/PlayerLaw.cs) implements it; fights via `Gameplay.Impact.Struck`                                                                                 | `GoldenMile.Player`                                    |
| Anything that pays or charges ([CanRecycler](../Assets/Scripts/Items/CanRecycler.cs))                             | money                                  | `Gameplay.IWallet`; [PlayerWallet](../Assets/Scripts/Player/PlayerWallet.cs) implements it                                                                                                                                                   | `GoldenMile.Player`                                    |
| Gameplay code                                                             | the HUD messages                       | `Gameplay.GameMessages.Posted` event (UI listens)                                                                                                                                                  | `GoldenMile.UI`                                        |
| Game code                                                                 | the network backend                    | `Networking.IConnectionService` via `Networking.Connection.Service` (`Connection.MaxPlayers` = 4)                                                                                                  | Sessions/Relay/Steam APIs                              |
| Backend calls (`Unity.Services.*`)                                        | Sessions, Relay                        | only `Networking.UnitySessionConnection` (a Steam backend would be a second implementation behind [Connection](../Assets/Scripts/Networking/Connection.cs))                                                                                    | anything else in [Assets/Scripts](../Assets/Scripts/)                      |
| Town ([TownPlanner](../Assets/Scripts/Town/TownPlanner.cs), [OrganicTownPlanner](../Assets/Scripts/Town/OrganicTownPlanner.cs), [TownAssembler](../Assets/Scripts/Town/TownAssembler.cs), [WallMesher](../Assets/Scripts/Town/Walls/WallMesher.cs)) | plan, kit, wall paths                  | pure runtime code: `System.Random(seed)`, same seed = same town                                                                                                                                    | `UnityEditor`, `UnityEngine.Random`                    |
| [WallMesher](../Assets/Scripts/Town/Walls/WallMesher.cs)                                                              | wall lines                             | `Walls.WallPath` (plain polyline); only [SplineWall](../Assets/Scripts/Town/Walls/SplineWall.cs) uses `com.unity.splines`                                                                                                                      | Splines package                                        |
| Map and runtime consumers of the layout                                   | town layout                            | `Town.TownLayout.Current.Plan`                                                                                                                                                                     | the scene's geometry                                   |

Notes: `Player` may use `Items`, `Drinks`, `Darts`, `Gameplay` and `Town` (the plan via `TownLayout`, [DistantLights](../Assets/Scripts/Town/DistantLights.cs)); `Npc` may use `Town`
([TownEntrances](../Assets/Scripts/Npc/TownEntrances.cs), [Pedestrians](../Assets/Scripts/Npc/Pedestrians.cs)) and
`Gameplay`; `Bots` may use `Player`, `Gameplay`, `Drinks`, `Darts` and `Npc` ([PrisonDesk](../Assets/Scripts/Npc/PrisonDesk.cs)), never `Ufo` (the beam rescue is found as an `Interactable` on the victim); only `UI` ([SessionMenu](../Assets/Scripts/UI/SessionMenu.cs)) references `Bots`; `Ufo` uses `Gameplay` only; `Events` uses `Gameplay` only (events are found through `Gameplay.IGameEvent`; [PatrolEvent](../Assets/Scripts/Npc/PatrolEvent.cs), [PoliceEvent](../Assets/Scripts/Npc/PoliceEvent.cs) and [UfoDirector](../Assets/Scripts/Ufo/UfoDirector.cs) implement it, so `Events` never names Npc or Ufo).
