using System.Collections.Generic;
using GoldenMile.Npc;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds a networked prefab for each townsperson (CharacterSetup.Townsfolk) in
    /// Assets/Prefabs/Townsfolk/{name}.prefab and adds it to the network prefab list:
    ///   root  NetworkObject, NetworkTransform (Server), NetworkAnimator (Server),
    ///         NavMeshAgent (disabled; NpcWander enables it on the server), CapsuleCollider, NpcWander,
    ///         Townsperson, HitReaction, NpcHits, NpcAbduction, and (all but Grandma) BarSitter
    ///   child the character model with its Animator (Mariner.controller, shared by all humanoids),
    ///         with PatronHead and DrinkHandIK (BarSitter), and a hidden TableMug.
    /// GoldenMile > Build NPC Prefabs; TownSceneBuilder calls it too.
    /// </summary>
    static class NpcPrefabBuilder
    {
        const string PrefabDir = "Assets/Prefabs/Townsfolk";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

        // The grannies disapprove of drinking (GrandmaPatrol), so Grandma never takes a bar seat.
        const string NoSitting = "Grandma";

        // Walking speed (m/s) of each townsperson; the walk animation is retimed to match.
        static readonly Dictionary<string, float> WalkSpeeds = new()
        {
            { "Elder", 0.8f }, { "Grandma", 0.7f }, { "Skater", 1.2f },
        };

        [MenuItem("GoldenMile/Build NPC Prefabs")]
        public static GameObject[] Build()
        {
            CharacterSetup.SetupMaterial();
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(CharacterSetup.ControllerPath)
                             ?? CharacterSetup.BuildController();
            System.IO.Directory.CreateDirectory(PrefabDir);
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            var result = new List<GameObject>();

            foreach (string name in CharacterSetup.Townsfolk)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.TownsfolkModelPath(name));
                if (model == null)
                {
                    Debug.LogWarning($"[GoldenMile] {CharacterSetup.TownsfolkModelPath(name)} is missing; no {name} NPC.");
                    continue;
                }
                var prefab = BuildOne(name, model, controller);
                result.Add(prefab);
                if (list != null && !list.Contains(prefab))
                {
                    list.Add(new NetworkPrefab { Prefab = prefab });
                    EditorUtility.SetDirty(list);
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[GoldenMile] Townsfolk prefabs built: {result.Count} in {PrefabDir}");
            return result.ToArray();
        }

        /// <summary>A HitReaction (the impact of blows on the body) driving <paramref name="animator"/>; used for every character.</summary>
        public static void AddHitReaction(GameObject root, Animator animator)
        {
            var reaction = root.AddComponent<GoldenMile.Gameplay.HitReaction>();
            var so = new SerializedObject(reaction);
            so.FindProperty("animator").objectReferenceValue = animator;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static GameObject BuildOne(string name, GameObject model, RuntimeAnimatorController controller)
        {
            var root = new GameObject(name);
            try
            {
                var agent = AddNetworkedBody(root, name, model, controller, WalkSpeeds.TryGetValue(name, out float s) ? s : 1.1f, out var animator);

                var wander = root.AddComponent<NpcWander>();
                var so = new SerializedObject(wander);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("walkSpeed").floatValue = agent.speed;
                so.FindProperty("animatorWalkSpeed").floatValue = CharacterSetup.WalkSpeed;
                so.ApplyModifiedPropertiesWithoutUndo();
                // Their life: out of a door, an errand, in at a door (TownsfolkDirector).
                root.AddComponent<Townsperson>();

                // Blows: the body flinches on every client, the server shoves the NPC back.
                AddHitReaction(root, animator);
                var hits = root.AddComponent<GoldenMile.Npc.NpcHits>();
                so = new SerializedObject(hits);
                so.FindProperty("wander").objectReferenceValue = wander;
                so.ApplyModifiedPropertiesWithoutUndo();

                // The flying saucer can carry them off (and players can pull them free).
                var abduction = root.AddComponent<NpcAbduction>();
                so = new SerializedObject(abduction);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.ApplyModifiedPropertiesWithoutUndo();

                if (name != NoSitting) AddBarSitter(root, animator);

                return PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/{name}.prefab");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// What lets a townsperson sit in a bar (BarSitter): PatronHead on the model, the mug for the hand (with
        /// DrinkHandIK, as the patrons have it) and a hidden one for the table, and the seat contact point measured as
        /// PatronBuilder.SeatedOn does it for the patron prefabs, with the same shift forward over the seat.
        /// </summary>
        static void AddBarSitter(GameObject root, Animator animator)
        {
            var head = animator.gameObject.AddComponent<PatronHead>();
            GameObject heldMug = PlayerPrefabBuilder.AddHeldMug(animator, PatronBuilder.MouthFromHead);
            var tableMug = new GameObject("TableMug").transform;
            tableMug.SetParent(root.transform, false);
            DrinkPrefabBuilder.AddMugModel(tableMug, out _);
            tableMug.gameObject.SetActive(false);

            // The body rests Patron-style on the seat, hips HipsAboveSeatForward in front of its middle.
            Vector3 contact = PatronBuilder.SeatedOn(animator, root.transform) - Vector3.forward * PatronBuilder.HipsAboveSeatForward;
            var drink = CharacterSetup.LoadClip("Drink");

            var sitter = root.AddComponent<BarSitter>();
            var so = new SerializedObject(sitter);
            so.FindProperty("animator").objectReferenceValue = animator;
            so.FindProperty("head").objectReferenceValue = head;
            so.FindProperty("tableMug").objectReferenceValue = tableMug.gameObject;
            so.FindProperty("heldMug").objectReferenceValue = heldMug;
            so.FindProperty("seatContact").vector3Value = contact;
            so.FindProperty("drinkSeconds").floatValue = Mathf.Max(1f, (drink != null ? drink.length : 4f) - 0.3f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Saves <paramref name="root"/> as {folder}/<paramref name="name"/>.prefab (default Assets/Prefabs/Townsfolk) and adds it to the network prefab list.</summary>
        internal static GameObject SavePrefab(GameObject root, string name, string folder = PrefabDir)
        {
            System.IO.Directory.CreateDirectory(folder);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{folder}/{name}.prefab");
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            if (list != null && !list.Contains(prefab))
            {
                list.Add(new NetworkPrefab { Prefab = prefab });
                EditorUtility.SetDirty(list);
                AssetDatabase.SaveAssets();
            }
            return prefab;
        }

        /// <summary>
        /// The networked body every server-driven NPC shares, on <paramref name="root"/>: the model (facing +Z)
        /// with its Animator, NetworkObject, NetworkTransform and NetworkAnimator (Server), a capsule and a
        /// disabled NavMeshAgent walking at <paramref name="speed"/>.
        /// </summary>
        internal static NavMeshAgent AddNetworkedBody(GameObject root, string name, GameObject model, RuntimeAnimatorController controller,
            float speed, out Animator animator)
        {
            var body = (GameObject)PrefabUtility.InstantiatePrefab(model);
            body.name = name + "Model";
            body.transform.SetParent(root.transform, false);
            animator = body.GetComponent<Animator>();
            if (animator == null) animator = body.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            // Face the root's +Z: the character's left arm on -X (as in PlayerPrefabBuilder).
            Transform leftArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
            if (leftArm != null && root.transform.InverseTransformPoint(leftArm.position).x > 0f)
                body.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * body.transform.localRotation;

            var bounds = new Bounds(root.transform.position, Vector3.zero);
            foreach (var r in body.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
            float height = Mathf.Max(1f, bounds.size.y);
            float radius = Mathf.Clamp(Mathf.Min(bounds.size.z, 0.6f) * 0.5f + 0.05f, 0.22f, 0.4f);

            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
            nt.SyncPositionX = nt.SyncPositionY = nt.SyncPositionZ = true;
            nt.SyncRotAngleX = nt.SyncRotAngleZ = false;
            nt.SyncRotAngleY = true;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.Interpolate = true;

            var na = root.AddComponent<NetworkAnimator>();
            na.AuthorityMode = NetworkAnimator.AuthorityModes.Server;
            na.Animator = animator;

            // Players can't walk through them (the NavMesh is built from the town only).
            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.height = height;
            capsule.radius = radius;
            capsule.center = new Vector3(0f, height / 2f, 0f);

            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = radius;
            agent.height = height;
            agent.speed = speed;
            agent.angularSpeed = 300f;
            agent.acceleration = 4f;
            agent.stoppingDistance = 0.3f;
            agent.autoBraking = true;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
            agent.enabled = false;
            return agent;
        }
    }
}
