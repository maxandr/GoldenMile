using GoldenMile.Drinks;
using GoldenMile.Gameplay;
using GoldenMile.Items;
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
    ///         PlayerDrinking (drinks a served drink; the mug shows in the left hand; what a drink leaves goes to the inventory),
    ///         PlayerWallet (money, server-authoritative; starts at $100),
    ///         PlayerDarts (plays darts at a Dartboard: aim, power, throw),
    ///         PlayerInteractor (E uses the bartender, a mug, ...),
    ///         PlayerInventory (5 item slots, keys 1-5; the item in the right hand is swung / thrown),
    ///         PlayerHits (blows from cues, balls and darts: damage, knockdown),
    ///         PlayerLaw (ILawbreaker: police fines, arrest with the CRT vanish, prison sentence),
    ///         PlayerMoneyCheat (+/- change the money by $10, editor / development builds),
    ///         PlayerPee (V: stream, puddle, crotch mosaic; materials in Assets/Art/Effects; PeeHandIK on the model)
    ///   child Mariner model with its Animator (CharacterSetup), the ragdoll bodies (RagdollBuilder),
    ///         HeldMug under the LeftHand bone (DrinkPrefabBuilder's beer mug, gripped by the fingers)
    ///         and DrinkHandIK on the model (brings the mug to the mouth),
    ///         RightHandGrip under the RightHand bone (the fist on MeleeIdle's first frame: held items).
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

        const string EffectsDir = "Assets/Art/Effects";

        /// <summary>A material of PlayerPee in <see cref="EffectsDir"/>: white (PlayerPee tints and textures
        /// its copies), alpha-blended when <paramref name="transparent"/>.</summary>
        static Material PeeMaterial(string name, string shaderName, bool transparent)
        {
            System.IO.Directory.CreateDirectory(EffectsDir);
            string path = $"{EffectsDir}/{name}.mat";
            var shader = Shader.Find(shaderName);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Surface", transparent ? 1f : 0f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_Cull", transparent ? 0f : 2f);
            mat.SetFloat("_AlphaClip", 0f);
            var src = transparent ? UnityEngine.Rendering.BlendMode.SrcAlpha : UnityEngine.Rendering.BlendMode.One;
            var dst = transparent ? UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha : UnityEngine.Rendering.BlendMode.Zero;
            mat.SetFloat("_SrcBlend", (float)src);
            mat.SetFloat("_DstBlend", (float)dst);
            mat.SetFloat("_SrcBlendAlpha", transparent ? (float)UnityEngine.Rendering.BlendMode.One : 1f);
            mat.SetFloat("_DstBlendAlpha", (float)dst);
            mat.SetFloat("_ZWrite", transparent ? 0f : 1f);
            mat.SetOverrideTag("RenderType", transparent ? "Transparent" : "Opaque");
            if (transparent) mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            else mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.renderQueue = (int)(transparent ? UnityEngine.Rendering.RenderQueue.Transparent : UnityEngine.Rendering.RenderQueue.Geometry);
            EditorUtility.SetDirty(mat);
            return mat;
        }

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

                // Island bar: put back on a checkpoint after falling into the pond (wired below, once PlayerKnockdown exists).
                var waterRespawn = root.AddComponent<PlayerWaterRespawn>();
                waterRespawn.enabled = false;

                // Cheat: F7 teleports to the next bar (owner-only, wired below).
                var barCheat = root.AddComponent<PlayerBarTeleportCheat>();
                barCheat.enabled = false;

                var net = root.AddComponent<PlayerNetwork>();
                so = new SerializedObject(net);
                var ownerOnly = so.FindProperty("ownerOnly");
                ownerOnly.arraySize = 4;
                ownerOnly.GetArrayElementAtIndex(0).objectReferenceValue = move;
                ownerOnly.GetArrayElementAtIndex(1).objectReferenceValue = drunkenness;
                ownerOnly.GetArrayElementAtIndex(2).objectReferenceValue = waterRespawn;
                ownerOnly.GetArrayElementAtIndex(3).objectReferenceValue = barCheat;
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

                so = new SerializedObject(waterRespawn);
                so.FindProperty("controller").objectReferenceValue = cc;
                so.FindProperty("networkTransform").objectReferenceValue = nt;
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.ApplyModifiedPropertiesWithoutUndo();

                so = new SerializedObject(barCheat);
                so.FindProperty("controller").objectReferenceValue = cc;
                so.FindProperty("networkTransform").objectReferenceValue = nt;
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.ApplyModifiedPropertiesWithoutUndo();

                // Splash when anyone falls into the island pond: runs on every client, not owner-only.
                var waterSplash = root.AddComponent<PlayerWaterSplash>();
                so = new SerializedObject(waterSplash);
                so.FindProperty("particleMaterial").objectReferenceValue = PeeMaterial("M_WaterSplash", "Universal Render Pipeline/Particles/Unlit", true);
                so.ApplyModifiedPropertiesWithoutUndo();

                var drinking =root.AddComponent<PlayerDrinking>();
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

                NpcPrefabBuilder.AddHitReaction(root, animator);
                var hits = root.AddComponent<PlayerHits>();
                so = new SerializedObject(hits);
                so.FindProperty("vitals").objectReferenceValue = vitals;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.ApplyModifiedPropertiesWithoutUndo();

                var inventory = root.AddComponent<PlayerInventory>();
                so = new SerializedObject(inventory);
                so.FindProperty("actions").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                var db = AssetDatabase.LoadAssetAtPath<ItemDatabase>(ItemPrefabBuilder.DatabasePath) ?? ItemPrefabBuilder.Build();
                so.FindProperty("database").objectReferenceValue = db;
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("grip").objectReferenceValue = AddGrip(animator, true);
                so.FindProperty("leftGrip").objectReferenceValue = AddGrip(animator, false);
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("drinking").objectReferenceValue = drinking;
                so.FindProperty("darts").objectReferenceValue = darts;
                so.ApplyModifiedPropertiesWithoutUndo();
                // What a drink leaves behind (DrinkData.Empty) goes into the inventory.
                so = new SerializedObject(drinking);
                so.FindProperty("inventory").objectReferenceValue = inventory;
                so.ApplyModifiedPropertiesWithoutUndo();

                var wallet = root.AddComponent<PlayerWallet>();
                root.AddComponent<PlayerPersistence>();

                // Cheat: +/- change the money by $10 (editor / development builds; the owner asks, the server pays).
                var moneyCheat = root.AddComponent<PlayerMoneyCheat>();
                so = new SerializedObject(moneyCheat);
                so.FindProperty("wallet").objectReferenceValue = wallet;
                so.ApplyModifiedPropertiesWithoutUndo();

                var interactor = root.AddComponent<PlayerInteractor>();
                so = new SerializedObject(interactor);
                so.FindProperty("actions").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("drinking").objectReferenceValue = drinking;
                so.FindProperty("darts").objectReferenceValue = darts;
                so.ApplyModifiedPropertiesWithoutUndo();

                // Tractor beams (the flying saucer): being carried off, and pulling others free.
                var abduction = root.AddComponent<PlayerAbduction>();
                so = new SerializedObject(abduction);
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("controller").objectReferenceValue = cc;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("pullDuration").floatValue = CharacterSetup.PullDuration;
                so.ApplyModifiedPropertiesWithoutUndo();

                // V: peeing (stream, puddle, mosaic over the crotch, sounds).
                var pee = root.AddComponent<PlayerPee>();
                so = new SerializedObject(pee);
                so.FindProperty("actions").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("vitals").objectReferenceValue = vitals;
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("drinking").objectReferenceValue = drinking;
                so.FindProperty("darts").objectReferenceValue = darts;
                so.FindProperty("streamMaterial").objectReferenceValue = PeeMaterial("M_PeeStream", "Universal Render Pipeline/Particles/Unlit", true);
                so.FindProperty("puddleMaterial").objectReferenceValue = PeeMaterial("M_PeePuddle", "Universal Render Pipeline/Unlit", true);
                so.FindProperty("censorMaterial").objectReferenceValue = PeeMaterial("M_PeeCensor", "Universal Render Pipeline/Unlit", false);
                so.ApplyModifiedPropertiesWithoutUndo();
                // The hands to the fly in the Pee layer's IK pass.
                var peeIk = animator.gameObject.AddComponent<PeeHandIK>();
                so = new SerializedObject(peeIk);
                so.FindProperty("pee").objectReferenceValue = pee;
                so.ApplyModifiedPropertiesWithoutUndo();

                // The police: fines, arrests, prison sentence (ILawbreaker).
                var law = root.AddComponent<PlayerLaw>();
                so = new SerializedObject(law);
                so.FindProperty("controller").objectReferenceValue = cc;
                so.FindProperty("networkTransform").objectReferenceValue = nt;
                so.FindProperty("movement").objectReferenceValue = move;
                so.FindProperty("knockdown").objectReferenceValue = knockdown;
                so.FindProperty("abduction").objectReferenceValue = abduction;
                so.FindProperty("pee").objectReferenceValue = pee;
                so.FindProperty("wallet").objectReferenceValue = wallet;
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
        /// The beer mug shown in the left hand while drinking (the Mixamo "Drinking" clip drinks with the
        /// left hand; hidden, PlayerDrinking shows it), plus DrinkHandIK, which brings it to the mouth.
        /// The grip is measured on the Drink clip's first frame, where the fingers are curled round a
        /// cup: the mug's axis runs along the knuckles (ring to index, so the thumb side is up) and
        /// its centre is the middle of the curled fingers.
        /// </summary>
        internal static GameObject AddHeldMug(Animator animator, Vector3? mouthFromHead = null)
        {
            Vector3 mouthOffset = mouthFromHead ?? MouthFromHead;
            Transform hand = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            if (hand == null) { Debug.LogWarning("[PlayerPrefabBuilder] No LeftHand bone; no mug in the hand."); return null; }
            var holder = new GameObject("HeldMug").transform;
            holder.SetParent(hand, false);
            // The bone may be scaled (FBX units); keep the mug at its real size.
            Vector3 s = hand.lossyScale;
            holder.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
            if (!DrinkPrefabBuilder.AddMugModel(holder, out float mugHeight, "Mug"))
                Debug.LogWarning("[PlayerPrefabBuilder] No beer mug mesh in Town.fbx; the hand is empty.");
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
                    mouthLocal = Quaternion.Inverse(head.rotation) * player.TransformDirection(mouthOffset); // rotation only, like DrinkHandIK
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
            if (!Fist(animator, false, out Vector3 centre, out Vector3 up, out _)) return false;
            mug.SetPositionAndRotation(centre - up * (mugHeight * GripHeight), Quaternion.FromToRotation(Vector3.up, up));
            return true;
        }

        /// <summary>
        /// The fist as the hand is posed now: <paramref name="centre"/> the middle of the curled fingers
        /// at the height of the knuckles, <paramref name="up"/> along the knuckles from the little-finger
        /// side to the index (the way a held handle leaves the fist past the thumb), <paramref name="palm"/>
        /// from the hand bone towards the fingers.
        /// </summary>
        static bool Fist(Animator animator, bool right, out Vector3 centre, out Vector3 up, out Vector3 palm)
        {
            centre = up = palm = default;
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            HumanBodyBones S(HumanBodyBones left, HumanBodyBones r) => right ? r : left;
            Transform index = B(S(HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal));
            Transform ring = B(S(HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal)) ?? B(S(HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal));
            Transform hand = B(S(HumanBodyBones.LeftHand, HumanBodyBones.RightHand));
            if (index == null || ring == null || hand == null) return false;
            var curled = right
                ? new[]
                {
                    HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
                    HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
                    HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
                    HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
                }
                : new[]
                {
                    HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
                    HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
                    HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
                    HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
                };
            int n = 0;
            foreach (var b in curled)
                if (B(b) != null) { centre += B(b).position; n++; }
            if (n < 3) return false;
            centre /= n;

            up = (index.position - ring.position).normalized;
            Vector3 knuckles = (index.position + ring.position) * 0.5f;
            centre -= up * Vector3.Dot(centre - knuckles, up); // at the height of the knuckles
            palm = (knuckles - hand.position).normalized;
            return true;
        }

        /// <summary>
        /// Where a handle lies in the hand as it is posed now: <paramref name="centre"/> 70% of the way
        /// from the wrist to the knuckles, moved towards the side the fingers curl to (the palm) by a
        /// quarter of the hand's length; <paramref name="up"/> along the knuckles (little finger side →
        /// index); <paramref name="forward"/> wrist → knuckles.
        /// </summary>
        static bool Palm(Animator animator, bool right, out Vector3 centre, out Vector3 up, out Vector3 forward)
        {
            centre = up = forward = default;
            Transform B(HumanBodyBones l, HumanBodyBones r) => animator.GetBoneTransform(right ? r : l);
            Transform hand = B(HumanBodyBones.LeftHand, HumanBodyBones.RightHand);
            Transform index = B(HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal);
            Transform middle = B(HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal);
            Transform ring = B(HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal) ?? middle;
            if (hand == null || index == null || ring == null) return false;
            Vector3 knuckles = middle != null ? (index.position + middle.position + ring.position) / 3f : (index.position + ring.position) * 0.5f;
            Vector3 along = knuckles - hand.position;
            float length = along.magnitude;
            forward = along / length;
            up = (index.position - ring.position).normalized;

            // The palm side: where the curled finger tips are, off the line of the hand.
            Vector3 tips = Vector3.zero;
            int n = 0;
            foreach (var b in right
                ? new[] { HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal }
                : new[] { HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal })
            {
                var t = animator.GetBoneTransform(b);
                if (t != null) { tips += t.position; n++; }
            }
            Vector3 palmSide = Vector3.Cross(forward, up) * (right ? 1f : -1f); // fallback if the fingers are straight
            if (n > 0)
            {
                Vector3 off = Vector3.ProjectOnPlane(tips / n - knuckles, forward);
                off = Vector3.ProjectOnPlane(off, up);
                if (off.magnitude > 0.01f) palmSide = off.normalized;
            }
            centre = hand.position + along * 0.7f + palmSide * (length * 0.25f);
            return true;
        }

        /// <summary>
        /// "RightHandGrip" / "LeftHandGrip" under the hand bone: where a held item sits (PlayerInventory),
        /// measured on the first frame of MeleeIdle, where both fists hold the weapon. The origin is
        /// in the palm just behind the knuckles, a little towards the curled fingers (where a handle
        /// lies across the hand, not at the fingertips); +Y runs along the knuckles towards the index.
        /// A two-handed item is aimed from one grip to the other at runtime. Unscaled whatever the
        /// bone's scale.
        /// </summary>
        internal static Transform AddGrip(Animator animator, bool right)
        {
            Transform hand = animator.isHuman ? animator.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand) : null;
            if (hand == null) { Debug.LogWarning("[PlayerPrefabBuilder] No hand bone; items are not shown in the hand."); return null; }
            var grip = new GameObject(right ? "RightHandGrip" : "LeftHandGrip").transform;
            grip.SetParent(hand, false);
            Vector3 s = hand.lossyScale;
            grip.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);

            var clip = CharacterSetup.LoadClip(CharacterSetup.MeleeIdleClip);
            bool fitted = false;
            AnimationMode.StartAnimationMode();
            try
            {
                if (clip != null)
                {
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(animator.gameObject, clip, 0f);
                    AnimationMode.EndSampling();
                }
                if (Palm(animator, right, out Vector3 centre, out Vector3 up, out Vector3 forward))
                {
                    grip.SetPositionAndRotation(centre, Quaternion.LookRotation(Vector3.ProjectOnPlane(forward, up), up));
                    fitted = true;
                }
            }
            finally
            {
                AnimationMode.StopAnimationMode();
            }
            if (!fitted)
            {
                Debug.LogWarning("[PlayerPrefabBuilder] No right finger bones; held items sit at the palm without a measured grip.");
                grip.localPosition = new Vector3(0f, 0.05f, 0f);
                grip.localRotation = Quaternion.identity;
            }
            return grip;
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
