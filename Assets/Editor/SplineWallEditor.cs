using GoldenMile.Town.Walls;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Inspector and scene handles of <see cref="SplineWall"/>: the knots are edited with Unity's spline
    /// tools, the doors here: a yellow ball per door, dragged along the spline.
    /// </summary>
    [CustomEditor(typeof(SplineWall))]
    sealed class SplineWallEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var wall = (SplineWall)target;
            EditorGUILayout.HelpBox(
                "Knots: select the Spline tool context in the Scene view's toolbar (Draw Splines adds knots; Linear knots make sharp corners). " +
                "A closed spline makes a house with a roof, an open one a wall. Doors: drag the yellow balls.",
                MessageType.None);
            DrawDefaultInspector();

            if (GUILayout.Button("Add door"))
            {
                Undo.RecordObject(wall, "Add door");
                wall.Doors.Add(new SplineWall.Door { position = 0.5f });
                Changed(wall);
            }
            if (wall.Kit == null) EditorGUILayout.HelpBox("No wall kit: run GoldenMile > Build Wall Kit and assign it.", MessageType.Warning);
        }

        void OnSceneGUI()
        {
            var wall = (SplineWall)target;
            var container = wall.GetComponent<SplineContainer>();
            Transform t = wall.transform;
            Handles.color = Color.yellow;
            for (int i = 0; i < wall.Doors.Count; i++)
            {
                SplineWall.Door door = wall.Doors[i];
                if (door.spline >= container.Splines.Count) continue;
                Spline spline = container.Splines[door.spline];
                if (spline.GetCurveCount() == 0) continue;

                Vector3 world = t.TransformPoint((float3)spline.EvaluatePosition(door.position));
                EditorGUI.BeginChangeCheck();
                Handles.FreeMoveHandle(world, HandleUtility.GetHandleSize(world) * 0.15f, Vector3.zero, Handles.SphereHandleCap);
                if (!EditorGUI.EndChangeCheck()) continue;

                Ray ray = HandleUtility.GUIPointToWorldRay(Event.current.mousePosition);
                var local = new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformDirection(ray.direction));
                SplineUtility.GetNearestPoint(spline, local, out float3 _, out float position);
                Undo.RecordObject(wall, "Move door");
                door.position = position;
                wall.Doors[i] = door;
                Changed(wall);
            }
        }

        static void Changed(SplineWall wall)
        {
            EditorUtility.SetDirty(wall);
            wall.RequestRebuild();
        }

        [MenuItem("GoldenMile/Create Spline Wall")]
        static void Create()
        {
            var go = NewWall("SplineWall", Vector3.zero, new float3[] { new(-10f, 0f, -7f), new(10f, 0f, -7f), new(0f, 0f, 10f) }, TangentMode.Linear, true, 1);
            if (SceneView.lastActiveSceneView != null)
            {
                Vector3 pivot = SceneView.lastActiveSceneView.pivot;
                go.transform.position = new Vector3(pivot.x, 0f, pivot.z);
            }
            Undo.RegisterCreatedObjectUndo(go, "Create Spline Wall");
            Selection.activeGameObject = go;
        }

        /// <summary>A scene to draw walls in: what is drawn in Town.unity would go with its next rebuild.</summary>
        [MenuItem("GoldenMile/Build Wall Sandbox")]
        static void BuildSandbox()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = Vector3.one * 20f;
            var asphalt = AssetDatabase.LoadAssetAtPath<Material>(TownKitBuilder.ArtRoot + "/Materials/M_Asphalt.mat");
            if (asphalt != null) ground.GetComponent<MeshRenderer>().sharedMaterial = asphalt;

            NewWall("TriangleHouse", new Vector3(-22f, 0f, 0f), new float3[] { new(-11f, 0f, -8f), new(11f, 0f, -8f), new(-3f, 0f, 10f) }, TangentMode.Linear, true, 1, 4, 0.15f);
            NewWall("RoundedHouse", new Vector3(16f, 0f, 2f), new float3[] { new(-8f, 0f, -8f), new(8f, 0f, -8f), new(9f, 0f, 7f), new(-7f, 0f, 9f) }, TangentMode.AutoSmooth, true, 2, 3, 0.75f);
            NewWall("CurvedWall", new Vector3(-5f, 0f, -24f), new float3[] { new(-20f, 0f, 0f), new(-7f, 0f, 5f), new(7f, 0f, -4f), new(20f, 0f, 0f) }, TangentMode.AutoSmooth, false, 3, 2, 0.5f);

            AddPlayer(new Vector3(-5f, 0f, -12f));

            EditorSceneManager.SaveScene(scene, "Assets/Scenes/WallSandbox.unity");
        }

        /// <summary>Lets a player run about the open scene: press Play, then Solo. They start where the Scene view looks.</summary>
        [MenuItem("GoldenMile/Add Player To Scene")]
        static void AddPlayerToScene()
        {
            Vector3 pivot = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            AddPlayer(new Vector3(pivot.x, 0f, pivot.z));
        }

        static void AddPlayer(Vector3 start)
        {
            if (Object.FindFirstObjectByType<NetworkManager>() != null)
            {
                Debug.LogWarning("[GoldenMile] This scene already has a NetworkManager, so it has its player set up.");
                return;
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
            if (prefab == null)
            {
                Debug.LogError("[GoldenMile] No Assets/Prefabs/Player.prefab: run GoldenMile > Build Player Prefab.");
                return;
            }

            // The rig brings its own camera, and a scene has one main camera.
            Vector3 view = new(start.x, start.y + 4f, start.z - 6f);
            if (Camera.main != null) Object.DestroyImmediate(Camera.main.gameObject);

            var spawn = new GameObject("SpawnPoint").transform;
            spawn.position = start;
            TownSceneBuilder.AddPlayerRig(prefab, spawn, null, out Camera camera);
            camera.farClipPlane = 400f;
            camera.transform.position = view;
            camera.transform.LookAt(start + Vector3.up * 1.6f);
            EditorSceneManager.MarkSceneDirty(spawn.gameObject.scene);
        }

        static GameObject NewWall(string name, Vector3 position, float3[] knots, TangentMode tangents, bool closed, int brick, int floors = 4, float door = 0.1f)
        {
            var go = new GameObject(name);
            go.transform.position = position;
            go.SetActive(false); // the wall is built when it is enabled, with the spline and the settings in place
            go.AddComponent<SplineContainer>().Spline = new Spline(knots, tangents, closed);
            var wall = go.AddComponent<SplineWall>();
            wall.Kit = AssetDatabase.LoadAssetAtPath<WallKit>(WallKitBuilder.KitPath);
            wall.Spec.floors = floors;
            wall.Spec.brick = brick;
            wall.Spec.seed = brick;
            wall.Doors.Add(new SplineWall.Door { position = door });
            go.SetActive(true);
            return go;
        }
    }
}
