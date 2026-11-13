using System;
using System.Collections.Generic;
using System.IO;
using GoldenMile.Town;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds the town kit from the Blender export (Assets/Art/Town: Town.fbx + Town_palette.json):
    /// the URP materials from the palette, then one prefab per module in Assets/Prefabs/Town/
    /// (Bar, House_N0..S4, EndBlock_E/W, Hospital, Prison, StreetLamp, Tree, Hydrant) and TownKit.asset listing them.
    /// Each module is a copy of its subtree of Town.fbx, re-rooted so it faces +Z (its street) with
    /// the pivot in the middle of its front on the building line; the point lights are added on
    /// its LIGHT_* empties from the palette (Art/Blender/split_town_props.py puts every light
    /// under the module it belongs to). GoldenMile > Build Town Kit; TownSceneBuilder calls it.
    /// </summary>
    static class TownKitBuilder
    {
        public const string ArtRoot = "Assets/Art/Town";
        public const string ModelPath = ArtRoot + "/Town.fbx";
        const string PalettePath = ArtRoot + "/Town_palette.json";
        const string MaterialDir = ArtRoot + "/Materials";
        const string PrefabDir = "Assets/Prefabs/Town";
        public const string KitPath = PrefabDir + "/TownKit.asset";
        public const float LightIntensityScale = 4f;

        // Blender town (in Unity axes): the street runs along X at Z = 0; north buildings (Unity -Z)
        // face +Z, south ones -Z, with their fronts on the building line Z = ±6.45.
        static readonly string[] Houses = { "House_N0", "House_N1", "House_N2", "House_N3", "House_S0", "House_S1", "House_S2", "House_S3", "House_S4" };
        static readonly string[] EndBlocks = { "EndBlock_E", "EndBlock_W" };

        // The Irish pub has its own models for these (or, for the neon and jukebox, a fireplace instead);
        // BarLamp_02 would hang right in front of its sign. Prefixes: "Chair_" does not match the "Chairs" folder.
        static readonly string[] ReplacedInIrishBar =
        {
            "Chair_", "BarStool_", "Rug", "Jukebox", "NeonSign_", "BarLamp_02",
            "LIGHT_BarIn_jukebox", "LIGHT_BarIn_neon",
        };
        // Placed by hand in the Irish pub only: offsets from the shared bar layout, in each object's local axes.
        static readonly (string name, Vector3 offset)[] IrishBarOffsets =
        {
            ("IrishPub_Carpets", new Vector3(0f, 0.01f, 0f)),
            ("BarChalkboard", new Vector3(0f, 0f, -0.991f)),
            ("BarPlanter", new Vector3(0f, 0f, 0.108f)),
            ("BarBenchPlanters", new Vector3(0f, 0f, 0.162f)),
        };
        // The bar's own interior lights are already dim (Town_palette.json), so the pub only dims them a little more.
        const float IrishLightScale = 0.8f;
        static readonly Color IrishLightTint = new(1f, 0.86f, 0.7f);

        [Serializable] class MatDef { public string name; public float[] color; public float smoothness; public float[] emission; public float emissionStrength; public string texture; public float tile; }
        [Serializable] internal class LightDef { public string name; public float[] color; public float range; public float intensity; }
        [Serializable] class Palette { public MatDef[] materials; public LightDef[] lights; }

        [MenuItem("GoldenMile/Build Town Kit")]
        public static TownKit Build()
        {
            var palette = JsonUtility.FromJson<Palette>(File.ReadAllText(PalettePath));
            var materials = CreateMaterials(palette);
            UseFootballPicture(materials);
            ConfigureModel(ModelPath, materials, addCollider: true);
            Directory.CreateDirectory(PrefabDir);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var town = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(town, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            var kit = LoadOrCreateKit();
            try
            {
                UseCollisionMeshes(town.transform);
                AddLights(town.transform, palette.lights, LampGlass(materials));
                foreach (var t in town.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = true;

                // Save both variants from the same source, retaining gameplay marker names.
                var sourceBar = Find(town.transform, "Bar");
                TownKit.SetInteriorLayer(Find(sourceBar, "Bar_Interior").gameObject);
                var irish =UnityEngine.Object.Instantiate(sourceBar.gameObject, sourceBar.parent);
                irish.name = "IrishBar";
                DressIrishBar(irish.transform);
                kit.irishBar = Building(town.transform, "IrishBar", "IrishBar");
                RemoveNamed(sourceBar, "IrishPub_");
                kit.bar = Building(town.transform, "Bar", "Bar");
                var houses = new List<GameObject>();
                foreach (var h in Houses)
                    if (Building(town.transform, h, h) is { } p) houses.Add(p);
                kit.houses = houses.ToArray();
                var ends = new List<GameObject>();
                foreach (var e in EndBlocks)
                    if (EndBlock(town.transform, e) is { } p) ends.Add(p);
                kit.endBlocks = ends.ToArray();
                // Three plots wide, modelled by Art/Blender/add_civic_buildings.py.
                kit.hospital = Building(town.transform, "Hospital", "Hospital");
                kit.prison = Building(town.transform, "Prison", "Prison");
                kit.streetLamp = Prop(town.transform, "StreetLamp_01", "StreetLamp");
                kit.tree = Prop(town.transform, "Tree_01", "Tree");
                kit.hydrant = Prop(town.transform, "Hydrant", "Hydrant");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(town);
            }

            Material M(string n) => materials.TryGetValue(n, out var m) ? m : null;
            kit.asphalt = M("M_Asphalt");
            kit.curb = M("M_Curb");
            kit.sidewalk = M("M_Sidewalk");
            kit.laneLine = M("M_LineWhite");
            kit.grass = M("M_Grass");
            kit.wall = M("M_BrickDark");
            kit.water = EnsureWaterMaterial();
            kit.sand = EnsureMaterial("M_Sand", new Color(0.76f, 0.66f, 0.45f), 0.1f);
            kit.stone = M("M_Stone");
            kit.wood = M("M_Wood");
            kit.woodDark = M("M_WoodDark");
            kit.woodFloor = M("M_WoodFloor");
            kit.lampGlow = M("M_LampGlow");
            EditorUtility.SetDirty(kit);
            AssetDatabase.SaveAssets();
            WallKitBuilder.Build(); // the materials it refers to have just been recreated
            Debug.Log($"[GoldenMile] Town kit built: {kit.houses.Length} houses, {kit.endBlocks.Length} end blocks, bar {kit.bar != null}, hospital {kit.hospital != null}, prison {kit.prison != null}");
            return kit;
        }

        /// <summary>
        /// Turns a copy of the bar into the Irish pub: what its IrishPub_* objects (Art/Blender/irish_pub.py)
        /// replace goes, and the room is dimmer and warmer than a normal bar.
        /// </summary>
        static void DressIrishBar(Transform irish)
        {
            RemoveNamed(irish, ReplacedInIrishBar);
            foreach (var (name, offset) in IrishBarOffsets)
            {
                Transform t = Find(irish, name);
                if (t != null) t.localPosition += offset;
                else Debug.LogWarning($"[GoldenMile] Town kit: no {name} in the Irish bar");
            }
            foreach (var collider in irish.GetComponentsInChildren<MeshCollider>(true))
                if (collider.name.StartsWith("IrishPub_Garland")) UnityEngine.Object.DestroyImmediate(collider);
            foreach (var light in irish.GetComponentsInChildren<Light>(true))
            {
                if (light.name.StartsWith("LIGHT_IrishPub_") || !light.name.StartsWith("LIGHT_BarIn_")) continue;
                light.intensity *= IrishLightScale;
                light.color *= IrishLightTint;
            }
        }

        /// <summary>Destroys every object under <paramref name="root"/> whose name starts with one of the prefixes.</summary>
        static void RemoveNamed(Transform root, params string[] prefixes)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue; // went with its parent
                foreach (string prefix in prefixes)
                {
                    if (!t.name.StartsWith(prefix)) continue;
                    UnityEngine.Object.DestroyImmediate(t.gameObject);
                    break;
                }
            }
        }

        static TownKit LoadOrCreateKit()
        {
            var kit = AssetDatabase.LoadAssetAtPath<TownKit>(KitPath);
            if (kit != null) return kit;
            kit = ScriptableObject.CreateInstance<TownKit>();
            AssetDatabase.CreateAsset(kit, KitPath);
            return kit;
        }

        /// <summary>A building on the original street: its front is the building line nearer to Z = 0.</summary>
        static GameObject Building(Transform town, string source, string prefabName)
        {
            Transform src = Find(town, source);
            if (src == null) { Debug.LogWarning($"[GoldenMile] Town kit: no {source} in Town.fbx"); return null; }
            Bounds b = RendererBounds(src);
            bool north = b.center.z < 0f;
            var pivot = new Vector3(b.center.x, 0f, north ? -TownPlan.BuildingLine : TownPlan.BuildingLine);
            return SaveModule(src, prefabName, pivot, north ? Vector3.forward : Vector3.back);
        }

        /// <summary>An end block stood across the street's end, its windowed long side facing the street.</summary>
        static GameObject EndBlock(Transform town, string source)
        {
            Transform src = Find(town, source);
            if (src == null) { Debug.LogWarning($"[GoldenMile] Town kit: no {source} in Town.fbx"); return null; }
            Bounds b = RendererBounds(src);
            bool west = b.center.x < 0f;
            var pivot = new Vector3(west ? b.max.x : b.min.x, 0f, b.center.z);
            return SaveModule(src, source, pivot, west ? Vector3.right : Vector3.left);
        }

        /// <summary>A street prop: pivot at its own origin (bottom centre), placed at sidewalk height.</summary>
        static GameObject Prop(Transform town, string source, string prefabName)
        {
            Transform src = Find(town, source);
            if (src == null) { Debug.LogWarning($"[GoldenMile] Town kit: no {source} in Town.fbx (run Art/Blender/split_town_props.py)"); return null; }
            Vector3 p = src.position;
            var pivot = new Vector3(p.x, TownPlan.SidewalkHeight, p.z);
            // Props stand on the sidewalk facing the road (Z = 0).
            return SaveModule(src, prefabName, pivot, p.z < 0f ? Vector3.forward : Vector3.back);
        }

        static GameObject SaveModule(Transform src, string prefabName, Vector3 pivot, Vector3 facing)
        {
            var root = new GameObject(prefabName) { isStatic = true };
            root.transform.SetPositionAndRotation(pivot, Quaternion.LookRotation(facing));
            src.SetParent(root.transform, true);
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                return PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/{prefabName}.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        static Bounds RendererBounds(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(t.position, Vector3.zero);
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            return b;
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        /// <summary>
        /// A building's `&lt;name&gt;_Collider` child (plain boxes from Art/Blender/restyle_buildings.py) is its
        /// only collider: it keeps its MeshCollider and loses its renderer, and the detailed mesh above it
        /// (sills, quoins, fire escapes) loses its own, so characters slide along flat walls and the runtime
        /// NavMesh bakes from a few boxes.
        /// </summary>
        static void UseCollisionMeshes(Transform town)
        {
            foreach (var t in town.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.EndsWith("_Collider")) continue;
                if (t.TryGetComponent(out MeshRenderer r)) UnityEngine.Object.DestroyImmediate(r);
                if (t.TryGetComponent(out MeshFilter f)) UnityEngine.Object.DestroyImmediate(f);
                if (t.parent != null && t.parent.TryGetComponent(out MeshCollider c)) UnityEngine.Object.DestroyImmediate(c);
            }
        }

        static void AddLights(Transform town, LightDef[] defs, Material lampGlass)
        {
            var byName = new Dictionary<string, LightDef>();
            foreach (var d in defs) byName[d.name] = d;
            int count = 0;
            foreach (var t in town.GetComponentsInChildren<Transform>(true))
            {
                if (!byName.TryGetValue(t.name, out var d)) continue;
                count++;
                if (IsLantern(t.name)) IntoGlass(t, lampGlass);
                var light = t.gameObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(d.color[0], d.color[1], d.color[2]);
                light.range = d.range;
                light.intensity = d.intensity * LightIntensityScale;
                light.shadows = LightShadows.None;
                light.lightmapBakeType = LightmapBakeType.Realtime;
            }
            if (count < defs.Length) Debug.LogWarning($"[GoldenMile] Town kit: {defs.Length - count} palette lights have no LIGHT_* empty in Town.fbx");
        }

        /// <summary>Street lamps and door lanterns: lights whose empty sits in the lamp's glass.</summary>
        static bool IsLantern(string name) => name.StartsWith("LIGHT_Street_") || name.EndsWith("_door");

        /// <summary>
        /// Puts the light in the middle of its lantern's glass and gives the lantern (and the other lamps
        /// of its module) the see-through glass material (<see cref="LampLightPlacement"/>).
        /// </summary>
        static void IntoGlass(Transform empty, Material lampGlass)
        {
            for (Transform scope = empty.parent; scope != null && scope.parent != null; scope = scope.parent)
            {
                MeshRenderer[] renderers = scope.GetComponentsInChildren<MeshRenderer>(true);
                Vector3 placed = LampLightPlacement.Place(empty.position, renderers);
                if (placed == empty.position) continue; // no glass in this object: look one level up
                empty.position = placed;
                LampLightPlacement.UseGlass(renderers, lampGlass);
                return;
            }
            Debug.LogWarning($"[GoldenMile] Town kit: no lamp glass near {empty.name}; its light stays in place");
        }

        const string LampGlassPath = MaterialDir + "/M_LampGlass.mat";

        /// <summary>
        /// The street lamps' and door lanterns' glass: see-through (alpha blended, both sides drawn, so
        /// the far panes show through the near ones), warm and glowing like M_LampGlow, whose colour and
        /// emission it takes. Not in the palette: made here, kept at the same path so its GUID stays.
        /// </summary>
        public static Material LampGlass(Dictionary<string, Material> materials)
        {
            if (!materials.TryGetValue("M_LampGlow", out var glow) || glow == null)
            {
                Debug.LogWarning("[GoldenMile] Town kit: no M_LampGlow in the palette; lamps keep it instead of glass");
                return null;
            }
            var glass = AssetDatabase.LoadAssetAtPath<Material>(LampGlassPath);
            bool created = glass == null;
            if (created) glass = new Material(glow.shader) { name = "M_LampGlass" };

            Color tint = glow.GetColor("_BaseColor");
            tint.a = 0.45f;
            glass.SetColor("_BaseColor", tint);
            glass.SetTexture("_BaseMap", null);
            glass.SetFloat("_Smoothness", 0.85f);
            glass.SetFloat("_Metallic", 0f);
            // Transparent, alpha blend, both faces, no depth write (URP Lit's own surface options).
            glass.SetFloat("_Surface", 1f);
            glass.SetFloat("_Blend", 0f);
            glass.SetFloat("_Cull", 0f);
            glass.SetFloat("_AlphaClip", 0f);
            glass.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            glass.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            glass.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            glass.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            glass.SetFloat("_ZWrite", 0f);
            glass.SetOverrideTag("RenderType", "Transparent");
            glass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            glass.DisableKeyword("_ALPHATEST_ON");
            glass.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            // Alpha blending dims the emission with the glass, so it glows a little harder than M_LampGlow.
            glass.EnableKeyword("_EMISSION");
            glass.SetColor("_EmissionColor", glow.GetColor("_EmissionColor") * 1.6f);
            glass.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;

            if (created) AssetDatabase.CreateAsset(glass, LampGlassPath);
            else EditorUtility.SetDirty(glass);
            AssetDatabase.SaveAssets();
            return glass;
        }

        /// <summary>The lamp glass as it is now (the wall kit uses it without rebuilding the materials).</summary>
        public static Material LoadLampGlass() =>
            AssetDatabase.LoadAssetAtPath<Material>(LampGlassPath) is { } glass ? glass : LampGlass(LoadPaletteMaterials());

        /// <summary>M_Water on the GoldenMile/Water shader (Water.shader). An existing material keeps its asset and GUID: only the shader is switched.</summary>
        public static Material EnsureWaterMaterial()
        {
            string path = $"{MaterialDir}/M_Water.mat";
            var shader = Shader.Find("GoldenMile/Water");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = "M_Water" };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>A plain lit material outside the palette: CreateMaterials recreates the palette ones on every build, this one is kept.</summary>
        static Material EnsureMaterial(string name, Color color, float smoothness)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", 0f);
            AssetDatabase.CreateAsset(mat, path);
            AssetDatabase.SaveAssets();
            return mat;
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
                var mat = new Material(shader) { name = def.name };

                var color = new Color(def.color[0], def.color[1], def.color[2]);
                mat.SetColor("_BaseColor", color);
                // Lamp glass glows by its emission; a specular glint of the nearby lights on it only shimmers.
                mat.SetFloat("_Smoothness", def.name == "M_LampGlow" ? 0f : Mathf.Clamp01(def.smoothness) * 0.6f);
                mat.SetFloat("_Metallic", 0f);

                Texture2D tex = null;
                if (!string.IsNullOrEmpty(def.texture))
                {
                    string texPath = $"{ArtRoot}/Textures/{def.texture}.png";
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
                // Update an existing material in place: deleting and re-creating it leaves the open scene and
                // loaded prefabs holding dead references (everything renders magenta until a reimport). The new
                // one is still created as an asset first (at a temporary path), so URP's postprocessor sets it up
                // (RenderType tag, disabled passes, _Color), and then copied into the existing one.
                var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing != null)
                {
                    string temp = $"{MaterialDir}/{def.name}__new.mat";
                    AssetDatabase.CreateAsset(mat, temp);
                    AssetDatabase.ImportAsset(temp, ImportAssetOptions.ForceUpdate);
                    var made = AssetDatabase.LoadAssetAtPath<Material>(temp);
                    EditorUtility.CopySerialized(made, existing);
                    existing.name = def.name;
                    EditorUtility.SetDirty(existing);
                    AssetDatabase.DeleteAsset(temp);
                    mat = existing;
                }
                else AssetDatabase.CreateAsset(mat, path);
                result[def.name] = mat;
            }
            AssetDatabase.SaveAssets();

            // Safety net in case a postprocessor cleared the keyword anyway.
            foreach (var def in palette.materials)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/{def.name}.mat");
                if (def.emissionStrength > 0f && !mat.IsKeywordEnabled("_EMISSION"))
                {
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                    mat.EnableKeyword("_EMISSION");
                    EditorUtility.SetDirty(mat);
                }
                result[def.name] = mat;
            }
            AssetDatabase.SaveAssets();
            return result;
        }

        /// <summary>The bar TV's screen shows the football match (FootballTv.shader), not a colour from the palette.</summary>
        static void UseFootballPicture(Dictionary<string, Material> materials)
        {
            if (!materials.TryGetValue("M_FootballTV", out var screen)) return;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ArtRoot + "/FootballTv.shader");
            if (shader == null) { Debug.LogWarning("[GoldenMile] FootballTv.shader is missing; the TV shows a green screen."); return; }
            screen.shader = shader;
            EditorUtility.SetDirty(screen);
            AssetDatabase.SaveAssets();
        }

        /// <summary>The palette's materials as they are now, without recreating them.</summary>
        public static Dictionary<string, Material> LoadPaletteMaterials()
        {
            var result = new Dictionary<string, Material>();
            foreach (var def in JsonUtility.FromJson<Palette>(File.ReadAllText(PalettePath)).materials)
                if (AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/{def.name}.mat") is { } mat) result[def.name] = mat;
            return result;
        }

        public static LightDef FindLight(string name) =>
            Array.Find(JsonUtility.FromJson<Palette>(File.ReadAllText(PalettePath)).lights, d => d.name == name);

        public static void ConfigureModel(string modelPath, Dictionary<string, Material> materials, bool addCollider)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
            importer.globalScale = 1f;
            importer.useFileScale = true;
            // The FBX is exported Y-up with the axis conversion already baked in (fbx_bake_fix.py).
            importer.bakeAxisConversion = false;
            importer.addCollider = addCollider;
            // NpcSpawner builds the NavMesh from these meshes at runtime, which needs CPU access to them.
            importer.isReadable = true;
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
    }
}
