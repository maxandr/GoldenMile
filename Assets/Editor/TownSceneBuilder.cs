using System;
using System.Collections.Generic;
using System.IO;
using GoldenMile.Player;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds Assets/Scenes/Town.unity from the Blender export in Assets/Art/Town
    /// (Town.fbx + Town_palette.json): URP materials, lights from the LIGHT_* empties,
    /// night atmosphere, post-processing and a local third-person player (the Mariner character).
    /// Runs once automatically if the scene is missing; rerun via GoldenMile > Build Town Scene.
    /// </summary>
    [InitializeOnLoad]
    static class TownSceneBuilder
    {
        const string Root = "Assets/Art/Town";
        const string ModelPath = Root + "/Town.fbx";
        const string PalettePath = Root + "/Town_palette.json";
        const string MaterialDir = Root + "/Materials";
        const string ScenePath = "Assets/Scenes/Town.unity";
        const string ActionsPath = "Assets/InputSystem_Actions.inputactions";
        const float LightIntensityScale = 4f;

        [Serializable] class MatDef { public string name; public float[] color; public float smoothness; public float[] emission; public float emissionStrength; public string texture; public float tile; }
        [Serializable] class LightDef { public string name; public float[] color; public float range; public float intensity; }
        [Serializable] class Palette { public MatDef[] materials; public LightDef[] lights; }

        static TownSceneBuilder()
        {
            EditorApplication.delayCall += () =>
            {
                // Multiplayer Play Mode clones live under Library/VP and must not write assets.
                if (Application.dataPath.Replace('\\', '/').Contains("/Library/VP/")) return;
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (File.Exists(ScenePath) || !File.Exists(ModelPath)) return;
                Build();
            };
        }

        [MenuItem("GoldenMile/Build Town Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var palette = JsonUtility.FromJson<Palette>(File.ReadAllText(PalettePath));
            var materials = CreateMaterials(palette);
            ConfigureModel(materials);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var town = (GameObject)PrefabUtility.InstantiatePrefab(model);
            town.name = "Town";
            foreach (var t in town.GetComponentsInChildren<Transform>()) t.gameObject.isStatic = true;

            AddLights(town.transform, palette.lights);
            SetupAtmosphere();
            AddBounds(town);
            AddPlayer(town.transform);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings();
            Debug.Log("[GoldenMile] Town scene built: " + ScenePath + ". Press Play.");
        }

        static Dictionary<string, Material> CreateMaterials(Palette palette)
        {
            Directory.CreateDirectory(MaterialDir);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var result = new Dictionary<string, Material>();
            foreach (var def in palette.materials)
            {
                // Build the material fully in memory and only then create the asset: URP's material
                // postprocessor sets the keywords (_EMISSION) from the properties at creation time.
                string path = $"{MaterialDir}/{def.name}.mat";
                AssetDatabase.DeleteAsset(path);
                var mat = new Material(shader) { name = def.name };

                var color = new Color(def.color[0], def.color[1], def.color[2]);
                mat.SetColor("_BaseColor", color);
                mat.SetFloat("_Smoothness", Mathf.Clamp01(def.smoothness) * 0.6f);
                mat.SetFloat("_Metallic", 0f);

                Texture2D tex = null;
                if (!string.IsNullOrEmpty(def.texture))
                {
                    string texPath = $"{Root}/Textures/{def.texture}.png";
                    if (AssetImporter.GetAtPath(texPath) is TextureImporter ti && ti.wrapMode != TextureWrapMode.Repeat)
                    { ti.wrapMode = TextureWrapMode.Repeat; ti.SaveAndReimport(); }
                    tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                }
                mat.SetTexture("_BaseMap", tex);
                // The mesh UVs are in metres, so tiling = 1 / texture size in metres.
                float tile = def.tile > 0f ? def.tile : 1f;
                mat.SetTextureScale("_BaseMap", Vector2.one / tile);

                if (def.emissionStrength > 0f)
                {
                    var e = new Color(def.emission[0], def.emission[1], def.emission[2]).linear * (def.emissionStrength * 0.6f);
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", e);
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                }
                else
                {
                    mat.DisableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", Color.black);
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                }
                AssetDatabase.CreateAsset(mat, path);
                result[def.name] = mat;
            }
            AssetDatabase.SaveAssets();

            // Safety net in case a postprocessor cleared the keyword anyway.
            int emissive = 0;
            foreach (var def in palette.materials)
            {
                if (def.emissionStrength <= 0f) continue;
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/{def.name}.mat");
                if (!mat.IsKeywordEnabled("_EMISSION"))
                {
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                    mat.EnableKeyword("_EMISSION");
                    EditorUtility.SetDirty(mat);
                }
                if (mat.IsKeywordEnabled("_EMISSION")) emissive++;
                result[def.name] = mat;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[GoldenMile] Town materials: {palette.materials.Length}, emissive: {emissive}");
            return result;
        }

        static void ConfigureModel(Dictionary<string, Material> materials)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            importer.globalScale = 1f;
            importer.useFileScale = true;
            // The FBX is exported Y-up with the axis conversion already baked in (export_town_fbx.py).
            importer.bakeAxisConversion = false;
            importer.addCollider = true;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            foreach (var kv in materials)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key), kv.Value);
            importer.SaveAndReimport();
        }

        static void AddLights(Transform town, LightDef[] defs)
        {
            // Lights are separate scene objects placed at the LIGHT_* empties, not components added
            // to the FBX instance: added components are prefab overrides keyed by the model's internal
            // object IDs, and they silently drop off when the hierarchy in Blender changes.
            var byName = new Dictionary<string, LightDef>();
            foreach (var d in defs) byName[d.name] = d;
            var root = new GameObject("TownLights").transform;
            int count = 0;
            foreach (var t in town.GetComponentsInChildren<Transform>())
            {
                if (!byName.TryGetValue(t.name, out var d)) continue;
                var go = new GameObject(t.name);
                go.transform.SetParent(root, false);
                go.transform.position = t.position;
                go.isStatic = true;
                count++;
                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(d.color[0], d.color[1], d.color[2]);
                light.range = d.range;
                light.intensity = d.intensity * LightIntensityScale;
                light.shadows = LightShadows.None;
                light.lightmapBakeType = LightmapBakeType.Realtime;
            }
            Debug.Log($"[GoldenMile] Town lights: {count} of {defs.Length} from the palette");
            if (count < defs.Length) Debug.LogWarning("[GoldenMile] Some palette lights have no LIGHT_* empty in Town.fbx");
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

            string profilePath = Root + "/TownVolumeProfile.asset";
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
            var volume = new GameObject("Global Volume").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        static void AddBounds(GameObject town)
        {
            var b = new Bounds(town.transform.position, Vector3.zero);
            foreach (var r in town.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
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

        static void AddPlayer(Transform town)
        {
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
            Transform spawn = FindChild(town, "SpawnPoint");
            Transform bar = FindChild(town, "LIGHT_Bar_awning");

            var player = new GameObject("Player");
            player.transform.position = spawn != null ? spawn.position + Vector3.up * 0.1f : Vector3.up;
            if (bar != null)
            {
                Vector3 look = bar.position - player.transform.position; look.y = 0f;
                if (look.sqrMagnitude > 0.01f) player.transform.rotation = Quaternion.LookRotation(look);
            }

            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.7f; cc.radius = 0.3f; cc.center = new Vector3(0f, 0.85f, 0f);
            cc.stepOffset = 0.35f; cc.slopeLimit = 50f; cc.skinWidth = 0.05f;

            Animator animator = AddCharacterModel(player.transform);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 300f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.1f, 0.07f, 0.2f);
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            camGo.transform.position = player.transform.position + player.transform.rotation * new Vector3(0f, 2.5f, -4.5f);
            camGo.transform.LookAt(player.transform.position + Vector3.up * 1.6f);

            var move = player.AddComponent<ThirdPersonPlayer>();
            var so = new SerializedObject(move);
            so.FindProperty("actions").objectReferenceValue = actions;
            so.FindProperty("cameraTransform").objectReferenceValue = camGo.transform;
            so.FindProperty("animator").objectReferenceValue = animator;
            so.ApplyModifiedPropertiesWithoutUndo();

            var orbit = camGo.AddComponent<ThirdPersonCamera>();
            so = new SerializedObject(orbit);
            so.FindProperty("actions").objectReferenceValue = actions;
            so.FindProperty("target").objectReferenceValue = player.transform;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>The Mariner model (CharacterSetup) as the player's body, facing the player's +Z.</summary>
        static Animator AddCharacterModel(Transform player)
        {
            var controller = CharacterSetup.BuildController();
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.ModelPath));
            model.name = "Mariner";
            model.transform.SetParent(player, false);

            var animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            // The FBX axis conversion decides which way the model faces; turn it so that the
            // character's left side is on the player's -X (i.e. it looks along +Z).
            Transform leftArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
            if (leftArm != null && player.InverseTransformPoint(leftArm.position).x > 0f)
                model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * model.transform.localRotation;
            return animator;
        }

        static Transform FindChild(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>())
                if (t.name == name) return t;
            return null;
        }

        static void AddToBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(s => s.path == ScenePath);
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
