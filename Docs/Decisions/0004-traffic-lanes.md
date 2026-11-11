# 0004. Cars drive on a lane network computed from the town plan

Supersedes [0003](0003-free-roaming-traffic.md).

## Context
With NavMesh paths the cars left the right-hand lane about 12% of the time on the streets: a
shortest path runs diagonally along a street and cuts the corners at junctions, and the lane was
only an offset guessed from rays to the mesh edges. There was no right of way, so cars met at
junctions, saw each other in their box casts, stopped and backed up, which is where the jams came
from. 0003 rejected splines because they were authored by hand and missed the cross streets; a
network computed from the plan has neither problem.

## Decision
[TrafficNetwork](../../Assets/Scripts/Vehicles/TrafficNetwork.cs) computes the lanes from
[TownPlan](../../Assets/Scripts/Town/TownPlan.cs) (plain data, no scene objects, nothing to bake):
one lane each way on every street, 2 m right of the centre line (the middle of its half of the
road), from stop line to stop line (7.6 m from the junction's centre, before the zebra). Connectors
join them: straight or a quadratic curve for every way through a junction except a U-turn, and a
turnaround at every dead end (the lane ends 12 m before it).

`TrafficZone` (one per junction or dead end) gives right of way: first come, first served, and two
connectors may run together only if their centre lines stay at least 2.6 m apart, computed from the
geometry, so nothing is listed by hand. A car asks when it is first on its lane near the stop line,
and also needs room on its way out, otherwise it stays behind the line and does not hold up the
queue. It holds the zone until it has cleared the connector.

[CarDriver](../../Assets/Scripts/Vehicles/CarDriver.cs) keeps the pure pursuit and the bicycle model, about the
rear axle, and takes each
connector's speed from its tightest radius. It sees other cars through the lanes they are on, not
through physics, and people through short box casts along its route. It also has:
- A three-point turn on full lock at a dead end. A car cannot U-turn in one go on an 8 m road. The
  next car waits 8 m earlier, because the turning car comes out across its lane.
- Passing: someone standing in the lane for 3 s (a person, or a car held up by one) is passed on the
  left if the other lane is free for 40 m and it is not the end of the lane. The car backs up first
  if it is too close to steer round them; the last in a queue goes first and makes room.

[TrafficSpawner](../../Assets/Scripts/Vehicles/TrafficSpawner.cs) builds the network on server start and places the
cars on it. Clients only see
`NetworkTransform` (Server mode), as before.

## Consequences
On the streets the cars keep to their lane all the time, and turn-taking at the junctions costs
seconds. Measured over 180 s with 28 cars: 100% in the right-hand lane on the streets, nobody on the
wrong side, no overlaps, nothing on the sidewalks, average 5.2 m/s, longest stop 16 s.
- Cars go only where there are streets; they no longer wander onto open ground.
- A car does not pass inside a junction: someone standing in the middle of one stops those whose
  path they are on, and the cars waiting for them, until they move.
- Pedestrians do not give way to cars, so a car can wait some seconds at a busy zebra.
- The network needs a street grid with right angles at the junctions; another kind of generated town
  would need its connectors checked.

## Rejected
- Keeping the NavMesh and correcting the lane: the path still cuts across junctions and gives no
  way to reason about who goes first.
- Traffic lights: more to model and draw than a town this size needs for now.
- A U-turn in one go: the car's turning circle does not fit between the curbs.
