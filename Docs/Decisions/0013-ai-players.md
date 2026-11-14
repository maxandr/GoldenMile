# 0013. AI players are server-owned player objects driven by a bot brain

## Context

The game is a co-op for up to four players, and a lone player could not try anything that needs friends: bailing
out, pulling someone out of the saucer's beam, a darts match, a round at the bar. A separate NPC type that imitates a
player would need its own copy of drinking, darts, knockdown, law and abduction, and would drift from the real thing.

## Decision

- A bot is the ordinary player prefab (`NetworkConfig.PlayerPrefab`) that the server spawns and owns
  ([BotDirector](../../Assets/Scripts/Bots/BotDirector.cs)). Before the spawn it is marked with
  `PlayerNetwork.ServerMakeBot(number)` (a NetworkVariable, so every peer knows) and gets a plain MonoBehaviour brain,
  [PlayerBot](../../Assets/Scripts/Bots/PlayerBot.cs), on the server only. Clients see just another player.
- On the host a bot is "owned" like the host's own player, so the owner-side simulation (movement, ragdoll, drinking,
  darts, peeing, the law's teleports, the beam) runs for it unchanged. What belongs to the person at this computer —
  input actions, the camera, HUD messages, the jail screen effect, cheats — checks `IsLocalHuman` (owned and not a bot)
  instead of `IsOwner`. Owner-only components that read input implement `IHumanOnly` and are never enabled on a bot.
- [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) takes an `IMovementDriver` (world direction,
  sprint, jump) instead of input; with a driver it never touches the Player action map, which is shared with the human.
  The other components got small owner entry points for the brain: `PlayerInteractor.TryInteract`,
  `PlayerInventory.TryUse/SelectSlot`, `PlayerDarts.ThrowAt/StopPlaying`, `PlayerPee.SetPeeing`.
- Players are told apart by `PlayerNetwork.PlayerId` ([PlayerIds](../../Assets/Scripts/Gameplay/PlayerIds.cs)): the
  client id of a human, `PlayerIds.Bot(n)` (from 2^40) of a bot. `Hit.attacker`, `IIntoxicated.ClientId`,
  `ILawbreaker.ClientId` and the dartboard's thrower carry it; RPCs aimed at one client skip bot ids.
- Bots are not connected clients: they take no place in `Connection.MaxPlayers`, `PlayerPresence` (the life zone)
  ignores them, and `PlayerPersistence` keeps nothing for them.
- The brain walks the server's town NavMesh (built by NpcSpawner) with its own path follower
  ([BotNavigator](../../Assets/Scripts/Bots/BotNavigator.cs)), because the body is a CharacterController, not a NavMeshAgent.

## Consequences

- A bot gets every player system for free, including new ones, as long as they keep input behind `IsLocalHuman` and
  identity behind `PlayerId`. Code that uses `OwnerClientId` to tell players apart is now a bug.
- Bots only exist on a host; a client joining someone else's game plays with that host's bots.
- New bot skills are a job in PlayerBot plus, at most, one owner entry point on the player component.
