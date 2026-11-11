# 0001. Owner-authoritative player movement and animation

## Context
The player character (CharacterController + ThirdPersonPlayer + Mariner Animator) has to be
networked for up to 4 players over Relay, client-server topology. Players walk, run and jump;
there is no combat or other interaction between players yet.

## Decision
- The owning client simulates its own character. `NetworkTransform` and `NetworkAnimator`
  use `AuthorityMode = Owner`; position (XYZ) and yaw are synced, scale and pitch/roll are not.
- The server decides who joins and where: [PlayerSpawner](../../Assets/Scripts/Networking/PlayerSpawner.cs) does connection approval
  (player limit, spawn slot and rotation).
- [ThirdPersonPlayer](../../Assets/Scripts/Player/ThirdPersonPlayer.cs) stays network-agnostic; [PlayerNetwork](../../Assets/Scripts/Player/PlayerNetwork.cs) enables it only on the owner.
- The Animator uses no triggers (replaced `Jump` with `VerticalSpeed`), because NetworkAnimator
  does not replicate `Animator.SetTrigger` and state must also reach late joiners.

## Consequences
- Controls respond instantly, including on clients with high Relay latency.
- A modified client can move its character anywhere (speed hacks, teleports). Acceptable for a
  co-op game among friends; anything that affects other players (damage, items, score) must
  still go through the server.
- Remote characters are interpolated, so they lag a little behind their owners.

## Rejected
- Server-authoritative movement with client prediction: much more code (input buffering,
  reconciliation) for no gain in a friends-only co-op game.
- Reusing the casual sample's `PlayerMovementController`: it is a different controller (no
  camera-relative movement, sprint, jump or animation) and lives in a package we do not edit.
