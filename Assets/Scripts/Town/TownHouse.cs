using System.Collections.Generic;
using GoldenMile.Town.Walls;
using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// A house of a generated town, built along its outline by <see cref="WallMesher"/>, like a
    /// <see cref="SplineWall"/> but from the plan. The mesh and the door lamps are not saved: they are
    /// built whenever this is enabled, so a house costs its outline in the scene (a whole town of
    /// baked meshes would be hundreds of megabytes) and a town built on a client needs nothing else.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
    public class TownHouse : MonoBehaviour
    {
        const string LampName = "DoorLamp";

        [SerializeField] HousePlan house;
        [SerializeField] WallKit kit;

        Mesh mesh, collision;
        readonly List<GameObject> lamps = new(); // and door leaves, hall lights

        public int VertexCount => mesh != null ? mesh.vertexCount : 0;

        public void Set(HousePlan plan, WallKit wallKit)
        {
            house = plan;
            kit = wallKit;
            if (isActiveAndEnabled) Rebuild();
        }

        void OnEnable() => Rebuild();

        void OnDisable() => Clear();

        void Rebuild()
        {
            Clear();
            if (kit == null || kit.bricks is not { Length: > 0 } || house.outline is not { Length: >= 3 }) return;

            WallPath path = PathOf(house);
            var spec = Spec(house);
            WallGeometry geometry = WallMesher.Build(new[] { path }, spec, house.doors, kit);

            mesh = geometry.mesh;
            collision = geometry.collision;
            mesh.hideFlags = collision.hideFlags = HideFlags.DontSave;
            GetComponent<MeshFilter>().sharedMesh = mesh;
            GetComponent<MeshRenderer>().sharedMaterials = geometry.materials;
            if (collision.vertexCount > 0) GetComponent<MeshCollider>().sharedMesh = collision;

            foreach (Vector3 position in geometry.lamps)
            {
                var go = new GameObject(LampName) { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(transform, false);
                go.transform.localPosition = position;
                var lamp = go.AddComponent<Light>();
                lamp.type = LightType.Point;
                lamp.color = kit.lampColor;
                lamp.range = kit.lampRange;
                lamp.intensity = kit.lampIntensity;
                lamp.shadows = LightShadows.None;
                DistantLights.Register(lamp);
                lamps.Add(go);
            }

            foreach (DoorPlace place in geometry.doors)
            {
                HouseDoor door = HouseDoor.Create(transform, place, kit);
                lamps.Add(door.gameObject);
                if (door.HallLight != null) lamps.Add(door.HallLight);
            }
        }

        static WallSpec Spec(HousePlan house) =>
            new() { floors = house.floors, brick = house.brick, seed = house.seed, blankChance = 0.08f };

        /// <summary>
        /// The house's wall, with only the side along the street open for windows and doors: the
        /// party walls and the back cannot be seen.
        /// </summary>
        public static WallPath PathOf(HousePlan house)
        {
            WallPath path = WallPath.From(house.outline, true);
            var front = new Vector3[Mathf.Clamp(house.frontPoints, 0, house.outline.Length)];
            System.Array.Copy(house.outline, front, front.Length);
            foreach (WallPath.Run run in path.runs)
            {
                run.Sample(run.Length / 2f, out Vector3 middle, out _);
                run.blind = front.Length < 2 || PolyLine.Distance(front, middle) > 0.2f;
            }
            return path;
        }

        /// <summary>Moves the plan's doors to where the house will really have them (the middle of their bays).</summary>
        public static Vector3[] PlaceDoors(HousePlan house) =>
            WallMesher.DoorPlaces(new[] { PathOf(house) }, Spec(house).bayWidth, house.doors).ToArray();

        void Clear()
        {
            if (TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
            if (TryGetComponent(out MeshCollider solid)) solid.sharedMesh = null;
            Release(mesh);
            Release(collision);
            mesh = collision = null;
            foreach (GameObject lamp in lamps) Release(lamp);
            lamps.Clear();
        }

        static void Release(Object thing)
        {
            if (thing == null) return;
            if (Application.isPlaying) Destroy(thing);
            else DestroyImmediate(thing);
        }
    }
}
