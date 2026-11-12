# 0007. Townsfolk come out of doors and go in again, round the players; house doors open onto a vestibule

## Context
The townsfolk were spawned all at once when the server started, at random spots over the whole
town, and wandered forever. A generated town has hundreds of houses and up to four players, who
only ever see a small part of it; people appearing out of nowhere and never going anywhere does
not look like a town. They should come out of houses, go somewhere (a stroll, a bar, now and then
the hospital or the prison) and go in. House doors should open when someone goes through them and
show a little hall behind; the player must not be able to go in.

## Decision
- **Population round the players** ([TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs), server, on the NetworkManager, started by
  [NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs) once the NavMesh is built): `perPlayer` (16) per player, at most `maxTownsfolk`,
  counted within `activeRadius` (90 m) of a player. When there are fewer, one comes out of a house
  door 15-80 m from a random player (one per `spawnInterval`). Whoever is further than
  `cullRadius` (130 m, beyond the 180 m far plane's fog and the 60-70 m interior/light culling) from
  every player for 5 s is despawned silently. At the start a share is already out walking round the
  spawn, so the first minute is not a parade out of doors.
- **One errand per life** ([Townsperson](../../Assets/Scripts/Npc/Townsperson.cs)): a stroll (2-4 stops on the sidewalks, then another
  house's door), a bar (in through the front, by NavMesh `AllAreas`; gone once no player is within
  20 m, otherwise it waits, up to 90 s, then walks out on a new errand) or the hospital/prison
  (waits at the entrance, gone when no player is within 25 m). [NpcWander](../../Assets/Scripts/Npc/NpcWander.cs) became the legs: in
  `Directed` mode it only walks where it is told, shoves still work and resume the walk.
- **Doors are not networked.** Houses are built on every machine from the plan, there are
  hundreds of doors, and a door only moves when a townsperson goes through it. So the one byte that
  is replicated is the townsperson's `Doorway` phase (`Exiting`, `Entering`, `Inside`); every
  machine finds the nearest [HouseDoor](../../Assets/Scripts/Town/Walls/HouseDoor.cs) to that NPC and swings its own copy. The server moves the
  body through the doorway and up/down the stoop by script with the agent off (`NetworkTransform`
  carries it), after a 0.5 s lead for the door to open, and despawns it after the door has shut.
- **The doorway**: [WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs) cuts only the visible face of the wall over a door bay
  (1.2 × 2.4 m above the stoop) and places a kit `Vestibule_*` (a 1.6 × 2 m hall: floor, panelling,
  ceiling lamp, coats, stairs or an inner door) behind it, picked from the bay's own seed so the
  windows do not reshuffle. The door section's leaf is a separate kit mesh (`Door_*_Leaf`, pivot on
  the hinge) that [TownHouse](../../Assets/Scripts/Town/TownHouse.cs)/[SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs) put on an unsaved child with [HouseDoor](../../Assets/Scripts/Town/Walls/HouseDoor.cs). The hall's
  light is an inactive object until the door opens ([DistantLights](../../Assets/Scripts/Town/DistantLights.cs) only takes lights that are on
  at its start, and a light per door would cost hundreds of lights).
- **The player cannot go in**: the wall's collision face is not cut, so the doorway is blocked by
  an invisible plane 15 cm in front of the wall (and the camera stays out too).
- Towns without opening doors (the grid `Town.unity`, kit house modules) use the house lots'
  fronts: townsfolk appear on the sidewalk there and vanish when they reach it.

## Consequences
- The NPC count no longer grows with the town: what costs is what is near players. `BakeOptions.npcs`
  only sets `maxTownsfolk` (half of it, 8-50).
- Doors swing on every machine at about the same time, from the phase change; a late joiner sees
  them in the state of whoever is in a doorway then.
- A townsperson walks through a player standing on the stoop (the scripted part ignores collisions).
- The patrol and the bar patrons are unchanged: always there.
- Hospital and prison entrances are still flat (they are kit modules); they could get the same
  doorway later.

## Addendum: bar visits sit down

The bar patrons are no longer "always there" except on the island. Ordinary bars start empty (free
[BarSeat](../../Assets/Scripts/Npc/BarSeat.cs)s baked by `PatronBuilder.AddSeats`), and a townsperson on a bar errand
(all but Grandma, who has no [BarSitter](../../Assets/Scripts/Npc/BarSitter.cs)) takes a free seat, sits for 90-240 s doing what a
[BarPatron](../../Assets/Scripts/Npc/BarPatron.cs) does ([PatronMood](../../Assets/Scripts/Npc/PatronMood.cs)), stands up and leaves like after a
standing visit. The island bar keeps its pre-seated BarPatrons. The `BarPrivacy` rule is unchanged: with no player near, a visitor
(seated or not) despawns. Seat claims are server-side and released on standing up, despawn and abduction. See
[Gameplay](../Systems/Gameplay.md#bar-patrons-and-the-football-tv).

## Addendum: Life zone and seeded bars

Everything alive lives in a "life zone" round the players ([PlayerPresence](../../Assets/Scripts/Gameplay/PlayerPresence.cs): culled beyond
130 m from every player, new things appear 55-110 m away); cars follow the same rule
([TrafficSpawner](../../Assets/Scripts/Vehicles/TrafficSpawner.cs): `carsPerPlayer` each, at most `carCount`). Bars are lively by default:
[TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs) seats 2-3 townsfolk in a bar within 90 m of a player, not while a player is
within 25 m (except at game start), at most `maxBarSitters` (18); they leave on their own after 60-200 s. A bar is seeded again only after it left
the life zone with no occupied seat. This supersedes the `BarPrivacy` rule for seated visitors (the cull handles them; standing visitors keep it).
Bar patrons are not counted in the street population. Errand weights default to stroll 45 / bar 50 / civic 5.
