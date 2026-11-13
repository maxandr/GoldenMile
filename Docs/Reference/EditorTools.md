# Editor tools and rebuild order

[Project map](../ProjectMap.md) · [Art pipeline](../Systems/ArtPipeline.md)

Namespace `GoldenMile.EditorTools`; code in [Assets/Editor/](../../Assets/Editor/) and
[Assets/Editor/Tools/](../../Assets/Editor/Tools/). Generated scenes and prefabs are build output: rerun the menu
item, never edit by hand.

| Menu item | File | Produces / does |
|---|---|---|
| Build Town Kit | [TownKitBuilder](../../Assets/Editor/TownKitBuilder.cs) | URP materials from (updated in place, so open scenes keep their references) [Assets/Art/Town/Town_palette.json](../../Assets/Art/Town/Town_palette.json) into [Assets/Art/Town/Materials/](../../Assets/Art/Town/Materials/); module prefabs (Bar, IrishBar, House_N0..S4, EndBlock_E/W, Hospital, Prison, StreetLamp, Tree, Hydrant) and `TownKit.asset` in [Assets/Prefabs/Town/](../../Assets/Prefabs/Town/); island bar materials in the kit (palette `M_Stone`, `M_Wood`, `M_WoodDark`, `M_WoodFloor`, `M_LampGlow` plus generated `M_Water` and `M_Sand`) |
| Build Town Scene | [TownSceneBuilder](../../Assets/Editor/TownSceneBuilder.cs) | [Assets/Scenes/Town.unity](../../Assets/Scenes/Town.unity) (first in build settings) + meshes in [Assets/Art/Town/Generated/](../../Assets/Art/Town/Generated/); calls the kit, item, drink, patron, recycler, bin, darts, player, NPC, police, patrol, vehicle builders; ends with Reload Prefabs. Also runs once on its own if the scene is missing |
| Reload Prefabs | [TownSceneBuilder](../../Assets/Editor/TownSceneBuilder.cs) | Reimports every prefab under [Assets/Prefabs](../../Assets/Prefabs/) and logs missing materials (fixes magenta prefabs after the town materials were recreated) |
| Refresh Town NPC Rosters | [TownSceneBuilder](../../Assets/Editor/TownSceneBuilder.cs) | Rebuilds NPC and police prefabs, adds/fills [GameEventDirector](../../Assets/Scripts/Events/GameEventDirector.cs), [PatrolEvent](../../Assets/Scripts/Npc/PatrolEvent.cs) and [PoliceEvent](../../Assets/Scripts/Npc/PoliceEvent.cs) on the NetworkManager (limits are set only when a component is added) and the [TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs) roster and errand weights in every scene of [Assets/Scenes](../../Assets/Scenes/) without regenerating geometry (needs saved scenes) |
| Town Generator | [TownGeneratorWindow](../../Assets/Editor/TownGeneratorWindow.cs) | Window: seed, settings (incl. the "Island bar" toggle), plan preview, Generate; bakes an organic town into [Assets/Scenes/GeneratedTown.unity](../../Assets/Scenes/GeneratedTown.unity) + meshes in [Assets/Art/Town/GeneratedTown/](../../Assets/Art/Town/GeneratedTown/); builds TownKit (also when it lacks the island materials) and WallKit first if missing; then walks the NavMesh to every street bar and civic building (and along the sidewalks alone between their street spots) and checks the island bar (gate reachable, `IslandCourse.Validate`, a collider under every course piece) |
| Bake Town Scenes | [TownGeneratorWindow](../../Assets/Editor/TownGeneratorWindow.cs) | Bakes the fixed seeds `TownGeneratorWindow.TownSceneSeeds` (1–5, each checked clean: everything reachable, island course intact) into `Assets/Scenes/Towns/Town_<seed>.unity` + meshes in `Assets/Art/Town/Towns/Town_<seed>/`, with the same walk checks as Town Generator; adds them to build settings (not first) |
| Build Player Prefab | [PlayerPrefabBuilder](../../Assets/Editor/PlayerPrefabBuilder.cs) | [Assets/Prefabs/Player.prefab](../../Assets/Prefabs/Player.prefab) (networked Mariner with all Player components, ragdoll, held mug and grips); also the PlayerPee materials in `Assets/Art/Effects/` |
| Build NPC Prefabs | [NpcPrefabBuilder](../../Assets/Editor/NpcPrefabBuilder.cs) | `Assets/Prefabs/Townsfolk/{Elder,Grandma,Skater,Streetwise}.prefab` + entries in `DefaultNetworkPrefabs.asset`; all but Grandma get BarSitter, PatronHead, DrinkHandIK + held mug and a hidden TableMug |
| Build Police Prefabs | [PoliceBuilder](../../Assets/Editor/PoliceBuilder.cs) | `Assets/Prefabs/Police/{OfficerDonut,PoliceOfficer}.prefab` (+ `DefaultNetworkPrefabs.asset`); moves the old copies from `Prefabs/Townsfolk` keeping their GUIDs |
| Build Prison Clerk | [PrisonBuilder](../../Assets/Editor/PrisonBuilder.cs) | [Assets/Prefabs/Police/PrisonClerk.prefab](../../Assets/Prefabs/Police/PrisonClerk.prefab) (Grandma sitting, no bag) and `Assets/Art/Characters/Grandma/PrisonClerk.controller` (SitIdle with SitLook) |
| [PrisonBuilder](../../Assets/Editor/PrisonBuilder.cs) | Prison clerk prefab and controller; `AddPrison` puts [Prison](../../Assets/Scripts/Npc/Prison.cs), the [PrisonDesk](../../Assets/Scripts/Npc/PrisonDesk.cs) and the seated clerk on each prison (called by the scene builder) |
| Build Hooligan Prefabs | [HooliganBuilder](../../Assets/Editor/HooliganBuilder.cs) | `Assets/Prefabs/Hooligans/Hooligan_{Skater,Streetwise}.prefab` (+ `DefaultNetworkPrefabs.asset`), `Assets/Art/Characters/Hooligan/Hooligan.controller` + generated `HooliganCry.anim` (stick in the right hand grip, [Stick](../../Assets/Art/Items/Stick.fbx) item from Build Item Prefabs) |
| Build Patrol Grandma | [GrandmaPatrolBuilder](../../Assets/Editor/GrandmaPatrolBuilder.cs) | [Assets/Prefabs/Townsfolk/PatrolGrandma.prefab](../../Assets/Prefabs/Townsfolk/PatrolGrandma.prefab) (cane, badge, armband), `PatrolGrandma.controller`, [Assets/Art/Characters/Grandma/PatrolKit/NoAlcohol_Emblem.png](../../Assets/Art/Characters/Grandma/PatrolKit/NoAlcohol_Emblem.png) |
| Build Patron Prefabs | [PatronBuilder](../../Assets/Editor/PatronBuilder.cs) | `Assets/Prefabs/Patrons/Patron_{Elder,Skater,Streetwise}.prefab` (seated bar customers); deletes `Patron_*` prefabs of other models and their network prefab entries |
| Build Item Prefabs | [ItemPrefabBuilder](../../Assets/Editor/ItemPrefabBuilder.cs) | `Assets/Data/Items/*.asset` (ItemData + `ItemDatabase.asset`), `Assets/Prefabs/Items/*.prefab` (world), `Assets/Prefabs/Items/Held/*.prefab`; network prefab list |
| Build Drink Prefabs | [DrinkPrefabBuilder](../../Assets/Editor/DrinkPrefabBuilder.cs) | [Assets/Prefabs/Drinks/BeerMug.prefab](../../Assets/Prefabs/Drinks/BeerMug.prefab), [Assets/Data/Drinks/Beer.asset](../../Assets/Data/Drinks/Beer.asset); network prefab list |
| Build Darts | [DartsBuilder](../../Assets/Editor/DartsBuilder.cs) | [Assets/Art/Darts/](../../Assets/Art/Darts/) (DartboardFace.png/.asset, dart materials) and [Assets/Prefabs/Darts/Dart.prefab](../../Assets/Prefabs/Darts/Dart.prefab) (local, not a network prefab) |
| Build UFO | [UfoPrefabBuilder](../../Assets/Editor/UfoPrefabBuilder.cs) | Saucer import/material in [Assets/Art/Ufo/](../../Assets/Art/Ufo/), [Assets/Prefabs/Ufo/Saucer.prefab](../../Assets/Prefabs/Ufo/Saucer.prefab), Abducted state + Pull layer on the animators, [PlayerAbduction](../../Assets/Scripts/Player/PlayerAbduction.cs)/[NpcAbduction](../../Assets/Scripts/Npc/NpcAbduction.cs), [UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) (and a GameEventDirector if missing) in every town scene |
| Build Vehicle Prefabs | [VehiclePrefabBuilder](../../Assets/Editor/VehiclePrefabBuilder.cs) | [Assets/Prefabs/Vehicles/RoadTripCar.prefab](../../Assets/Prefabs/Vehicles/RoadTripCar.prefab); network prefab list |
| Setup Vehicle Materials | [VehicleSetup](../../Assets/Editor/VehicleSetup.cs) | `M_{name}` URP Lit material from `Assets/Art/Vehicles/{name}/{name}_Albedo.png` onto the model (also runs on import) |
| Build Wall Kit | [WallKitBuilder](../../Assets/Editor/WallKitBuilder.cs) | [Assets/Prefabs/Town/WallKit.asset](../../Assets/Prefabs/Town/WallKit.asset) from [Assets/Art/Town/WallKit/WallKit.fbx](../../Assets/Art/Town/WallKit/WallKit.fbx) |
| Create Spline Wall | [SplineWallEditor](../../Assets/Editor/SplineWallEditor.cs) | A [SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs) triangle object in the open scene at the Scene view pivot |
| Build Wall Sandbox | [SplineWallEditor](../../Assets/Editor/SplineWallEditor.cs) | [Assets/Scenes/WallSandbox.unity](../../Assets/Scenes/WallSandbox.unity): three sample walls, ground, a player |
| Add Player To Scene | [SplineWallEditor](../../Assets/Editor/SplineWallEditor.cs) | Adds a NetworkManager with `Player.prefab` to the open scene (for Solo play in any scene) |
| Setup Character Material | [CharacterSetup](../../Assets/Editor/CharacterSetup.cs) | URP Lit materials `M_{name}` with the Meshy albedo on every character model (also runs on import) |
| Build Character Animator | [CharacterSetup](../../Assets/Editor/CharacterSetup.cs) | [Assets/Art/Characters/Mariner/Mariner.controller](../../Assets/Art/Characters/Mariner/Mariner.controller) (locomotion, jump/fall, drunk, melee, drink, knockdown, abduct layers/states, plus the sitting states on `Seated`/`Activity` for BarSitter; IK pass on the base layer for PatronHead), shared by all humanoids |
| Build Patron Animator | [CharacterSetup](../../Assets/Editor/CharacterSetup.cs) | [Assets/Art/Characters/Patron.controller](../../Assets/Art/Characters/Patron.controller) (sitting clips) |
| Build Bartender Animator | [CharacterSetup](../../Assets/Editor/CharacterSetup.cs) | [Assets/Art/Characters/Bartender/Bartender.controller](../../Assets/Art/Characters/Bartender/Bartender.controller) (single idle) |
| Check Character Retargeting | [RetargetCheck](../../Assets/Editor/RetargetCheck.cs) | Read-only check of Walk/Run clips for lopsided feet/knees; logs the result, writes nothing |
| Check Project Map | [ProjectMapCheck](../../Assets/Editor/ProjectMapCheck.cs) | Read-only check: checks linked documentation, local files and sections, script/scene/Blender coverage and GoldenMile menu items; logs "Project map is up to date" otherwise |

