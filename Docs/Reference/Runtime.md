# Runtime code catalog

[Project map](../ProjectMap.md) · [Architecture](../Architecture.md)

## Runtime code — Assets/Scripts

### Networking — GoldenMile.Networking
Details: [Docs/Architecture.md](../Architecture.md) (Networking), Docs/Decisions/.

| File | Kind | Authority | Role |
|---|---|---|---|
| [Connection](../../Assets/Scripts/Networking/Connection.cs) | static | — | Single access point to the active backend: `Connection.Service`, `Connection.MaxPlayers` (4) |
| [IConnectionService](../../Assets/Scripts/Networking/IConnectionService.cs) | interface | — | Create/join/leave a game (play = quick join or host, host, join by code, leave); also `ConnectionException` |
| [UnitySessionConnection](../../Assets/Scripts/Networking/UnitySessionConnection.cs) | plain class | — | [IConnectionService](../../Assets/Scripts/Networking/IConnectionService.cs) over Multiplayer Services Sessions + Relay; the only backend caller; starts/stops the NetworkManager |
| [PlayerSpawner](../../Assets/Scripts/Networking/PlayerSpawner.cs) | MonoBehaviour | server | On the NetworkManager: connection approval, refuses beyond `MaxPlayers`, picks spawn slot, keeps leavers' data |
| [PlayerReturnData](../../Assets/Scripts/Networking/PlayerReturnData.cs) | plain class | server | What the server keeps of a leaver; also static `JoinTicket` (client's connection data: player key, town) |

### Player — GoldenMile.Player
Details: [Docs/Architecture.md](../Architecture.md) (Player), [Docs/Systems/Gameplay.md](../Systems/Gameplay.md).

| File | Kind | Authority | Role |
|---|---|---|---|
| [PlayerNetwork](../../Assets/Scripts/Player/PlayerNetwork.cs) | NetworkBehaviour | owner | Thin network layer: enables owner-only components, announces `PlayerNetwork.Local`; registry `All`; bot marking (`ServerMakeBot`, `IsBot`, `IsLocalHuman`, `PlayerId`, `ServerSay`); also `PlayerControl` (IsLocalHuman / IsBot extensions), `IHumanOnly`, `BotNames` (ADR 0013) |
| [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) | MonoBehaviour | owner | Movement (walk, sprint, jump with coyote time) and Animator parameters from input or an `IMovementDriver` (a bot); enabled only on the owner; `SpeedMultiplier`, `SidewaysDrift`, `MovementLocked`, `ResetVelocity` (after a teleport) |
| [PlayerCamera](../../Assets/Scripts/Player/PlayerCamera.cs) | MonoBehaviour | owner | Scene camera: first person by default, B orbit view, orbits the ragdoll when down (look still works); adds [DistantLights](../../Assets/Scripts/Town/DistantLights.cs) |
| [InputCapture](../../Assets/Scripts/Player/InputCapture.cs) | static class | local | Flags an overlay (MinigameHud) sets to take Attack/Jump (`Buttons`) and camera look (`Look`) from the player while open |
| [LocalPlayerCamera](../../Assets/Scripts/Player/LocalPlayerCamera.cs) | MonoBehaviour | owner | Points the scene's [PlayerCamera](../../Assets/Scripts/Player/PlayerCamera.cs) at this client's own player when it spawns |
| [PlayerVitals](../../Assets/Scripts/Player/PlayerVitals.cs) | NetworkBehaviour | server | Health, intoxication, bladder (server-write NetworkVariables); implements [IIntoxicated](../../Assets/Scripts/Gameplay/IIntoxicated.cs); `Damage`, `Drink`, `Relieve(amount)` |
| [PlayerWallet](../../Assets/Scripts/Player/PlayerWallet.cs) | NetworkBehaviour | server | Money in whole dollars (server-write); implements [IWallet](../../Assets/Scripts/Gameplay/IWallet.cs) |
| [PlayerMoneyCheat](../../Assets/Scripts/Player/PlayerMoneyCheat.cs) | NetworkBehaviour | owner input, server applies | Cheat (editor/development): `Cheats/MoneyUp`/`MoneyDown` add or take $10 |
| [PlayerLaw](../../Assets/Scripts/Player/PlayerLaw.cs) | NetworkBehaviour | server (jail state replicated), owner teleports | Implements [ILawbreaker](../../Assets/Scripts/Gameplay/ILawbreaker.cs): fines are told to the owner, arrest/release chain (CRT vanish, owner teleport, appear), sentence timer, `LocalScreenTransition` for the HUD |
| [PlayerInventory](../../Assets/Scripts/Player/PlayerInventory.cs) | NetworkBehaviour | server | 5 slots (NetworkList of ids) + owner-written selected slot; melee/throw RPCs; implements [IItemHolder](../../Assets/Scripts/Items/IItemHolder.cs) |
| [PlayerInteractor](../../Assets/Scripts/Player/PlayerInteractor.cs) | NetworkBehaviour | server | Owner focuses an [Interactable](../../Assets/Scripts/Gameplay/Interactable.cs), E sends `InteractRpc`, server re-checks range and `CanInteract` |
| [PlayerHits](../../Assets/Scripts/Player/PlayerHits.cs) | NetworkBehaviour | server | The player as [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs): server takes health; a knockdown goes to the owner |
| [PlayerKnockdown](../../Assets/Scripts/Player/PlayerKnockdown.cs) | NetworkBehaviour | owner | Ragdoll knockdown by [IKnockdownSource](../../Assets/Scripts/Gameplay/IKnockdownSource.cs), get-up, pose RPCs to others ([Ragdoll](../../Assets/Scripts/Gameplay/Ragdoll.cs), `RagdollPose`) |
| [PlayerPresence](../../Assets/Scripts/Gameplay/PlayerPresence.cs) | static | server | The players' positions and the life zone (cull radius 130 m, spawn ring 55-110 m) for townsfolk, cars and events |
| [GetUpState](../../Assets/Scripts/Player/GetUpState.cs) | StateMachineBehaviour | owner | On GetUpBack/GetUpFront states: tells [PlayerKnockdown](../../Assets/Scripts/Player/PlayerKnockdown.cs) when getting up starts and ends |
| [PlayerDrinking](../../Assets/Scripts/Player/PlayerDrinking.cs) | NetworkBehaviour | server | Server hands over a [DrinkData](../../Assets/Scripts/Drinks/DrinkData.cs); owner plays the Drink layer; server applies it at the end; implements [IDrinker](../../Assets/Scripts/Drinks/IDrinker.cs) |
| [PlayerDrunkenness](../../Assets/Scripts/Player/PlayerDrunkenness.cs) | MonoBehaviour | owner | Rounds intoxication to a drunk level, sets Animator `Drunk`, slows the player and makes the walk veer |
| [PlayerWaterRespawn](../../Assets/Scripts/Player/PlayerWaterRespawn.cs) | MonoBehaviour | owner | Island bar of a generated town (reads `TownLayout.Current.Plan`): sinking 0.6 m below the water in the basin teleports the owner to the furthest checkpoint reached (or the start; after reaching the island, the exit); waits while knocked down; 1 s cooldown |
| [PlayerWaterSplash](../../Assets/Scripts/Player/PlayerWaterSplash.cs) | MonoBehaviour | all clients | Local visual and sound only: when the transform crosses the island pond's water level downwards inside the basin, plays droplets, a foam ring (no start speed), drifting foam patches (procedural blob texture, 2.5–4.5 s) and the sound bank `waterSplash` (quiet, placeholder) at the surface point; ignores teleports (>3 m per frame) and has a 0.5 s cooldown; material `M_WaterSplash` wired by Build Player Prefab |
| [PlayerBarTeleportCheat](../../Assets/Scripts/Player/PlayerBarTeleportCheat.cs) | MonoBehaviour | owner | Cheat (editor and development builds): F7 (`Cheats/TeleportToNextBar`) teleports the owner 1.6 m in front of the next bar in plan order after the nearest one, facing its door; not while knocked down |
| [DrinkHandIK](../../Assets/Scripts/Player/DrinkHandIK.cs) | MonoBehaviour | every client | On the model: IK pass moving the left hand so the mug reaches the mouth |
| [DrunkVision](../../Assets/Scripts/Player/DrunkVision.cs) | MonoBehaviour | every client | Local drunk view (blur, bloom, vignette, hue); creates itself on start; G cheat toggles; `WarpScreenPoint` lets screen-space UI swim and double with it |
| [DrunkScreenPass](../../Assets/Scripts/Player/DrunkScreenPass.cs) | plain class | every client | URP `ScriptableRenderPass` for the swim/double-vision pass; enqueued by [DrunkVision](../../Assets/Scripts/Player/DrunkVision.cs) |
| [PlayerDarts](../../Assets/Scripts/Player/PlayerDarts.cs) | NetworkBehaviour | server | Darts at the oche: owner aims/throws, server flies and scores; implements [IDartThrower](../../Assets/Scripts/Darts/IDartThrower.cs) |
| [PlayerAbduction](../../Assets/Scripts/Player/PlayerAbduction.cs) | NetworkBehaviour | server | Server seizes/releases; owner floats the body in the beam; implements `IAbductable`, `IRescuer` |
| [PlayerPee](../../Assets/Scripts/Player/PlayerPee.cs) | NetworkBehaviour | server (peeing flag replicated) | Hold V: owner asks, server drains the bladder and stops when empty; every client plays the stream, splashes, [PeePuddle](../../Assets/Scripts/Player/PeePuddle.cs), crotch mosaic and sounds from the [SoundBank](../../Assets/Scripts/Gameplay/SoundBank.cs); owner stands still meanwhile |
| [PeePuddle](../../Assets/Scripts/Player/PeePuddle.cs) | MonoBehaviour | every client | Local puddle disc that grows while fed and dries after ~35 s; at most 12 |
| [PeeHandIK](../../Assets/Scripts/Player/PeeHandIK.cs) | MonoBehaviour | every client | On the model: Pee layer IK pass puts both hands at the fly (crotch and pelvis frame from [PlayerPee](../../Assets/Scripts/Player/PlayerPee.cs)), elbows out |
| [PlayerPersistence](../../Assets/Scripts/Player/PlayerPersistence.cs) | NetworkBehaviour | server | Hands position, vitals, money and inventory to [PlayerSpawner](../../Assets/Scripts/Networking/PlayerSpawner.cs) on leave; restores on return |
| [DebugFreeCam](../../Assets/Scripts/Player/DebugFreeCam.cs) | MonoBehaviour | every client | F8 debug fly camera (local only, nothing networked); creates itself on start |

### Gameplay — GoldenMile.Gameplay
Details: [Docs/Systems/Gameplay.md](../Systems/Gameplay.md).

| File | Kind | Authority | Role |
|---|---|---|---|
| [Interactable](../../Assets/Scripts/Gameplay/Interactable.cs) | NetworkBehaviour | server | Abstract base of everything usable with E: `Prompt`, `Range`, `CanInteract`, `Interact`; registry `All` |
| [IKnockdownSource](../../Assets/Scripts/Gameplay/IKnockdownSource.cs) | interface | owner | A hazard that knocks players down by `Velocity` (implemented by [CarDriver](../../Assets/Scripts/Vehicles/CarDriver.cs)) |
| [PlayerIds](../../Assets/Scripts/Gameplay/PlayerIds.cs) | static | — | Player identity: a human's client id or a bot id (`Bot(n)`, `IsBot`, `BotNumber`); what `Hit.attacker` and the registries' `ClientId` carry (ADR 0013) |
| [Ragdoll](../../Assets/Scripts/Gameplay/Ragdoll.cs) | MonoBehaviour | every client | Animated / simulated / posed bones; blends back to animation; built by [RagdollBuilder](../../Assets/Editor/RagdollBuilder.cs); used by [PlayerKnockdown](../../Assets/Scripts/Player/PlayerKnockdown.cs) (owner simulates); the wire struct `RagdollPose` is in the same file |
| [RootMotionRelay](../../Assets/Scripts/Gameplay/RootMotionRelay.cs) | MonoBehaviour | owner | On the model: applies get-up root motion to the character root while `Active` (PlayerKnockdown) |
| [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) | interface | server | Something that can be struck; also struct `Hit` (damage, knockdown, point, impulse, attacker) |
| [Impact](../../Assets/Scripts/Gameplay/Impact.cs) | static | server | `Impact.Strike`: the one call for every blow; applies the `Hit` and triggers [HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs); raises `Struck` for blows a player struck (the police watch it) |
| [HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs) | NetworkBehaviour | every client | Server decides the blow; every client plays the spring flinch on the nearest humanoid bone |
| [HumanoidBones](../../Assets/Scripts/Gameplay/HumanoidBones.cs) | static | — | Finds the humanoid bone nearest to a point |
| [IIntoxicated](../../Assets/Scripts/Gameplay/IIntoxicated.cs) | interface | — | Drunkenness others react to; also static registry `Intoxicated` (`All`) |
| [IGameEvent](../../Assets/Scripts/Gameplay/IGameEvent.cs) | interface | server | One kind of game event the [GameEventDirector](../../Assets/Scripts/Events/GameEventDirector.cs) paces (weight, first delay, cooldown, limit, `TryStart`); ADR 0011 |
| [IWallet](../../Assets/Scripts/Gameplay/IWallet.cs) | interface | — | Whoever has money; lets shops/recyclers work without Player |
| [ILawbreaker](../../Assets/Scripts/Gameplay/ILawbreaker.cs) | interface + registry | — | Someone the police fine, jail and bail out (`Lawbreakers.All`, enum `Offence`); lets Npc work without Player |
| [CrtEffect](../../Assets/Scripts/Gameplay/CrtEffect.cs) | static | every client | Old-TV switch off/on of a character (`Vanish`/`Appear`), run by [CrtEffectRunner](../../Assets/Scripts/Gameplay/CrtEffectRunner.cs) on the root; visual model only, restores it exactly |
| [CrtEffectRunner](../../Assets/Scripts/Gameplay/CrtEffectRunner.cs) | MonoBehaviour | every client | Hidden runner of CrtEffect: squash, white line, dot, light, sounds |
| [GameMessages](../../Assets/Scripts/Gameplay/GameMessages.cs) | static | every client | Short HUD messages for the local player (`Posted` event) |
| [FootballBroadcast](../../Assets/Scripts/Gameplay/FootballBroadcast.cs) | MonoBehaviour | every client | Fixed goal timetable from the network clock for the bar TVs; sets shader globals |
| [NavBlocker](../../Assets/Scripts/Gameplay/NavBlocker.cs) | static | server | Makes a fixed street object a carving NavMeshObstacle hole in the NPC NavMesh |
| [SoloTimeScale](../../Assets/Scripts/Gameplay/SoloTimeScale.cs) | MonoBehaviour | every client | Solo game only: mouse wheel changes `Time.timeScale`; creates itself on start |
| [SoundBank](../../Assets/Scripts/Gameplay/SoundBank.cs) | ScriptableObject | every client | The WAV clips of all sound effects (`Resources/SoundBank.asset`, WAVs in `Assets/Art/Audio/`); `SoundBank.Instance` |
| [Abduction](../../Assets/Scripts/Gameplay/Abduction.cs) | interface | server | `IAbductable`, `Abductables` registry, `IRescuer`, structs `TractorLift` and [Abduction](../../Assets/Scripts/Gameplay/Abduction.cs) (replicated carrier + time + ground height) |

### Items — GoldenMile.Items
Details: [Docs/Architecture.md](../Architecture.md) (Items), [Docs/Systems/Gameplay.md](../Systems/Gameplay.md).

| File | Kind | Authority | Role |
|---|---|---|---|
| [ItemData](../../Assets/Scripts/Items/ItemData.cs) | ScriptableObject | — | An item kind (use, prefabs, damage, reach, timings); also enum `ItemUse` (Melee/Throw) |
| [ItemDatabase](../../Assets/Scripts/Items/ItemDatabase.cs) | ScriptableObject | — | All [ItemData](../../Assets/Scripts/Items/ItemData.cs); the id is the index (never persist ids) |
| [IItemHolder](../../Assets/Scripts/Items/IItemHolder.cs) | interface | server | Whoever can carry items ([PlayerInventory](../../Assets/Scripts/Player/PlayerInventory.cs)) |
| [ItemPickup](../../Assets/Scripts/Items/ItemPickup.cs) | NetworkBehaviour | server | World item (Interactable "Pick up"): server-simulated Rigidbody, launch/throw, strikes [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) |
| [ItemSpawnPoint](../../Assets/Scripts/Items/ItemSpawnPoint.cs) | MonoBehaviour | — | Scene marker where an item rests at game start |
| [ItemSpawner](../../Assets/Scripts/Items/ItemSpawner.cs) | MonoBehaviour | server | On the NetworkManager: spawns each [ItemSpawnPoint](../../Assets/Scripts/Items/ItemSpawnPoint.cs)'s world prefab when hosting |
| [TrashBin](../../Assets/Scripts/Items/TrashBin.cs) | NetworkBehaviour | server | In-scene Interactable: search for empty cans, refills after a delay |
| [CanRecycler](../../Assets/Scripts/Items/CanRecycler.cs) | NetworkBehaviour | server | In-scene Interactable: takes empty cans from the holder, pays into the [IWallet](../../Assets/Scripts/Gameplay/IWallet.cs) |

### Drinks — GoldenMile.Drinks
Details: [Docs/Architecture.md](../Architecture.md) (Drinks and the bar).

| File | Kind | Authority | Role |
|---|---|---|---|
| [DrinkData](../../Assets/Scripts/Drinks/DrinkData.cs) | ScriptableObject | — | A kind of drink (alcohol, volume, leftover `Empty`); [Assets/Data/Drinks/](../../Assets/Data/Drinks/) |
| [IDrinker](../../Assets/Scripts/Drinks/IDrinker.cs) | interface | server | Someone who can drink a served drink ([PlayerDrinking](../../Assets/Scripts/Player/PlayerDrinking.cs)) |
| [Bartender](../../Assets/Scripts/Drinks/Bartender.cs) | NetworkBehaviour | server | In-scene Interactable: E orders a beer, one mug on the counter at a time |
| [DrinkPickup](../../Assets/Scripts/Drinks/DrinkPickup.cs) | NetworkBehaviour | server | Served mug (Interactable): E gives its [DrinkData](../../Assets/Scripts/Drinks/DrinkData.cs) to the [IDrinker](../../Assets/Scripts/Drinks/IDrinker.cs) and despawns it |

### Darts — GoldenMile.Darts
Details: [Docs/Architecture.md](../Architecture.md) (Darts), [Docs/Systems/Gameplay.md](../Systems/Gameplay.md).

| File | Kind | Authority | Role |
|---|---|---|---|
| [Dartboard](../../Assets/Scripts/Darts/Dartboard.cs) | NetworkBehaviour | server | In-scene Interactable per bar: turn, scoring, best turn, throw broadcast |
| [IDartThrower](../../Assets/Scripts/Darts/IDartThrower.cs) | interface | server | Someone who can play darts ([PlayerDarts](../../Assets/Scripts/Player/PlayerDarts.cs)) |
| [DartboardLayout](../../Assets/Scripts/Darts/DartboardLayout.cs) | static | — | Board maths (sectors, rings, bull) shared by scoring and the face texture |
| [DartFlight](../../Assets/Scripts/Darts/DartFlight.cs) | static | server | Ballistic arc `Simulate`/`Position`; also struct `DartHit` |
| [DartBody](../../Assets/Scripts/Darts/DartBody.cs) | plain class | server | Tests a dart against a character's skinned mesh as posed now; hit kept relative to a bone |
| [ThrownDart](../../Assets/Scripts/Darts/ThrownDart.cs) | MonoBehaviour | every client | Local dart flying the arc, sticking to the board or a bone; not a networked object |

### Npc — GoldenMile.Npc
Details: [Docs/Architecture.md](../Architecture.md) (Townsfolk NPCs, patrol, police),
[Docs/Systems/Gameplay.md](../Systems/Gameplay.md), [Docs/Systems/Characters.md](../Systems/Characters.md).

| File | Kind | Authority | Role |
|---|---|---|---|
| [NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs) | MonoBehaviour | server | On the NetworkManager: builds the NavMesh, starts [TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs) and [HooliganDirector](../../Assets/Scripts/Npc/HooliganDirector.cs) |
| [PatrolEvent](../../Assets/Scripts/Npc/PatrolEvent.cs) | MonoBehaviour | server | [IGameEvent](../../Assets/Scripts/Gameplay/IGameEvent.cs) on the NetworkManager: anti-alcohol squads near the players (`patrolPrefab`, `squadSize`, `maxSquads`), drift towards the nearest player, removed out of the life zone |
| [PoliceEvent](../../Assets/Scripts/Npc/PoliceEvent.cs) | MonoBehaviour | server | [IGameEvent](../../Assets/Scripts/Gameplay/IGameEvent.cs) on the NetworkManager: lone officers (`policePrefabs` in turn, `maxOfficers`) near the players, beat re-centred on the nearest player, removed out of the life zone |
| [SidewalkSpots](../../Assets/Scripts/Npc/SidewalkSpots.cs) | static class | server | Sidewalk spawn spots 55-110 m from a player out of sight, nearest player, spots away from the players (for the game events) | 
| [TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs) | MonoBehaviour | server | Keeps ~16 townsfolk round each player; spawns out of doors, culls far ones; seats 2-3 townsfolk in bars near players |
| [Townsperson](../../Assets/Scripts/Npc/Townsperson.cs) | NetworkBehaviour | server | One townsperson's errands and door phases (`Doorway` replicated) |
| [NpcWander](../../Assets/Scripts/Npc/NpcWander.cs) | NetworkBehaviour | server | Runs the NavMeshAgent on the server, `Directed` mode, `WalkTo`, `Chase`/`EndChase` (run anywhere on the NavMesh), `Stagger`; drives Animator Speed |
| [NpcHits](../../Assets/Scripts/Npc/NpcHits.cs) | NetworkBehaviour | server | Townsperson as [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs): shove and stagger (seated in a bar: only anger, via BarSitter) |
| [NpcAbduction](../../Assets/Scripts/Npc/NpcAbduction.cs) | NetworkBehaviour | server | Townsperson as `IAbductable`: suspends errand, moves body under the carrier |
| [BarPatron](../../Assets/Scripts/Npc/BarPatron.cs) | NetworkBehaviour | server | In-scene seated bar customer (island bar only); one replicated activity byte drives animation; [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) |
| [PatronMood](../../Assets/Scripts/Npc/PatronMood.cs) | plain class | server | What a seated customer does next (`Activity` enum = Animator int; weighted pick, goal and blow reactions); shared by BarPatron and BarSitter |
| [BarSeat](../../Assets/Scripts/Npc/BarSeat.cs) | MonoBehaviour | data on every machine, claims on the server | A free seat baked in an ordinary bar by `PatronBuilder.AddSeats` (id, mug point, TV, approach point); static registry, `PickFree`, `NearestOccupied` |
| [BarSitter](../../Assets/Scripts/Npc/BarSitter.cs) | NetworkBehaviour | server | Townsperson (not Grandma) who sits on a BarSeat: moves the body to the seat pose, runs PatronMood; replicates seat id, activity and neighbour id (mugs and head on every client; Animator through NetworkAnimator) |
| [PatronHead](../../Assets/Scripts/Npc/PatronHead.cs) | MonoBehaviour | every client | Turns a seated patron's head and shoulders towards the TV or neighbour (OnAnimatorIK) |
| [GrandmaPatrol](../../Assets/Scripts/Npc/GrandmaPatrol.cs) | NetworkBehaviour | server | Anti-alcohol granny: patrol/alert/chase drunks via [IIntoxicated](../../Assets/Scripts/Gameplay/IIntoxicated.cs), beats them via `Impact.Strike`; [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) |
| [PolicePatrol](../../Assets/Scripts/Npc/PolicePatrol.cs) | NetworkBehaviour | server | Police officer over `NpcWander`: walks the beat (`Assign(beatCentre, beatRadius)` before Spawn); sees peeing and fighting players ([ILawbreaker](../../Assets/Scripts/Gameplay/ILawbreaker.cs), `Impact.Struck`), chases, fines or arrests them (CRT vanish RPC, then despawns); not a Townsperson, no NpcAbduction |
| [Sight](../../Assets/Scripts/Npc/Sight.cs) | static | server | View cone and clear line of sight, shared by GrandmaPatrol and PolicePatrol |
| [Prison](../../Assets/Scripts/Npc/Prison.cs) | MonoBehaviour | server | In-scene on each prison: registry `Prison.All`, `Nearest`, cells (`Prison_Cell_*`), release point (`Prison_Gate`), window point |
| [PrisonDesk](../../Assets/Scripts/Npc/PrisonDesk.cs) | NetworkBehaviour | server | In-scene Interactable at the bail window: frees a jailed friend for $100 |
| [PatrolSquad](../../Assets/Scripts/Npc/PatrolSquad.cs) | plain class | server | Shared state of a granny squad (leader, target, blows landed) |
| [CaneGrip](../../Assets/Scripts/Npc/CaneGrip.cs) | MonoBehaviour | every client | Visual only: how a patrol granny holds and swings her cane |
| [Hooligan](../../Assets/Scripts/Npc/Hooligan.cs) | NetworkBehaviour | server (fleeing flag replicated) | Street hooligan: roam, whistle (3D, clips from the [SoundBank](../../Assets/Scripts/Gameplay/SoundBank.cs)), chase and beat a player with a stick; health, beaten he covers his face and runs from the players crying, despawned once far and out of their sight; [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) |
| [HooliganGang](../../Assets/Scripts/Npc/HooliganGang.cs) | plain class | server | Shared state of a gang of 1-4 hooligans (leader = first member; a beaten one leaves it, target, blows, knockdowns, cooldown) |
| [HooliganDirector](../../Assets/Scripts/Npc/HooliganDirector.cs) | MonoBehaviour | server | On the NetworkManager: spawns gangs 45-80 m from the players, despawns those left far behind |
| [TownEntrances](../../Assets/Scripts/Npc/TownEntrances.cs) | static | server | The town's doors (houses, bars except the island bar, hospital, prison) reachable on the NavMesh; also `Entrance`, enum `EntranceKind` |
| [TownNavMesh](../../Assets/Scripts/Npc/TownNavMesh.cs) | static | server | Builds the town NavMesh from colliders and marks sidewalks/zebras as [Pedestrians](../../Assets/Scripts/Npc/Pedestrians.cs) area; a `NavMeshBuildMarkup` makes the island bar subtree (`IslandAssembler.RootName`) Not Walkable; `CanWalk` tests reachability leg by leg past `CalculatePath`'s search budget |
| [Pedestrians](../../Assets/Scripts/Npc/Pedestrians.cs) | static | — | The `Sidewalk` NavMesh area index and mask |

### Vehicles — GoldenMile.Vehicles
Details: [Docs/Architecture.md](../Architecture.md) (Vehicles), [Docs/Systems/Gameplay.md](../Systems/Gameplay.md), ADR 0004.

| File | Kind | Authority | Role |
|---|---|---|---|
| [TrafficSpawner](../../Assets/Scripts/Vehicles/TrafficSpawner.cs) | MonoBehaviour | server | On the NetworkManager: builds [TrafficNetwork](../../Assets/Scripts/Vehicles/TrafficNetwork.cs) and keeps cars (at most `carCount`, `carsPerPlayer` each) in the life zone round the players |
| [TrafficNetwork](../../Assets/Scripts/Vehicles/TrafficNetwork.cs) | plain class | server | Lanes from [TownPlan](../../Assets/Scripts/Town/TownPlan.cs); also classes `TrafficLane` and `TrafficZone` (junction right of way) |
| [CarDriver](../../Assets/Scripts/Vehicles/CarDriver.cs) | NetworkBehaviour | server | Drives one car along lanes (pure pursuit), brakes for people, turns at dead ends; implements [IKnockdownSource](../../Assets/Scripts/Gameplay/IKnockdownSource.cs) |
| [CarWheels](../../Assets/Scripts/Vehicles/CarWheels.cs) | MonoBehaviour | every client | Spins and steers wheels from the car's actual movement; no network data |

### Town — GoldenMile.Town
Details: [Docs/Systems/Town.md](../Systems/Town.md), ADR 0009 (modular town).

| File | Kind | Authority | Role |
|---|---|---|---|
| [TownPlan](../../Assets/Scripts/Town/TownPlan.cs) | plain class | — | The town as data (streets, junctions, lots, props, walls, houses, spawn, `island` / `HasIsland`); also lot/prop/segment structs and enums `LotKind`, `PropKind` |
| [TownPlanner](../../Assets/Scripts/Town/TownPlanner.cs) | static | — | Grid-town plan from a seed (`System.Random`); also class `TownPlanSettings` |
| [OrganicTownPlanner](../../Assets/Scripts/Town/OrganicTownPlanner.cs) | static | — | Organic-town plan from a seed (curved streets, line houses, optional island bar); also class `OrganicTownSettings` |
| [TownKit](../../Assets/Scripts/Town/TownKit.cs) | ScriptableObject | — | Module prefabs the town is built from ([Assets/Prefabs/Town/TownKit.asset](../../Assets/Prefabs/Town/TownKit.asset)), plus the island bar materials (water, stone, sand, wood, lamp glow) |
| [TownAssembler](../../Assets/Scripts/Town/TownAssembler.cs) | static | editor+runtime | Plan + kit → GameObjects and street/ground/wall meshes (ground with a hole for the island basin); also class `Result` |
| [IslandAssembler](../../Assets/Scripts/Town/IslandAssembler.cs) | static | editor+runtime | Island bar plan → basin, water, island, apron, course, lanterns, railing under a root named `Island`; called by TownAssembler |
| [TownLayout](../../Assets/Scripts/Town/TownLayout.cs) | MonoBehaviour | every client | On the scene's `Town` root: keeps the plan at runtime (`Current`, `Set`) |
| [TownHouse](../../Assets/Scripts/Town/TownHouse.cs) | MonoBehaviour | every client | Line house built from its outline by [WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs) whenever enabled (mesh not saved) |
| [TownMapTexture](../../Assets/Scripts/Town/TownMapTexture.cs) | static | — | Renders a [TownPlan](../../Assets/Scripts/Town/TownPlan.cs) into a top-down map texture (island basin, island and course included); `Uv` for markers |
| [DistantLights](../../Assets/Scripts/Town/DistantLights.cs) | MonoBehaviour | every client | Switches off point lights far from the camera (local); lives on the player camera |
| [PolyLine](../../Assets/Scripts/Town/PolyLine.cs) | static | — | Flat polyline/polygon geometry in XZ, deterministic |
| [IslandPlan](../../Assets/Scripts/Town/IslandPlan.cs) | plain class | — | Island bar data in `TownPlan.island` (`exists` flag): basin outline, water level, gate, start/checkpoints/exit, course pieces, lanterns, railing; also structs `CoursePiece`, `CoursePoint`, enum `CoursePieceKind` |
| [IslandCourse](../../Assets/Scripts/Town/IslandCourse.cs) | static | — | Designs and validates the island bar course (`Design`, `Validate`, `EdgeGap`); seed-deterministic, `System.Random` only |
| [MeshBuilder](../../Assets/Scripts/Town/MeshBuilder.cs) | plain class | — | Collects faces per material into one mesh with submeshes |

### Town/Walls — GoldenMile.Town.Walls
Details: [Docs/Systems/Town.md](../Systems/Town.md) (Spline walls), ADR 0005, ADR 0007.

| File | Kind | Authority | Role |
|---|---|---|---|
| [WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs) | static | editor+runtime | Sweeps wall body and mouldings along [WallPath](../../Assets/Scripts/Town/Walls/WallPath.cs), places kit sections; also `WallSpec`, `WallGeometry`, `DoorPlace` |
| [WallPath](../../Assets/Scripts/Town/Walls/WallPath.cs) | plain class | — | Wall line as plain data: polyline cut into runs (also nested `Run`) |
| [WallKit](../../Assets/Scripts/Town/Walls/WallKit.cs) | ScriptableObject | — | Window/door/moulding pieces of walls ([Assets/Prefabs/Town/WallKit.asset](../../Assets/Prefabs/Town/WallKit.asset)); also class `WallSection` |
| [SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs) | MonoBehaviour | editor+runtime | Hand tool: spline → [WallPath](../../Assets/Scripts/Town/Walls/WallPath.cs) → mesh; the only user of `com.unity.splines` |
| [HouseDoor](../../Assets/Scripts/Town/Walls/HouseDoor.cs) | MonoBehaviour | every client | Local (not networked) swinging door, driven by [Townsperson](../../Assets/Scripts/Npc/Townsperson.cs)'s replicated phase; registry `All` |

### UI — GoldenMile.UI
Details: [Docs/Architecture.md](../Architecture.md) (UI).

| File | Kind | Authority | Role |
|---|---|---|---|
| [SessionMenu](../../Assets/Scripts/UI/SessionMenu.cs) | MonoBehaviour | every client | Temporary IMGUI main menu: Play, Solo, Leave, AI players count ([BotDirector](../../Assets/Scripts/Bots/BotDirector.cs).Desired); talks only to `Connection.Service` |
| [PlayerHud](../../Assets/Scripts/UI/PlayerHud.cs) | MonoBehaviour | every client | Temporary IMGUI HUD: vitals bars, inventory slots, money, E prompt, darts view, messages |
| [ScreenTransitionOverlay](../../Assets/Scripts/UI/ScreenTransitionOverlay.cs) | MonoBehaviour | local player | Fullscreen CRT switch off/on while the local player is arrested or released (from `PlayerLaw.LocalScreenTransition`; added by PlayerHud) |
| [TownMap](../../Assets/Scripts/UI/TownMap.cs) | MonoBehaviour | every client | Temporary IMGUI map (M), drawn from `TownLayout.Current` with bar/hospital/prison icons and player arrows |
| [MinigameHud](../../Assets/Scripts/UI/MinigameHud.cs) | MonoBehaviour | local | Temporary IMGUI host of the minigames on the left (K cycles games and closed, left mouse / gamepad south hits, mouse / right stick aims); takes Attack, Jump and look through InputCapture while open; creates itself; swims and doubles with [DrunkVision](../../Assets/Scripts/Player/DrunkVision.cs); event `Finished(bool)` |
| [MinigameView](../../Assets/Scripts/UI/MinigameView.cs) | abstract class | local | Draws one minigame in MinigameHud's widget; shared ring-texture baking helpers and colours |
| [TimingRingsView](../../Assets/Scripts/UI/TimingRingsView.cs) | plain class | local | MinigameView of TimingRings: ring(s), green zones, running arrow |
| [NoseTapView](../../Assets/Scripts/UI/NoseTapView.cs) | plain class | local | MinigameView of NoseTap: baked nose ringed in green, crosshair, time left round the rim; hides the centre key |
| [DredgeRingView](../../Assets/Scripts/UI/DredgeRingView.cs) | plain class | local | MinigameView of DredgeRing: turning two-lane green ring with dark holes as obstacles, grab marker on its lane, progress bar and knocks left |

### Minigames — GoldenMile.Minigames

| File | Kind | Authority | Role |
|---|---|---|---|
| [IMinigame](../../Assets/Scripts/Minigames/IMinigame.cs) | interface | local | One-button minigame rules: State (`MinigameOutcome`), Version, Tick, Press; `IAimedMinigame` adds a steered crosshair (AimX/AimY, Steer) |
| [NoseTap](../../Assets/Scripts/Minigames/NoseTap.cs) | plain class | local | Rules of touch-your-nose: drifting crosshair steered by the player, one tap on the nose wins, 8 s limit; intoxication strengthens the drift, delays and surges the steering |
| [TimingRings](../../Assets/Scripts/Minigames/TimingRings.cs) | plain class | local | Rules of the timing-rings minigame: 1 ring x 4 seeded green zones, arrow speed per ring, 3 laps per ring, a wrong press loses |
| [DredgeRing](../../Assets/Scripts/Minigames/DredgeRing.cs) | plain class | local | Rules of the dredge minigame (after Dredge): two-lane ring with seeded obstacles, Hit switches lane, 12 s progress, 3 knocks lose; always passable (one lane always open, ≥ 35° clear between obstacles, first 0.5 s clear); spins up from rest over 1 s |

### Events — GoldenMile.Events
Details: ADR 0011, [Docs/Systems/Gameplay.md](../Systems/Gameplay.md).

| File | Kind | Authority | Role |
|---|---|---|---|
| [GameEventDirector](../../Assets/Scripts/Events/GameEventDirector.cs) | MonoBehaviour | server | On the NetworkManager: every 15-40 s (`gap`) picks one eligible [IGameEvent](../../Assets/Scripts/Gameplay/IGameEvent.cs) by weight and starts it; paused with no players |

### Ufo — GoldenMile.Ufo
Details: [Docs/Architecture.md](../Architecture.md) (Flying saucer),
[Docs/Systems/Gameplay.md](../Systems/Gameplay.md), ADR 0008.

| File | Kind | Authority | Role |
|---|---|---|---|
| [UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) | MonoBehaviour | server | On the NetworkManager: a game event ([IGameEvent](../../Assets/Scripts/Gameplay/IGameEvent.cs), paced by the GameEventDirector) that sends one saucer at a time at someone; U/I cheats (host, dev builds) |
| [UfoSaucer](../../Assets/Scripts/Ufo/UfoSaucer.cs) | NetworkBehaviour | server | Saucer state machine (arrive, hunt, lift, carry, leave) over `IAbductable`; also enum `UfoState` |
| [UfoVisuals](../../Assets/Scripts/Ufo/UfoVisuals.cs) | MonoBehaviour | every client | Hull lean and beam drawn from replicated state |
| [UfoRescue](../../Assets/Scripts/Ufo/UfoRescue.cs) | NetworkBehaviour | server | Interactable on the saucer: E pulls a victim out of the beam while within reach |

### Bots — GoldenMile.Bots
Details: [AI players](../Systems/Gameplay.md#ai-players-bots), ADR [0013](../Decisions/0013-ai-players.md).

| File | Kind | Authority | Role |
|---|---|---|---|
| [BotDirector](../../Assets/Scripts/Bots/BotDirector.cs) | MonoBehaviour | server | Creates itself; keeps `Desired` (0-3, PlayerPrefs) bots: spawns the player prefab as a server-owned bot behind the host's player, despawns extras |
| [PlayerBot](../../Assets/Scripts/Bots/PlayerBot.cs) | MonoBehaviour | server (host) | A bot's brain, added before the spawn: `IMovementDriver` for its ThirdPersonPlayer; jobs rescue, bail, pee, order and drink, darts, follow the nearest human; talks through `PlayerNetwork.ServerSay` |
| [BotNavigator](../../Assets/Scripts/Bots/BotNavigator.cs) | plain class | server | NavMesh path follower for a CharacterController body (roads cost more than sidewalks), with stuck jump / sidestep |

## Who lives where at runtime
From the builders ([Assets/Editor/TownSceneBuilder.cs](../../Assets/Editor/TownSceneBuilder.cs),
[PlayerPrefabBuilder.cs](../../Assets/Editor/PlayerPrefabBuilder.cs)); the scene and prefabs themselves were not
opened.

**`NetworkManager` object** (`TownSceneBuilder.AddPlayerRig` + `AddPlayer`):
`UnityTransport`, `NetworkManager` (client-server, connection approval, player prefab `Player.prefab`,
`DefaultNetworkPrefabs.asset`), [PlayerSpawner](../../Assets/Scripts/Networking/PlayerSpawner.cs),
[SessionMenu](../../Assets/Scripts/UI/SessionMenu.cs), [PlayerHud](../../Assets/Scripts/UI/PlayerHud.cs),
[FootballBroadcast](../../Assets/Scripts/Gameplay/FootballBroadcast.cs),
[TownMap](../../Assets/Scripts/UI/TownMap.cs), [TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs), [NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs), [ItemSpawner](../../Assets/Scripts/Items/ItemSpawner.cs),
[TrafficSpawner](../../Assets/Scripts/Vehicles/TrafficSpawner.cs),
[UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs), [PatrolEvent](../../Assets/Scripts/Npc/PatrolEvent.cs), [PoliceEvent](../../Assets/Scripts/Npc/PoliceEvent.cs), [GameEventDirector](../../Assets/Scripts/Events/GameEventDirector.cs) (added by `UfoPrefabBuilder.AddDirector` and `TownSceneBuilder.AddGameEvents`).

**`Main Camera`**: `Camera`, `AudioListener`, `UniversalAdditionalCameraData`,
[PlayerCamera](../../Assets/Scripts/Player/PlayerCamera.cs) (adds
[DistantLights](../../Assets/Scripts/Town/DistantLights.cs) at runtime),
[LocalPlayerCamera](../../Assets/Scripts/Player/LocalPlayerCamera.cs).

**Root `Town` ** (the assembled town): [TownLayout](../../Assets/Scripts/Town/TownLayout.cs) (holds the plan;
`Set(plan)`); under it the kit modules, generated street/ground/wall meshes and
[TownHouse](../../Assets/Scripts/Town/TownHouse.cs) houses and, in a generated town with an island bar, the `Island` child built by [IslandAssembler](../../Assets/Scripts/Town/IslandAssembler.cs) (houses spawn
[HouseDoor](../../Assets/Scripts/Town/Walls/HouseDoor.cs)s as unsaved children).

**`Player.prefab`** (`PlayerPrefabBuilder.Build`), on the root: `CharacterController`, `NetworkObject`,
`NetworkTransform` (Owner), `NetworkAnimator` (Owner),
[ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) (off; owner enables),
[PlayerVitals](../../Assets/Scripts/Player/PlayerVitals.cs),
[PlayerDrunkenness](../../Assets/Scripts/Player/PlayerDrunkenness.cs) (off; owner enables),
[PlayerNetwork](../../Assets/Scripts/Player/PlayerNetwork.cs), [Ragdoll](../../Assets/Scripts/Gameplay/Ragdoll.cs)
(+ bodies/joints from [RagdollBuilder](../../Assets/Editor/RagdollBuilder.cs)),
[PlayerKnockdown](../../Assets/Scripts/Player/PlayerKnockdown.cs),
[PlayerDrinking](../../Assets/Scripts/Player/PlayerDrinking.cs),
[PlayerDarts](../../Assets/Scripts/Player/PlayerDarts.cs),
[HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs),
[PlayerHits](../../Assets/Scripts/Player/PlayerHits.cs),
[PlayerInventory](../../Assets/Scripts/Player/PlayerInventory.cs),
[PlayerWallet](../../Assets/Scripts/Player/PlayerWallet.cs),
[PlayerPersistence](../../Assets/Scripts/Player/PlayerPersistence.cs),
[PlayerInteractor](../../Assets/Scripts/Player/PlayerInteractor.cs),
[PlayerAbduction](../../Assets/Scripts/Player/PlayerAbduction.cs),
[PlayerPee](../../Assets/Scripts/Player/PlayerPee.cs),
[PlayerWaterRespawn](../../Assets/Scripts/Player/PlayerWaterRespawn.cs),
[PlayerBarTeleportCheat](../../Assets/Scripts/Player/PlayerBarTeleportCheat.cs) (off; owner enables). On the model child (Animator):
[RootMotionRelay](../../Assets/Scripts/Gameplay/RootMotionRelay.cs),
[DrinkHandIK](../../Assets/Scripts/Player/DrinkHandIK.cs), [PeeHandIK](../../Assets/Scripts/Player/PeeHandIK.cs), hand grips and the hidden `HeldMug`.

**In-scene networked objects** placed by the scene builder: [Bartender](../../Assets/Scripts/Drinks/Bartender.cs)
(one per bar), [Dartboard](../../Assets/Scripts/Darts/Dartboard.cs) (per bar),
[BarPatron](../../Assets/Scripts/Npc/BarPatron.cs) (seated customers of the island bar),
[TrashBin](../../Assets/Scripts/Items/TrashBin.cs), [CanRecycler](../../Assets/Scripts/Items/CanRecycler.cs);
[ItemSpawnPoint](../../Assets/Scripts/Items/ItemSpawnPoint.cs) markers (plain MonoBehaviours) mark where
[ItemSpawner](../../Assets/Scripts/Items/ItemSpawner.cs) puts cues and balls.

**Spawned prefabs** (all in `DefaultNetworkPrefabs.asset`): townsfolk
([NpcWander](../../Assets/Scripts/Npc/NpcWander.cs), [Townsperson](../../Assets/Scripts/Npc/Townsperson.cs),
[NpcHits](../../Assets/Scripts/Npc/NpcHits.cs), [NpcAbduction](../../Assets/Scripts/Npc/NpcAbduction.cs),
[HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs), from
[NpcPrefabBuilder](../../Assets/Editor/NpcPrefabBuilder.cs)), police `{OfficerDonut,PoliceOfficer}`
([NpcWander](../../Assets/Scripts/Npc/NpcWander.cs), [PolicePatrol](../../Assets/Scripts/Npc/PolicePatrol.cs),
[NpcHits](../../Assets/Scripts/Npc/NpcHits.cs), [HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs), from
[PoliceBuilder](../../Assets/Editor/PoliceBuilder.cs)), `PatrolGrandma`
([GrandmaPatrol](../../Assets/Scripts/Npc/GrandmaPatrol.cs), [CaneGrip](../../Assets/Scripts/Npc/CaneGrip.cs)), hooligans `Hooligan_{Skater,Streetwise}` ([Hooligan](../../Assets/Scripts/Npc/Hooligan.cs), [HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs), from [HooliganBuilder](../../Assets/Editor/HooliganBuilder.cs)),
cars ([CarDriver](../../Assets/Scripts/Vehicles/CarDriver.cs),
[CarWheels](../../Assets/Scripts/Vehicles/CarWheels.cs)), `Saucer`
([UfoSaucer](../../Assets/Scripts/Ufo/UfoSaucer.cs), [UfoVisuals](../../Assets/Scripts/Ufo/UfoVisuals.cs),
[UfoRescue](../../Assets/Scripts/Ufo/UfoRescue.cs)), `BeerMug`
([DrinkPickup](../../Assets/Scripts/Drinks/DrinkPickup.cs)), item world prefabs
([ItemPickup](../../Assets/Scripts/Items/ItemPickup.cs)).

**Created by themselves at start** (no scene object needed):
[SoloTimeScale](../../Assets/Scripts/Gameplay/SoloTimeScale.cs),
[DrunkVision](../../Assets/Scripts/Player/DrunkVision.cs),
[DebugFreeCam](../../Assets/Scripts/Player/DebugFreeCam.cs).
