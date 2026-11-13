using System.Collections.Generic;
using System.IO;
using GoldenMile.Drinks;
using GoldenMile.Networking;
using GoldenMile.Npc;
using GoldenMile.Player;
using GoldenMile.Town;
using GoldenMile.UI;
using GoldenMile.Vehicles;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds Assets/Scenes/Town.unity: plans the town (<see cref="TownPlanner"/>, fixed
    /// <see cref="Seed"/> and <see cref="Settings"/>), assembles it from the town kit
    /// (<see cref="TownKitBuilder"/>, modules from Town.fbx) with <see cref="TownAssembler"/>, and adds
    /// a bartender and a playable dartboard to every bar, night atmosphere, post-processing, the camera and the NetworkManager
    /// that spawns the networked players, the townsfolk and the traffic.
    /// Runs once automatically if the scene is missing; rerun via GoldenMile > Build Town Scene.
    /// The generated meshes (streets, ground, walls) are saved to Assets/Art/Town/Generated/.
    /// </summary>
    [InitializeOnLoad]
    static class TownSceneBuilder
    {
        const string ScenePath = "Assets/Scenes/Town.unity";
        const string GeneratedDir = TownKitBuilder.ArtRoot + "/Generated";
        const string ActionsPath = "Assets/InputSystem_Actions.inputactions";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";
        const string BarIconPath = "Assets/Art/UI/Icons/Bar_Icon.png";
        const string HospitalIconPath = "Assets/Art/UI/Icons/Hospital_Icon.png";
        const string PrisonIconPath = "Assets/Art/UI/Icons/Jail_Icon.png";

        /// <summary>The town's seed. Fixed for now; a runtime generator will pick a new one per game (Docs/Decisions/0009-modular-town.md).</summary>
        public const int Seed = 1;
        /// <summary>Wandering townsfolk and cars the host spawns over the whole town.</summary>
        public const int NpcCount = 120;
        /// <summary>Anti-alcohol patrol squads (GrandmaPatrol) and grannies in each.</summary>
        public const int PatrolSquads = 6, PatrolSquadSize = 4;
        /// <summary>Police officers (PolicePatrol), each walking a beat alone.</summary>
        public const int PoliceOfficers = 6;
        /// <summary>Most hooligan gangs (HooliganDirector) out at once.</summary>
        public const int HooliganGangs = 3;
        public const int CarCount = 28;
        public static TownPlanSettings Settings => new() { avenues = 6, segments = 4, lotsPerRow = 5, bars = 16 };

        /// <summary>
        /// Puts the game events on a scene's NetworkManager object: the <see cref="GoldenMile.Events.GameEventDirector"/>,
        /// <see cref="PatrolEvent"/> (anti-alcohol squads) and <see cref="PoliceEvent"/> (lone officers) with their prefabs.
        /// <paramref name="squads"/> and <paramref name="police"/> are the old whole-town counts, only used to size the
        /// limits on a new component. The flying saucer (UfoDirector) is added by <see cref="UfoPrefabBuilder.AddDirector"/>.
        /// True if anything changed.
        /// </summary>
        public static bool AddGameEvents(GameObject netGo, GameObject[] policePrefabs, GameObject patrolPrefab, int squads = PatrolSquads, int police = PoliceOfficers)
        {
            bool changed = false;
            if (!netGo.TryGetComponent(out GoldenMile.Events.GameEventDirector _))
            {
                netGo.AddComponent<GoldenMile.Events.GameEventDirector>();
                changed = true;
            }

            bool added = !netGo.TryGetComponent(out PatrolEvent patrol);
            if (added) patrol = netGo.AddComponent<PatrolEvent>();
            var so = new SerializedObject(patrol);
            so.FindProperty("patrolPrefab").objectReferenceValue = patrolPrefab;
            if (added)
            {
                so.FindProperty("squadSize").intValue = PatrolSquadSize;
                so.FindProperty("maxSquads").intValue = squads <= 0 ? 0 : Mathf.Clamp(squads / 3, 1, 3);
            }
            changed |= so.ApplyModifiedPropertiesWithoutUndo() | added;

            added = !netGo.TryGetComponent(out PoliceEvent officers);
            if (added) officers = netGo.AddComponent<PoliceEvent>();
            so = new SerializedObject(officers);
            var roster = so.FindProperty("policePrefabs");
            roster.arraySize = policePrefabs.Length;
            for (int i = 0; i < policePrefabs.Length; i++)
                roster.GetArrayElementAtIndex(i).objectReferenceValue = policePrefabs[i];
            if (added) so.FindProperty("maxOfficers").intValue = police <= 0 ? 0 : Mathf.Clamp(police / 2, 1, 4);
            changed |= so.ApplyModifiedPropertiesWithoutUndo() | added;
            return changed;
        }

        /// <summary>Refreshes NPC rosters through the builder without regenerating town geometry.</summary>
        [MenuItem("GoldenMile/Refresh Town NPC Rosters")]
        public static void RefreshNpcRosters()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogWarning("Save scene changes before refreshing town NPC rosters.");
                    return;
                }

            GameObject[] prefabs = NpcPrefabBuilder.Build();
            GameObject[] policePrefabs = PoliceBuilder.Build();
            GameObject[] hooliganPrefabs = HooliganBuilder.Build();
            GameObject patrolPrefab = GrandmaPatrolBuilder.Build();
            var active =UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(path);
                bool opened = !scene.isLoaded;
                if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    bool changed = false;
                    foreach (var root in scene.GetRootGameObjects())
                    foreach (var director in root.GetComponentsInChildren<TownsfolkDirector>(true))
                    {
                        var so = new SerializedObject(director);
                        var roster = so.FindProperty("prefabs");
                        roster.arraySize = prefabs.Length;
                        for (int i = 0; i < prefabs.Length; i++)
                            roster.GetArrayElementAtIndex(i).objectReferenceValue = prefabs[i];
                        // Errand mix: bars are visited more often than in the first scenes.
                        so.FindProperty("strollWeight").floatValue = 45f;
                        so.FindProperty("barWeight").floatValue = 50f;
                        so.FindProperty("civicWeight").floatValue = 5f;
                        changed |= so.ApplyModifiedPropertiesWithoutUndo();
                        // The hooligan gangs live on the same NetworkManager.
                        changed |= HooliganBuilder.AddDirector(director.gameObject, hooliganPrefabs);
                    }
                    foreach (var root in scene.GetRootGameObjects())
                    foreach (var spawner in root.GetComponentsInChildren<NpcSpawner>(true))
                    {
                        // Police and patrol squads are game events now (added to scenes built before them).
                        changed |= AddGameEvents(spawner.gameObject, policePrefabs, patrolPrefab);
                    }
                    if (changed) EditorSceneManager.SaveScene(scene);
                }
                finally
                {
                    if (opened) EditorSceneManager.CloseScene(scene, true);
                }
            }
            if (active.IsValid() && active.isLoaded)
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(active);
            Debug.Log($"[GoldenMile] Town NPC rosters refreshed: {prefabs.Length} characters.");
        }

        static TownSceneBuilder()
        {
            EditorApplication.delayCall += () =>
            {
                // Multiplayer Play Mode clones live under Library/VP and must not write assets.
                if (Application.dataPath.Replace('\\', '/').Contains("/Library/VP/")) return;
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (File.Exists(ScenePath) || !File.Exists(TownKitBuilder.ModelPath)) return;
                Build();
            };
        }

        [MenuItem("GoldenMile/Build Town Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            TownKit kit = TownKitBuilder.Build();
            TownPlanSettings settings = Settings;
            settings.houseVariants = kit.houses.Length;
            settings.endBlockVariants = kit.endBlocks.Length;
            TownPlan plan = TownPlanner.Plan(settings, Seed);

            Bake(plan, kit, null, new BakeOptions
            {
                scenePath = ScenePath, meshDir = GeneratedDir, npcs = NpcCount, squads = PatrolSquads, police = PoliceOfficers, cars = CarCount, hooliganGangs = HooliganGangs,
            });
            ReloadPrefabs();
            AddToBuildSettings(ScenePath, first: true);
        }

        /// <summary>Where a town scene goes and how busy it is.</summary>
        public struct BakeOptions
        {
            public string scenePath, meshDir;
            public int npcs, squads, police, cars, hooliganGangs;
        }

        /// <summary>A plan as a saved scene with everything in it: the town, the people in the bars, the camera and the NetworkManager.</summary>
        public static GameObject Bake(TownPlan plan, TownKit kit, GoldenMile.Town.Walls.WallKit wallKit, BakeOptions options)
        {
            string ScenePath = options.scenePath;
            int Seed = plan.seed;

            // A new scene unloads assets nothing references any more: load the kits again after it.
            string kitPath = AssetDatabase.GetAssetPath(kit), wallKitPath = wallKit != null ? AssetDatabase.GetAssetPath(wallKit) : null;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (kit == null && !string.IsNullOrEmpty(kitPath)) kit = AssetDatabase.LoadAssetAtPath<TownKit>(kitPath);
            if (wallKitPath != null) wallKit = AssetDatabase.LoadAssetAtPath<GoldenMile.Town.Walls.WallKit>(wallKitPath);
            var town = TownAssembler.Build(plan, kit, null, (prefab, parent) => (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent), wallKit);
            foreach (var t in town.root.GetComponentsInChildren<Transform>(true))
                // A line house has its mesh only at runtime: nothing for static batching.
                t.gameObject.isStatic = t.GetComponentInParent<TownHouse>(true) == null;
            SaveMeshes(town.meshes, options.meshDir);
            // The plan stays in the scene for the map (and anything else that needs the layout at runtime).
            town.root.AddComponent<TownLayout>().Set(plan);

            SetupAtmosphere();
            AddBounds(plan.bounds);
            var spawn = new GameObject("SpawnPoint").transform;
            spawn.SetPositionAndRotation(plan.spawnPoint, Quaternion.Euler(0f, plan.spawnYaw, 0f));
            Transform lookAt = town.spawnBar != null ? FindChild(town.spawnBar.transform, "LIGHT_Bar_awning") : null;
            // Pool cues and balls become real items (ItemPrefabBuilder); built before the player, whose inventory lists them.
            ItemPrefabBuilder.Build();
            int itemSpots = 0;
            foreach (var bar in town.bars) itemSpots += ItemPrefabBuilder.AddSpawnPoints(bar.transform);
            Debug.Log($"[GoldenMile] {itemSpots} item spawn points in {town.bars.Count} bars.");
            AddPlayer(town.root.transform, spawn, lookAt, plan, options);

            var beer = DrinkPrefabBuilder.Build();
            foreach (var bar in town.bars) AddBartender(bar.transform, beer);
            // The island bar is always full: customers sitting there, drinking and watching the football. In every
            // other bar the seats are free: townsfolk on a bar errand take them (BarSitter).
            GameObject[] patronPrefabs = PatronBuilder.BuildPrefabs();
            int patrons = 0, seats = 0, seatId = 0, seatBars = 0;
            for (int i = 0; i < town.bars.Count; i++)
            {
                Transform barTransform = town.bars[i].transform;
                if (town.bars[i] == town.islandBar) patrons += PatronBuilder.AddPatrons(barTransform, patronPrefabs, Seed * 7000 + i);
                else
                {
                    seats += PatronBuilder.AddSeats(barTransform, ref seatId);
                    seatBars++;
                }
            }
            Debug.Log($"[GoldenMile] {patrons} patrons in the island bar, {seats} free seats in {seatBars} other bars.");
            // A can recycler (empty cans -> $1 each) and some litter in front of every bar.
            var recyclers = new List<GoldenMile.Items.CanRecycler>();
            for (int i = 0; i < town.bars.Count; i++) recyclers.Add(RecyclerBuilder.AddRecycler(town.bars[i].transform, Seed * 1000 + i));
            PlaceLitterByHand(town.spawnBar);
            // Trash bins to search for empty cans: along the streets and next to every recycler.
            int bins = TrashBinBuilder.AddBins(plan, recyclers);
            Debug.Log($"[GoldenMile] {bins} trash bins.");
            // Darts: a playable board on every bar's Dartboard (DartsBuilder).
            var dart = DartsBuilder.Build();
            foreach (var bar in town.bars) DartsBuilder.AddBoard(bar.transform, dart);
            // Prisons: the Prison component, the bail window and the clerk on every prison building (PrisonBuilder).
            var clerk = PrisonBuilder.BuildClerk();
            foreach (var civic in town.civic)
                if (PrisonBuilder.IsPrison(civic)) PrisonBuilder.AddPrison(civic, clerk);

            EditorSceneManager.SaveScene(scene, ScenePath);
            HashInSceneNetworkObjects(scene);
            Debug.Log($"[GoldenMile] Town scene built: {ScenePath} — {town.bars.Count} bars, {plan.lots.Count} plots, {plan.houses.Count} line houses, " +
                      $"{town.civic.Count} civic buildings, {plan.bounds.size.x:0} x {plan.bounds.size.z:0} m. Press Play.");
            return town.root;
        }

        /// <summary>Litter moved by hand in front of the players' start bar: local X/Z in the bar (the height stays on the ground).</summary>
        static void PlaceLitterByHand(GameObject spawnBar)
        {
            if (spawnBar == null) return;
            Transform can = FindChild(spawnBar.transform, "Spawn_EmptyCan_2");
            if (can == null)
            {
                Debug.LogWarning($"[GoldenMile] No Spawn_EmptyCan_2 in {spawnBar.name} to place by hand.");
                return;
            }
            Vector3 world = spawnBar.transform.TransformPoint(new Vector3(3.296f, 0f, 0.672f));
            can.position = new Vector3(world.x, can.position.y, world.z);
        }

        static void SaveMeshes(List<Mesh> meshes, string directory)
        {
            Directory.CreateDirectory(directory);
            AssetDatabase.Refresh();
            foreach (var mesh in meshes)
            {
                string path = $"{directory}/{mesh.name}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
            }
            AssetDatabase.SaveAssets();
        }

        static void SetupAtmosphere()
        {
            var moonGo = new GameObject("Moonlight");
            var moon = moonGo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.color = new Color(0.55f, 0.55f, 0.95f);
            moon.intensity = 0.35f;
            moon.shadows = LightShadows.Soft;
            moonGo.transform.rotation = Quaternion.Euler(45f, 150f, 0f);
            RenderSettings.sun = moon;

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.32f, 0.28f, 0.55f);
            RenderSettings.ambientEquatorColor = new Color(0.3f, 0.22f, 0.32f);
            RenderSettings.ambientGroundColor = new Color(0.15f, 0.1f, 0.1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.12f, 0.09f, 0.22f);
            RenderSettings.fogDensity = 0.012f;

            string profilePath = TownKitBuilder.ArtRoot + "/TownVolumeProfile.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, profilePath);

                var bloom = profile.Add<Bloom>(true);
                bloom.threshold.Override(0.9f);
                bloom.intensity.Override(1.3f);
                bloom.scatter.Override(0.65f);
                var tone = profile.Add<Tonemapping>(true);
                tone.mode.Override(TonemappingMode.ACES);
                var color = profile.Add<ColorAdjustments>(true);
                color.postExposure.Override(0.6f);
                color.saturation.Override(12f);
                var vignette = profile.Add<Vignette>(true);
                vignette.intensity.Override(0.28f);
                foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
                AssetDatabase.SaveAssets();
            }
            // Also on a profile made before: tiny over-bright pixels (lamp glass, glints) must not make
            // Bloom flicker as the camera moves.
            if (profile.TryGet(out Bloom townBloom))
            {
                townBloom.highQualityFiltering.Override(true);
                townBloom.clamp.Override(20f);
                EditorUtility.SetDirty(townBloom);
                AssetDatabase.SaveAssets();
            }
            var volume = new GameObject("Global Volume").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        /// <summary>Invisible walls round the town (the boundary walls are only 4 m high).</summary>
        static void AddBounds(Bounds b)
        {
            var root = new GameObject("WorldBounds").transform;
            const float h = 30f, t = 1f;
            void Wall(string n, Vector3 c, Vector3 s)
            {
                var go = new GameObject(n);
                go.transform.SetParent(root);
                go.transform.position = c;
                go.AddComponent<BoxCollider>().size = s;
            }
            Vector3 ctr = b.center; ctr.y = h / 2f;
            Wall("North", ctr + Vector3.forward * (b.extents.z + t / 2), new Vector3(b.size.x, h, t));
            Wall("South", ctr - Vector3.forward * (b.extents.z + t / 2), new Vector3(b.size.x, h, t));
            Wall("East", ctr + Vector3.right * (b.extents.x + t / 2), new Vector3(t, h, b.size.z));
            Wall("West", ctr - Vector3.right * (b.extents.x + t / 2), new Vector3(t, h, b.size.z));
        }

        /// <summary>
        /// Players are networked: the NetworkManager spawns Assets/Prefabs/Player.prefab for each
        /// client once a game is hosted or joined (SessionMenu). The scene has the camera, which
        /// follows the local player, and the NetworkManager with the spawn rules.
        /// </summary>
        static void AddPlayer(Transform town, Transform spawn, Transform lookAt, TownPlan plan, BakeOptions options)
        {
            GameObject netGo = AddPlayerRig(PlayerPrefabBuilder.Build(), spawn, lookAt, out Camera cam);
            // The fog (SetupAtmosphere) leaves under 1% of anything beyond this.
            cam.farClipPlane = 180f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.1f, 0.07f, 0.2f);

            var map = netGo.AddComponent<TownMap>();
            var so = new SerializedObject(map);
            so.FindProperty("barIcon").objectReferenceValue = LoadIcon(BarIconPath);
            so.FindProperty("hospitalIcon").objectReferenceValue = LoadIcon(HospitalIconPath);
            so.FindProperty("prisonIcon").objectReferenceValue = LoadIcon(PrisonIconPath);
            so.ApplyModifiedPropertiesWithoutUndo();

            // Townsfolk: they come out of doors and go in again round the players (TownsfolkDirector).
            var townsfolk = netGo.AddComponent<TownsfolkDirector>();
            so = new SerializedObject(townsfolk);
            GameObject[] npcPrefabs = NpcPrefabBuilder.Build();
            var prefabsProp = so.FindProperty("prefabs");
            prefabsProp.arraySize = npcPrefabs.Length;
            for (int i = 0; i < npcPrefabs.Length; i++) prefabsProp.GetArrayElementAtIndex(i).objectReferenceValue = npcPrefabs[i];
            // options.npcs is how busy the whole town would be; only the players' surroundings are kept alive.
            so.FindProperty("maxTownsfolk").intValue = Mathf.Clamp(options.npcs / 2, 8, 50);
            so.ApplyModifiedPropertiesWithoutUndo();

            // The host builds the NavMesh, starts the townsfolk and spawns the patrol.
            var npcs = netGo.AddComponent<NpcSpawner>();
            so = new SerializedObject(npcs);
            so.FindProperty("town").objectReferenceValue = town;
            so.FindProperty("center").objectReferenceValue = spawn;
            so.ApplyModifiedPropertiesWithoutUndo();

            // Police, patrol squads and the flying saucer turn up near the players (GameEventDirector).
            AddGameEvents(netGo, PoliceBuilder.Build(), GrandmaPatrolBuilder.Build(), options.squads, options.police);

            // Street hooligans: gangs roam the sidewalks and pick on players (HooliganDirector).
            HooliganBuilder.AddDirector(netGo, HooliganBuilder.Build(), options.hooliganGangs > 0 ? options.hooliganGangs : HooliganGangs);

            // Items: the host spawns the pool cues and balls at their spawn points.
            netGo.AddComponent<GoldenMile.Items.ItemSpawner>();

            AddTraffic(netGo, options.cars);

            // Now and then a flying saucer comes for someone.
            UfoPrefabBuilder.AddDirector(netGo);
        }

        /// <summary>
        /// What any scene needs for a player to run around in it: the camera following the local
        /// player and the NetworkManager with the spawn rules, the menu and the HUD.
        /// </summary>
        public static GameObject AddPlayerRig(GameObject playerPrefab, Transform spawn, Transform lookAt, out Camera cam)
        {
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            // Until the local player spawns, the camera shows the start bar from the spawn point.
            camGo.transform.position = spawn.position + spawn.rotation * new Vector3(0f, 2.5f, -4.5f);
            camGo.transform.LookAt(spawn.position + Vector3.up * 1.6f);

            var orbit = camGo.AddComponent<PlayerCamera>();
            var so = new SerializedObject(orbit);
            so.FindProperty("actions").objectReferenceValue = actions;
            so.ApplyModifiedPropertiesWithoutUndo();
            camGo.AddComponent<LocalPlayerCamera>();

            var netGo = new GameObject("NetworkManager");
            var transport = netGo.AddComponent<UnityTransport>();
            var network = netGo.AddComponent<NetworkManager>();
            network.NetworkConfig ??= new NetworkConfig();
            network.NetworkConfig.NetworkTransport = transport;
            network.NetworkConfig.NetworkTopology = NetworkTopologyTypes.ClientServer;
            network.NetworkConfig.PlayerPrefab = playerPrefab;
            network.NetworkConfig.ConnectionApproval = true;
            var prefabList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            if (prefabList != null && !network.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(prefabList))
                network.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabList);

            var spawner = netGo.AddComponent<PlayerSpawner>();
            so = new SerializedObject(spawner);
            so.FindProperty("spawnPoint").objectReferenceValue = spawn;
            so.FindProperty("lookAt").objectReferenceValue = lookAt;
            so.ApplyModifiedPropertiesWithoutUndo();

            netGo.AddComponent<SessionMenu>();
            netGo.AddComponent<PlayerHud>();
            netGo.AddComponent<GoldenMile.Gameplay.FootballBroadcast>();
            return netGo;
        }

        /// <summary>Cars spawn directly on the vehicle NavMesh.</summary>
        static void AddTraffic(GameObject netGo, int carCount)
        {
            var traffic = netGo.AddComponent<TrafficSpawner>();
            var so = new SerializedObject(traffic);
            GameObject[] cars = VehiclePrefabBuilder.Build();
            var prefabsProp = so.FindProperty("prefabs");
            prefabsProp.arraySize = cars.Length;
            for (int i = 0; i < cars.Length; i++) prefabsProp.GetArrayElementAtIndex(i).objectReferenceValue = cars[i];
            so.FindProperty("carCount").intValue = carCount;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// A bartender at the bar's NPC_Bartender empty (behind the counter), facing the BarCounter,
        /// playing Idle. Every client has the same copy in its scene: an in-scene placed NetworkObject
        /// with Bartender (E orders a beer, served on the counter at ServeSpot). A separate scene
        /// object next to the bar module, not a child of it.
        /// </summary>
        static void AddBartender(Transform bar, DrinkPickup mugPrefab)
        {
            Transform spot = FindChild(bar, "NPC_Bartender");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.BartenderModelPath);
            if (spot == null || model == null)
            {
                Debug.LogWarning($"[GoldenMile] No bartender in {bar.name}: NPC_Bartender empty in Town.fbx or Bartender.fbx is missing");
                return;
            }

            var bartender = (GameObject)PrefabUtility.InstantiatePrefab(model);
            bartender.name = "Bartender_" + bar.name;
            bartender.transform.position = spot.position;

            var animator = bartender.GetComponent<Animator>();
            if (animator == null) animator = bartender.AddComponent<Animator>();
            // Built together with the player's controller (PlayerPrefabBuilder, CharacterSetup.BuildController).
            animator.runtimeAnimatorController =
                AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(CharacterSetup.BartenderControllerPath)
                ?? CharacterSetup.BuildBartenderController();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            // Players can walk round the ends of the counter; don't let them pass through him.
            var body = bartender.AddComponent<CapsuleCollider>();
            body.height = 1.7f; body.radius = 0.25f; body.center = new Vector3(0f, 0.85f, 0f);

            // Face the counter: the character looks along +Z when its left arm is on -X.
            Transform counter = FindChild(bar, "BarCounter");
            Vector3 look = counter != null ? counter.position - spot.position : bar.forward;
            look.y = 0f;
            if (look.sqrMagnitude < 0.0001f) look = bar.forward;
            bartender.transform.rotation = Quaternion.LookRotation(look);
            Transform leftArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
            if (leftArm != null && bartender.transform.InverseTransformPoint(leftArm.position).x > 0f)
                bartender.transform.rotation *= Quaternion.Euler(0f, 180f, 0f);

            // He serves beer: E orders a mug, which he puts on the counter in front of him, at the
            // customers' edge. In-scene placed NetworkObject (hashed by HashInSceneNetworkObjects).
            var serveSpot = new GameObject("ServeSpot").transform;
            serveSpot.SetParent(bartender.transform, false);
            Vector3 fwd = look.normalized;
            Vector3 servePos = spot.position + fwd * 0.9f + Vector3.up * 0.95f;
            if (counter != null && counter.TryGetComponent(out Renderer counterRenderer))
            {
                // In the bar's axes, where the counter's box is the counter whichever way the bar stands.
                Bounds b = BarFrame.Bounds(counterRenderer, bar);
                Vector3 localSpot = bar.InverseTransformPoint(spot.position), localFwd = bar.InverseTransformDirection(fwd);
                // Enter the counter's box from the customers' side, along the bartender's view line.
                Vector3 from = new Vector3(localSpot.x, b.center.y, localSpot.z) + localFwd * 10f;
                Vector3 local = bar.InverseTransformPoint(servePos);
                if (b.IntersectRay(new Ray(from, -localFwd), out float dist))
                    local = from - localFwd * dist - localFwd * 0.15f;
                local.y = b.max.y;
                servePos = bar.TransformPoint(local);
            }
            serveSpot.position = servePos;
            serveSpot.rotation = Quaternion.LookRotation(-fwd);

            TownKit.SetInteriorLayer(bartender);
            bartender.AddComponent<NetworkObject>();
            NpcPrefabBuilder.AddHitReaction(bartender, animator);
            var service = bartender.AddComponent<Bartender>();
            var so = new SerializedObject(service);
            so.FindProperty("drinkPrefab").objectReferenceValue = mugPrefab;
            so.FindProperty("serveSpot").objectReferenceValue = serveSpot;
            // From the customers' side of the counter (he stands ~1 m behind it).
            so.FindProperty("range").floatValue = 2.4f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// In-scene placed NetworkObjects (the bartenders) are identified by GlobalObjectIdHash, which
        /// NGO computes in NetworkObject.OnValidate from the object's id in the saved scene. A new,
        /// unsaved scene has no such id yet, so the hash stays 0 and the clients cannot match the
        /// object: compute it now that the scene is saved, and save again.
        /// </summary>
        static void HashInSceneNetworkObjects(UnityEngine.SceneManagement.Scene scene)
        {
            var onValidate = typeof(NetworkObject).GetMethod("OnValidate",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (onValidate == null) { Debug.LogError("[GoldenMile] NetworkObject.OnValidate not found; in-scene NetworkObjects are not hashed."); return; }
            foreach (var root in scene.GetRootGameObjects())
                foreach (var no in root.GetComponentsInChildren<NetworkObject>(true))
                {
                    onValidate.Invoke(no, null);
                    EditorUtility.SetDirty(no);
                }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>
        /// Reimports every prefab from disk. TownKitBuilder recreates the town materials at the start;
        /// prefabs saved afterwards from meshes of Town.fbx (the beer mug on the counter and in the
        /// player's hand) can keep pointing at the destroyed material objects in memory, so they render
        /// magenta until the editor restarts, although their files name the right materials.
        /// </summary>
        [MenuItem("GoldenMile/Reload Prefabs")]
        public static void ReloadPrefabs()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                    if (System.Array.Exists(r.sharedMaterials, m => m == null))
                        Debug.LogError($"[GoldenMile] {path}: {r.name} has a missing material.", go);
            }
        }

        /// <summary>A UI icon (PNG with alpha), imported as an uncompressed sprite-free texture without mipmaps.</summary>
        static Texture2D LoadIcon(string path)
        {
            // A PNG just copied into Assets has no importer until it is imported.
            if (AssetImporter.GetAtPath(path) == null && File.Exists(path)) AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter ti &&
                (ti.mipmapEnabled || !ti.alphaIsTransparency || ti.textureCompression != TextureImporterCompression.Uncompressed))
            {
                ti.textureType = TextureImporterType.Default;
                ti.mipmapEnabled = false;
                ti.alphaIsTransparency = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (icon == null) Debug.LogWarning($"[GoldenMile] {path} is missing; the map shows no icon for it.");
            return icon;
        }

        static Transform FindChild(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        /// <param name="first">The scene the game starts in; otherwise it just has to be listed for clients to be able to load it.</param>
        public static void AddToBuildSettings(string scenePath, bool first)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!first && scenes.Exists(s => s.path == scenePath)) return;
            scenes.RemoveAll(s => s.path == scenePath);
            if (first) scenes.Insert(0, new EditorBuildSettingsScene(scenePath, true));
            else scenes.Add(new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
