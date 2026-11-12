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
            settings.islandBar = EditorGUILayout.Toggle("Island bar", settings.islandBar);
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
        public static string Generate(OrganicTownSettings settings, int seed) =>
            Generate(settings, seed, ScenePath, MeshDir, out _);

        /// <summary>Folder of the fixed town scenes the game is played in (<see cref="BakeTownScenes"/>).</summary>
        public const string TownScenesDir = "Assets/Scenes/Towns";

        /// <summary>Seeds of the fixed town scenes: each one checked clean (everything reachable, island course intact).</summary>
        public static readonly int[] TownSceneSeeds = { 1, 2, 3, 4, 5 };

        public static string TownScenePath(int seed) => $"{TownScenesDir}/Town_{seed}.unity";

        /// <summary>Bakes every seed of <see cref="TownSceneSeeds"/> into its own scene under <see cref="TownScenesDir"/>.</summary>
        [MenuItem("GoldenMile/Bake Town Scenes")]
        public static void BakeTownScenes()
        {
            System.IO.Directory.CreateDirectory(TownScenesDir);
            foreach (int seed in TownSceneSeeds)
            {
                Generate(new OrganicTownSettings(), seed, TownScenePath(seed), $"{TownKitBuilder.ArtRoot}/Towns/Town_{seed}", out int problems);
                if (problems > 0) Debug.LogError($"[GoldenMile] Town scene {seed} has {problems} problems.");
            }
        }

        /// <summary>Bakes the town of this seed into <paramref name="scenePath"/> and checks it can be walked; <paramref name="problems"/> counts what failed.</summary>
        public static string Generate(OrganicTownSettings settings, int seed, string scenePath, string meshDir, out int problems)
        {
            problems = -1;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return null;

            TownKit kit = AssetDatabase.LoadAssetAtPath<TownKit>(TownKitBuilder.KitPath);
            if (kit == null || kit.water == null) kit = TownKitBuilder.Build();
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
                scenePath = scenePath,
                meshDir = meshDir,
                npcs = Mathf.CeilToInt(TownSceneBuilder.NpcCount * share),
                squads = Mathf.CeilToInt(TownSceneBuilder.PatrolSquads * share),
                police = Mathf.CeilToInt(TownSceneBuilder.PoliceOfficers * share),
                cars = Mathf.CeilToInt(TownSceneBuilder.CarCount * share),
                hooliganGangs = Mathf.Max(1, Mathf.CeilToInt(TownSceneBuilder.HooliganGangs * share)),
            });
            TownSceneBuilder.AddToBuildSettings(scenePath, first: false);
            return WalkBars(root.transform, plan, out problems);
        }

        /// <summary>
        /// From inside the first bar to inside every other one and to the hospital's and prison's doors, on the game's NavMesh;
        /// and, on the sidewalks only (as the townsfolk walk), between the street spots in front of all of them.
        /// </summary>
        static string WalkBars(Transform town, TownPlan plan, out int problemCount)
        {
            problemCount = 1;
            NavMeshData data = TownNavMesh.Build(town, plan, 0.3f, 1.7f, 0.35f, 40f);
            if (data == null) return "NavMesh build failed";
            NavMeshDataInstance instance = NavMesh.AddNavMeshData(data);
            var problems = new List<string>();
            int reached = 0, total = 0;
            var anywhere = new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };
            NavMeshQueryFilter sidewalk = Pedestrians.Filter();
            var path = new NavMeshPath();
            Vector3? start = null, sidewalkStart = null;
            for (int i = 0; i < plan.lots.Count; i++)
            {
                if (plan.HasIsland && i == plan.island.bar) continue; // checked below, from the gate
                Lot lot = plan.lots[i];
                // A bar's room; the civic buildings are shells, so the sidewalk in front of their doors.
                Vector3 goal = lot.kind == LotKind.Bar ? lot.position - lot.Facing * 4f : lot.position + lot.Facing * 1.5f;
                if (!NavMesh.SamplePosition(goal + Vector3.up * 0.3f, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                {
                    problems.Add($"{lot.kind} at {lot.position}: no NavMesh there");
                    total++;
                    continue;
                }
                total++;

                // The townsfolk keep to the sidewalks and zebras: the street spot in front of the door, as TownEntrances finds it.
                if (!NavMesh.SamplePosition(lot.position + lot.Facing * TownEntrances.StreetDistance, out NavMeshHit street, 2.5f, sidewalk))
                    problems.Add($"{lot.kind} at {lot.position}: no sidewalk in front of it");
                else if (sidewalkStart == null) sidewalkStart = street.position;
                else if (!TownNavMesh.CanWalk(sidewalkStart.Value, street.position, sidewalk, path))
                    problems.Add($"{lot.kind} at {lot.position}: its sidewalk cannot be walked to on the sidewalks ({path.status}, the way ends at {End(path)})");

                if (start == null) { start = hit.position; reached++; continue; }
                if (TownNavMesh.CanWalk(start.Value, hit.position, anywhere, path)) reached++;
                else problems.Add($"{lot.kind} at {lot.position}: cannot be walked to ({path.status}, the way ends at {End(path)})");
            }
            string islandNote = "";
            if (plan.HasIsland)
            {
                IslandPlan island = plan.island;
                bool gateReached = false;
                if (start == null) problems.Add("Island: no start point to walk from");
                else if (!NavMesh.SamplePosition(island.gate + Vector3.up * 0.3f, out NavMeshHit gateHit, 3f, NavMesh.AllAreas))
                    problems.Add($"Island: no NavMesh near the gate {island.gate}");
                else if (TownNavMesh.CanWalk(start.Value, gateHit.position, anywhere, path))
                    gateReached = true;
                else problems.Add($"Island: the gate cannot be walked to ({path.status}, the way ends at {End(path)})");

                foreach (string issue in IslandCourse.Validate(island)) problems.Add($"Island course: {issue}");

                // Every piece must have a collider under its top.
                Physics.SyncTransforms();
                for (int p = 0; p < island.pieces.Count; p++)
                {
                    CoursePiece piece = island.pieces[p];
                    float planned = piece.center.y;
                    var origin = new Vector3(piece.center.x, planned + 0.5f, piece.center.z);
                    if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore))
                        problems.Add($"Island piece {p} ({piece.kind}) at {piece.center}: nothing to stand on");
                    else if (Mathf.Abs(hit.point.y - planned) > 0.05f)
                        problems.Add($"Island piece {p} ({piece.kind}) at {piece.center}: top at {hit.point.y:0.00}, planned {planned:0.00}");
                }
                int checkpoints = island.checkpoints?.Length ?? 0;
                if (checkpoints != 2) problems.Add($"Island: {checkpoints} checkpoints, expected 2");
                islandNote = $" Island: {island.pieces.Count} pieces, {checkpoints} checkpoints, gate {(gateReached ? "reached" : "NOT reached")}.";
            }
            NavMesh.RemoveNavMeshData(instance);
            DestroyImmediate(data);

            problemCount = problems.Count;
            string result = $"Town {plan.seed}: {reached} of {total} street bars and civic buildings reached on foot.{islandNote}";
            if (problems.Count > 0) Debug.LogError($"[GoldenMile] {result}\n{string.Join("\n", problems)}");
            else Debug.Log($"[GoldenMile] {result}");
            return result + (problems.Count > 0 ? "\n" + string.Join("\n", problems) : "");
        }

        static string End(NavMeshPath path) => path.corners.Length > 0 ? path.corners[path.corners.Length - 1].ToString() : "nowhere";
    }
}
