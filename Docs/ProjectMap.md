# GoldenMile project map

Start here after [agent instructions](../AGENTS.md). Read the row for the task, then only the relevant sections
and source files. Verify details against the code before editing.

## Find the system

| Task | System documentation | Code entry point |
|---|---|---|
| Connect, matchmaking, reconnect | [Networking](Architecture.md#networking) | [UnitySessionConnection](../Assets/Scripts/Networking/UnitySessionConnection.cs) |
| Movement, camera, knockdown, player state | [Player](Architecture.md#player) · [Gameplay](Systems/Gameplay.md) | [ThirdPersonPlayer](../Assets/Scripts/Player/ThirdPersonPlayer.cs), [PlayerCamera](../Assets/Scripts/Player/PlayerCamera.cs), [PlayerKnockdown](../Assets/Scripts/Player/PlayerKnockdown.cs) |
| Interaction, inventory, hits, drinking, darts | [Gameplay](Systems/Gameplay.md) | [PlayerInteractor](../Assets/Scripts/Player/PlayerInteractor.cs), [PlayerInventory](../Assets/Scripts/Player/PlayerInventory.cs), [Impact](../Assets/Scripts/Gameplay/Impact.cs), [Dartboard](../Assets/Scripts/Darts/Dartboard.cs) |
| Townsfolk, patrol, police, fines and prisons, hooligans, bar patrons | [Patrol](Systems/Gameplay.md#anti-alcohol-patrol) · [Police](Systems/Gameplay.md#police) · [Prisons](Systems/Gameplay.md#fines-arrests-and-the-prisons) · [Hooligans](Systems/Gameplay.md#street-hooligans) · [Patrons](Systems/Gameplay.md#bar-patrons-and-the-football-tv) · [Characters](Systems/Characters.md) | [TownsfolkDirector](../Assets/Scripts/Npc/TownsfolkDirector.cs), [GrandmaPatrol](../Assets/Scripts/Npc/GrandmaPatrol.cs), [PolicePatrol](../Assets/Scripts/Npc/PolicePatrol.cs), [Hooligan](../Assets/Scripts/Npc/Hooligan.cs), [BarPatron](../Assets/Scripts/Npc/BarPatron.cs) |
| Cars and traffic | [Vehicles](Architecture.md#vehicles) · [Lane decision](Decisions/0004-traffic-lanes.md) | [TrafficNetwork](../Assets/Scripts/Vehicles/TrafficNetwork.cs), [CarDriver](../Assets/Scripts/Vehicles/CarDriver.cs) |
| Flying saucer | [Abduction](Systems/Gameplay.md#flying-saucer) · [Abduction decision](Decisions/0008-flying-saucer.md) | [GameEventDirector](../Assets/Scripts/Events/GameEventDirector.cs) ([ADR 0011](Decisions/0011-game-event-director.md)), [UfoDirector](../Assets/Scripts/Ufo/UfoDirector.cs), [UfoSaucer](../Assets/Scripts/Ufo/UfoSaucer.cs) |
| AI players (bots) | [AI players](Systems/Gameplay.md#ai-players-bots) · [ADR 0013](Decisions/0013-ai-players.md) | [BotDirector](../Assets/Scripts/Bots/BotDirector.cs), [PlayerBot](../Assets/Scripts/Bots/PlayerBot.cs) |
| Sounds | [Sounds](Systems/Gameplay.md#sounds) · [WAV rule](Development.md#assets-and-generated-content) | [SoundBank](../Assets/Scripts/Gameplay/SoundBank.cs) |
| HUD, session menu, town map | [UI](Architecture.md#ui) | [PlayerHud](../Assets/Scripts/UI/PlayerHud.cs), [SessionMenu](../Assets/Scripts/UI/SessionMenu.cs), [TownMap](../Assets/Scripts/UI/TownMap.cs) |
| Town planning, generation, walls, Irish pub, island bar | [Town](Systems/Town.md) · [Island bar](Systems/Town.md#island-bar-generated-towns) | [TownPlanner](../Assets/Scripts/Town/TownPlanner.cs), [OrganicTownPlanner](../Assets/Scripts/Town/OrganicTownPlanner.cs), [TownAssembler](../Assets/Scripts/Town/TownAssembler.cs), [WallMesher](../Assets/Scripts/Town/Walls/WallMesher.cs) |
| Lights, visibility, rendering | [Lighting](Systems/Town.md#lighting-and-visibility) · [Settings](Development.md#settings) | [DistantLights](../Assets/Scripts/Town/DistantLights.cs), [LampLightPlacement](../Assets/Editor/LampLightPlacement.cs) |
| Rigging, retargeting, animation | [Characters](Systems/Characters.md) | [CharacterSetup](../Assets/Editor/CharacterSetup.cs), [RetargetCheck](../Assets/Editor/RetargetCheck.cs) |
| Models, export, materials, art style | [Art pipeline](Systems/ArtPipeline.md) · [Blender scripts](Reference/Blender.md) | [TownKitBuilder](../Assets/Editor/TownKitBuilder.cs), [mesh_cleanup](../Art/Blender/mesh_cleanup.py) |
| Prefabs, scene builders, editor tools | [Editor tools and rebuild order](Reference/EditorTools.md) | [TownSceneBuilder](../Assets/Editor/TownSceneBuilder.cs), [PlayerPrefabBuilder](../Assets/Editor/PlayerPrefabBuilder.cs) |

## Detailed references

- [Runtime code and object composition](Reference/Runtime.md): one row per script, role and authority.
- [Editor tools and rebuild order](Reference/EditorTools.md): menus, builders and their output.
- [Scenes, prefabs and data](Reference/Assets.md): generated content, inputs and embedded package.
- [Blender scripts](Reference/Blender.md): model preparation, cleanup and export.
- [Architecture and dependency rules](Architecture.md): system boundaries and allowed interfaces.
- [Development and verification](Development.md): tools, packages, settings and feature design rules.

## Decisions

- [0001. Owner-authoritative player movement and animation](Decisions/0001-owner-authoritative-player-movement.md)
- [0002. Event-driven input through Input Actions](Decisions/0002-event-driven-input.md)
- [0003. Cars roam the town using a dedicated NavMesh](Decisions/0003-free-roaming-traffic.md)
- [0004. Cars drive on a lane network computed from the town plan](Decisions/0004-traffic-lanes.md)
- [0005. House walls are built along a line from swept parts and bay sections](Decisions/0005-spline-walls.md)
- [0006. Generated towns: a warped street graph, kit buildings where they fit, line houses everywhere else](Decisions/0006-generated-towns.md)
- [0007. Townsfolk come out of doors and go in again, round the players; house doors open onto a vestibule](Decisions/0007-townsfolk-lifecycle.md)
- [0008. A flying saucer abducts players and townsfolk; a victim can be pulled out of the beam](Decisions/0008-flying-saucer.md)
- [0009. The town is a plan assembled from modules (ready for generated locations)](Decisions/0009-modular-town.md) (renumbered from a second 0002; written before 0003)
- [0010. The island bar is a sunken basin in a generated town, with a course designed by the planner](Decisions/0010-island-bar.md)
- [0011. Police, patrol squads and the flying saucer are game events paced by one director, near the players](Decisions/0011-game-event-director.md)
- [0012. Police fine or jail players they catch; friends bail them out at any prison](Decisions/0012-police-fines-and-jail.md)
- [0013. AI players are server-owned player objects driven by a bot brain](Decisions/0013-ai-players.md)

## Keeping this map useful

- Add or change a system: update its documentation and the relevant reference catalog in the same change.
- Keep this page short; put implementation details in the linked system documents.
- Run **GoldenMile > Check Project Map** after changes: it checks linked documentation, local links and catalog coverage.
- Documentation is English. The Obsidian vault is [Docs](./); links to source files leave that vault.
