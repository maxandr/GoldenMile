using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

namespace GoldenMile.Town.Walls
{
    /// <summary>
    /// A wall drawn by hand: the SplineContainer's splines are its lines (a closed spline makes a house
    /// with a roof, an open one a free-standing wall) and <see cref="WallMesher"/> builds it from them.
    /// The mesh is not saved: it is built again from the splines whenever this is enabled or changed.
    /// Everything that depends on Unity's Splines package stops here; the mesher only sees
    /// <see cref="WallPath"/>, which a generated town can make from its plan without splines.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [RequireComponent(typeof(SplineContainer), typeof(MeshFilter), typeof(MeshRenderer))]
    [RequireComponent(typeof(MeshCollider))]
    public class SplineWall : MonoBehaviour
    {
        const string LampName = "DoorLamp";
        /// <summary>Curves are followed in steps of this many metres (straight lines lose the extra points in WallPath).</summary>
        const float CurveStep = 0.4f;
        const int MaxStepsPerCurve = 128;

        [Serializable]
        public struct Door
        {
            [Min(0)] public int spline;
            [Range(0f, 1f), Tooltip("Where along the spline; the door takes the nearest bay.")]
            public float position;
        }

        [SerializeField] WallKit kit;
        [SerializeField] WallSpec spec = new();
        [SerializeField, Tooltip("Open splines only: the windows are on the other side.")]
        bool flip;
        [SerializeField] List<Door> doors = new();

        Mesh mesh, collision;
        /// <summary>Door leaves and hall lights: unsaved, made again on every build.</summary>
        readonly List<GameObject> doorObjects = new();

        public IList<Door> Doors => doors;
        public WallKit Kit { get => kit; set => kit = value; }
        public WallSpec Spec => spec;

        SplineContainer Container => GetComponent<SplineContainer>();

        void OnEnable()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Spline.Changed += OnSplineChanged;
                SplineContainer.SplineAdded += OnSplineListChanged;
                SplineContainer.SplineRemoved += OnSplineListChanged;
                UnityEditor.Undo.undoRedoPerformed += RequestRebuild;
            }
#endif
            Rebuild(removeExtraLamps: false); // objects cannot be destroyed while this is being activated
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            Spline.Changed -= OnSplineChanged;
            SplineContainer.SplineAdded -= OnSplineListChanged;
            SplineContainer.SplineRemoved -= OnSplineListChanged;
            UnityEditor.Undo.undoRedoPerformed -= RequestRebuild;
#endif
            if (TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
            if (TryGetComponent(out MeshCollider solid)) solid.sharedMesh = null;
            ClearDoors();
            Release(ref mesh);
            Release(ref collision);
        }

#if UNITY_EDITOR
        bool rebuildPending;

        void Reset()
        {
            string[] found = UnityEditor.AssetDatabase.FindAssets("t:" + nameof(WallKit));
            if (found.Length > 0)
                kit = UnityEditor.AssetDatabase.LoadAssetAtPath<WallKit>(UnityEditor.AssetDatabase.GUIDToAssetPath(found[0]));
        }

        void OnValidate() => RequestRebuild();

        void OnSplineChanged(Spline spline, int knot, SplineModification modification)
        {
            foreach (Spline own in Container.Splines)
                if (own == spline) { RequestRebuild(); return; }
        }

        void OnSplineListChanged(SplineContainer container, int index)
        {
            if (container == Container) RequestRebuild();
        }

        /// <summary>Editor: builds on the next editor tick, once however many changes came in.</summary>
        public void RequestRebuild()
        {
            if (rebuildPending) return;
            rebuildPending = true;
            UnityEditor.EditorApplication.update += RebuildPending;
        }

        void RebuildPending()
        {
            UnityEditor.EditorApplication.update -= RebuildPending;
            rebuildPending = false;
            if (this != null && isActiveAndEnabled && !Application.isPlaying) Rebuild(removeExtraLamps: true);
        }
#endif

