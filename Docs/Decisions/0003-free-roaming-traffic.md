# 0003. Cars roam the town using a dedicated NavMesh

Superseded by [0004](0004-traffic-lanes.md).

## Context
Cars used to follow avenue splines forever and could never enter cross streets, courtyards
or open ground. The town is generated, so manually authored driving paths do not scale.

## Decision
TrafficSpawner builds TrafficNavigation from TownLayout's colliders on server start: a separate
runtime agent type, radius = half the widest car + 0.35 m, climb 0.08 m (below the 0.13-0.15 m
curb step), 0.1 m voxels, and a not-walkable modifier box over everything above 0.09 m. Only the
road (0.02 m) and the open ground (0 m) are on it; the sidewalks, where players spawn and walk,
are not (their corners at the crossings would otherwise join the road). Pedestrians keep their
own agent type and NavMesh; all pedestrian sampling and path queries filter by their agent type
so the two meshes cannot be confused.

Cars pick complete paths to sampled destinations using a seeded System.Random. CarDriver does
not use a NavMeshAgent (it moves sideways and turns on the spot): it only takes the path, moves
its inner corners out of the turn (they lie on the mesh edge), and steers itself with pure
pursuit of a point ahead, placed in the right half of the road measured from the mesh edges
(right-hand traffic, so oncoming cars pass), and a bicycle model about the rear axle with a
35° steering limit. The car's middle stays on the mesh (a little over is allowed; further, it
turns along the edge). It slows for turns, brakes only for people, NPCs and cars (box cast);
walls and curbs are left to the mesh, otherwise a car facing a wall stops and can never turn.
A path that turns round behind the car gives a three-point turn. The next destination is picked
before arriving, preferably one that carries straight on. Stuck for 5-8 s, a car backs up and
picks another destination. Spawn spots are on the mesh, connected to a crossing and spaced a
car length apart. TrafficSpawner's carCount controls the population.

Spline code, route data and generated route objects have been removed.
NetworkTransform remains server-authoritative; clients and late joiners receive movement as before.
The navigation mesh and agent settings belong to the server session and are removed on shutdown.

## Consequences
No manual scene edits or rebake are needed. Cars keep to the roads and the right half of them,
but do not obey right of way at crossings. Kinematic arcade steering, not tyre physics.
Collider accuracy determines where cars can drive. Runtime geometry changes require a new bake
(~0.5 s for the current town).

## Rejected
- More splines: still restricts travel to manually defined paths.
- Pedestrian NavMesh: too little clearance for cars and allows doors and steep steps.
- NavMeshAgent movement: slides sideways, turns on the spot, avoidance pushes cars about.
- Full wheel physics and a vehicle lattice planner: unnecessary scope for ambient roaming.