Also a menu item, but defined through a constant and so not in the table: GoldenMile > Fullscreen Game View (F11),
[FullscreenGameView](../../Assets/Editor/Tools/FullscreenGameView.cs).

### Rebuild order
- **Town model or palette changed** (after [Art/Blender/export_town_fbx.py](../../Art/Blender/export_town_fbx.py)): Build Town Scene alone is enough: it calls Build Town Kit first, then the item, drink, patron, recycler, bin, darts, player, NPC, police, patrol and vehicle builders, then Reload Prefabs. Run Reload Prefabs by hand only after running Build Town Kit (or another builder that touches town materials) on its own.
- **Town kit only** (no new scene wanted): Build Town Kit → Reload Prefabs. Then Build Town Scene (and Town Generator for `GeneratedTown`) to make the scenes pick up the new modules.
- **Wall kit changed** ([make_wall_kit.py](../../Art/Blender/make_wall_kit.py)): Build Wall Kit → Town Generator / Build Wall Sandbox. `Town.unity` does not use the wall kit.
- **New or changed character**: Setup Character Material → Build Character Animator (and Patron/Bartender Animator if the clips changed) → Check Character Retargeting → Build Player Prefab / Build NPC Prefabs / Build Police Prefabs / Build Hooligan Prefabs / Build Patrol Grandma / Build Patron Prefabs → Refresh Town NPC Rosters (cheaper than a full scene rebuild) or Build Town Scene.
- **Network prefab or item/drink data changed**: the single builder, then Build Town Scene if scenes must see it (in-scene placed networked objects are hashed by the scene builder). `DefaultNetworkPrefabs.asset` is edited by the prefab builders themselves.
- **Saucer**: Build UFO (it also patches the animators and adds [UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) to town scenes; rerun Build Player Prefab / Build NPC Prefabs after it if their components went missing).
- Not obvious: no strict order is enforced between the small builders; the scene builder is the only place where the whole sequence is guaranteed, so when unsure run Build Town Scene.

