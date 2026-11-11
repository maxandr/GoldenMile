using System.Collections.Generic;
using GoldenMile.Npc;
using GoldenMile.Town;
using GoldenMile.Town.Walls;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// GoldenMile > Town Generator: pick a seed, look at the plan as the M map will show it, and
    /// generate. Generating bakes the plan (<see cref="OrganicTownPlanner"/>) into
    /// Assets/Scenes/GeneratedTown.unity, then walks it: a NavMesh is built as in the game and
    /// every bar must be reachable on foot from the first one.
    /// </summary>
    class TownGeneratorWindow : EditorWindow
    {
        public const string ScenePath = "Assets/Scenes/GeneratedTown.unity";
        const string MeshDir = TownKitBuilder.ArtRoot + "/GeneratedTown";
        const string SeedKey = "GoldenMile.TownGenerator.Seed";

        OrganicTownSettings settings = new();
        int seed;
        TownPlan preview;
        string previewFailure;
        Texture2D map;
        Vector2 scroll;

        [MenuItem("GoldenMile/Town Generator")]
        static void Open() => GetWindow<TownGeneratorWindow>("Town Generator");

        void OnEnable()
        {
            seed = EditorPrefs.GetInt(SeedKey, 1);
            RefreshPreview();
        }

        void OnDisable()
        {
            if (map != null) DestroyImmediate(map);
        }

        void RefreshPreview()
        {
            if (map != null) DestroyImmediate(map);
            preview = OrganicTownPlanner.Plan(settings, seed, out previewFailure);
            map = preview != null ? TownMapTexture.Render(preview, 1.5f) : null;
            EditorPrefs.SetInt(SeedKey, seed);
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.HorizontalScope())
            {
                seed = EditorGUILayout.IntField("Seed", seed);
                if (GUILayout.Button("Random", GUILayout.Width(70))) seed = Random.Range(1, 1000000);
            }
            settings.bars = EditorGUILayout.IntSlider("Bars", settings.bars, 1, 16);
            settings.blocks = EditorGUILayout.IntSlider("Blocks", settings.blocks, 6, 40);
            settings.parks = EditorGUILayout.IntSlider("Parks", settings.parks, 0, 4);
            settings.blockSize = EditorGUILayout.Slider("Block size (m)", settings.blockSize, 60f, 110f);
            settings.warp = EditorGUILayout.Slider("Warp (m)", settings.warp, 0f, 28f);
            settings.curvedStreets = EditorGUILayout.Slider("Curved streets", settings.curvedStreets, 0f, 1f);
            settings.mergedBlocks = EditorGUILayout.Slider("Merged blocks", settings.mergedBlocks, 0f, 0.5f);
            if (EditorGUI.EndChangeCheck()) RefreshPreview();

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(preview == null || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("Generate Town", GUILayout.Height(36)))
                {
                    Generate(settings, seed);
                    GUIUtility.ExitGUI();
                }

            if (preview == null)
            {
                EditorGUILayout.HelpBox($"No town for these settings: {previewFailure}", MessageType.Warning);
            }
            else
            {
                EditorGUILayout.LabelField($"{preview.bounds.size.x:0} x {preview.bounds.size.z:0} m, {preview.streets.Count} streets, {preview.houses.Count} houses");
                float width = position.width - 12f;
                float height = width * preview.bounds.size.z / preview.bounds.size.x;
                GUI.DrawTexture(GUILayoutUtility.GetRect(width, height), map, ScaleMode.ScaleToFit);
            }
            EditorGUILayout.EndScrollView();
        }

        /// <summary>Bakes the town of this seed, saves the scene and checks it can be walked. Returns null if it failed.</summary>
        public static string Generate(OrganicTownSettings settings, int seed)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return null;

            TownKit kit = AssetDatabase.LoadAssetAtPath<TownKit>(TownKitBuilder.KitPath);
            if (kit == null) kit = TownKitBuilder.Build();
            WallKit wallKit = AssetDatabase.LoadAssetAtPath<WallKit>(WallKitBuilder.KitPath);
            if (wallKit == null) wallKit = WallKitBuilder.Build();
            settings.brickVariants = wallKit.bricks.Length;

            TownPlan plan = OrganicTownPlanner.Plan(settings, seed, out string failure);
            if (plan == null)
            {
                Debug.LogError($"[GoldenMile] Town generator, seed {seed}: {failure}");
                return null;
            }

            // Busy like the big town, for its size.
            float share = plan.houses.Count / 300f;
            GameObject root = TownSceneBuilder.Bake(plan, kit, wallKit, new TownSceneBuilder.BakeOptions
            {
                scenePath = ScenePath,
                meshDir = MeshDir,
                npcs = Mathf.CeilToInt(TownSceneBuilder.NpcCount * share),
                squads = Mathf.CeilToInt(TownSceneBuilder.PatrolSquads * share),
                police = Mathf.CeilToInt(TownSceneBuilder.PoliceOfficers * share),
                cars = Mathf.CeilToInt(TownSceneBuilder.CarCount * share),
                hooliganGangs = Mathf.Max(1, Mathf.CeilToInt(TownSceneBuilder.HooliganGangs * share)),
            });
            TownSceneBuilder.AddToBuildSettings(ScenePath, first: false);
            return WalkBars(root.transform, plan);
        }

        /// <summary>From inside the first bar to inside every other one and to the hospital's and prison's doors, on the game's NavMesh.</summary>
        static string WalkBars(Transform town, TownPlan plan)
        {
            NavMeshData data = TownNavMesh.Build(town, plan, 0.3f, 1.7f, 0.35f, 40f);
            if (data == null) return "NavMesh build failed";
            NavMeshDataInstance instance = NavMesh.AddNavMeshData(data);
            var problems = new List<string>();
            int reached = 0, total = 0;
            var path = new NavMeshPath();
            Vector3? start = null;
            foreach (Lot lot in plan.lots)
            {
                // A bar's room; the civic buildings are shells, so the sidewalk in front of their doors.
                Vector3 goal = lot.kind == LotKind.Bar ? lot.position - lot.Facing * 4f : lot.position + lot.Facing * 1.5f;
                if (!NavMesh.SamplePosition(goal + Vector3.up * 0.3f, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                {
                    problems.Add($"{lot.kind} at {lot.position}: no NavMesh there");
                    total++;
                    continue;
                }
                total++;
                if (start == null) { start = hit.position; reached++; continue; }
                if (NavMesh.CalculatePath(start.Value, hit.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete) reached++;
                else problems.Add($"{lot.kind} at {lot.position}: cannot be walked to ({path.status})");
            }
            NavMesh.RemoveNavMeshData(instance);
            DestroyImmediate(data);

            string result = $"Town {plan.seed}: {reached} of {total} bars and civic buildings reached on foot.";
            if (problems.Count > 0) Debug.LogError($"[GoldenMile] {result}\n{string.Join("\n", problems)}");
            else Debug.Log($"[GoldenMile] {result}");
            return result + (problems.Count > 0 ? "\n" + string.Join("\n", problems) : "");
        }
    }
}
