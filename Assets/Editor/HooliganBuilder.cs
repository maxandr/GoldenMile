using System.Collections.Generic;
using GoldenMile.Gameplay;
using GoldenMile.Npc;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds a networked prefab for each street hooligan (CharacterSetup.Hooligans) in
    /// Assets/Prefabs/Hooligans/Hooligan_{name}.prefab and adds it to the network prefab list:
    /// the networked NPC body (NpcPrefabBuilder.AddNetworkedBody: server-mode NetworkTransform and
    /// NetworkAnimator, a non-trigger capsule the players' blows find), <see cref="Hooligan"/>, HitReaction,
    /// a <see cref="Ragdoll"/> (RagdollBuilder bodies; he falls as one when knocked out),
    /// <see cref="HooliganWhistle"/> with its AudioSource, Hooligan.controller (CharacterSetup) and the stick
    /// (the held Stick prefab of ItemPrefabBuilder) under the right-hand grip, placed as the player's cue is.
    /// No NpcWander, Townsperson, NpcHits or NpcAbduction: the hooligan walks himself.
    /// <see cref="AddDirector"/> puts the <see cref="HooliganDirector"/> on a scene's NetworkManager.
    /// GoldenMile > Build Hooligan Prefabs; TownSceneBuilder calls it too.
    /// </summary>
    static class HooliganBuilder
    {
        const string PrefabDir = "Assets/Prefabs/Hooligans";
        const string HeldStickPath = "Assets/Prefabs/Items/Held/Stick.prefab";

        // Speeds (m/s): strolling and chasing (slower than a sober player's sprint, RunSpeed 5.5).
        const float WalkSpeed = 1.3f, ChaseSpeed = 4.4f;
        // The blow lands this much after the clip's impact frame: the layer blends into the swing first.
        const float SwingBlendIn = 0.06f;

        [MenuItem("GoldenMile/Build Hooligan Prefabs")]
        public static GameObject[] Build()
        {
            CharacterSetup.SetupMaterial();
            var heldStick = AssetDatabase.LoadAssetAtPath<GameObject>(HeldStickPath);
            var stickDrop = AssetDatabase.LoadAssetAtPath<GameObject>(ItemPrefabBuilder.StickWorldPath);
            if (heldStick == null || stickDrop == null)
            {
                ItemPrefabBuilder.Build();
                heldStick = AssetDatabase.LoadAssetAtPath<GameObject>(HeldStickPath);
                stickDrop = AssetDatabase.LoadAssetAtPath<GameObject>(ItemPrefabBuilder.StickWorldPath);
            }
            if (heldStick == null || stickDrop == null)
                Debug.LogWarning("[GoldenMile] No Stick item prefabs (Stick.fbx missing?); the hooligans go without sticks.");

            var models = new List<(string name, GameObject model)>();
            foreach (string name in CharacterSetup.Hooligans)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.TownsfolkModelPath(name));
                if (model == null)
                {
                    Debug.LogWarning($"[GoldenMile] {CharacterSetup.TownsfolkModelPath(name)} is missing; no {name} hooligan.");
                    continue;
                }
                models.Add((name, model));
            }

            // One controller for all of them: the walk and run clips are retimed for their average size.
            float scale = 0f;
            foreach (var (_, model) in models)
                scale += model.TryGetComponent(out Animator a) && a.humanScale > 0.1f ? a.humanScale : 1f;
            var controller = CharacterSetup.BuildHooliganController(models.Count > 0 ? scale / models.Count : 1f, WalkSpeed, ChaseSpeed);

            var result = new List<GameObject>();
            foreach (var (name, model) in models)
                result.Add(BuildOne(name, model, controller, heldStick, stickDrop));
            AssetDatabase.SaveAssets();
            Debug.Log($"[GoldenMile] Hooligan prefabs built: {result.Count} in {PrefabDir}");
            return result.ToArray();
        }

        static GameObject BuildOne(string name, GameObject model, RuntimeAnimatorController controller, GameObject heldStick, GameObject stickDrop)
        {
            string prefabName = "Hooligan_" + name;
            var root = new GameObject(prefabName);
            try
            {
                var agent = NpcPrefabBuilder.AddNetworkedBody(root, prefabName, model, controller, WalkSpeed, out var animator);

                // The stick in the right fist, where the player holds his cue (RightHandGrip, no extra turn).
                GameObject stick = null;
                if (heldStick != null)
                {
                    var grip = PlayerPrefabBuilder.AddGrip(animator, true);
                    if (grip != null)
                    {
                        stick = (GameObject)PrefabUtility.InstantiatePrefab(heldStick);
                        stick.name = "Stick";
                        stick.transform.SetParent(grip, false);
                        stick.transform.localPosition = Vector3.zero;
                        stick.transform.localRotation = Quaternion.identity;
                    }
                }

                NpcPrefabBuilder.AddHitReaction(root, animator);

                // The ragdoll he falls as when knocked out (the server simulates it), as on the player.
                Rigidbody[] bodies = RagdollBuilder.Build(animator);
                var ragdoll = root.AddComponent<Ragdoll>();
                var rso = new SerializedObject(ragdoll);
                rso.FindProperty("animator").objectReferenceValue = animator;
                var bodiesProp = rso.FindProperty("bodies");
                bodiesProp.arraySize = bodies.Length;
                for (int i = 0; i < bodies.Length; i++) bodiesProp.GetArrayElementAtIndex(i).objectReferenceValue = bodies[i];
                rso.ApplyModifiedPropertiesWithoutUndo();

                // Getting up, the server lets the clip's root motion move the root (clients follow it by NetworkTransform).
                var relay = animator.gameObject.AddComponent<RootMotionRelay>();
                rso = new SerializedObject(relay);
                rso.FindProperty("target").objectReferenceValue = root.transform;
                rso.ApplyModifiedPropertiesWithoutUndo();

                var source = root.AddComponent<AudioSource>();
                source.playOnAwake = false;
                var whistle = root.AddComponent<HooliganWhistle>();

                var hooligan = root.AddComponent<Hooligan>();
                var so = new SerializedObject(hooligan);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("heldStick").objectReferenceValue = stick;
                so.FindProperty("stickDropPrefab").objectReferenceValue = stickDrop;
                so.FindProperty("whistle").objectReferenceValue = whistle;
                so.FindProperty("walkSpeed").floatValue = WalkSpeed;
                so.FindProperty("chaseSpeed").floatValue = ChaseSpeed;
                // Same swing as the player's cue: the blow lands at the clip's impact frame plus the blend into it.
                so.FindProperty("impactTime").floatValue = CharacterSetup.SwingImpactTime + SwingBlendIn;
                so.FindProperty("swingDuration").floatValue = CharacterSetup.SwingDuration;
                so.FindProperty("ragdoll").objectReferenceValue = ragdoll;
                so.FindProperty("rootMotion").objectReferenceValue = relay;
                so.FindProperty("networkTransform").objectReferenceValue = root.GetComponent<NetworkTransform>();
                so.FindProperty("getUpBackDuration").floatValue = CharacterSetup.HooliganGetUpBackDuration;
                so.FindProperty("getUpFrontDuration").floatValue = CharacterSetup.HooliganGetUpFrontDuration;
                so.ApplyModifiedPropertiesWithoutUndo();
                agent.speed = WalkSpeed;

                return NpcPrefabBuilder.SavePrefab(root, prefabName, PrefabDir);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Puts a <see cref="HooliganDirector"/> on <paramref name="networkManager"/> (the NetworkManager's
        /// GameObject) if it has none and fills in its prefabs; <paramref name="maxGangs"/> below 0 leaves the count alone.
        /// Returns true if anything changed.
        /// </summary>
        public static bool AddDirector(GameObject networkManager, GameObject[] prefabs, int maxGangs = -1)
        {
            bool changed = false;
            if (!networkManager.TryGetComponent(out HooliganDirector director))
            {
                director = networkManager.AddComponent<HooliganDirector>();
                changed = true;
            }
            var so = new SerializedObject(director);
            var roster = so.FindProperty("hooliganPrefabs");
            roster.arraySize = prefabs.Length;
            for (int i = 0; i < prefabs.Length; i++) roster.GetArrayElementAtIndex(i).objectReferenceValue = prefabs[i];
            if (maxGangs >= 0) so.FindProperty("maxGangs").intValue = maxGangs;
            changed |= so.ApplyModifiedPropertiesWithoutUndo();
            return changed;
        }
    }
}