### Files
| File | Role |
|---|---|
| [TownKitBuilder](../../Assets/Editor/TownKitBuilder.cs) | Town.fbx + palette → materials (plus `M_Water`/`M_Sand` for the island bar), module prefabs, `TownKit.asset`; holds `IrishBarOffsets` and the Irish bar's replaced objects |
| [TownSceneBuilder](../../Assets/Editor/TownSceneBuilder.cs) | Plans, assembles and bakes a town scene (NetworkManager, camera, bars' contents, NPC/patrol/car spawners); Reload Prefabs; Refresh NPC Rosters; build-settings helper |
| [TownGeneratorWindow](../../Assets/Editor/TownGeneratorWindow.cs) | Town Generator window: seed, settings, preview, bake `GeneratedTown.unity`, NavMesh walk and island bar checks |
| [WallKitBuilder](../../Assets/Editor/WallKitBuilder.cs) | WallKit.fbx → `WallKit.asset` |
| [SplineWallEditor](../../Assets/Editor/SplineWallEditor.cs) | Inspector/scene handles for [SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs) doors; Create Spline Wall, Build Wall Sandbox, Add Player To Scene |
| [PlayerPrefabBuilder](../../Assets/Editor/PlayerPrefabBuilder.cs) | Builds `Player.prefab` |
| [NpcPrefabBuilder](../../Assets/Editor/NpcPrefabBuilder.cs) | Townsfolk prefabs; `AddNetworkedBody` shared by the patrol granny and police builders |
| [PoliceBuilder](../../Assets/Editor/PoliceBuilder.cs) | Police prefabs (`PolicePatrol` instead of `Townsperson`/`NpcAbduction`), their migration from `Prefabs/Townsfolk` |
| [HooliganBuilder](../../Assets/Editor/HooliganBuilder.cs) | Hooligan prefabs (`Hooligan` with its 3D AudioSource, stick in the hand) and `AddDirector` (`HooliganDirector` on the scene's NetworkManager; called by the scene builder and Refresh Town NPC Rosters) |
| [GrandmaPatrolBuilder](../../Assets/Editor/GrandmaPatrolBuilder.cs) | Patrol granny prefab and her kit |
| [PatronBuilder](../../Assets/Editor/PatronBuilder.cs) | Patron prefabs; seeded patrons in the island bar; free BarSeats in the other bars |
| [ItemPrefabBuilder](../../Assets/Editor/ItemPrefabBuilder.cs) | Item data, world/held prefabs, `AddSpawnPoints` for bars |
| [DrinkPrefabBuilder](../../Assets/Editor/DrinkPrefabBuilder.cs) | Beer mug prefab and `Beer.asset` |
| [DartsBuilder](../../Assets/Editor/DartsBuilder.cs) | Dart assets, `AddBoard` (playable board in a bar) |
| [RecyclerBuilder](../../Assets/Editor/RecyclerBuilder.cs) | Places a [CanRecycler](../../Assets/Scripts/Items/CanRecycler.cs) and can spawn points by a bar door (called by the scene builder) |
| [TrashBinBuilder](../../Assets/Editor/TrashBinBuilder.cs) | Places [TrashBin](../../Assets/Scripts/Items/TrashBin.cs)s beside street lamps and recyclers (called by the scene builder) |
| [UfoPrefabBuilder](../../Assets/Editor/UfoPrefabBuilder.cs) | Saucer import, prefab, character patches, `AddDirector` |
| [VehicleSetup](../../Assets/Editor/VehicleSetup.cs) | Vehicle model import settings, materials, the `Vehicles` list |
| [VehiclePrefabBuilder](../../Assets/Editor/VehiclePrefabBuilder.cs) | Car prefabs |
| [CharacterSetup](../../Assets/Editor/CharacterSetup.cs) | Character/animation import settings, materials, all Animator controllers, the `Townsfolk`, `Police` and `NpcModels` (both) lists and clip paths |
| [RetargetCheck](../../Assets/Editor/RetargetCheck.cs) | Check Character Retargeting |
| [ProjectMapCheck](../../Assets/Editor/ProjectMapCheck.cs) | Check Project Map: validates the documentation graph, file/section links and catalog coverage |
| [RagdollBuilder](../../Assets/Editor/RagdollBuilder.cs) | Adds the humanoid ragdoll (11 bodies + joints) to a model; used by the player and hooligan builders |
| [BarFrame](../../Assets/Editor/BarFrame.cs) | Helper: a renderer's box in a bar's own axes (bars stand at any angle in generated towns) |
| [EditorInternals](../../Assets/Editor/Tools/EditorInternals.cs) | Reflection helpers into Unity's internal editor objects (previews, timelines) for the tools below |
| [AltDragDuplicate](../../Assets/Editor/Tools/AltDragDuplicate.cs) | Tool: Alt-drag in Scene view duplicates the selection (Unreal style) |
| [DropToGround](../../Assets/Editor/Tools/DropToGround.cs) | Tool: End key drops selected objects onto the collider below |
| [FullscreenGameView](../../Assets/Editor/Tools/FullscreenGameView.cs) | Tool: F11 borderless fullscreen Game view |
| [SpacePlaysPreview](../../Assets/Editor/Tools/SpacePlaysPreview.cs) | Tool: Space plays/pauses the Inspector animation preview |
| [TempPivot](../../Assets/Editor/Tools/TempPivot.cs) | Tool: Alt + middle-drag sets a temporary pivot in Scene view |
| [TransitionTimelineScrub](../../Assets/Editor/Tools/TransitionTimelineScrub.cs) | Tool: click/drag the Animator transition timeline ruler to scrub |

## Lamp light placement

[LampLightPlacement](../../Assets/Editor/LampLightPlacement.cs) gives street lamps and door lanterns the see-through
`M_LampGlass` (made by `TownKitBuilder.LampGlass`) and puts their point light in the middle of the glass; used by
`TownKitBuilder` and `WallKitBuilder`. Change the helper, then run GoldenMile > Build Town Scene (it rebuilds both kits
and reloads the prefabs).
