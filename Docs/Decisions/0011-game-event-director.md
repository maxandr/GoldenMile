# 0011. Police, patrol squads and the flying saucer are game events paced by one director, near the players

## Context
The anti-alcohol patrol and the police were spawned once at server start over the whole town
([NpcSpawner](../../Assets/Scripts/Npc/NpcSpawner.cs)), so most of them walked where no player ever came. The saucer had a
timer of its own in [UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) (ADR [0008](0008-flying-saucer.md)). Ambient
life now exists only round the players (ADR [0007](0007-townsfolk-lifecycle.md), [PlayerPresence](../../Assets/Scripts/Gameplay/PlayerPresence.cs));
these three have to follow the same rule, and something has to decide how often each turns up.

## Decision
- **`Gameplay.IGameEvent`** ([IGameEvent](../../Assets/Scripts/Gameplay/IGameEvent.cs)) describes one kind of event: name, weight,
  first delay, cooldown, `MaxRunning(players)`, `Running` and `TryStart()`. Each implementation is a MonoBehaviour on the
  NetworkManager that owns what it spawns and removes it again once it is out of the players' life zone.
- **[GameEventDirector](../../Assets/Scripts/Events/GameEventDirector.cs)** (`GoldenMile.Events`, uses only Gameplay) collects the
  events with `GetComponents<IGameEvent>()`. While players exist it picks, every 15-40 s (`gap`), one eligible event by weight
  (past its first delay and cooldown, below its limit) and calls `TryStart()`; on failure (no spot, no victim, no NavMesh yet)
  it tries again after 5 s. Nothing runs while nobody is in the game.
- **Events**: [PatrolEvent](../../Assets/Scripts/Npc/PatrolEvent.cs) (squads), [PoliceEvent](../../Assets/Scripts/Npc/PoliceEvent.cs)
  (lone officers), [UfoDirector](../../Assets/Scripts/Ufo/UfoDirector.cs) (its own timer is gone; its first visit and interval are
  now the first delay and cooldown). Walkers appear on a sidewalk 55-110 m from a player and out of sight
  ([SidewalkSpots](../../Assets/Scripts/Npc/SidewalkSpots.cs)), roam round the nearest player (re-centred every 20 s), and are
  removed 6 s after leaving the 130 m life zone, or after their lifetime once they have walked out of sight.
- `NpcSpawner` only builds the NavMesh and starts the townsfolk and hooligan directors. The scene builders
  ([TownSceneBuilder](../../Assets/Editor/TownSceneBuilder.cs) `AddGameEvents`, [UfoPrefabBuilder](../../Assets/Editor/UfoPrefabBuilder.cs))
  add the director and the events.

## Consequences
- New events (a fight, a delivery truck, ...) are one more `IGameEvent` component; the director needs no change.
- Without a `GameEventDirector` on the NetworkManager none of the three ever appears; the builders add it.
- The limits and delays are serialized per event; old scenes need GoldenMile > Refresh Town NPC Rosters (or a rebuild) to get the components.
- Nothing walks the far edge of town any more; a second player far from the first gets their own patrol and police.
