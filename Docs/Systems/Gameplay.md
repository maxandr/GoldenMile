# Gameplay systems: darts, items, patrons, patrol, police, cars, player, AI players

[Project map](../ProjectMap.md) · [Architecture](../Architecture.md) · [Runtime catalog](../Reference/Runtime.md) ·
[Builders and verification](../Reference/EditorTools.md)

Check the code before relying on exact numbers.

## Darts

Every bar module has a [Dartboard](../../Assets/Scripts/Darts/Dartboard.cs) model on a side wall (board ~1.9×
regulation, bull 1.73 m above the floor). [Assets/Editor/DartsBuilder.cs](../../Assets/Editor/DartsBuilder.cs)
(GoldenMile > Build Darts, also called by TownSceneBuilder) paints the face from
[DartboardLayout](../../Assets/Scripts/Darts/DartboardLayout.cs) into
[Assets/Art/Darts/DartboardFace.png](../../Assets/Art/Darts/DartboardFace.png) (so what is painted is what scores),
makes the face disc and the local (non-networked)
[Assets/Prefabs/Darts/Dart.prefab](../../Assets/Prefabs/Darts/Dart.prefab)
([ThrownDart](../../Assets/Scripts/Darts/ThrownDart.cs), primitives, tip at the origin along +Z, scaled 1.5×) and,
per bar, an in-scene placed NetworkObject `Dartboard_<bar>`
([Assets/Scripts/Darts/Dartboard.cs](../../Assets/Scripts/Darts/Dartboard.cs), an
[Interactable](../../Assets/Scripts/Gameplay/Interactable.cs): origin at the face centre, +Z into the wall) with
the face just in front of the model and an `Oche` 1.7 m away.

E ("Play Darts") gives the board to the player through [IDartThrower](../../Assets/Scripts/Darts/IDartThrower.cs)
([PlayerDarts](../../Assets/Scripts/Player/PlayerDarts.cs) on the player): the owner is teleported to the oche,
`ThirdPersonPlayer.MovementLocked`, `PlayerCamera.ForceFirstPerson`/`HoldEyes` (eyes stop following the head
bone's idle sway)/`FovScale` zoom; the crosshair sways with intoxication (Perlin, 0.35° sober → 4.5° drunk),
holding Attack (LMB) runs a ping-pong power meter (faster and shakier when drunk), release throws: at the sweet
spot (0.75) the dart flies exactly to the crosshair (`DartFlight.Aim`, plain ballistic arc), weaker lands lower,
stronger higher; a drunk hand also jerks at release.

The owner sends origin + velocity (`ThrowRpc`); the server flies it (`DartFlight.Simulate`), scores it, keeps the
turn (3 darts) and the board's best in NetworkVariables and sends the throw to all clients, which fly their own
[ThrownDart](../../Assets/Scripts/Darts/ThrownDart.cs).

E again stops; [PlayerHud](../../Assets/Scripts/UI/PlayerHud.cs) draws the crosshair, the meter and the turn.

A dart that enters a character's collider (CharacterController capsule, ragdoll) is tested against the character's
real skinned mesh ([DartBody](../../Assets/Scripts/Darts/DartBody.cs): `BakeMesh` once per throw, segment/triangle
test); it sticks where it meets the surface, kept relative to the nearest humanoid bone (`StuckRpc`: object id,
bone, bone-local point/direction), so every client's [ThrownDart](../../Assets/Scripts/Darts/ThrownDart.cs) follows
that bone's position and rotation (not parented; a dart in one's own first-person head is drawn shadow only, like
that head) for 45 s; a dart that passes the hull without touching the mesh flies on.

Blows are applied when they land as seen: a dart's when it arrives
([Dartboard](../../Assets/Scripts/Darts/Dartboard.cs) queues it for the flight time), a thrown item's 0.12 s later
on clients ([HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs) client delay for the interpolated item), a
cue's at the impact frame plus the 0.06 s blend into the swing.

## Items and inventory

