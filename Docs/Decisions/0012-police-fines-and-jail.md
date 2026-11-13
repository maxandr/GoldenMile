# 0012. Police fine or jail players they catch; friends bail them out at any prison

## Context

Police officers ([ADR 0011](0011-game-event-director.md)) only walked a beat. Players should pay for peeing in public
and for fighting, but only when an officer sees it; a player who cannot pay goes to prison, and the other players can
get them out. Generated towns had one prison.

## Decision

- Officers ([PolicePatrol](../../Assets/Scripts/Npc/PolicePatrol.cs), server) see players only through
  `Gameplay.ILawbreaker` (`Lawbreakers.All`), implemented by [PlayerLaw](../../Assets/Scripts/Player/PlayerLaw.cs), so Npc
  still never references Player. Fighting is any blow a player lands: `Impact.Strike` raises the server event
  `Impact.Struck` for blows whose `Hit.attacker` is a player, so no hitter needed changing.
- Seen offence → shout, chase, fine ($20 peeing, $30 fighting) through `IWallet`; not enough money → arrest.
- An arrest is a shared visual: the officer and the player switch off like an old CRT TV
  ([CrtEffect](../../Assets/Scripts/Gameplay/CrtEffect.cs), local on every client after an RPC). The officer is
  despawned; the player reappears in the yard of the nearest prison. Movement stays owner-authoritative
  ([ADR 0001](0001-owner-authoritative-player-movement.md)): the server sends the owner the cell, the owner teleports
  itself and confirms, then everyone plays the appear. The jail state and sentence end are server-authoritative and
  replicated.
- Prisons keep players in their walled yard (the module's colliders). A sentence ends by itself (120 s), so a player
  alone is never stuck; a friend can bail them out for $100 at the window of any prison
  ([PrisonDesk](../../Assets/Scripts/Npc/PrisonDesk.cs)) and the prisoner walks out at that window.
- Generated towns have 3 prisons spread far apart (deterministic, planner `System.Random` only).

## Consequences

- New offences only need a check in PolicePatrol (and maybe a member on `ILawbreaker`).
- The clerk behind the window is decoration (not networked); a real clerk NPC is a later change.
- The baked town scenes had to be rebaked: three prisons change every seed's layout.