        void Rebuild(bool removeExtraLamps)
        {
            var paths = new List<WallPath>();
            var doorPoints = new List<Vector3>();
            var splines = Container.Splines;
            foreach (Spline spline in splines)
            {
                if (spline.GetCurveCount() == 0) continue;
                paths.Add(WallPath.From(Polyline(spline), spline.Closed, flip));
            }
            foreach (Door door in doors)
                if (door.spline < splines.Count && splines[door.spline].GetCurveCount() > 0)
                    doorPoints.Add((float3)splines[door.spline].EvaluatePosition(door.position));

            var filter = GetComponent<MeshFilter>();
            var solid = GetComponent<MeshCollider>();
            filter.sharedMesh = null;
            solid.sharedMesh = null;
            Release(ref mesh);
            Release(ref collision);

            var lamps = new List<Vector3>();
            ClearDoors();
            if (kit != null && kit.bricks is { Length: > 0 } && paths.Count > 0)
            {
                WallGeometry geometry = WallMesher.Build(paths, spec, doorPoints, kit);
                mesh = geometry.mesh;
                collision = geometry.collision;
                mesh.hideFlags = collision.hideFlags = HideFlags.DontSave;
                filter.sharedMesh = mesh;
                GetComponent<MeshRenderer>().sharedMaterials = geometry.materials;
                if (collision.vertexCount > 0) solid.sharedMesh = collision;
                lamps = geometry.lamps;
                foreach (DoorPlace place in geometry.doors)
                {
                    HouseDoor door = HouseDoor.Create(transform, place, kit);
                    doorObjects.Add(door.gameObject);
                    if (door.HallLight != null) doorObjects.Add(door.HallLight);
                }
            }
            UpdateLamps(lamps, removeExtraLamps);
        }

        static List<Vector3> Polyline(Spline spline)
        {
            var points = new List<Vector3>();
            int curves = spline.GetCurveCount();
            for (int c = 0; c < curves; c++)
            {
                BezierCurve curve = spline.GetCurve(c);
                int steps = Mathf.Clamp(Mathf.CeilToInt(spline.GetCurveLength(c) / CurveStep), 1, MaxStepsPerCurve);
                for (int s = 0; s < steps; s++) points.Add((float3)CurveUtility.EvaluatePosition(curve, s / (float)steps));
                if (!spline.Closed && c == curves - 1) points.Add((float3)CurveUtility.EvaluatePosition(curve, 1f));
            }
            return points;
        }

        /// <summary>Door lamps are ordinary saved children, so a scene keeps them without rebuilding.</summary>
        void UpdateLamps(List<Vector3> positions, bool removeExtra)
        {
#if UNITY_EDITOR
            if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(gameObject)) return; // the prefab's own lamps are kept
#endif
            var existing = new List<Light>();
            foreach (Transform child in transform)
                if (child.name == LampName && child.TryGetComponent(out Light light)) existing.Add(light);

            for (int i = 0; i < positions.Count; i++)
            {
                Light light;
                if (i < existing.Count) light = existing[i];
                else
                {
                    var go = new GameObject(LampName);
                    go.transform.SetParent(transform, false);
                    light = go.AddComponent<Light>();
                }
                light.type = LightType.Point;
                light.color = kit.lampColor;
                light.range = kit.lampRange;
                light.intensity = kit.lampIntensity;
                light.shadows = LightShadows.None;
                light.transform.localPosition = positions[i];
            }
            if (!removeExtra) return;
            for (int i = positions.Count; i < existing.Count; i++)
                if (Application.isPlaying) Destroy(existing[i].gameObject);
                else DestroyImmediate(existing[i].gameObject);
        }

        void ClearDoors()
        {
            foreach (GameObject go in doorObjects)
                if (go != null)
                {
                    if (Application.isPlaying) Destroy(go);
                    else DestroyImmediate(go);
                }
            doorObjects.Clear();
        }

        static void Release(ref Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Destroy(m);
            else DestroyImmediate(m);
            m = null;
        }
    }
}
