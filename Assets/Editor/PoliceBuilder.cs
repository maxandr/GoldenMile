using System.Collections.Generic;
using GoldenMile.Npc;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds a networked prefab for each police officer (CharacterSetup.Police) in
    /// Assets/Prefabs/Police/{name}.prefab and adds it to the network prefab list:
    /// the networked NPC body (NpcPrefabBuilder.AddNetworkedBody), NpcWander, <see cref="PolicePatrol"/>,
    /// HitReaction and NpcHits; no Townsperson and no NpcAbduction. Same Mariner.controller as the townsfolk.
    /// An officer prefab left in Assets/Prefabs/Townsfolk from before is moved here (same GUID).
    /// GoldenMile > Build Police Prefabs; TownSceneBuilder calls it too.
    /// </summary>
    static class PoliceBuilder
    {
        const string PrefabDir = "Assets/Prefabs/Police";
        const string OldDir = "Assets/Prefabs/Townsfolk";

        // Walking speed (m/s) of each officer; the walk animation is retimed to match.
        static readonly Dictionary<string, float> WalkSpeeds = new()
        {
            { "OfficerDonut", 1.0f }, { "PoliceOfficer", 1.3f },
        };

        [MenuItem("GoldenMile/Build Police Prefabs")]
        public static GameObject[] Build()
        {
            CharacterSetup.SetupMaterial();
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(CharacterSetup.ControllerPath)
                             ?? CharacterSetup.BuildController();
            if (!AssetDatabase.IsValidFolder(PrefabDir)) AssetDatabase.CreateFolder("Assets/Prefabs", "Police");
            var result = new List<GameObject>();

            foreach (string name in CharacterSetup.Police)
            {
                // From when the officers were townsfolk: keep the GUID.
                string oldPath = $"{OldDir}/{name}.prefab", newPath = $"{PrefabDir}/{name}.prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(oldPath) != null && AssetDatabase.LoadAssetAtPath<GameObject>(newPath) == null)
                {
                    string error = AssetDatabase.MoveAsset(oldPath, newPath);
                    if (!string.IsNullOrEmpty(error)) Debug.LogWarning($"[GoldenMile] Could not move {oldPath}: {error}");
                }

                var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.TownsfolkModelPath(name));
                if (model == null)
                {
                    Debug.LogWarning($"[GoldenMile] {CharacterSetup.TownsfolkModelPath(name)} is missing; no {name} officer.");
                    continue;
                }
                result.Add(BuildOne(name, model, controller));
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[GoldenMile] Police prefabs built: {result.Count} in {PrefabDir}");
            return result.ToArray();
        }

        static GameObject BuildOne(string name, GameObject model, RuntimeAnimatorController controller)
        {
            var root = new GameObject(name);
            try
            {
                var agent = NpcPrefabBuilder.AddNetworkedBody(root, name, model, controller, WalkSpeeds.TryGetValue(name, out float s) ? s : 1.1f, out var animator);

                var wander = root.AddComponent<NpcWander>();
                var so = new SerializedObject(wander);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("walkSpeed").floatValue = agent.speed;
                so.FindProperty("animatorWalkSpeed").floatValue = CharacterSetup.WalkSpeed;
                so.FindProperty("pause").vector2Value = new Vector2(1f, 4f);
                so.ApplyModifiedPropertiesWithoutUndo();

                var patrol = root.AddComponent<PolicePatrol>();
                so = new SerializedObject(patrol);
                so.FindProperty("wander").objectReferenceValue = wander;
                so.ApplyModifiedPropertiesWithoutUndo();

                // Blows: the body flinches on every client, the server shoves the officer back.
                NpcPrefabBuilder.AddHitReaction(root, animator);
                var hits = root.AddComponent<NpcHits>();
                so = new SerializedObject(hits);
                so.FindProperty("wander").objectReferenceValue = wander;
                so.ApplyModifiedPropertiesWithoutUndo();

                return NpcPrefabBuilder.SavePrefab(root, name, PrefabDir);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
