using System.Collections.Generic;
using GoldenMile.Town.Walls;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds Assets/Prefabs/Town/WallKit.asset from the sections in WallKit.fbx
    /// (Art/Blender/make_wall_kit.py) and the town's palette materials. GoldenMile > Build Wall Kit;
    /// TownKitBuilder calls it after it recreates the materials.
    /// </summary>
    static class WallKitBuilder
    {
        const string ModelPath = TownKitBuilder.ArtRoot + "/WallKit/WallKit.fbx";
        public const string KitPath = "Assets/Prefabs/Town/WallKit.asset";
        const string LampLight = "LIGHT_House_N1_door"; // door lamps look like the houses' own

        [MenuItem("GoldenMile/Build Wall Kit")]
        public static WallKit Build()
        {
            var materials = TownKitBuilder.LoadPaletteMaterials();
            TownKitBuilder.ConfigureModel(ModelPath, materials, addCollider: false);
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);

            var kit = AssetDatabase.LoadAssetAtPath<WallKit>(KitPath);
            if (kit == null)
            {
                kit = ScriptableObject.CreateInstance<WallKit>();
                AssetDatabase.CreateAsset(kit, KitPath);
            }

            Material M(string name)
            {
                if (materials.TryGetValue(name, out var m)) return m;
                Debug.LogError($"[GoldenMile] Wall kit: no material {name} in the palette");
                return null;
            }
            kit.bricks = new[] { M("M_BrickRed"), M("M_BrickDark"), M("M_BrickBrown"), M("M_BrickOrange"), M("M_BrickPlum") };
            kit.stone = M("M_Stone");
            kit.trim = M("M_Trim");
            kit.roof = M("M_RoofTar");

            WallSection[] Windows(string floor) => new[]
            {
                Section(root, $"Window_{floor}_Plain", 3f),
                Section(root, $"Window_{floor}_Dim", 3f),
                Section(root, $"Window_{floor}_Curtains", 3f),
                Section(root, $"Window_{floor}_Flowers", 1f),
            };
            kit.groundWindows = Windows("Ground");
            kit.upperWindows = Windows("Upper");
            kit.doors = new[]
            {
                Section(root, "Door_Green", 1f, lampInGlass: true), Section(root, "Door_Blue", 1f, lampInGlass: true),
                Section(root, "Door_Red", 1f, lampInGlass: true), Section(root, "Door_Dark", 1f, lampInGlass: true),
            };
            kit.vestibules = new[]
            {
                Section(root, "Vestibule_Stairs", 1f), Section(root, "Vestibule_Hall", 1f), Section(root, "Vestibule_Green", 1f),
            };
            kit.corner = Section(root, "Corner", 1f);

            if (TownKitBuilder.FindLight(LampLight) is { } lamp)
            {
                kit.lampColor = new Color(lamp.color[0], lamp.color[1], lamp.color[2]);
                kit.lampRange = lamp.range;
                kit.lampIntensity = lamp.intensity * TownKitBuilder.LightIntensityScale;
            }

            EditorUtility.SetDirty(kit);
            AssetDatabase.SaveAssets();
            return kit;
        }

        /// <param name="lampInGlass">The section's lamp is a door lantern: its glass becomes see-through and its
        /// light goes to the middle of the glass (<see cref="LampLightPlacement"/>). A vestibule's ceiling light
        /// and lamp stay as they are.</param>
        static WallSection Section(GameObject root, string name, float weight, bool lampInGlass = false)
        {
            Transform t = root.transform.Find(name);
            if (t == null)
            {
                Debug.LogError($"[GoldenMile] Wall kit: no {name} in {ModelPath} (run Art/Blender/make_wall_kit.py)");
                return new WallSection { name = name, weight = 0f, materials = new Material[0] };
            }
            var section = new WallSection
            {
                name = name,
                weight = weight,
                mesh = t.GetComponent<MeshFilter>().sharedMesh,
                materials = t.GetComponent<MeshRenderer>().sharedMaterials,
            };
            if (t.Find($"{name}_Collider") is { } collider) section.collision = collider.GetComponent<MeshFilter>().sharedMesh;
            if (t.Find($"LIGHT_{name}") is { } lamp)
            {
                section.hasLamp = true;
                Vector3 light = lamp.position;
                if (lampInGlass)
                {
                    light = LampLightPlacement.Place(light, t.GetComponentsInChildren<MeshRenderer>());
                    section.materials = LampLightPlacement.WithGlass(section.materials, TownKitBuilder.LoadLampGlass());
                }
                section.lamp = root.transform.InverseTransformPoint(light);
            }
            if (t.Find($"{name}_Leaf") is { } leaf)
            {
                section.leaf = leaf.GetComponent<MeshFilter>().sharedMesh;
                section.leafMaterials = leaf.GetComponent<MeshRenderer>().sharedMaterials;
                section.leafHinge = root.transform.InverseTransformPoint(leaf.position);
                section.leafRotation = Quaternion.Inverse(root.transform.rotation) * leaf.rotation;
            }
            return section;
        }
    }
}
