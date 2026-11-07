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
    ///         PlayerDrinking (drinks a served drink; the mug shows in the left hand),
    ///         PlayerDarts (plays darts at a Dartboard: aim, power, throw),
    ///         PlayerInteractor (E uses the bartender, a mug, ...)
    ///   child Mariner model with its Animator (CharacterSetup), the ragdoll bodies (RagdollBuilder),
    ///         HeldMug under the LeftHand bone (DrinkPrefabBuilder's mug mesh, gripped by the fingers)
    ///         and DrinkHandIK on the model (brings the mug to the mouth).
    /// GoldenMile > Build Player Prefab; TownSceneBuilder calls it too.
    /// </summary>
    static class PlayerPrefabBuilder
    {
        public const string PrefabPath = "Assets/Prefabs/Player.prefab";
        const string ActionsPath = "Assets/InputSystem_Actions.inputactions";
        // What the T cheat drinks (a DrinkData asset made by hand, not by this builder).
        const string CheatDrinkPath = "Assets/Data/Drinks/Beer.asset";
        // The Mariner's mouth (just in front of the lips) relative to his Head bone, in the player's
        // axes (+Z forward), on the Drink clip's first frame; measured on the model. DrinkHandIK aims the mug at it.
        static readonly Vector3 MouthFromHead = new(0f, 0.035f, 0.28f);
        // Where the fist holds the mug, as a fraction of its height from the bottom.
        const float GripHeight = 0.5f;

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
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("vitals").objectReferenceValue = vitals;
                so.FindProperty("heldMug").objectReferenceValue = AddHeldMug(animator);
                var beer = AssetDatabase.LoadAssetAtPath<DrinkData>(CheatDrinkPath);
                if (beer == null) Debug.LogWarning($"[PlayerPrefabBuilder] {CheatDrinkPath} is missing; the T cheat drinks nothing.");
                so.FindProperty("cheatDrink").objectReferenceValue = beer;
                var drinkClip = CharacterSetup.LoadClip("Drink");
                if (drinkClip != null) so.FindProperty("drinkDuration").floatValue = drinkClip.length;
                so.ApplyModifiedPropertiesWithoutUndo();

                var darts = root.AddComponent<PlayerDarts>();
                so = new SerializedObject(darts);
                so.FindProperty("actions").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("vitals").objectReferenceValue = vitals;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("drinking").objectReferenceValue = drinking;
                so.FindProperty("controller").objectReferenceValue = cc;
                so.FindProperty("networkTransform").objectReferenceValue = nt;
                so.ApplyModifiedPropertiesWithoutUndo();

                var interactor = root.AddComponent<PlayerInteractor>();
                so = new SerializedObject(interactor);
                so.FindProperty("actions").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("drinking").objectReferenceValue = drinking;
                so.FindProperty("darts").objectReferenceValue = darts;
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

        /// <summary>
        /// The mug shown in the left hand while drinking (the Mixamo "Drinking" clip drinks with the
        /// left hand; hidden, PlayerDrinking shows it), plus DrinkHandIK, which brings it to the mouth.
        /// The grip is measured on the Drink clip's first frame, where the fingers are curled round a
        /// cup: the mug's axis runs along the knuckles (ring to index, so the thumb side is up) and
        /// its centre is the middle of the curled fingers.
        /// </summary>
        static GameObject AddHeldMug(Animator animator)
        {
            Transform hand = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            if (hand == null) { Debug.LogWarning("[PlayerPrefabBuilder] No LeftHand bone; no mug in the hand."); return null; }
            var holder = new GameObject("HeldMug").transform;
            holder.SetParent(hand, false);
            // The bone may be scaled (FBX units); keep the mug at its real size.
            Vector3 s = hand.lossyScale;
            holder.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
            if (!DrinkPrefabBuilder.AddMugModel(holder, out float mugHeight, "Mug"))
                Debug.LogWarning("[PlayerPrefabBuilder] No mug mesh in Town.fbx; the hand is empty.");
            if (mugHeight <= 0f) mugHeight = 0.18f;

            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Transform player = animator.transform.parent;
            var clip = CharacterSetup.LoadClip("Drink");
            Vector3 mouthLocal = Vector3.zero;
            bool gripped = false;
            AnimationMode.StartAnimationMode();
            try
            {
                if (clip != null)
                {
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(animator.gameObject, clip, 0f);
                    AnimationMode.EndSampling();
                }
                gripped = FitGrip(animator, holder, mugHeight);
                if (head != null)
                    mouthLocal = Quaternion.Inverse(head.rotation) * player.TransformDirection(MouthFromHead); // rotation only, like DrinkHandIK
            }
            finally
            {
                // Puts the bones back into the bind pose; the holder keeps its pose relative to the hand.
                AnimationMode.StopAnimationMode();
            }
            if (!gripped)
            {
                Debug.LogWarning("[PlayerPrefabBuilder] No left finger bones; the mug is placed at the palm without a measured grip.");
                holder.localPosition = new Vector3(0f, 0.05f, 0f);
                holder.localRotation = Quaternion.identity;
            }

            var ik = animator.gameObject.AddComponent<DrinkHandIK>();
            var so = new SerializedObject(ik);
            so.FindProperty("mug").objectReferenceValue = holder;
            so.FindProperty("mugLip").vector3Value = new Vector3(0f, mugHeight * 0.95f, 0f);
            so.FindProperty("mouth").vector3Value = mouthLocal;
            so.ApplyModifiedPropertiesWithoutUndo();

            holder.gameObject.SetActive(false);
            return holder.gameObject;
        }

        /// <summary>Puts the mug (origin at its bottom centre) into the left fist as it is posed now.</summary>
        static bool FitGrip(Animator animator, Transform mug, float mugHeight)
        {
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            Transform index = B(HumanBodyBones.LeftIndexProximal), ring = B(HumanBodyBones.LeftRingProximal) ?? B(HumanBodyBones.LeftMiddleProximal);
            if (index == null || ring == null) return false;
            var curled = new[]
            {
                HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
                HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
                HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
                HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            };
            Vector3 centre = Vector3.zero;
            int n = 0;
            foreach (var b in curled)
                if (B(b) != null) { centre += B(b).position; n++; }
            if (n < 3) return false;
            centre /= n;

            Vector3 up = (index.position - ring.position).normalized;
            Vector3 knuckles = (index.position + ring.position) * 0.5f;
            centre -= up * Vector3.Dot(centre - knuckles, up); // at the height of the knuckles
            mug.SetPositionAndRotation(centre - up * (mugHeight * GripHeight), Quaternion.FromToRotation(Vector3.up, up));
            return true;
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
