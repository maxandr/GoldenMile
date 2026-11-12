using System.IO;
using GoldenMile.Ufo;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// The flying saucer (Docs/Decisions/0008-flying-saucer.md). Import settings and material for
    /// Assets/Art/Ufo/Saucer.fbx (a Meshy model prepared by Art/Blender/prepare_meshy_saucer.py: origin in
    /// the middle of the underside, +Y up, 7 m across; Saucer_Albedo.png and Saucer_Emission.png next
    /// to it), and the networked prefab Assets/Prefabs/Ufo/Saucer.prefab:
    ///   root  NetworkObject, NetworkTransform (Server, position only), UfoSaucer, UfoRescue, UfoVisuals
    ///   Hull  the model (UfoVisuals turns and leans it)
    ///   Beam, Pool, Spot  the tractor beam: a cone and a disc with the additive UfoBeam shader, a spot light
    /// No collider: it stays above the roofs.
    /// GoldenMile > Build UFO builds it, rebuilds what the saucer needs on the characters (the animator's
    /// Abducted state and Pull layer, PlayerAbduction, NpcAbduction) and puts a UfoDirector on the
    /// NetworkManager of every town scene; TownSceneBuilder calls <see cref="AddDirector"/> when it bakes one.
    /// </summary>
    class UfoPrefabBuilder : AssetPostprocessor
    {
        const string Dir = "Assets/Art/Ufo";
        const string ModelPath = Dir + "/Saucer.fbx";
        const string AlbedoPath = Dir + "/Saucer_Albedo.png";
        const string EmissionPath = Dir + "/Saucer_Emission.png";
        const string MaterialName = "M_Saucer";
        const string BeamShaderPath = Dir + "/UfoBeam.shader";
        const string PrefabPath = "Assets/Prefabs/Ufo/Saucer.prefab";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

        /// <summary>Radius of the tractor beam on the ground (m): what the saucer checks and what is drawn.</summary>
        const float BeamRadius = 2.2f;
        /// <summary>The emission map is the albedo's own (dim) green; this makes the lamps glow.</summary>
        const float EmissionBoost = 5f;

        public override uint GetVersion() => 1;

        void OnPreprocessModel()
        {
            if (assetPath != ModelPath) return;
            var importer = (ModelImporter)assetImporter;
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.bakeAxisConversion = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importAnimation = false;
            importer.importCameras = importer.importLights = false;
            importer.addCollider = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        }

        [MenuItem("GoldenMile/Build UFO")]
        public static void BuildAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogWarning("Save scene changes before building the UFO.");
                    return;
                }

            // The characters' side of it: the Abducted state and the Pull layer, and the components.
            CharacterSetup.BuildController();
            PlayerPrefabBuilder.Build();
            NpcPrefabBuilder.Build();
            GameObject prefab = Build();
            if (prefab == null) return;

            int scenes = 0;
            Scene active = SceneManager.GetActiveScene();
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Scene scene = SceneManager.GetSceneByPath(path);
                bool opened = !scene.isLoaded;
                if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    bool changed = false;
                    foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (var townsfolk in root.GetComponentsInChildren<GoldenMile.Npc.TownsfolkDirector>(true))
                        changed |= AddDirector(townsfolk.gameObject, prefab);
                    if (changed)
                    {
                        EditorSceneManager.MarkSceneDirty(scene);
                        EditorSceneManager.SaveScene(scene);
                        scenes++;
                    }
                }
                finally
                {
                    if (opened) EditorSceneManager.CloseScene(scene, true);
                }
            }
            if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
            Debug.Log($"[GoldenMile] UFO built: {PrefabPath}; UfoDirector added to {scenes} scene(s).");
        }

        /// <summary>Puts a UfoDirector with the saucer prefab on a NetworkManager object; true if anything changed.</summary>
        public static bool AddDirector(GameObject netGo, GameObject prefab = null)
        {
            prefab ??= Build();
            if (prefab == null) return false;
            bool added = !netGo.TryGetComponent(out UfoDirector director);
            if (added) director = netGo.AddComponent<UfoDirector>();
            var so = new SerializedObject(director);
            so.FindProperty("saucerPrefab").objectReferenceValue = prefab;
            bool changed = so.ApplyModifiedPropertiesWithoutUndo() || added;
            // The saucer only comes when the game event director paces it.
            if (!netGo.TryGetComponent(out GoldenMile.Events.GameEventDirector _))
            {
                netGo.AddComponent<GoldenMile.Events.GameEventDirector>();
                changed = true;
            }
            return changed;
        }

        /// <summary>Builds Assets/Prefabs/Ufo/Saucer.prefab and adds it to the network prefab list.</summary>
        public static GameObject Build()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null)
            {
                Debug.LogWarning($"[GoldenMile] {ModelPath} is missing (run Art/Blender/prepare_meshy_saucer.py); no UFO.");
                return null;
            }
            SetupMaterial();
            model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(BeamShaderPath);
            Material beamMaterial = BeamMaterial("M_UfoBeam", shader, false);
            Material poolMaterial = BeamMaterial("M_UfoBeamPool", shader, true);
            Mesh cone = SaveMesh(ConeMesh(), Dir + "/UfoBeamCone.asset");
            Mesh disc = SaveMesh(DiscMesh(), Dir + "/UfoBeamDisc.asset");

            var root = new GameObject("Saucer");
            try
            {
                var hull = (GameObject)PrefabUtility.InstantiatePrefab(model);
                hull.name = "Hull";
                hull.transform.SetParent(root.transform, false);

                Renderer beam = Shape(root.transform, "Beam", cone, beamMaterial);
                Renderer pool = Shape(root.transform, "Pool", disc, poolMaterial);

                var spotGo = new GameObject("Spot");
                spotGo.transform.SetParent(root.transform, false);
                spotGo.transform.localRotation = Quaternion.LookRotation(Vector3.down);
                var spot = spotGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.shadows = LightShadows.None;
                spot.color = new Color(0.3f, 1f, 0.45f);
                spot.range = 26f;
                spot.spotAngle = 20f;
                spot.innerSpotAngle = 8f;
                spot.intensity = 60f;
                spot.enabled = false;

                root.AddComponent<NetworkObject>();
                var nt = root.AddComponent<NetworkTransform>();
                nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                nt.SyncPositionX = nt.SyncPositionY = nt.SyncPositionZ = true;
                nt.SyncRotAngleX = nt.SyncRotAngleY = nt.SyncRotAngleZ = false;
                nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                nt.Interpolate = true;

                var saucer = root.AddComponent<UfoSaucer>();
                var so = new SerializedObject(saucer);
                so.FindProperty("beamRadius").floatValue = BeamRadius;
                so.ApplyModifiedPropertiesWithoutUndo();
                root.AddComponent<UfoRescue>();

                var visuals = root.AddComponent<UfoVisuals>();
                so = new SerializedObject(visuals);
                so.FindProperty("hull").objectReferenceValue = hull.transform;
                so.FindProperty("beam").objectReferenceValue = beam;
                so.FindProperty("pool").objectReferenceValue = pool;
                so.FindProperty("spot").objectReferenceValue = spot;
                so.FindProperty("beamRadius").floatValue = BeamRadius;
                so.ApplyModifiedPropertiesWithoutUndo();

                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
                if (list != null && !list.Contains(prefab))
                {
                    list.Add(new NetworkPrefab { Prefab = prefab });
                    EditorUtility.SetDirty(list);
                }
                AssetDatabase.SaveAssets();
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static Renderer Shape(Transform parent, string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            return renderer;
        }

        /// <summary>URP Lit with the albedo and the emission map (lamps, the ring underneath, the dome), remapped into the FBX.</summary>
        static void SetupMaterial()
        {
            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoPath);
            var emission = AssetDatabase.LoadAssetAtPath<Texture2D>(EmissionPath);
            string materialPath = $"{Dir}/{MaterialName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, materialPath);
            }
            mat.SetTexture("_BaseMap", albedo);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", 0.4f);
            mat.SetFloat("_Metallic", 0.3f);
            mat.SetTexture("_EmissionMap", emission);
            mat.SetColor("_EmissionColor", Color.white * EmissionBoost);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();

            var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), MaterialName);
            if (importer.GetExternalObjectMap().TryGetValue(id, out var current) && current == mat) return;
            importer.AddRemap(id, mat);
            importer.SaveAndReimport();
        }

        static Material BeamMaterial(string name, Shader shader, bool disc)
        {
            string path = $"{Dir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.SetFloat("_Disc", disc ? 1f : 0f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Mesh SaveMesh(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            // Keep the asset (and the references to it), replace its contents.
            existing.Clear();
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        /// <summary>The beam: a cone frustum from a ring at the origin down to radius 1 one metre below; UV.y 0 at the top, 1 at the bottom.</summary>
        static Mesh ConeMesh()
        {
            const int segments = 40;
            const float topRadius = 0.3f;
            var vertices = new Vector3[(segments + 1) * 2];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                vertices[i * 2] = dir * topRadius;
                vertices[i * 2 + 1] = dir + Vector3.down;
                // Outwards and a little up: the wall leans out by (1 - topRadius) per metre down.
                Vector3 normal = (dir + Vector3.up * (1f - topRadius)).normalized;
                normals[i * 2] = normals[i * 2 + 1] = normal;
                uvs[i * 2] = new Vector2(i / (float)segments, 0f);
                uvs[i * 2 + 1] = new Vector2(i / (float)segments, 1f);
            }
            for (int i = 0; i < segments; i++)
            {
                int v = i * 2, t = i * 6;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }
            return new Mesh { name = "UfoBeamCone", vertices = vertices, normals = normals, uv = uvs, triangles = triangles };
        }

        /// <summary>The pool of light: a 1 x 1 m square lying flat, facing up.</summary>
        static Mesh DiscMesh()
        {
            return new Mesh
            {
                name = "UfoBeamDisc",
                vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) },
                normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
        }
    }
}
