# 0008. A flying saucer abducts players and townsfolk; a victim can be pulled out of the beam

## Context
The town needs a hazard that comes from outside the bars and gives the players a reason to look
after each other. A flying saucer comes now and then and carries someone off: a player or a
passer-by. It must not be instant: while the victim hangs in the beam there has to be time for a
player to run up and save them.

## Decision
- **A new module, [Assets/Scripts/Ufo/](../../Assets/Scripts/Ufo/) (`GoldenMile.Ufo`)**, that depends only on Gameplay. It
  knows its victims as `IAbductable` ([Assets/Scripts/Gameplay/Abduction.cs](../../Assets/Scripts/Gameplay/Abduction.cs)) and they know nothing
  of saucers: [PlayerAbduction](../../Assets/Scripts/Player/PlayerAbduction.cs) (Player) and [NpcAbduction](../../Assets/Scripts/Npc/NpcAbduction.cs) (Npc) implement it. Another abductor or
  another kind of victim is a new class, not a change to these.
- **Server-authoritative saucer** ([UfoSaucer](../../Assets/Scripts/Ufo/UfoSaucer.cs), NetworkTransform in Server mode, a replicated state
  byte and the victim's NetworkObjectReference). One visit:
  `Arriving` (in from 150 m away and 34 m up, out of the fog) → `Hunting` (hangs 19 m over the
  victim, above the roofs, with a pale searchlight and follows at 6.5 m/s; the victim must stay
  within 2.2 m of the beam's axis under an open sky for 1.6 s; a roof stops it, and after 30 s it
  gives up) → `Lifting` → for a player `Carrying` (60-120 m to another walkable spot under an open
  sky, down to 7 m, let go) → `Leaving`.
- **The time to save someone is the lift itself** (`TractorLift`): for `holdTime` (7 s) the
  victim only rises to `holdHeight` (1.3 m), flailing; then 2.5 s up into the saucer. While their
  feet are within reach, [UfoRescue](../../Assets/Scripts/Ufo/UfoRescue.cs) (an [Interactable](../../Assets/Scripts/Gameplay/Interactable.cs) on the saucer whose point is the victim)
  offers E "Pull them free" to every other player: the server lets the victim go, the saucer
  leaves and the rescuer plays the pull (`IRescuer`). Together with the hunt this gives a
  teammate about ten seconds to get there.
- **The victim moves itself.** The server only says "this object has you since this server time"
  ([Abduction](../../Assets/Scripts/Gameplay/Abduction.cs), a small struct); where the body is follows from the carrier's transform and the
  clock (`Abduction.TryPosition`). A player's owner does it (movement is owner-authoritative, ADR
  0001) with [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) and the `CharacterController` off; for a townsperson the server
  does, with the errand suspended (`Townsperson.ServerSuspend`/`ServerResume`) and the agent off.
- **What happens to the taken.** A townsperson is despawned (the [TownsfolkDirector](../../Assets/Scripts/Npc/TownsfolkDirector.cs) lets another
  out of a door). A player rides inside, hidden on every machine, and is dropped elsewhere as a
  ragdoll ([PlayerKnockdown](../../Assets/Scripts/Player/PlayerKnockdown.cs)); nothing is taken from them, and no beam takes them again for 45 s.
  Pulled free, a player lands on their feet and a townsperson drops and starts a new errand.
- **Who and when** ([UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs), server, on the NetworkManager; since ADR [0011](0011-game-event-director.md) the timing is paced by the GameEventDirector with the same ranges, but the interval now runs from the start of a visit, not from when the saucer leaves): one saucer at a time, the first
  90-180 s into a game, then every 150-300 s after the last one left; 35% of visits are for a
  player, the rest for a townsperson within 40 m of a player, so there is always a witness.
  Cheats (host, editor and development builds): U (`Cheats/SummonUfo`) sends one at once for anyone; I (`Cheats/SummonUfoForPlayer`) sends one for a player only, appearing close by.
- **Animations** are Mixamo clips on X Bot like the rest: `Abducted` (Mixamo "Floating", looped,
  an any-state transition on the `Abducted` bool in `Mariner.controller`, shared by the player and
  the townsfolk) and `PullFree` ("Pulling A Rope", frames 20-62, upper-body layer `Pull` on the
  `Pulling` bool).

## Consequences
- The saucer has no collider and never comes below the roofs except to drop a passenger, so it
  needs no avoidance and nothing can hit it.
- A solo player cannot be saved by anyone: they can only avoid the light (run out of it, go
  indoors). Being taken costs them only the trip.
- The patrol grannies, bartenders and patrons are not `IAbductable` and are never taken. (Later: the police officers are not townsfolk and are not taken either.)
- `Player.prefab`, the townsfolk prefabs and `Mariner.controller` carry the saucer's parts;
  GoldenMile > Build UFO rebuilds them and puts the [UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) into the town scenes.

## Rejected
- **The saucer moving the victim** (parenting, or the server writing the player's position): the
  player's transform belongs to its owner; a server-moved player would fight NetworkTransform.
- **A separate "rescue" object spawned next to the victim**: one more networked object per
  abduction for what the saucer's own state already says.
- **A hold-to-rescue or a quick-time event**: the difficulty is getting there in time; a second
  test at the end only makes failures feel unfair.
