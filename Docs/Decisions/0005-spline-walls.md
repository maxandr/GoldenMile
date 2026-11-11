# 0005. House walls are built along a line from swept parts and bay sections

## Context
Houses should be made by a line: along it the wall builds itself, with windows and doors. The
outlines are not only rectangles: triangular houses are wanted too, so corners have any angle.
The first step is a tool to draw walls by hand; later the town generator (ADR 0009) will make the
outlines from its seed. `Town.unity` is generated and must not be edited by hand, so walls drawn
in it would be lost on its next rebuild.

## Decision
Three layers, each ignorant of the one above it:
- **[WallPath](../../Assets/Scripts/Town/Walls/WallPath.cs)**: plain data. A flat polyline cut at its sharp corners into runs, with mitres and
  normals. The outside is always on the right of travel; a closed path is turned anticlockwise.
- **[WallMesher](../../Assets/Scripts/Town/Walls/WallMesher.cs)**: [WallPath](../../Assets/Scripts/Town/Walls/WallPath.cs) + `WallSpec` + door points + [WallKit](../../Assets/Scripts/Town/Walls/WallKit.cs) → mesh, collision mesh and lamp
  positions. No editor API, no `UnityEngine.Random`, no Splines package, so a generated town can
  call it on every client with paths made from its plan.
- **[SplineWall](../../Assets/Scripts/Town/Walls/SplineWall.cs)**: the hand tool. Turns the splines of a `SplineContainer` into paths and shows the
  result, rebuilding when they change. Only this class and its editor use `com.unity.splines`.

**Geometry.** The brick body, plinth, belt course, cornice and coping are swept along the path by
code, because only a sweep with mitres joins two walls at any angle. Windows and doors are kit
meshes ([Art/Blender/make_wall_kit.py](../../Art/Blender/make_wall_kit.py), pieces shared with
[restyle_buildings.py](../../Art/Blender/restyle_buildings.py)), standing on the
wall's face as on the town's houses (no holes). Each run is shared out evenly into bays of at least
`WallSpec.bayWidth`, without scaling the sections; on a curve their vertices bend along the path, and
a bay on a tight bend stays plain brick (the sections' flat panels follow the chord, so the wall would come through
them). A
stone pillar stands on every corner and open end. A closed path gets a flat roof (ear clipping).

**Saving.** The mesh is not saved: it is rebuilt when the component is enabled, so a wall costs its
splines in the scene and always uses the current kit and materials.

## Consequences
- The town's houses do not use this yet. Connecting it means the planner producing paths per plot;
  repeated meshes then need sharing (a mesh per house is about 50k vertices, too many to bake 270
  different ones, and the current houses have shop fronts, fire escapes and roof furniture that
  the kit does not have yet).
- A door is the bay nearest its point, so doors do not need a position to be exact, and two doors
  in one bay are one door. Doors are decoration, as on the other houses.
- `com.unity.splines` is a new dependency.
- Walls are flat: a spline's heights are ignored (the first point's height is used).

## Rejected
- Stretching a whole module per wall segment: distorts windows, and leaves gaps at corners that are not right angles.
- Prefab per bay: thousands of GameObjects for a town.
- Blender curves or geometry nodes: not available at runtime, so they could not serve generated towns.
