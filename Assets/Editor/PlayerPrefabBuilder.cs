using GoldenMile.Drinks;
using GoldenMile.Player;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds the networked player prefab, Assets/Prefabs/Player.prefab:
    ///   root  CharacterController, NetworkObject, NetworkTransform (Owner), NetworkAnimator (Owner),
    ///         ThirdPersonPlayer (disabled; PlayerNetwork enables it on the owner), PlayerNetwork
    ///         Ragdoll, PlayerKnockdown (cars knock the player down),
    ///         PlayerVitals (health, intoxication, bladder; server-authoritative),
    ///         PlayerDrunkenness (disabled, owner only; intoxication -> drunk walk / idle and slower movement),
    ///         PlayerDrinking (E drinks)
    ///   child Mariner model with its Animator (CharacterSetup) and the ragdoll bodies (RagdollBuilder).
    /// GoldenMile > Build Player Prefab; TownSceneBuilder calls it too.
    /// </summary>
    static class PlayerPrefabBuilder
    {
        public const string PrefabPath = "Assets/Prefabs/Player.prefab";
        const string ActionsPath = "Assets/InputSystem_Actions.inputactions";
        // What E drinks (a DrinkData asset made by hand, not by this builder).
        const string DefaultDrinkPath = "Assets/Data/Drinks/Beer.asset";

        [MenuItem("GoldenMile/Build Player Prefab")]
        public static GameObject Build()
        {
            var root = new GameObject("Player");
            try
            {
                var cc = root.AddComponent<CharacterController>();
                cc.height = 1.7f; cc.radius = 0.3f; cc.center = new Vector3(0f, 0.85f, 0f);
                cc.stepOffset = 0.35f; cc.slopeLimit = 50f; cc.skinWidth = 0.05f;

                Animator animator = AddCharacterModel(root.transform);

                root.AddComponent<NetworkObject>();

                // Owner-authoritative: the owning client moves its own character (responsive
                // controls); the server only decides who joins and where they spawn.
                var nt = root.AddComponent<NetworkTransform>();
                nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
                nt.SyncPositionX = nt.SyncPositionY = nt.SyncPositionZ = true;
                nt.SyncRotAngleX = nt.SyncRotAngleZ = false;
                nt.SyncRotAngleY = true;
                nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                nt.Interpolate = true;

                var na = root.AddComponent<NetworkAnimator>();
                na.AuthorityMode = NetworkAnimator.AuthorityModes.Owner;
                na.Animator = animator;

                var move = root.AddComponent<ThirdPersonPlayer>();
                move.enabled = false;
                var so = new SerializedObject(move);
                so.FindProperty("actions").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.ApplyModifiedPropertiesWithoutUndo();

                var vitals = root.AddComponent<PlayerVitals>();

                var drunkenness = root.AddComponent<PlayerDrunkenness>();
                drunkenness.enabled = false;
                so = new SerializedObject(drunkenness);
                so.FindProperty("vitals").objectReferenceValue = vitals;
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("animator").objectReferenceValue = animator;
                so.ApplyModifiedPropertiesWithoutUndo();

                var net = root.AddComponent<PlayerNetwork>();
                so = new SerializedObject(net);
                var ownerOnly = so.FindProperty("ownerOnly");
                ownerOnly.arraySize = 2;
                ownerOnly.GetArrayElementAtIndex(0).objectReferenceValue = move;
                ownerOnly.GetArrayElementAtIndex(1).objectReferenceValue = drunkenness;
                so.ApplyModifiedPropertiesWithoutUndo();

                // Ragdoll and getting knocked down by cars.
                Rigidbody[] bodies = RagdollBuilder.Build(animator);
                var ragdoll = root.AddComponent<Ragdoll>();
                so = new SerializedObject(ragdoll);
                so.FindProperty("animator").objectReferenceValue = animator;
                var bodiesProp = so.FindProperty("bodies");
                bodiesProp.arraySize = bodies.Length;
                for (int i = 0; i < bodies.Length; i++) bodiesProp.GetArrayElementAtIndex(i).objectReferenceValue = bodies[i];
                so.ApplyModifiedPropertiesWithoutUndo();

                var relay = animator.gameObject.AddComponent<RootMotionRelay>();
                so = new SerializedObject(relay);
                so.FindProperty("target").objectReferenceValue = root.transform;
                so.ApplyModifiedPropertiesWithoutUndo();

                var knockdown = root.AddComponent<PlayerKnockdown>();
                so = new SerializedObject(knockdown);
                so.FindProperty("rootMotion").objectReferenceValue = relay;
                so.FindProperty("ragdoll").objectReferenceValue = ragdoll;
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("controller").objectReferenceValue = cc;
                so.FindProperty("networkTransform").objectReferenceValue = nt;
                so.ApplyModifiedPropertiesWithoutUndo();

                var drinking = root.AddComponent<PlayerDrinking>();
                so = new SerializedObject(drinking);
                so.FindProperty("actions").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("vitals").objectReferenceValue = vitals;
                var beer = AssetDatabase.LoadAssetAtPath<DrinkData>(DefaultDrinkPath);
                if (beer == null) Debug.LogWarning($"[PlayerPrefabBuilder] {DefaultDrinkPath} is missing; E drinks nothing.");
                so.FindProperty("drink").objectReferenceValue = beer;
                var drinkClip = CharacterSetup.LoadClip("Drink");
                if (drinkClip != null) so.FindProperty("drinkDuration").floatValue = drinkClip.length;
                so.ApplyModifiedPropertiesWithoutUndo();

                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PrefabPath));
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log("[GoldenMile] Player prefab built: " + PrefabPath);
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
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
    }
}
