using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Import settings and materials for the vehicles in Assets/Art/Vehicles/{name}/{name}.fbx
    /// (Meshy models prepared by Art/Blender/prepare_meshy_vehicle.py: mesh cleaned, wheels split
    /// off as Wheel_FL/FR/RL/RR with their pivot on the axle, exported Y-up with the axis
    /// conversion baked in, facing +Z). Each gets a URP Lit material M_{name} with {name}_Albedo.png.
    /// </summary>
    class VehicleSetup : AssetPostprocessor
    {
        public const string Dir = "Assets/Art/Vehicles";

        /// <summary>Cars that drive round the town (VehiclePrefabBuilder).</summary>
        public static readonly string[] Vehicles = { "RoadTripCar" };

        public static string ModelPath(string name) => $"{Dir}/{name}/{name}.fbx";
        static string AlbedoPath(string name) => $"{Dir}/{name}/{name}_Albedo.png";

        public override uint GetVersion() => 1;

        static bool IsVehicle(string path) => Vehicles.Any(v => ModelPath(v) == path);

        void OnPreprocessModel()
        {
            if (!IsVehicle(assetPath)) return;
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

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Any(p => Vehicles.Any(v => AlbedoPath(v) == p || ModelPath(v) == p)))
                EditorApplication.delayCall += SetupMaterials;
        }

        [MenuItem("GoldenMile/Setup Vehicle Materials")]
        public static void SetupMaterials()
        {
            foreach (string name in Vehicles) SetupMaterial(name);
        }

        static void SetupMaterial(string name)
        {
            string modelPath = ModelPath(name);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoPath(name));
            if (tex == null || !File.Exists(modelPath)) return;

            string materialName = "M_" + name;
            string materialPath = $"{Dir}/{name}/{materialName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, materialPath);
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", 0.3f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();

            var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), materialName);
            if (importer.GetExternalObjectMap().TryGetValue(id, out var current) && current == mat) return;
            importer.AddRemap(id, mat);
            importer.SaveAndReimport();
        }
    }
}
