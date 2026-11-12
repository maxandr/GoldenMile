# Characters, animation and NPCs

[Project map](../ProjectMap.md) · [Architecture](../Architecture.md) · [Runtime catalog](../Reference/Runtime.md) ·
[Builders and verification](../Reference/EditorTools.md)

Check the code before relying on exact numbers.

## Player character (Mariner)

A Meshy AI model, rigged by hand in [Art/Blender/Mariner.blend](../../Art/Blender/Mariner.blend) (21 bones named
after Unity's humanoid bones, T-pose, faces -Y), exported with
[Art/Blender/export_mariner_fbx.py](../../Art/Blender/export_mariner_fbx.py) to
[Assets/Art/Characters/Mariner/Mariner.fbx](../../Assets/Art/Characters/Mariner/Mariner.fbx) (+
`Mariner_Albedo.png`). The head is a separate mesh, `MarinerHead`
([split_head.py](../../Art/Blender/split_head.py), same rig, weights and material): in first person
[PlayerCamera](../../Assets/Scripts/Player/PlayerCamera.cs) draws it shadow only (Unity's equivalent of Unreal's Owner
No See + Cast Hidden Shadow), so the camera is not inside the head and the player's shadow keeps it.

Animations are from Mixamo, not made by hand:
`Assets/Art/Characters/Animations/{Idle,Walk,Run,Jump,Fall,GetUpBack,GetUpFront}.fbx` (FBX for Unity, Without Skin,
30 fps, Walk/Run "In Place"; downloaded on X Bot: Breathing Idle, Walking, Running, Jumping Up, Falling Idle,
Getting Up From Back, Getting Up From Stomach).

Drinking: `Drink`, `DrunkIdle`, `DrunkIdle1`, `WalkDrunk0..3` (Mixamo Drinking, Drunk Idle x2, Drunk Walking x4,
In Place).

Items: `MeleeHorizontal` (Mixamo Standing Melee Attack Horizontal, one-handed axe; cut to start with the arm
raised, so the blow lands 0.27 s after the click), `MeleeIdle` (Standing Idle with the axe: the stance while a cue
is in the hand) and `Throw` (Throwing An Object From A Standard Pose); frame ranges, impact/release frames and
playback speeds are constants in [CharacterSetup](../../Assets/Editor/CharacterSetup.cs) (`SwingFirst`...).

They can be downloaded without the UI through Mixamo's web API from a logged-in mixamo.com tab (products search →
`animations/export` with X Bot's character id → `characters/<id>/monitor` → job_result URL).

Everything is Humanoid and retargeted.

The clips have no T-pose (Without Skin), so they all copy the avatar of
[Assets/Art/Characters/XBot/XBot.fbx](../../Assets/Art/Characters/XBot/XBot.fbx) (Mixamo X Bot, FBX for Unity,
T-pose; `CharacterSetup.ClipAvatarModelPath`); an avatar built from a clip's own first frame adds that frame's
asymmetry to every frame.

GoldenMile > Check Character Retargeting ([RetargetCheck](../../Assets/Editor/RetargetCheck.cs)) verifies this and
compares left/right legs on Walk/Run for every character.

The [.claude/skills/character-pipeline](../../.claude/skills/character-pipeline/) skill has the rules and
checklist. [Assets/Editor/CharacterSetup.cs](../../Assets/Editor/CharacterSetup.cs) holds the import settings, the
material and `Mariner.controller` (blend tree on `Speed`, plus `Grounded` bool and `VerticalSpeed` float, no
triggers so NetworkAnimator can sync them; GoldenMile > Build Character Animator).

Idle and Walk are sub-trees on `Drunk` (one clip per level of `PlayerDrunkenness.DrunkLevels`); upper-body layers
play over locomotion: `Item` (bools `HoldMelee`/`Swinging`/`Throwing`) and, above it, `Drink` (`UpperBody.mask`,
bool `Drinking`); the whole-body `Pee` layer (bool `Peeing`, set by [PlayerPee](../../Assets/Scripts/Player/PlayerPee.cs)) plays `GrandmaIdle` (Mixamo "Old Man Idle") with an IK pass in which [PeeHandIK](../../Assets/Scripts/Player/PeeHandIK.cs) (on the model) puts both hands at the fly. [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) drives those parameters;
root motion is off. [PlayerDrinking](../../Assets/Scripts/Player/PlayerDrinking.cs) (implements
[IDrinker](../../Assets/Scripts/Drinks/IDrinker.cs)): the server hands it a served
[DrinkData](../../Assets/Scripts/Drinks/DrinkData.cs) (ScriptableObject in
[Assets/Scripts/Drinks/](../../Assets/Scripts/Drinks/), assets in [Assets/Data/Drinks/](../../Assets/Data/Drinks/), `Beer.asset`), the owner plays the Drink layer with the mug (`HeldMug`) in the left hand (the Mixamo clip drinks
with the left; the builder fits it into the fist from the finger bones on the clip's first frame);
[DrinkHandIK](../../Assets/Scripts/Player/DrinkHandIK.cs) (on the model, Drink layer IK pass) moves the hand so the
mug reaches the mouth, because the Mariner's big head puts his mouth ~25 cm in front of the head bone and the X Bot
clip stops at his cheek (`PlayerPrefabBuilder.MouthFromHead`), and at the end the server applies
`PlayerVitals.Drink` with the numbers of the drink it handed over (T is a cheat that drinks at once; at 100% the
next T sobers up to 0); [PlayerDrunkenness](../../Assets/Scripts/Player/PlayerDrunkenness.cs) (owner only) turns
the replicated intoxication into the `Drunk` animator parameter (drunk walk/idle), slows movement through the
generic `ThirdPersonPlayer.SpeedMultiplier` and makes the walk veer left and right (Perlin noise) through the
generic `ThirdPersonPlayer.SidewaysDrift`; [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs)
itself knows nothing about drinking. [DrunkVision](../../Assets/Scripts/Player/DrunkVision.cs) (creates itself on
start) is a runtime global Volume over the scene's one, weighted by the local player's intoxication (chromatic
aberration, blur, glare) plus [DrunkScreenPass](../../Assets/Scripts/Player/DrunkScreenPass.cs) (enqueued from
code, shader [Assets/Resources/DrunkScreen.shader](../../Assets/Resources/DrunkScreen.shader)): the image swims
and, from ~55%, doubles; it zooms in so it never samples outside the frame (URP Lens Distortion and Motion Blur
smeared the edges, not used); G toggles it (cheat).

## Bartender NPC

Another Meshy model ("Tired Brewer"), rigged the same way in
[Art/Blender/Bartender.blend](../../Art/Blender/Bartender.blend) (same 21 humanoid bones, automatic weights),
exported with [export_bartender_fbx.py](../../Art/Blender/export_bartender_fbx.py) to
[Assets/Art/Characters/Bartender/](../../Assets/Art/Characters/Bartender/).
[CharacterSetup](../../Assets/Editor/CharacterSetup.cs) imports it like the Mariner and builds
`Bartender.controller` (Idle only). [TownSceneBuilder](../../Assets/Editor/TownSceneBuilder.cs) places one in every
bar at the bar module's `NPC_Bartender` empty behind the counter (under `Counter` in the .blend), facing
`BarCounter`, as an in-scene placed NetworkObject (its `GlobalObjectIdHash` is computed after the scene is saved,
`HashInSceneNetworkObjects`) with [Bartender](../../Assets/Scripts/Drinks/Bartender.cs). **Interaction (E):**
[Interactable](../../Assets/Scripts/Gameplay/Interactable.cs)
([Assets/Scripts/Gameplay/](../../Assets/Scripts/Gameplay/), NetworkBehaviour base with a static registry) is
anything E can use; the owner's [PlayerInteractor](../../Assets/Scripts/Player/PlayerInteractor.cs) focuses the one
in range closest to the view centre, [PlayerHud](../../Assets/Scripts/UI/PlayerHud.cs) shows its prompt, E sends an
RPC and the server re-checks range and `CanInteract` before `Interact`.
[Bartender](../../Assets/Scripts/Drinks/Bartender.cs) (E: "Order Beer") spawns
[Assets/Prefabs/Drinks/BeerMug.prefab](../../Assets/Prefabs/Drinks/BeerMug.prefab)
([DrinkPickup](../../Assets/Scripts/Drinks/DrinkPickup.cs), built by
[DrinkPrefabBuilder](../../Assets/Editor/DrinkPrefabBuilder.cs) from the town's `BeerMug_01` mesh, the mugs on the
bar tables, GoldenMile > Build Drink Prefabs) at its `ServeSpot` on the counter, one at a time; E on the mug
("Drink Beer") hands its [DrinkData](../../Assets/Scripts/Drinks/DrinkData.cs) to the player's
[IDrinker](../../Assets/Scripts/Drinks/IDrinker.cs) and despawns it; the player drinks from the same mug
(`HeldMug`), and when done the server puts `DrinkData.Empty`, if the drink has one (beer has none), into the
inventory (`PlayerInventory.ServerGive`, dropped at the feet when full). **Cans for money:**
[CanRecycler](../../Assets/Scripts/Items/CanRecycler.cs) ([Assets/Scripts/Items/](../../Assets/Scripts/Items/), an
[Interactable](../../Assets/Scripts/Gameplay/Interactable.cs);
[RecyclerBuilder](../../Assets/Editor/RecyclerBuilder.cs) puts one as an in-scene NetworkObject on the sidewalk in
front of every bar, plus 3 litter empty cans as [ItemSpawnPoint](../../Assets/Scripts/Items/ItemSpawnPoint.cs)s)
takes every empty can (the `EmptyCan` item, mesh `BeerCan_Crushed`) from the player's
[IItemHolder](../../Assets/Scripts/Items/IItemHolder.cs) (`CountOf`/`RemoveAll`) and pays $1 each into
[IWallet](../../Assets/Scripts/Gameplay/IWallet.cs) (cans also come from
[TrashBin](../../Assets/Scripts/Items/TrashBin.cs)s: [TrashBinBuilder](../../Assets/Editor/TrashBinBuilder.cs)
puts 112 in-scene NetworkObjects, next to every 3rd street lamp of the plan and beside every recycler; E "Search
the bin" gives 0-3 empty cans (overflow falls out), then the bin is empty for 90 s via a replicated server time;
the searcher gets a [GameMessages](../../Assets/Scripts/Gameplay/GameMessages.cs) line, shown by the HUD)
([Assets/Scripts/Gameplay/](../../Assets/Scripts/Gameplay/)) =
[PlayerWallet](../../Assets/Scripts/Player/PlayerWallet.cs) (server-authoritative int, starts at $100;
[PlayerHud](../../Assets/Scripts/UI/PlayerHud.cs) shows it top-right with a "+$N" popup).

The can, crushed can, machine and [TrashBin](../../Assets/Scripts/Items/TrashBin.cs) are modelled by
[Art/Blender/add_cans_recycler.py](../../Art/Blender/add_cans_recycler.py) (folder `Props_Items` in
GoldenMileTown.blend, toon.py style; rerun, then export).

TownKitBuilder recreates the town materials, which leaves prefabs built from Town.fbx pointing at destroyed
materials in memory (magenta); `TownSceneBuilder.ReloadPrefabs` (GoldenMile > Reload Prefabs, run at the end of
Build Town Scene) reimports them.

## Townsfolk NPCs

Six more Meshy models wander the town: four townsfolk (Elder, Grandma, Skater, Streetwise; list in
`CharacterSetup.Townsfolk`) and two police officers (OfficerDonut, PoliceOfficer; `CharacterSetup.Police`, see
[Police](Gameplay.md#police)). `CharacterSetup.NpcModels` is both lists, so materials, import settings and the
retargeting check cover every model. Bar patrons use Elder, Skater and Streetwise.
[Art/Blender/rig_meshy_character.py](../../Art/Blender/rig_meshy_character.py) cleans
([mesh_cleanup.py](../../Art/Blender/mesh_cleanup.py)) and rigs a Meshy T-pose .blend automatically (`blender -b
<meshy.blend> --python Art/Blender/rig_meshy_character.py -- <Name> [height_m] [hips_ratio]`: same 21 bones, joints
measured from the mesh, automatic weights, loose parts given to the nearest bone), saves `Art/Blender/<Name>.blend`
and exports `Assets/Art/Characters/<Name>/` (re-export: `export_character_fbx.py -- <Name>`; it also re-rigs an
already rigged `Art/Blender/<Name>.blend`).

The wrist is measured as the thinnest slice of the forearm.

Loose head parts (eyes, glasses, brows, nose) go wholly to Head and the face skin fades from Neck into Head up to
eye level (`Art/Blender/rigid_head.py -- <Name>`, called by the rig script; already run on the townsfolk): bone
heat had given the eyes to the Neck, so they stayed behind when the head turned.

OfficerDonut's Meshy eyes were broken (scattered UVs on the eye surface):
[Art/Blender/fix_officer_eyes.py](../../Art/Blender/fix_officer_eyes.py) (run once, marked on the mesh) replaced
them with clean eyeballs, pupils, lids and sockets that use flat colour patches already in the atlas.

Meshy feet are turned out, so `Art/Blender/align_feet.py -- <Name>` (called by the rig script; already run on the
Mariner, Bartender and townsfolk) turns Foot/Toes to the foot's real direction and re-splits their weights.

Fingers: `Art/Blender/add_fingers.py -- <Name>` (also called by the rig script; already run on all characters)
finds the fingers on the mesh (geodesic merge tree from the forearm; the thumb is the most forward one) and adds
three bones each, named like the humanoid finger bones without spaces (`LeftIndexProximal`...), splitting the Hand
weights along them; the Mariner has no little finger. [CharacterSetup](../../Assets/Editor/CharacterSetup.cs) maps
whichever finger bones the FBX contains, and the Mixamo clips (through X Bot) animate them.
[CharacterSetup](../../Assets/Editor/CharacterSetup.cs) rebuilds each character avatar's T-pose from the model on
every import, so re-rigged bones are not retargeted against the old pose stored in the `.meta`.
[NpcPrefabBuilder](../../Assets/Editor/NpcPrefabBuilder.cs) (GoldenMile > Build NPC Prefabs, also called by
TownSceneBuilder) makes `Assets/Prefabs/Townsfolk/{Elder,Grandma,Skater,Streetwise}.prefab`; they are server-authoritative:
[NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs) on the NetworkManager builds the NavMesh from the town
colliders at runtime on the server and starts [TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs)
(also on the NetworkManager; ADR
[Docs/Decisions/0007-townsfolk-lifecycle.md](../Decisions/0007-townsfolk-lifecycle.md)),
[NpcWander](../../Assets/Scripts/Npc/NpcWander.cs) drives a server-only `NavMeshAgent`.
[PoliceBuilder](../../Assets/Editor/PoliceBuilder.cs) (GoldenMile > Build Police Prefabs, also called by
TownSceneBuilder) makes `Assets/Prefabs/Police/{OfficerDonut,PoliceOfficer}.prefab` the same way, with
[PolicePatrol](../../Assets/Scripts/Npc/PolicePatrol.cs) instead of `Townsperson` and `NpcAbduction`.

They live round the players: the director keeps `perPlayer` (16) per player within 90 m (at most `maxTownsfolk`),
lets new ones out of house doors 15-80 m from a player and silently drops whoever is over 130 m from every player
for 5 s; [TownEntrances](../../Assets/Scripts/Npc/TownEntrances.cs) lists the doors (every
[HouseDoor](../../Assets/Scripts/Town/Walls/HouseDoor.cs), or the house lots in a town without them, plus bars,
hospital, prison).

Each [Townsperson](../../Assets/Scripts/Npc/Townsperson.cs) (on the prefabs) runs one errand (stroll with 2-4 stops
then another house; bar: walks in, gone when no player is within 20 m; hospital/prison: waits at the door, gone
when no player is within 25 m) with [NpcWander](../../Assets/Scripts/Npc/NpcWander.cs) in `Directed` mode
(`WalkTo`/`HasArrived`/`Failed`); through a door that opens it moves the body by script with the agent off (stoop
and vestibule) and replicates only its `Doorway` phase, from which every machine swings its own
[HouseDoor](../../Assets/Scripts/Town/Walls/HouseDoor.cs).

They walk only on the sidewalks and zebra crossings: `TownPlan.PedestrianAreas()` gives those as boxes (the outside
of a turn at a junction as slices of at most 20°, so its corner by the curb is covered and the sidewalk round it
is not cut in two),
[NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs) marks them as the NavMesh area `Sidewalk` (`Pedestrians.Area`)
and the agents' `areaMask` is `Pedestrians.Mask`, so paths, avoidance and shoves all stay on it (the rest stays
Walkable for the patrol's chases). [NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs) raises
`NavMesh.pathfindingIterationsPerFrame` to 1000: at Unity's default of 100 this many walkers queue for seconds for
a path. One `NavMesh.CalculatePath` searches only a few thousand polygons and returns `PathPartial` for a long walk
across a generated town even when the way is open, so "can it be walked to" is asked with `TownNavMesh.CanWalk`,
which follows a partial path on from its end leg by leg while each leg gets nearer the goal (used by
[TownEntrances](../../Assets/Scripts/Npc/TownEntrances.cs) and the Town Generator's walk).

The Grandma's shoulder bag is a separate skinned object `Grandma_Bag` weighted to the hips/chest
([Art/Blender/fix_grandma_bag.py](../../Art/Blender/fix_grandma_bag.py); automatic weights had given it to the
thigh and arm, which tore it apart); [export_character_fbx.py](../../Art/Blender/export_character_fbx.py) exports
every mesh on the rig.