The bars' pool cues and balls are real items. [Assets/Scripts/Items/](../../Assets/Scripts/Items/)
(`GoldenMile.Items`): [ItemData](../../Assets/Scripts/Items/ItemData.cs) (ScriptableObject,
[Assets/Data/Items/](../../Assets/Data/Items/); use `Melee`/`Throw`, damage, timings),
[ItemDatabase](../../Assets/Scripts/Items/ItemDatabase.cs) (id = index, what the network sends),
[ItemPickup](../../Assets/Scripts/Items/ItemPickup.cs)
([Interactable](../../Assets/Scripts/Gameplay/Interactable.cs), E "Pick up ..."; Rigidbody + NetworkRigidbody +
NetworkTransform, server-simulated; placed items rest kinematic until hit; a thrown one hurts the first
[IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) its path sweeps into),
[IItemHolder](../../Assets/Scripts/Items/IItemHolder.cs),
[ItemSpawnPoint](../../Assets/Scripts/Items/ItemSpawnPoint.cs) +
[ItemSpawner](../../Assets/Scripts/Items/ItemSpawner.cs) (on the NetworkManager, spawns them when the server
starts). [Assets/Editor/ItemPrefabBuilder.cs](../../Assets/Editor/ItemPrefabBuilder.cs) (GoldenMile > Build Item
Prefabs, called by TownSceneBuilder) makes the data, the world prefabs
[Assets/Prefabs/Items/](../../Assets/Prefabs/Items/) (in the network prefab list) and the in-hand models
[Assets/Prefabs/Items/Held/](../../Assets/Prefabs/Items/Held/) (grip at the origin, along +Y) from the town meshes
(`PoolCue`, `PoolBall_01..11`), and swaps each bar's static cues/balls for spawn points (192 in 8 bars).
[PlayerInventory](../../Assets/Scripts/Player/PlayerInventory.cs) (Player): 5 slots, a server-written NetworkList
with one int per slot (item id in the low 16 bits, stack size above: id and count always arrive together); a slot
holds a stack of one item kind up to `ItemData.MaxStack` (10), a picked-up item joins a stack of its kind first
(`IItemHolder.HasRoomFor`), Q drops one, a throw uses one, leaving drops all; the HUD shows xN; the selected slot
is owner-written (keys 1-5 = actions `Player/Slot1..5`, the same key again empties the hands, d-pad `Previous`/`Next` cycle), Q (`Drop`) drops; the item shows in the right hand on every client under `RightHandGrip`
(PlayerPrefabBuilder measures both palms, `RightHandGrip`/`LeftHandGrip`, on MeleeIdle's first frame); an item
marked `ItemData.TwoHanded` would be re-aimed every LateUpdate from the left grip through the right one (the cue is
one-handed now, like the axe clips).

Attack: cue → `Swing`, at the impact the server sweeps a capsule in front of the chest
([IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) gets damage + knockdown, loose items a push); ball →
`Throw`, at the release the server takes it out of the slot and launches its world prefab towards what the view
centre is on.

Every blow (cue, thrown item, dart) goes through `Impact.Strike`
([Assets/Scripts/Gameplay/](../../Assets/Scripts/Gameplay/), struct `Hit` with damage, knockdown, point, impulse):
the [IHittable](../../Assets/Scripts/Gameplay/IHittable.cs) gets it
([PlayerHits](../../Assets/Scripts/Player/PlayerHits.cs): health + owner `PlayerKnockdown.KnockDown(launch)`;
[NpcHits](../../Assets/Scripts/Npc/NpcHits.cs): `NpcWander.Stagger` slides the NPC back ~0.3-0.5 m standing,
without walking or turning, then a pause) and [HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs) (on the
player, every townsfolk and police prefab and the bartenders) makes the body flinch on every client: damped springs on the hit
bone, the chain up to the hips and the torso, added after the animation (off while the Animator is off, i.e.
ragdolled).

## Bar patrons and the football TV

[PatronBuilder](../../Assets/Editor/PatronBuilder.cs) (GoldenMile > Build Patron Prefabs, also called by
TownSceneBuilder) makes `Assets/Prefabs/Patrons/Patron_{Elder,Skater,Streetwise}.prefab` (`PatronBuilder.Models`; a `Patron_*` prefab of a
model outside that list, and its network prefab entry, is deleted on build; origin =
the seat's surface under them, measured on the mesh the hips bone carries in the SitIdle pose).

**The island bar is always occupied**: TownSceneBuilder seats a seeded 5-11 patrons there (`Seed * 7000 + bar index`) on
stools, chairs and the Irish pub's booths, as in-scene placed NetworkObjects, each with a mug on the table/counter. The island
bar is `TownAssembler.Result.islandBar` (placed with the other bars, not under the `Island` root).
**Every other bar starts empty**: `PatronBuilder.AddSeats` bakes a [BarSeat](../../Assets/Scripts/Npc/BarSeat.cs) for each
stool, chair and booth place (scene-wide numbered ids, mug point, TV if visible within ~105°, an approach point behind the seat),
and townsfolk on a bar errand fill them (see below). `TownEntrances` skips the island lot, so no bar errand targets the island bar (checked; nothing to change).

No Grandma (she is on patrol; she keeps standing in a bar) and no police officers (they walk the town, see [Police](#police)).
[BarPatron](../../Assets/Scripts/Npc/BarPatron.cs) (server picks; one replicated
byte, no NetworkTransform/NetworkAnimator): sit, look round, talk to the nearest neighbour, sip (the same
upper-body Drink layer, `HeldMug` and [DrinkHandIK](../../Assets/Scripts/Player/DrinkHandIK.cs) as the player),
watch the TV ([PatronHead](../../Assets/Scripts/Npc/PatronHead.cs), look-at IK, only from seats within ~105° of
it), and cheer/clap or get angry/yell on a goal for or against their side, and also when struck (seat kept,
[HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs) flinch). The picking is [PatronMood](../../Assets/Scripts/Npc/PatronMood.cs),
shared with the seated townsfolk. `Patron.controller`
(`CharacterSetup.BuildPatronController`): int `Activity`, in `PatronMood.Activity`'s order.

**Townsfolk in a bar**: a [Townsperson](../../Assets/Scripts/Npc/Townsperson.cs) on a bar errand (all but Grandma carry a
[BarSitter](../../Assets/Scripts/Npc/BarSitter.cs)) walks in, claims a random free seat of that bar (`BarSeat.PickFree`, server-only
claim), walks to its approach point and sits (the body slides to the seat pose over 0.5 s, agent off). While seated it does the
same things as a BarPatron; the server sets the Animator's `Seated`/`Activity`/`Drinking` (NetworkAnimator replicates them, the
sitting states are in `Mariner.controller`) and replicates seat id, activity and, for a chat, the neighbour's seat id (mugs and
head on every client). After 90-240 s it stands up and leaves like after a standing visit (`Townsperson.LeaveAgain`); a standing
visitor with no player within `BarPrivacy` just vanishes, a seated one stays while the bar is in the life zone (the director's
cull drops it beyond `PlayerPresence.CullRadius`).

Bars are lively by default: `TownsfolkDirector` seats 2-3 townsfolk in each bar within 90 m of a player, out of sight
(`BarSitter.SitNow`: straight into the pose, visit 60-200 s), at most `maxBarSitters` (18) in all; in the first seconds of a game
it also fills the bar the players spawn in. A bar is filled again only after it has left the life zone and emptied. They do not
count towards the street population (`Townsperson.InBar`). Errand weights default to stroll 45 / bar 50 / civic 5; GoldenMile > Refresh Town NPC Rosters sets them on existing scenes. A blow does not shove a seated one (only the flinch and the
anger); with no free seat (or no path to one) they stand in the bar as before. The seat is released on standing up, on
despawn and when a tractor beam takes the body.

Clips `SitIdle`, `SitLook`, `SitTalk`, `SitCheer`, `SitClap`, `SitAngry`, `SitYell` (Mixamo, X Bot).

The TV (`TV_Football` + arm + `TV_Football_Screen` in the bar module,
[Art/Blender/add_football_tv.py](../../Art/Blender/add_football_tv.py); rerun, then export) shows
[Assets/Art/Town/FootballTv.shader](../../Assets/Art/Town/FootballTv.shader), a procedural match;
`TownKitBuilder.UseFootballPicture` gives `M_FootballTV` that shader.
[FootballBroadcast](../../Assets/Scripts/Gameplay/FootballBroadcast.cs)
([Assets/Scripts/Gameplay/](../../Assets/Scripts/Gameplay/), on the NetworkManager) replays a fixed timetable of
goals from the network clock, so all clients see the same score and patrons react to the goals on screen.

## Anti-alcohol patrol

Grannies Against Booze.

The squads are a game event ([PatrolEvent](../../Assets/Scripts/Npc/PatrolEvent.cs), ADR
[0011](../Decisions/0011-game-event-director.md)): the GameEventDirector starts one near the players, 55-110 m away
on a sidewalk out of sight ([SidewalkSpots](../../Assets/Scripts/Npc/SidewalkSpots.cs)), `squadSize` (4) grannies
([PatrolSquad](../../Assets/Scripts/Npc/PatrolSquad.cs) `Center` = the nearest player, `Radius` = `roamRadius` 50 m).
At most `maxSquads` at once (also `1 + (players - 1) / 2`), first after 40-90 s, then 90-180 s apart. While a squad
is not after a drunk its `Center` is moved to the nearest player every 20 s, so it drifts where the players are. A
squad is removed 6 s after all its members are out of the life zone (130 m, [PlayerPresence](../../Assets/Scripts/Gameplay/PlayerPresence.cs))
and not chasing; after `lifetime` (240 s) it walks off (`Center` away from the players) and is removed once beyond 60 m
of everyone. The grannies
([Assets/Prefabs/Townsfolk/PatrolGrandma.prefab](../../Assets/Prefabs/Townsfolk/PatrolGrandma.prefab), built by
[GrandmaPatrolBuilder](../../Assets/Editor/GrandmaPatrolBuilder.cs), GoldenMile > Build Patrol Grandma, also
called by TownSceneBuilder: the Grandma model with the bag hidden, a cane from
[Art/Blender/make_cane.py](../../Art/Blender/make_cane.py) →
[Assets/Art/Characters/Grandma/Cane.fbx](../../Assets/Art/Characters/Grandma/Cane.fbx) held by
[CaneGrip](../../Assets/Scripts/Npc/CaneGrip.cs) (hangs to the ground while walking, turned out like a club when
brandished), and a "no alcohol" badge + armband painted and measured on the model in
[Assets/Art/Characters/Grandma/PatrolKit/](../../Assets/Art/Characters/Grandma/PatrolKit/)).
[GrandmaPatrol](../../Assets/Scripts/Npc/GrandmaPatrol.cs) (server, one per granny) +
[PatrolSquad](../../Assets/Scripts/Npc/PatrolSquad.cs) (shared server data, the first member leads): they walk the
town in a column by the sidewalks and zebras (a chase goes anywhere, roads and bars included; afterwards each walks
back to the nearest sidewalk); whoever they see with intoxication ≥ 40% gets a shaken fist, then the squad runs,
surrounds and beats them with canes (`Impact.Strike`, every 4th blow knocks down, no blows while the target is
down) until they drop below 30%, get 32 m away or 70 s pass; hitting a granny sets the squad on you regardless.

NPC code sees players only through [IIntoxicated](../../Assets/Scripts/Gameplay/IIntoxicated.cs)/
`Intoxicated.All` ([Assets/Scripts/Gameplay/](../../Assets/Scripts/Gameplay/), implemented by
[PlayerVitals](../../Assets/Scripts/Player/PlayerVitals.cs)).

Clips (Mixamo on X Bot): `GrandmaIdle`/`GrandmaWalk` (Old Man Idle/Walk), `ShakeFist`, `CaneStrike` (Standing
Melee Attack Downward; frames and speed in `CharacterSetup.CaneStrike*`); `PatrolGrandma.controller`
(`CharacterSetup.BuildPatrolController`) retimes the walks for her `humanScale` (0.58).

## Police

Two police models (`CharacterSetup.Police`: OfficerDonut, PoliceOfficer) walk the town alone. They are not townsfolk
and not bar patrons. Prefabs `Assets/Prefabs/Police/{OfficerDonut,PoliceOfficer}.prefab`, built by
[PoliceBuilder](../../Assets/Editor/PoliceBuilder.cs) (GoldenMile > Build Police Prefabs, also called by
TownSceneBuilder and Refresh Town NPC Rosters).

[PolicePatrol](../../Assets/Scripts/Npc/PolicePatrol.cs) (server) runs on top of
[NpcWander](../../Assets/Scripts/Npc/NpcWander.cs) in free-wander mode: `Assign(beatCentre, beatRadius)` (before
Spawn) gives the beat. The officer picks a random sidewalk spot in it, walks there (OfficerDonut 1.0 m/s,
PoliceOfficer 1.3 m/s), pauses 1-4 s and repeats.

Officers are a game event ([PoliceEvent](../../Assets/Scripts/Npc/PoliceEvent.cs), ADR
[0011](../Decisions/0011-game-event-director.md)): the GameEventDirector starts one at a time on a sidewalk 55-110 m
from a player and out of sight (prefabs used in turn), with a 45 m beat round the nearest player, re-centred every 20 s.
At most `maxOfficers` (3, also `players + 1`), first after 20-60 s, then 40-90 s apart. An officer is removed 6 s after
leaving the life zone (130 m from every player); after `lifetime` (240 s) it walks off and is removed once beyond 60 m
of everyone. `maxOfficers` is set by the scene builders from `TownSceneBuilder.PoliceOfficers`.

### Fines, arrests and the prisons

Officers enforce the law (ADR [0012](../Decisions/0012-police-fines-and-jail.md)). Players are seen only through
[ILawbreaker](../../Assets/Scripts/Gameplay/ILawbreaker.cs) (`Lawbreakers.All`, implemented by
[PlayerLaw](../../Assets/Scripts/Player/PlayerLaw.cs)). An officer sees an offence within `sightRange` (22 m), inside a
140° cone (anywhere within 4 m) and with a clear line from the eyes ([Sight](../../Assets/Scripts/Npc/Sight.cs), shared
with the patrol grannies): a player peeing (polled every 0.25 s) or a player's blow landing on anything
(`Impact.Struck`, raised only when `Hit.attacker` is a player; a blow on the officer itself always counts). He shouts
"Police! Stop right there!", runs after them anywhere on the NavMesh (`NpcWander.Chase`, walk speed × 2.2, then
`EndChase` back to the sidewalks) and stops 1.8 m away; one officer per offender, and someone knocked down or
abducted is waited on. Fine: $20 for peeing, $30 for fighting, then 15 s of peace. Without the money: arrest. The
officer and the player switch off together like an old CRT TV ([CrtEffect](../../Assets/Scripts/Gameplay/CrtEffect.cs):
the body squashes to a white line round its middle, the line to a dot, the dot fades; WAVs `CrtSwitchOff`/`CrtSwitchOn`
in the [sound bank](#sounds); the arrested player also sees it fullscreen,
[ScreenTransitionOverlay](../../Assets/Scripts/UI/ScreenTransitionOverlay.cs)). The officer is despawned; the player
reappears in the yard of the nearest prison ([Prison](../../Assets/Scripts/Npc/Prison.cs), markers `Prison_Cell_0..3`)
for a 120 s sentence (the HUD counts it down), then walks out at `Prison_Gate`; a jailed or arrested player cannot be abducted by the saucer. Officers ignore jailed players, those in an arrest and, for 10 s (`releaseImmunitySeconds`), those just freed; they ignore
nothing else. Gave up after 45 s or beyond 40 m.

Teleports are owner-authoritative: the server tells the owner where to go after the vanish, the owner moves itself and
confirms, and every client then plays the appear (a knocked-down player is moved after getting up). The jail state and
the sentence end (server time) are replicated, and a jailed player who leaves keeps the rest of the sentence
([PlayerPersistence](../../Assets/Scripts/Player/PlayerPersistence.cs)).

Every generated town has 3 prisons spread over it (see [Town](Town.md#generated-towns)). Each has a bail window
right of the gate: [PrisonDesk](../../Assets/Scripts/Npc/PrisonDesk.cs) (Interactable at `Prison_Window`) frees the
jailed player (not one still in an arrest transition) with the most time left, from any prison, for $100 (`bailPrice`) at this window; the money is taken only when `ServerRelease` accepts the release (one payment per release); a grandma clerk
(`PrisonClerk.prefab`, decoration, not networked) sits behind it. Both are added by
[PrisonBuilder](../../Assets/Editor/PrisonBuilder.cs) from the scene builders.

Cheat: `=`/numpad `+` and `-`/numpad `-` (`Cheats/MoneyUp`/`MoneyDown`,
[PlayerMoneyCheat](../../Assets/Scripts/Player/PlayerMoneyCheat.cs), editor and development builds) add or take $10.

What officers do not do: react to drunks ([IIntoxicated](../../Assets/Scripts/Gameplay/IIntoxicated.cs) is not used),
walk in groups, or get abducted (no [NpcAbduction](../../Assets/Scripts/Npc/NpcAbduction.cs)).
[TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs) neither spawns nor removes them (no
[Townsperson](../../Assets/Scripts/Npc/Townsperson.cs)). Blows land through [NpcHits](../../Assets/Scripts/Npc/NpcHits.cs)
and [HitReaction](../../Assets/Scripts/Gameplay/HitReaction.cs) (a shove). Server-authoritative like the
townsfolk: the `NavMeshAgent` runs on the server, clients see `NetworkTransform`/`NetworkAnimator` in Server mode.
The town map shows them as blue dots ([TownMap](../../Assets/Scripts/UI/TownMap.cs)).

## Street hooligans

Gangs of 1-4 hooligans (`Assets/Prefabs/Hooligans/Hooligan_{Skater,Streetwise}.prefab`, built by
[HooliganBuilder](../../Assets/Editor/HooliganBuilder.cs), GoldenMile > Build Hooligan Prefabs; the Skater and
Streetwise models with a wooden club from [Art/Blender/make_stick.py](../../Art/Blender/make_stick.py) under the
right-hand grip) roam the sidewalks and pick on players.

[HooliganDirector](../../Assets/Scripts/Npc/HooliganDirector.cs) (server, on the NetworkManager; started by
[NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs) after the NavMesh is built) keeps `gangsPerPlayer` gangs per
player, at most `maxGangs` (3 in Town, scaled in generated towns): a new gang appears 45-80 m from a player (and
at least 45 m from every player), 30-90 s after the last one left. A gang whose members are all over 110 m from
every player for 6 s, and that is not after anyone, is despawned.

[Hooligan](../../Assets/Scripts/Npc/Hooligan.cs) (server, one per member) + [HooliganGang](../../Assets/Scripts/Npc/HooliganGang.cs)
(shared server data; the leader is the first member standing): the leader walks to random spots, the others
follow. Every ~2 s the leader looks at the players within 30 m in sight; each check picks one with a chance of
3% sober up to 35% blind drunk. Then the leader whistles (a 3D wolf
whistle from the [sound bank](#sounds) on the hooligan's AudioSource, played on every client over RPC), the target gets a HUD message,
the gang raises its sticks for ~1.2 s and runs at them at 4.4 m/s (a sober player sprints 5.5 m/s and can get
away; drunk ones are slower), anywhere on the NavMesh, surrounds them and swings (`Impact.Strike`, 0.06 health a
blow, every 3rd knocks down, no blows while the target is down). After two knockdowns they stand round a moment and
leave (cooldown 60-90 s); they give up at 35 m or after 60 s. Hitting any hooligan sets the whole gang on you.

Health: 0.9 in `Hit.damage` units (nine Stick blows, six cue blows). At zero a hooligan is beaten and does not
fall: he leaves his gang (the rest fight on; with nobody left the target is dropped), sets the replicated
fleeing flag and the `Crying` animator bool (hands over his face, the stick still in hand: a collider-less held
model that is never dropped, so nothing else gives the player a `Stick`), and the player who beat him gets a
HUD message. Further blows do nothing. He runs at 3.6 m/s anywhere on the NavMesh, every 1.5 s (or on arrival)
picking, of a fan of directions away from the players (nearer ones weigh more) 25 m ahead, the end of the
NavMesh path (it stops short in a dead end or on an island) that is furthest from the nearest player, and
keeping his current goal unless a new one is 3 m better, and sobs on every client every 1.4-2.4 s (one of
three [baked](#sounds) sobs of falling "hoo"s and a gasp, on the hooligan's 3D AudioSource). Every 0.25 s the server checks whether any player
sees him: within 70° of where they face and a clear line from their eyes (1.6 m) to his chest or head (static
geometry hides him; people, hooligans and loose items do not). He is despawned once he has been out of every
player's sight for 1.5 s and is at least 25 m from all of them, or out of sight for 1.5 s after 60 s of running
(stuck), or beyond 90 m from everyone in any case.

`Hooligan.controller` (`CharacterSetup.BuildHooliganController`): Locomotion on `Speed` (m/s); upper-body
layer `Stick`: `MeleeIdle` while `Alerted`, `MeleeHorizontal` while `Swinging`, `Cry` from any state once
`Crying` (`HooliganCry.anim`, generated by `CharacterSetup.BuildHooliganCryClip` from Humanoid muscle curves:
fists rubbing the eyes, head and chest bowed, shoulders heaving three times a 2 s loop; no Mixamo clip).
Not townsfolk (no [Townsperson](../../Assets/Scripts/Npc/Townsperson.cs)) and
not abducted (no [NpcAbduction](../../Assets/Scripts/Npc/NpcAbduction.cs)). The town map shows them as purple dots, grey while running away crying ([TownMap](../../Assets/Scripts/UI/TownMap.cs)).

## Cars

Meshy car models (list in `VehicleSetup.Vehicles`; first: `RoadTripCar`) are prepared with
`blender -b <meshy.blend> --python Art/Blender/prepare_meshy_vehicle.py -- <Name> [length_m] [front_axis]` (cleans
the mesh and fills holes, turns the front to -Y, scales, splits the four wheels into `Wheel_FL/FR/RL/RR` with the
pivot on the axle), which saves `Art/Blender/<Name>.blend` and exports `Assets/Art/Vehicles/<Name>/` (re-export:
`export_vehicle_fbx.py -- <Name>`). [VehiclePrefabBuilder](../../Assets/Editor/VehiclePrefabBuilder.cs)
(GoldenMile > Build Vehicle Prefabs, also called by TownSceneBuilder) makes `Assets/Prefabs/Vehicles/*.prefab`.

Server-authoritative: [TrafficNetwork](../../Assets/Scripts/Vehicles/TrafficNetwork.cs) computes the lanes from
[TownPlan](../../Assets/Scripts/Town/TownPlan.cs) on server start (a right-hand lane each way on every street,
connectors through junctions, a turnaround at each dead end);
[TrafficSpawner](../../Assets/Scripts/Vehicles/TrafficSpawner.cs) keeps cars only in the life zone round the players: `carsPerPlayer` (3) each, at most `carCount` in all, appearing on free lane spots 55-110 m from a player and removed beyond 130 m from everyone for 5 s (no players, no cars); see [PlayerPresence](../../Assets/Scripts/Gameplay/PlayerPresence.cs). `TrafficZone`
gives right of way at each junction or dead end (first come, first served; connectors that stay 2.6 m apart run
together; a car enters only with room on its way out). [CarDriver](../../Assets/Scripts/Vehicles/CarDriver.cs)
follows its route (no NavMesh, no NavMeshAgent): pure pursuit, bicycle model about the rear axle, sees cars through
the lanes and people through box casts along the route, three-point turn at a dead end, passes on the left whoever
has been standing in the lane (ADR 0004); [CarWheels](../../Assets/Scripts/Vehicles/CarWheels.cs) spins/steers the
wheels locally from the movement.

## Networked player

[Assets/Prefabs/Player.prefab](../../Assets/Prefabs/Player.prefab) (built by
[Assets/Editor/PlayerPrefabBuilder.cs](../../Assets/Editor/PlayerPrefabBuilder.cs), GoldenMile > Build Player
Prefab) is the NetworkManager's player prefab.

Movement and animation are owner-authoritative (`NetworkTransform`/`NetworkAnimator` in Owner mode);
[PlayerNetwork](../../Assets/Scripts/Player/PlayerNetwork.cs) enables
[ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) only on the owner and announces the local
player to [LocalPlayerCamera](../../Assets/Scripts/Player/LocalPlayerCamera.cs).

Jumping works from the ground and, with coyote time, for `coyoteTime` (0.12 s) after walking off an edge; that
grace jump is spent once and comes back on landing, so there is no double jump. Jump height is unchanged by it; a longer window lets players take off a little past
an edge, which counts as jump tuning for the island course gaps ([ADR 0010](../Decisions/0010-island-bar.md)).

Cars knock the player down (Player sees them only through the
[IKnockdownSource](../../Assets/Scripts/Gameplay/IKnockdownSource.cs) interface in
[Assets/Scripts/Gameplay/](../../Assets/Scripts/Gameplay/), which
[CarDriver](../../Assets/Scripts/Vehicles/CarDriver.cs) implements; Player must not reference Vehicles):
[PlayerKnockdown](../../Assets/Scripts/Player/PlayerKnockdown.cs) (ragdoll built by
[Assets/Editor/RagdollBuilder.cs](../../Assets/Editor/RagdollBuilder.cs), run by
[Ragdoll](../../Assets/Scripts/Gameplay/Ragdoll.cs); the owner simulates it, the others get the pose over RPC; the bones are rigid: joints use tight
projection (0.01 m) while simulated, and while posed every body except the hips is put back at its bind local
position, so limbs and the head only rotate and never stretch; live bodies are not teleported, or they twitch), then
a get-up animation (`GetUpBack`/`GetUpFront`) blended from the ragdoll pose.
[PlayerVitals](../../Assets/Scripts/Player/PlayerVitals.cs) holds health, intoxication and bladder (0..1,
server-authoritative NetworkVariables; server API `Damage`/`Drink`/`Relieve(amount)`, car hits are reported by the owner).
Holding V (`Player/Pee`) empties the bladder through [PlayerPee](../../Assets/Scripts/Player/PlayerPee.cs): the
owner asks the server (refused with "Nothing to let out" below 2 %, or while drinking, at darts, down or in a beam),
the server sets a replicated `peeing` flag, drains 7 %/s and stops on its own when empty; releasing V or being
knocked down stops it. The owner stands still meanwhile (`MovementLocked`; first person can still turn) and sets the
Animator bool `Peeing` until the zip up: a hunched whole-body stance with both hands at the fly (Pee layer and
PeeHandIK, see [Characters](Characters.md)); the crotch is measured in the pelvis frame (from the hips and upper
legs), so the mosaic and the stream follow the stance. From the
flag every client plays the same scene locally: zip down, then a world-space particle stream from the crotch along
the traced ballistic arc (speed falls as the bladder empties, it wanders more the drunker the player), splashes and a
growing [PeePuddle](../../Assets/Scripts/Player/PeePuddle.cs) where it lands, zip up; a flickering 6×6
mosaic quad faces the camera over the crotch for the whole time. Sounds come from the [sound bank](#sounds);
materials `Assets/Art/Effects/M_Pee*` come from Build Player
Prefab. The camera's orbit toggle moved from V to B for this;
[PlayerHud](../../Assets/Scripts/UI/PlayerHud.cs) ([Assets/Scripts/UI/](../../Assets/Scripts/UI/), temporary IMGUI
on the NetworkManager) shows the local player's bars. [TownMap](../../Assets/Scripts/UI/TownMap.cs) (same place, M
= `Hud/ToggleMap`) shows a map drawn from the town plan kept in the scene by
[TownLayout](../../Assets/Scripts/Town/TownLayout.cs)
([TownMapTexture](../../Assets/Scripts/Town/TownMapTexture.cs)), with the bars, hospital and prison marked by
`Assets/Art/UI/Icons/{Bar,Hospital,Jail}_Icon.png` (copied from [Images/](../../Images/)) and the players as
arrows. [PlayerSpawner](../../Assets/Scripts/Networking/PlayerSpawner.cs) (on the NetworkManager) does connection
approval: player limit and spawn slots. [SessionMenu](../../Assets/Scripts/UI/SessionMenu.cs)
([Assets/Scripts/UI/](../../Assets/Scripts/UI/)) is a temporary IMGUI menu with one Play button:
`Connection.Service.PlayAsync()` joins any open game with room or hosts a new open one (no join code).

Systems overview: [Docs/Architecture.md](../Architecture.md); decisions: [Docs/Decisions/](../Decisions/).


## Flying saucer

Flying saucer (ADR [Docs/Decisions/0008-flying-saucer.md](../Decisions/0008-flying-saucer.md))

[Assets/Scripts/Ufo/](../../Assets/Scripts/Ufo/) (`GoldenMile.Ufo`, depends only on Gameplay).
[UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) (server, on the NetworkManager) is a game event
([IGameEvent](../../Assets/Scripts/Gameplay/IGameEvent.cs), paced by the GameEventDirector, ADR
[0011](../Decisions/0011-game-event-director.md); it has no timer of its own; weight 2) and sends one
[Assets/Prefabs/Ufo/Saucer.prefab](../../Assets/Prefabs/Ufo/Saucer.prefab) at a time: the first 90-180 s into a
game, then 150-300 s after the last one started, 35% for a player, otherwise for a townsperson within 40 m of a
player; cheats (host only): U (`Cheats/SummonUfo`) sends one at once for anyone, I (`Cheats/SummonUfoForPlayer`)
one for a player only, appearing close by. [UfoSaucer](../../Assets/Scripts/Ufo/UfoSaucer.cs) (server-driven;
replicated state and victim): `Arriving` → `Hunting` (19 m over the victim with a pale searchlight, follows at 6.5
m/s; 1.6 s within 2.2 m of the axis under an open sky and the beam takes hold; under a roof it cannot, after 30 s
it gives up) → `Lifting` (`TractorLift`: 7 s hanging up to 1.3 m, then 2.5 s up into the saucer) → `Carrying`
(players only: 60-120 m away, dropped from 7 m as a ragdoll) → `Leaving`.

While the victim hangs low, [UfoRescue](../../Assets/Scripts/Ufo/UfoRescue.cs) (the saucer's
[Interactable](../../Assets/Scripts/Gameplay/Interactable.cs), its point is the victim) gives every other player E
"Pull them free".

Victims are `IAbductable` ([Assets/Scripts/Gameplay/Abduction.cs](../../Assets/Scripts/Gameplay/Abduction.cs);
registry `Abductables.All`): [PlayerAbduction](../../Assets/Scripts/Player/PlayerAbduction.cs) (the owner floats
the body from the replicated [Abduction](../../Assets/Scripts/Gameplay/Abduction.cs) with walking and the
CharacterController off; hidden while aboard; 45 s of immunity afterwards; also `IRescuer`: plays the `Pull`
layer) and [NpcAbduction](../../Assets/Scripts/Npc/NpcAbduction.cs) on the townsfolk (server moves the body,
`Townsperson.ServerSuspend`/`ServerResume`; taken aboard = despawned).

The patrol, police, bartenders and patrons are never taken. [UfoVisuals](../../Assets/Scripts/Ufo/UfoVisuals.cs) (every
machine): the hull spins and leans, the beam is a cone + ground disc with
[Assets/Art/Ufo/UfoBeam.shader](../../Assets/Art/Ufo/UfoBeam.shader) (additive) and a spot light.

Clips: `Abducted` (Mixamo Floating; any-state on the `Abducted` bool of `Mariner.controller`) and `PullFree`
(Pulling A Rope, frames `CharacterSetup.PullFirst..PullLast`).

Model: a Meshy saucer prepared by `blender -b <meshy.blend> --python Art/Blender/prepare_meshy_saucer.py` (cleanup,
dents round the patched holes moved back onto the hull's profile and repainted, 7 m across, origin in the middle of
the underside, emission map cut from the albedo's green) →
[Art/Blender/Saucer.blend](../../Art/Blender/Saucer.blend),
[Assets/Art/Ufo/Saucer.fbx](../../Assets/Art/Ufo/Saucer.fbx) + `_Albedo`/`_Emission`.
[Assets/Editor/UfoPrefabBuilder.cs](../../Assets/Editor/UfoPrefabBuilder.cs) (GoldenMile > Build UFO) makes the
material, beam meshes and prefab, rebuilds the animator, player and townsfolk prefabs, and adds the
[UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) and, if missing, the GameEventDirector to the town scenes
(TownSceneBuilder calls `AddDirector` too).

## Minigames

Not tied to anything yet. [MinigameHud](../../Assets/Scripts/UI/MinigameHud.cs) shows one round
widget on the left of the screen. K (`Minigame/NextMinigame`) cycles timing rings → dredge →
touch your nose → closed → timing rings, each time with a fresh seeded round; the left mouse
button or the gamepad south button (`Minigame/Hit`) presses, and mouse motion or the right stick
(`Minigame/Aim`) steers the crosshair of an aimed game
([IAimedMinigame](../../Assets/Scripts/Minigames/IMinigame.cs)). Those buttons are also Attack and
Jump, and the mouse also turns the camera, so while a widget is open the hud sets
[InputCapture](../../Assets/Scripts/Player/InputCapture.cs): Attack (items, darts) and Jump are
ignored, and during an aimed game the camera does not turn. Rules are plain classes implementing
[IMinigame](../../Assets/Scripts/Minigames/IMinigame.cs); each has a
[MinigameView](../../Assets/Scripts/UI/MinigameView.cs) that draws it, and a new game is one more
entry in `MinigameHud.Games`. Under the widget are the game's name and a one-line hint (`MinigameView.Hint`); the centre shows the Hit key of the last used device (`{hit}` in a hint is replaced by it too; a
view can hide it with `ShowsKey`), then OK!/MISS for 1.5 s; the result is raised
as `MinigameHud.Finished(bool)`. While drunk the widget swims, breathes and doubles exactly like
the 3D view under it (IMGUI is drawn after the drunk screen pass, so it applies the inverse of
the DrunkScreen shader mapping itself).

- Timing rings ([TimingRings](../../Assets/Scripts/Minigames/TimingRings.cs)): a maroon ring with
  four green zones, one in each quarter of the lap, placed from the seed; an arrow runs clockwise
  round it at 90°/s (4 s a lap). Pressing over a zone lights it; all four win. A press outside a
  zone, or three laps without hitting them all, loses.
- Dredge ([DredgeRing](../../Assets/Scripts/Minigames/DredgeRing.cs)), after the dredging
  minigame of Dredge: a ring of two green lanes (outer, inner) in a light frame, with 3–5 seeded
  obstacles drawn as dark holes (split evenly between the lanes, so both always have some), turns
  clockwise under a fixed grab marker at the top; the marker rides one lane and each press
  switches it to the other. Progress fills over 12 s of dredging while the ring, starting from rest and spun up over the first second, speeds up from
  85 to 130°/s; running into an obstacle costs 15% progress and blinks the marker for 0.8 s of
  grace; full progress wins, a third knock loses. Always passable: obstacles follow one another
  round the ring with a clear stretch on both lanes of at least 35° between any two (and the first
  0.5 s of a round are clear), so at every angle one lane is open and there is ≥ 0.27 s to switch even at top
  speed. A bot switching 12° before each obstacle won 5000 of 5000 seeds without a knock.
- Touch your nose ([NoseTap](../../Assets/Scripts/Minigames/NoseTap.cs)), the sobriety test: a
  nose ringed in green on the dark widget (no face); a crosshair starts at least half a radius away and
  drifts on its own (a heading eased toward a new random one every 0.4–1 s) while the player
  steers it. One Hit taps: inside the nose ring (0.13 of the radius) wins, anywhere else loses, and
  so do 8 s without a tap (the rim shows the time left). The local player's intoxication at the
  start of the round (`PlayerVitals.Intoxication`) sets how hard it is: drift 0.08 + 0.6·drunk
  radius/s, steering delayed by a 0.03 + 0.3·drunk s time constant (corrections overshoot) and its
  strength swinging ±50%·drunk. A bot that sees 0.15 s late, steers toward the nose and taps
  0.2 s after its predicted position is well inside won 100% sober (≈1 s), 100% at 0.35 (≈2 s),
  92% at 0.6, 42% at 0.85 and 24% fully drunk (500 seeds each).

Ring counts, zones, obstacles, speeds and limits are constants in the rules classes.

## AI players (bots)

With nobody to play with, the host fills the game with up to three AI players (ADR
[0013](../Decisions/0013-ai-players.md)). The count is the "AI players" row of the session menu (0-3, default 2,
remembered between runs; it can be changed in a game too). [BotDirector](../../Assets/Scripts/Bots/BotDirector.cs)
spawns them behind the host's own player once it exists; they are the real player prefab, owned by the server, so
they get drunk, wobble, are knocked down by cars, chased by grannies and hooligans, fined, jailed and abducted like
anyone. Clients see them as ordinary players; names (Paddy, Siobhan, Declan, ...) come from `BotNames`, and what
they say shows as a HUD message "Name: text" on every client.

The brain, [PlayerBot](../../Assets/Scripts/Bots/PlayerBot.cs), runs on the host and thinks four times a second.
It picks the first job that applies:

1. **Not in control** (knocked down, being arrested, in a beam): wait. Jailed: stroll round the yard and ask to be bailed out.
2. **Rescue**: a player within 45 m hangs in a saucer beam: run under them and use whatever usable thing sits on
   them (the saucer's "Pull them free").
3. **Bail**: a human friend is jailed and the bot can pay ($100 at start): run to the nearest prison window and bail them out.
4. **Pee**: bladder over 85%: stop and pee (the police may fine it).
5. **Drink**: the leader is within 14 m of a bartender, the bot is below its own thirst (30-85% intoxication) and its
   pause between drinks (15-45 s) is over: order at the counter, walk back to where it ordered and drink the mug
   served there (a mug nobody took blocks the bartender, so a thirsty bot drinks a mug left on the counter too).
   It never jumps in the last 3 m to a goal, so it does not end up on the counter.
6. **Darts**: every 15-30 s, with its own liking for darts, take a free board in the leader's bar: 1-3 turns aimed at
   the bull, the spread growing with intoxication; it comments on good and bad turns and leaves if the leader walks off.
7. **Follow** the nearest human: a place a little behind them, walking, or running when more than 9 m away or when
   the leader runs; standing and facing them while they stand. More than 90 m away (the leader teleported) it
   appears 3 m behind them. While the leader is jailed it stays where it is (never into the prison yard).

It walks the server's town NavMesh with [BotNavigator](../../Assets/Scripts/Bots/BotNavigator.cs) (any area, roads
cost 2.5× sidewalks; jumps, then sidesteps and searches again when stuck). Humans can bail jailed bots out and
pull them out of a beam the same way as each other.

## Sounds

Sound effects are WAV assets (16-bit mono, 44.1 kHz) in `Assets/Art/Audio/`, referenced by
`Assets/Resources/SoundBank.asset` ([SoundBank](../../Assets/Scripts/Gameplay/SoundBank.cs), loaded once by name;
audio only, every client reads the same bank): pee stream loop, hooligan whistle, three sobs, the pond splash (`waterSplash`, [PlayerWaterSplash](../../Assets/Scripts/Player/PlayerWaterSplash.cs)), the CRT switch off/on of an arrest (`crtSwitchOff`, `crtSwitchOn`).
Import settings: Decompress On Load, forced mono; the loop stays PCM so it does not click at the seam, the rest is
Vorbis. Nothing is synthesized at runtime: the current WAVs were synthesized once and baked, and the synthesis code
was removed (rule in [Development](../Development.md#assets-and-generated-content)). To change a sound, replace its WAV under the same name; a new
sound gets a field in SoundBank and its clip in the asset. A missing bank logs an error and the sounds stay silent.
