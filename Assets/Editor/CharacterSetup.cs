using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Import settings for the player character and its Mixamo animations, and the Animator
    /// Controller that ties them together.
    ///
    /// Assets/Art/Characters/Mariner/Mariner.fbx: rigged in Blender (Art/Blender/Mariner.blend,
    ///   export_mariner_fbx.py), bone names follow Unity's humanoid names, imported as Humanoid.
    /// Assets/Art/Characters/Animations/*.fbx: Mixamo clips downloaded "FBX for Unity, Without Skin";
    ///   each file is imported as Humanoid with its own avatar and the clip is renamed after the file.
    ///   Idle, Walk, Run and Fall loop; locomotion is expected to be "In Place".
    ///   GetUpBack / GetUpFront ("Getting Up" from back / stomach) are played by PlayerKnockdown.
    ///   MeleeHorizontal / MeleeIdle (Mixamo axe set, one-handed) and Throw ("Throwing An Object From A
    ///   Standard Pose") are the items' animations (PlayerInventory, upper-body Item layer).
    ///
    /// Assets/Art/Characters/Bartender/Bartender.fbx: the bar NPC, rigged the same way
    ///   (Art/Blender/Bartender.blend, export_bartender_fbx.py); Bartender.controller only plays Idle.
    /// Assets/Art/Characters/{Townsfolk,Police}/*.fbx: the walking NPCs (see NpcModels), rigged the same
    ///   way by rig_meshy_character.py; they use Mariner.controller (only Speed changes).
    ///
    /// GoldenMile > Build Character Animator rebuilds Mariner.controller and Bartender.controller
    /// (TownSceneBuilder calls it too).
    /// </summary>
    class CharacterSetup : AssetPostprocessor
    {
        public const string CharacterDir = "Assets/Art/Characters/Mariner";
        public const string ModelPath = CharacterDir + "/Mariner.fbx";
        public const string ControllerPath = CharacterDir + "/Mariner.controller";
        public const string BartenderDir = "Assets/Art/Characters/Bartender";
        public const string BartenderModelPath = BartenderDir + "/Bartender.fbx";
        public const string BartenderControllerPath = BartenderDir + "/Bartender.controller";

        /// <summary>
        /// Townsfolk NPCs that wander the town (NpcPrefabBuilder). Each is
        /// Assets/Art/Characters/{name}/{name}.fbx, rigged by Art/Blender/rig_meshy_character.py.
        /// </summary>
        public static readonly string[] Townsfolk = { "Elder", "Grandma", "Skater", "Streetwise" };
        /// <summary>
        /// Police officers who walk the beat alone (PoliceBuilder, PolicePatrol); not townsfolk, but the
        /// same kind of model (Assets/Art/Characters/{name}/{name}.fbx, rig_meshy_character.py).
        /// </summary>
        public static readonly string[] Police = { "OfficerDonut", "PoliceOfficer" };
        /// <summary>
        /// Models of the street hooligans (HooliganBuilder, Hooligan): townsfolk models, which also stroll
        /// the town as ordinary people; their gangs get their own prefabs.
        /// </summary>
        public static readonly string[] Hooligans = { "Skater", "Streetwise" };
        /// <summary>Every Meshy NPC model, whatever its role: imported, given its material and retarget-checked alike.</summary>
        public static IEnumerable<string> NpcModels => Townsfolk.Concat(Police);
        public static string TownsfolkModelPath(string name) => $"Assets/Art/Characters/{name}/{name}.fbx";

        // Character models: the FBX, its material name (also the .mat asset next to it) and the albedo.
        static readonly (string model, string material, string albedo)[] Characters = new[]
        {
            (ModelPath, "M_Mariner", CharacterDir + "/Mariner_Albedo.png"),
            (BartenderModelPath, "M_Bartender", BartenderDir + "/Bartender_Albedo.png"),
        }.Concat(NpcModels.Select(n => (TownsfolkModelPath(n), "M_" + n, $"Assets/Art/Characters/{n}/{n}_Albedo.png"))).ToArray();
        const string AnimDir = "Assets/Art/Characters/Animations";
        static readonly string[] LoopingClips = { "Idle", "Walk", "Run", "Fall", "Abducted", "DrunkIdle", "DrunkIdle1", "WalkDrunk0", "WalkDrunk1", "WalkDrunk2", "WalkDrunk3", MeleeIdleClip,
            "GrandmaIdle", "GrandmaWalk", "ShakeFist",
            "SitIdle", "SitLook", "SitTalk", "SitCheer", "SitClap", "SitAngry", "SitYell" };

        public const string PatronControllerPath = "Assets/Art/Characters/Patron.controller";

        // Anti-alcohol patrol grannies (GrandmaPatrol, PatrolGrandma.controller). GrandmaIdle / GrandmaWalk:
        // Mixamo "Old Man Idle" / "Old Man Walk" (slow shuffle, In Place); ShakeFist: "Shake Fist";
        // CaneStrike: "Standing Melee Attack Downward" (one-handed axe, right hand), cut to start as the arm
        // goes up, the blow lands at CaneStrikeImpact. Ground speeds of the in-place walks at humanScale 1
        // (m/s, measured from the planted foot): the builder retimes them for the granny's size.
        public const string PatrolControllerPath = "Assets/Art/Characters/Grandma/PatrolGrandma.controller";
        public const float CaneStrikeFirst = 6f, CaneStrikeLast = 50f, CaneStrikeImpact = 26f, CaneStrikeSpeed = 1.3f;
        public static float CaneStrikeDuration => (CaneStrikeLast - CaneStrikeFirst) / ClipFrameRate / CaneStrikeSpeed;
        public static float CaneStrikeImpactTime => (CaneStrikeImpact - CaneStrikeFirst) / ClipFrameRate / CaneStrikeSpeed;
        // Street hooligans (Hooligan, Hooligan.controller): the stick is swung with the player's cue clips
        // (MeleeIdle to brandish it, MeleeHorizontal to strike); beaten they run away crying with the generated
        // HooliganCry pose (hands over the face) on the upper body.
        public const string HooliganControllerPath = "Assets/Art/Characters/Hooligan/Hooligan.controller";
        public const float GrandmaWalkClipSpeed = 0.33f, WalkClipSpeed = 1.4f, RunClipSpeed = 2.75f;

        // Drunk walks, from slightly tipsy to barely standing (Mixamo "Drunk Walking" variants, In Place);
        // index i plays at PlayerDrunkenness.DrunkLevels[i]. Standing: Idle up to level 0, DrunkIdle at
        // level 1, DrunkIdle1 (more drunk) from level 2.
        static readonly string[] DrunkWalkClips = { "WalkDrunk0", "WalkDrunk1", "WalkDrunk2", "WalkDrunk3" };
        // Upper-body layer that plays Drink (Mixamo "Drinking") over the locomotion; PlayerDrinking.
        public const string UpperBodyMaskPath = CharacterDir + "/UpperBody.mask";
        const float JumpFirstFrame = 12f; // bottom of the crouch; the feet leave the ground at ~16

        // Item clips (frames of the 30 fps Mixamo takes, Unity counts from 0). Melee: Mixamo "Standing Melee
        // Attack Horizontal" (right to left, one-handed axe), cut to start with the arm already raised, so the
        // blow lands almost at once (SwingImpact, the fastest hand), then the follow-through; MeleeIdle
        // ("Standing Idle" with the axe) is the stance while a melee item is in the hand. Throw: the ball
        // leaves the hand at ThrowRelease. Played faster (state speed). ItemPrefabBuilder turns these into
        // ItemData.UseDuration / ActionTime.
        public const string MeleeClip = "MeleeHorizontal", MeleeIdleClip = "MeleeIdle";
        public const float SwingFirst = 19f, SwingLast = 52f, SwingImpact = 29f, SwingSpeed = 1.25f;
        public const float ThrowFirst = 0f, ThrowLast = 52f, ThrowRelease = 26f, ThrowSpeed = 1.3f;
        public const float ClipFrameRate = 30f;
        public static float SwingDuration => (SwingLast - SwingFirst) / ClipFrameRate / SwingSpeed;
        public static float SwingImpactTime => (SwingImpact - SwingFirst) / ClipFrameRate / SwingSpeed;
        public static float ThrowDuration => (ThrowLast - ThrowFirst) / ClipFrameRate / ThrowSpeed;
        public static float ThrowReleaseTime => (ThrowRelease - ThrowFirst) / ClipFrameRate / ThrowSpeed;

        // Get-up clips. They are trimmed to the movement in Mixamo already, so the whole take is used.
        static readonly string[] GetUpClips = { "GetUpBack", "GetUpFront" };

        // The flying saucer. Abducted: Mixamo "Floating" (flailing in the air), looped while a tractor beam
        // has the character. PullFree: Mixamo "Pulling A Rope" (14 s of it), cut to two heaves, played on the
        // upper body by whoever pulls a victim out of the beam (PlayerAbduction).
        public const float PullFirst = 20f, PullLast = 62f, PullSpeed = 1.2f;
        public static float PullDuration => (PullLast - PullFirst) / ClipFrameRate / PullSpeed;

        // Peeing (PlayerPee): GrandmaIdle again (Mixamo "Old Man Idle": hunched, looking down), looped on the whole body while
        // the Peeing bool is set; PeeHandIK brings the hands to the fly in the layer's IK pass.
        public const string PeeClip = "GrandmaIdle";

        // Speeds (m/s) at which the blend tree shows each clip; ThirdPersonPlayer feeds real speed,
        // so these must equal its walkSpeed / sprintSpeed.
        public const float WalkSpeed = 2.5f, RunSpeed = 5.5f;
        // Playback rate of the walk clips (sober and drunk) in the blend tree: they were tuned
        // for 2 m/s, so at WalkSpeed the steps are quickened to keep up with the ground.
        public const float WalkTimeScale = WalkSpeed / 2f;

        // Bump when the import settings below change, so Unity reimports the models.
        public override uint GetVersion() => 9;

        /// <summary>
        /// Mixamo X Bot in T-pose (Mixamo Characters > X Bot, "FBX for Unity", T-pose, with skin).
        /// The clips are downloaded without skin, so each file has no bind pose and Unity would build
        /// its avatar from the clip's first frame: every clip then carries its own "neutral" pose
        /// (in Walk the left foot is 26 degrees off the right), which is added to every frame on
        /// retargeting. All clips copy this avatar instead.
        /// </summary>
        public const string ClipAvatarModelPath = "Assets/Art/Characters/XBot/XBot.fbx";

        static bool IsCharacter(string path) => Characters.Any(c => c.model == path);
        static bool IsAnimation(string path) => path.StartsWith(AnimDir + "/") && path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (assetPath == ClipAvatarModelPath)
            {
                var xbot = (ModelImporter)assetImporter;
                xbot.animationType = ModelImporterAnimationType.Human;
                xbot.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                xbot.importAnimation = false;
                xbot.materialImportMode = ModelImporterMaterialImportMode.None;
                xbot.importCameras = xbot.importLights = false;
                return;
            }
            if (!IsCharacter(assetPath) && !IsAnimation(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            if (IsAnimation(assetPath))
            {
                // Reimported when the X Bot changes (or first appears).
                context.DependsOnArtifact(ClipAvatarModelPath);
                var clipAvatar = AssetDatabase.LoadAllAssetsAtPath(ClipAvatarModelPath).OfType<Avatar>().FirstOrDefault();
                if (clipAvatar != null && clipAvatar.isHuman)
                {
                    importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    importer.sourceAvatar = clipAvatar;
                }
                else
                    Debug.LogWarning($"{ClipAvatarModelPath} is missing: {assetPath} gets an avatar from its first frame, and the retargeted pose will be off.");
            }
            if (IsCharacter(assetPath))
            {
                importer.importAnimation = false;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
                importer.importCameras = importer.importLights = false;
                importer.humanDescription = FreshHumanDescription(assetPath);
            }
            else
            {
                importer.importAnimation = true;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
            }
        }

        // The 21 body bones of the Blender rigs, named after Unity's humanoid bones.
        static readonly string[] RigBones =
        {
            "Hips", "Spine", "Chest", "Neck", "Head",
            "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
            "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand",
            "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes",
            "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes",
        };

        // Finger bones (Art/Blender/add_fingers.py): the humanoid finger names without spaces, e.g.
        // "LeftIndexProximal" for "Left Index Proximal". Only the ones the model has are mapped (the
        // Mariner has no little finger).
        static readonly string[] FingerHumanNames = HumanTrait.BoneName
            .Where(n => n.StartsWith("Left ") || n.StartsWith("Right "))
            .Where(n => n.EndsWith(" Proximal") || n.EndsWith(" Intermediate") || n.EndsWith(" Distal"))
            .ToArray();

        /// <summary>Whether the model file names a node <paramref name="bone"/> (FBX keeps node names as plain ASCII).</summary>
        static bool HasNode(byte[] fbx, string bone)
        {
            var name = System.Text.Encoding.ASCII.GetBytes(bone);
            for (int i = 0; i + name.Length < fbx.Length; i++)
            {
                int k = 0;
                while (k < name.Length && fbx[i + k] == name[k]) k++;
                // Whole name only: "LeftIndexProximal" must not match inside a longer name.
                if (k == name.Length && !char.IsLetterOrDigit((char)fbx[i + k]) && (i == 0 || !char.IsLetterOrDigit((char)fbx[i - 1])))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Bone mapping with an empty skeleton, so the avatar takes its T-pose from the model as it
        /// is now. Otherwise the importer keeps the skeleton pose saved in the .meta at the first
        /// import, and a model re-rigged in Blender (bones moved or turned) is retargeted against
        /// its old bind pose: e.g. the feet turn out twice as far.
        /// </summary>
        static HumanDescription FreshHumanDescription(string modelPath)
        {
            var fbx = File.ReadAllBytes(modelPath);
            var bones = RigBones.Select(b => (bone: b, human: b))
                .Concat(FingerHumanNames.Select(h => (bone: h.Replace(" ", ""), human: h)).Where(f => HasNode(fbx, f.bone)));
            return new HumanDescription
            {
                human = bones.Select(b => new HumanBone { boneName = b.bone, humanName = b.human, limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                skeleton = new SkeletonBone[0],
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
            };
        }

        void OnPreprocessAnimation()
        {
            if (!IsAnimation(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            string name = Path.GetFileNameWithoutExtension(assetPath);
            bool loop = LoopingClips.Contains(name);
            var clips = importer.defaultClipAnimations;
            foreach (var clip in clips)
            {
                clip.name = name;
                clip.loopTime = loop;
                clip.loopPose = loop;
                // Root motion is not used: the CharacterController moves the player.
                clip.lockRootRotation = true;
                clip.lockRootHeightY = true;
                clip.lockRootPositionXZ = true;
                if (name == "Jump")
                {
                    // Mixamo "Jumping Up": skip the long crouch (the physics jump starts at once)
                    // and leave its vertical travel to root motion, which is discarded, so the
                    // CharacterController alone decides the height.
                    clip.firstFrame = Mathf.Max(clip.firstFrame, JumpFirstFrame);
                    clip.lockRootHeightY = false;
                }
                if (GetUpClips.Contains(name))
                {
                    // Mixamo "Getting Up": turning and travel stay root motion, which
                    // PlayerKnockdown applies to the root while getting up, so the body ends
                    // standing on the root and the blend to Locomotion does not slide it.
                    clip.lockRootRotation = false;
                    clip.lockRootPositionXZ = false;
                }
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
                if (name == "Throw") { clip.firstFrame = ThrowFirst; clip.lastFrame = ThrowLast; }
                if (name == MeleeClip) { clip.firstFrame = SwingFirst; clip.lastFrame = SwingLast; }
                if (name == "CaneStrike") { clip.firstFrame = CaneStrikeFirst; clip.lastFrame = CaneStrikeLast; }
                if (name == "PullFree") { clip.firstFrame = PullFirst; clip.lastFrame = PullLast; }
            }
            importer.clipAnimations = clips;
        }

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Any(p => Characters.Any(c => c.albedo == p)))
                EditorApplication.delayCall += SetupMaterial;
        }

        /// <summary>URP Lit materials with the Meshy albedo, remapped onto each character model.</summary>
        [MenuItem("GoldenMile/Setup Character Material")]
        public static void SetupMaterial()
        {
            foreach (var (model, material, albedo) in Characters) SetupMaterial(model, material, albedo);
        }

        static void SetupMaterial(string modelPath, string materialName, string albedoPath)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
            if (tex == null || !File.Exists(modelPath)) return;

            string materialPath = Path.GetDirectoryName(modelPath).Replace('\\', '/') + "/" + materialName + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, materialPath);
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", 0.15f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();

            var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), materialName);
            if (importer.GetExternalObjectMap().TryGetValue(id, out var current) && current == mat) return;
            importer.AddRemap(id, mat);
            importer.SaveAndReimport();
        }

        /// <summary>
        /// An empty controller at the path (one empty Base Layer). An existing asset is emptied
        /// in place, not deleted and recreated: deleting it destroys the object that loaded
        /// prefabs and scenes point at, and their Animators are left without a controller
        /// until the editor reloads them.
        /// </summary>
        static AnimatorController ResetController(string path)
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (ctrl == null) return AnimatorController.CreateAnimatorControllerAtPath(path);
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(path))
                if (sub != null && sub != ctrl) Object.DestroyImmediate(sub, true);
            ctrl.parameters = new AnimatorControllerParameter[0];
            ctrl.layers = new AnimatorControllerLayer[0];
            ctrl.AddLayer("Base Layer");
            return ctrl;
        }

        public static AnimationClip LoadClip(string name)
        {
            return AssetDatabase.LoadAllAssetsAtPath($"{AnimDir}/{name}.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => c.name == name)
                ?? AssetDatabase.LoadAllAssetsAtPath($"{AnimDir}/{name}.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        }

        /// <summary>The clip <paramref name="clip"/> of the file <paramref name="file"/>.fbx (a file with several clips).</summary>
        public static AnimationClip LoadClip(string file, string clip)
        {
            return AssetDatabase.LoadAllAssetsAtPath($"{AnimDir}/{file}.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => c.name == clip);
        }

        /// <summary>
        /// Locomotion blend tree on Speed (Idle / Walk / Run); leaving the ground goes to Jump
        /// when VerticalSpeed is positive and to Fall otherwise. Only bools and floats, no
        /// triggers, so NetworkAnimator replicates everything (also to late joiners).
        /// Missing clips are skipped with a warning.
        /// </summary>
        [MenuItem("GoldenMile/Build Character Animator")]
        public static AnimatorController BuildController()
        {
            SetupMaterial();
            AnimationClip idle = LoadClip("Idle"), walk = LoadClip("Walk"), run = LoadClip("Run"),
                jump = LoadClip("Jump"), fall = LoadClip("Fall");
            foreach (var (n, c) in new[] { ("Idle", idle), ("Walk", walk), ("Run", run), ("Jump", jump), ("Fall", fall) })
                if (c == null) Debug.LogWarning($"[CharacterSetup] {AnimDir}/{n}.fbx is missing; the {n} state will be empty.");

            var ctrl = ResetController(ControllerPath);
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Grounded", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("VerticalSpeed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Drunk", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Drinking", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("HoldMelee", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Swinging", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Throwing", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Abducted", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Pulling", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Peeing", AnimatorControllerParameterType.Bool);
            // A townsperson on a bar seat (BarSitter): Seated plus the int Activity, in PatronMood.Activity's order.
            ctrl.AddParameter("Seated", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Activity", AnimatorControllerParameterType.Int);
            ctrl.parameters = ctrl.parameters.Select(p => { if (p.name == "Grounded") p.defaultBool = true; return p; }).ToArray();

            // IK pass on the base layer for PatronHead (the seated head turning); every other OnAnimatorIK user
            // (DrinkHandIK, PeeHandIK) filters by its own layer, so players are unaffected.
            var baseLayers = ctrl.layers;
            baseLayers[0].iKPass = true;
            ctrl.layers = baseLayers;

            var sm = ctrl.layers[0].stateMachine;
            var tree = new BlendTree { name = "Locomotion", blendType = BlendTreeType.Simple1D, blendParameter = "Speed", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, ctrl);

            // Idle and Walk are each a tree on Drunk (PlayerDrunkenness sets it to one of its
            // DrunkLevels, so normally exactly one clip plays). Run stays sober.
            float[] levels = GoldenMile.Player.PlayerDrunkenness.DrunkLevels;
            AnimationClip drunkIdle = LoadClip("DrunkIdle"), drunkIdle1 = LoadClip("DrunkIdle1");
            var idleTree = DrunkTree(ctrl, "Idle", idle, new[] { (idle, levels[0]), (drunkIdle, levels[1]), (drunkIdle1, levels[2]) });
            var walkTree = DrunkTree(ctrl, "Walk", walk, DrunkWalkClips.Select((n, i) => (LoadClip(n), levels[i])).ToArray());
            if (walkTree is BlendTree wt) SetTimeScale(wt, WalkTimeScale);
            if (idleTree) tree.AddChild(idleTree, 0f);
            if (walkTree) tree.AddChild(walkTree, WalkSpeed);
            if (run) tree.AddChild(run, RunSpeed);
            // A lone walk clip (no drunk variants) gets its time scale as a child of Locomotion.
            if (walkTree is AnimationClip) SetTimeScale(tree, WalkTimeScale, walkTree);

            var locomotion = sm.AddState("Locomotion", new Vector3(300, 0));
            locomotion.motion = tree;
            sm.defaultState = locomotion;
            var jumpState = sm.AddState("Jump", new Vector3(300, 120));
            jumpState.motion = jump;
            var fallState = sm.AddState("Fall", new Vector3(560, 60));
            fallState.motion = fall;

            var t = locomotion.AddTransition(jumpState);
            t.hasExitTime = false; t.duration = 0.1f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "Grounded");
            t.AddCondition(AnimatorConditionMode.Greater, 0.1f, "VerticalSpeed");

            t = locomotion.AddTransition(fallState);
            t.hasExitTime = false; t.duration = 0.2f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "Grounded");
            t.AddCondition(AnimatorConditionMode.Less, 0.1f, "VerticalSpeed");

            t = jumpState.AddTransition(fallState);
            t.hasExitTime = true; t.exitTime = 0.85f; t.duration = 0.2f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "Grounded");

            t = jumpState.AddTransition(locomotion);
            t.hasExitTime = true; t.exitTime = 0.3f; t.duration = 0.15f;
            t.AddCondition(AnimatorConditionMode.If, 0, "Grounded");

            t = fallState.AddTransition(locomotion);
            t.hasExitTime = false; t.duration = 0.15f;
            t.AddCondition(AnimatorConditionMode.If, 0, "Grounded");

            // Getting up after a knockdown (PlayerKnockdown plays them with Animator.Play, GetUpState on
            // the state reports its start and end back to it; NetworkAnimator
            // replicates the state change). No transitions lead in; each returns to Locomotion at its end.
            foreach (var (name, y) in new[] { ("GetUpBack", 240f), ("GetUpFront", 300f) })
            {
                var clip = LoadClip(name);
                if (clip == null) Debug.LogWarning($"[CharacterSetup] {AnimDir}/{name}.fbx is missing; the {name} state will be empty.");
                var getUp = sm.AddState(name, new Vector3(0, y));
                getUp.motion = clip;
                getUp.AddStateMachineBehaviour<GoldenMile.Player.GetUpState>();
                t = getUp.AddTransition(locomotion);
                // Blend into standing over the last bit of the (trimmed) movement.
                t.hasExitTime = true; t.exitTime = 0.85f; t.hasFixedDuration = true; t.duration = 0.4f;
            }

            // In a tractor beam (PlayerAbduction, NpcAbduction): flailing in the air, from any state,
            // for as long as Abducted is set.
            var abducted = LoadClip("Abducted");
            if (abducted == null) Debug.LogWarning($"[CharacterSetup] {AnimDir}/Abducted.fbx is missing; the Abducted state will be empty.");
            var abductedState = sm.AddState("Abducted", new Vector3(560, 180));
            abductedState.motion = abducted;
            var any = sm.AddAnyStateTransition(abductedState);
            any.hasExitTime = false; any.hasFixedDuration = true; any.duration = 0.3f; any.canTransitionToSelf = false;
            any.AddCondition(AnimatorConditionMode.If, 0, "Abducted");
            t = abductedState.AddTransition(locomotion);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.25f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "Abducted");

            AddSittingStates(sm, locomotion);

            // Item before Drink: drinking overrides a held stance.
            BuildItemLayer(ctrl);
            BuildDrinkLayer(ctrl);
            BuildPullLayer(ctrl);
            BuildPeeLayer(ctrl);

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            BuildBartenderController();
            return ctrl;
        }

        /// <summary>
        /// The sitting states of a townsperson on a bar seat (BarSitter), one per value of the int Activity (the clips
        /// and their order as in <see cref="BuildPatronController"/>; the Drink layer handles the sip over plain sitting):
        /// from any state while Seated and Activity is its value, back to Locomotion when Seated is cleared.
        /// </summary>
        static void AddSittingStates(AnimatorStateMachine sm, AnimatorState locomotion)
        {
            for (int i = 0; i < PatronClips.Length; i++)
            {
                var clip = LoadClip(PatronClips[i]);
                if (clip == null) Debug.LogWarning($"[CharacterSetup] {AnimDir}/{PatronClips[i]}.fbx is missing; seated townsfolk have no {PatronStates[i]} clip.");
                var state = sm.AddState("Sit" + PatronStates[i], new Vector3(820, i * 60));
                state.motion = clip;
                var any = sm.AddAnyStateTransition(state);
                any.hasExitTime = false; any.hasFixedDuration = true; any.duration = 0.4f; any.canTransitionToSelf = false;
                any.AddCondition(AnimatorConditionMode.If, 0, "Seated");
                any.AddCondition(AnimatorConditionMode.Equals, i, "Activity");
                var up = state.AddTransition(locomotion);
                up.hasExitTime = false; up.hasFixedDuration = true; up.duration = 0.4f;
                up.AddCondition(AnimatorConditionMode.IfNot, 0, "Seated");
            }
        }

        /// <summary>
        /// A 1D tree on Drunk: the sober clip at 0, then each drunk variant at its level. Missing
        /// variants are skipped with a warning; with none, the sober clip itself is returned.
        /// </summary>
        static Motion DrunkTree(AnimatorController ctrl, string name, AnimationClip sober, (AnimationClip clip, float level)[] drunk)
        {
            var present = drunk.Where(d => d.clip != null).ToArray();
            if (present.Length < drunk.Length)
                Debug.LogWarning($"[CharacterSetup] Some drunk {name} clips are missing in {AnimDir}; they are left out.");
            if (present.Length == 0) return sober;

            var t = new BlendTree { name = name, blendType = BlendTreeType.Simple1D, blendParameter = "Drunk", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(t, ctrl);
            if (sober) t.AddChild(sober, 0f);
            foreach (var (clip, level) in present) t.AddChild(clip, level);
            return t;
        }

        /// <summary>Sets the playback rate of the tree's children (only <paramref name="only"/>, if given).</summary>
        static void SetTimeScale(BlendTree tree, float timeScale, Motion only = null)
        {
            var children = tree.children;
            for (int i = 0; i < children.Length; i++)
                if (only == null || children[i].motion == only) children[i].timeScale = timeScale;
            tree.children = children;
        }

        /// <summary>
        /// Layer "Drink": override, upper body only (UpperBody.mask), so the legs keep walking.
        /// Empty (default, no motion) -> Drink while the Drinking bool is set, back when it is
        /// cleared (PlayerDrinking clears it just before the clip ends). IK pass on, for DrinkHandIK.
        /// </summary>
        static void BuildDrinkLayer(AnimatorController ctrl)
        {
            var clip = LoadClip("Drink");
            if (clip == null) { Debug.LogWarning($"[CharacterSetup] {AnimDir}/Drink.fbx is missing; no Drink layer."); return; }

            ctrl.AddLayer("Drink");
            var layers = ctrl.layers;
            var layer = layers[layers.Length - 1];
            layer.defaultWeight = 1f;
            layer.blendingMode = AnimatorLayerBlendingMode.Override;
            layer.avatarMask = UpperBodyMask();
            // DrinkHandIK (on the model) brings the mug to the mouth in this layer's IK pass.
            layer.iKPass = true;
            ctrl.layers = layers;

            var sm = layer.stateMachine;
            var empty = sm.AddState("Empty", new Vector3(300, 0));
            sm.defaultState = empty;
            var drink = sm.AddState("Drink", new Vector3(300, 120));
            drink.motion = clip;

            var t = empty.AddTransition(drink);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.25f;
            t.AddCondition(AnimatorConditionMode.If, 0, "Drinking");
            t = drink.AddTransition(empty);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.3f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "Drinking");
        }

        /// <summary>
        /// Layer "Pull" (PlayerAbduction): override, upper body only. Empty -> Pull (PullFree, two
        /// heaves on a rope) while the Pulling bool is set: pulling someone out of a tractor beam.
        /// </summary>
        static void BuildPullLayer(AnimatorController ctrl)
        {
            var clip = LoadClip("PullFree");
            if (clip == null) { Debug.LogWarning($"[CharacterSetup] {AnimDir}/PullFree.fbx is missing; no Pull layer."); return; }

            ctrl.AddLayer("Pull");
            var layers = ctrl.layers;
            var layer = layers[layers.Length - 1];
            layer.defaultWeight = 1f;
            layer.blendingMode = AnimatorLayerBlendingMode.Override;
            layer.avatarMask = UpperBodyMask();
            ctrl.layers = layers;

            var sm = layer.stateMachine;
            var empty = sm.AddState("Empty", new Vector3(300, 0));
            sm.defaultState = empty;
            var pull = sm.AddState("Pull", new Vector3(300, 120));
            pull.motion = clip;
            pull.speed = PullSpeed;

            var t = empty.AddTransition(pull);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.15f;
            t.AddCondition(AnimatorConditionMode.If, 0, "Pulling");
            t = pull.AddTransition(empty);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.25f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "Pulling");
        }

        /// <summary>
        /// Layer "Pee" (PlayerPee): override, whole body (the player stands still meanwhile, and the stance
        /// needs the pelvis and legs). Empty -> Pee (looping) while the Peeing bool is set. IK pass on, for
        /// PeeHandIK (hands to the fly).
        /// </summary>
        static void BuildPeeLayer(AnimatorController ctrl)
        {
            var clip = LoadClip(PeeClip);
            if (clip == null) { Debug.LogWarning($"[CharacterSetup] {AnimDir}/{PeeClip}.fbx is missing; no Pee layer."); return; }

            ctrl.AddLayer("Pee");
            var layers = ctrl.layers;
            var layer = layers[layers.Length - 1];
            layer.defaultWeight = 1f;
            layer.blendingMode = AnimatorLayerBlendingMode.Override;
            layer.iKPass = true;
            ctrl.layers = layers;

            var sm = layer.stateMachine;
            var empty = sm.AddState("Empty", new Vector3(300, 0));
            sm.defaultState = empty;
            var pee = sm.AddState("Pee", new Vector3(300, 120));
            pee.motion = clip;

            var t = empty.AddTransition(pee);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.35f;
            t.AddCondition(AnimatorConditionMode.If, 0, "Peeing");
            t = pee.AddTransition(empty);
            t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.4f;
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "Peeing");
        }

        /// <summary>
        /// Layer "Item" (PlayerInventory): override, upper body only, so the legs keep walking.
        /// Empty -> Ready (MeleeIdle, the stance with a cue) while HoldMelee; Swing while Swinging,
        /// Throw while Throwing (PlayerInventory clears them just before the clip ends). Bools only, so
        /// NetworkAnimator replicates them.
        /// </summary>
        static void BuildItemLayer(AnimatorController ctrl)
        {
            AnimationClip swing = LoadClip(MeleeClip), ready = LoadClip(MeleeIdleClip), throwClip = LoadClip("Throw");
            if (swing == null || throwClip == null) { Debug.LogWarning($"[CharacterSetup] {AnimDir}/{MeleeClip}.fbx, {MeleeIdleClip}.fbx or Throw.fbx is missing; no Item layer."); return; }

            ctrl.AddLayer("Item");
            var layers = ctrl.layers;
            var layer = layers[layers.Length - 1];
            layer.defaultWeight = 1f;
            layer.blendingMode = AnimatorLayerBlendingMode.Override;
            layer.avatarMask = UpperBodyMask();
            ctrl.layers = layers;

            var sm = layer.stateMachine;
            var empty = sm.AddState("Empty", new Vector3(300, 0));
            sm.defaultState = empty;
            var readyState = sm.AddState("Ready", new Vector3(560, 0));
            readyState.motion = ready;
            var swingState = sm.AddState("Swing", new Vector3(560, 120));
            swingState.motion = swing;
            swingState.speed = SwingSpeed;
            var throwState = sm.AddState("Throw", new Vector3(300, 120));
            throwState.motion = throwClip;
            throwState.speed = ThrowSpeed;

            AnimatorStateTransition T(AnimatorState from, AnimatorState to, float duration)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = false; t.hasFixedDuration = true; t.duration = duration;
                return t;
            }
            T(empty, swingState, 0.08f).AddCondition(AnimatorConditionMode.If, 0, "Swinging");
            T(readyState, swingState, 0.06f).AddCondition(AnimatorConditionMode.If, 0, "Swinging");
            T(empty, throwState, 0.15f).AddCondition(AnimatorConditionMode.If, 0, "Throwing");
            T(readyState, throwState, 0.15f).AddCondition(AnimatorConditionMode.If, 0, "Throwing");
            T(empty, readyState, 0.25f).AddCondition(AnimatorConditionMode.If, 0, "HoldMelee");
            T(readyState, empty, 0.25f).AddCondition(AnimatorConditionMode.IfNot, 0, "HoldMelee");
            var s2r = T(swingState, readyState, 0.3f);
            s2r.AddCondition(AnimatorConditionMode.IfNot, 0, "Swinging");
            s2r.AddCondition(AnimatorConditionMode.If, 0, "HoldMelee");
            var s2e = T(swingState, empty, 0.3f);
            s2e.AddCondition(AnimatorConditionMode.IfNot, 0, "Swinging");
            s2e.AddCondition(AnimatorConditionMode.IfNot, 0, "HoldMelee");
            T(throwState, empty, 0.25f).AddCondition(AnimatorConditionMode.IfNot, 0, "Throwing");
        }

        /// <summary>Humanoid mask: body, head, arms and hands; no root, legs or foot IK.</summary>
        static AvatarMask UpperBodyMask()
        {
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
            if (mask == null)
            {
                mask = new AvatarMask();
                AssetDatabase.CreateAsset(mask, UpperBodyMaskPath);
            }
            for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++)
            {
                bool lower = part == AvatarMaskBodyPart.Root || part == AvatarMaskBodyPart.LeftLeg || part == AvatarMaskBodyPart.RightLeg
                    || part == AvatarMaskBodyPart.LeftFootIK || part == AvatarMaskBodyPart.RightFootIK;
                mask.SetHumanoidBodyPartActive(part, !lower);
            }
            EditorUtility.SetDirty(mask);
            return mask;
        }

        /// <summary>
        /// PatrolGrandma.controller (GrandmaPatrol). Base: Locomotion on Speed in m/s (GrandmaIdle, the
        /// GrandmaWalk shuffle, Walk, Run at the speeds given; each walk/run is retimed so the feet keep up
        /// with the ground for a character of <paramref name="humanScale"/>). Layer "Cane" (upper body):
        /// ShakeFist while Alerted, CaneStrike while Swinging. Bools and floats only (NetworkAnimator).
        /// </summary>
        public static AnimatorController BuildPatrolController(float humanScale, float shuffleSpeed, float walkSpeed, float runSpeed)
        {
            AnimationClip idle = LoadClip("GrandmaIdle") ?? LoadClip("Idle"), shuffle = LoadClip("GrandmaWalk"),
                walk = LoadClip("Walk"), run = LoadClip("Run"), fist = LoadClip("ShakeFist"), strike = LoadClip("CaneStrike");
            foreach (var (n, c) in new[] { ("GrandmaWalk", shuffle), ("Walk", walk), ("Run", run), ("ShakeFist", fist), ("CaneStrike", strike) })
                if (c == null) Debug.LogWarning($"[CharacterSetup] {AnimDir}/{n}.fbx is missing; the patrol granny will lack it.");

            var ctrl = ResetController(PatrolControllerPath);
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Alerted", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Swinging", AnimatorControllerParameterType.Bool);

            float hs = Mathf.Max(0.1f, humanScale);
            float Scale(float speed, float clipSpeed) => Mathf.Clamp(speed / (clipSpeed * hs), 0.3f, 3f);
            var tree = new BlendTree { name = "Locomotion", blendType = BlendTreeType.Simple1D, blendParameter = "Speed", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, ctrl);
            if (idle) tree.AddChild(idle, 0f);
            if (shuffle) tree.AddChild(shuffle, shuffleSpeed);
            if (walk) tree.AddChild(walk, walkSpeed);
            if (run) tree.AddChild(run, runSpeed);
            var children = tree.children;
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i].motion == shuffle) children[i].timeScale = Scale(shuffleSpeed, GrandmaWalkClipSpeed);
                else if (children[i].motion == walk) children[i].timeScale = Scale(walkSpeed, WalkClipSpeed);
                else if (children[i].motion == run) children[i].timeScale = Scale(runSpeed, RunClipSpeed);
            }
            tree.children = children;

            var sm = ctrl.layers[0].stateMachine;
            var locomotion = sm.AddState("Locomotion", new Vector3(300, 0));
            locomotion.motion = tree;
            sm.defaultState = locomotion;

            ctrl.AddLayer("Cane");
            var layers = ctrl.layers;
            var layer = layers[layers.Length - 1];
            layer.defaultWeight = 1f;
            layer.blendingMode = AnimatorLayerBlendingMode.Override;
            layer.avatarMask = UpperBodyMask();
            ctrl.layers = layers;

            var csm = layer.stateMachine;
            var empty = csm.AddState("Empty", new Vector3(300, 0));
            csm.defaultState = empty;
            var shake = csm.AddState("ShakeFist", new Vector3(560, 0));
            shake.motion = fist;
            var swing = csm.AddState("Strike", new Vector3(560, 120));
            swing.motion = strike;
            swing.speed = CaneStrikeSpeed;

            AnimatorStateTransition T(AnimatorState from, AnimatorState to, float duration)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = false; t.hasFixedDuration = true; t.duration = duration;
                return t;
            }
            T(empty, swing, 0.08f).AddCondition(AnimatorConditionMode.If, 0, "Swinging");
            T(shake, swing, 0.08f).AddCondition(AnimatorConditionMode.If, 0, "Swinging");
            T(empty, shake, 0.2f).AddCondition(AnimatorConditionMode.If, 0, "Alerted");
            T(shake, empty, 0.3f).AddCondition(AnimatorConditionMode.IfNot, 0, "Alerted");
            var s2s = T(swing, shake, 0.25f);
            s2s.AddCondition(AnimatorConditionMode.IfNot, 0, "Swinging");
            s2s.AddCondition(AnimatorConditionMode.If, 0, "Alerted");
            var s2e = T(swing, empty, 0.25f);
            s2e.AddCondition(AnimatorConditionMode.IfNot, 0, "Swinging");
            s2e.AddCondition(AnimatorConditionMode.IfNot, 0, "Alerted");

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        public const string HooliganCryClipPath = "Assets/Art/Characters/Hooligan/HooliganCry.anim";

        // The crying pose: fists rubbing the eyes, head and chest bowed into them (Humanoid muscles, the same on
        // both sides; fitted numerically on the Skater model so the hands rest on the eyes).
        static readonly (string muscle, float value)[] HooliganCryBody =
        {
            ("Spine Front-Back", -0.3f), ("Chest Front-Back", -0.3f), ("UpperChest Front-Back", -0.1f),
            ("Neck Nod Down-Up", -0.6f), ("Head Nod Down-Up", -0.6f),
        };
        static readonly (string muscle, float value)[] HooliganCryArm =
        {
            ("Shoulder Down-Up", 1f), ("Shoulder Front-Back", -1f), ("Arm Down-Up", 0.244f), ("Arm Front-Back", -0.614f),
            ("Arm Twist In-Out", 0.795f), ("Forearm Stretch", 0.493f), ("Forearm Twist In-Out", -0.828f),
            ("Hand Down-Up", 0.127f), ("Hand In-Out", 0.125f),
        };

        /// <summary>
        /// HooliganCry.anim: the crying pose (<see cref="HooliganCryBody"/>, <see cref="HooliganCryArm"/>,
        /// loose fists) as Humanoid muscle curves, looping over 2 s with sobs: the shoulders heave and the head
        /// and chest nod a little, three times irregularly. Generated, not from Mixamo.
        /// </summary>
        public static AnimationClip BuildHooliganCryClip()
        {
            const float Length = 2f, Step = 1f / 30f;
            // Sobs: start times (s) of a quick hitch up and a slower settle.
            float[] sobs = { 0.1f, 0.55f, 1.3f };
            float Sob(float t)
            {
                float s = 0f;
                foreach (float at in sobs)
                {
                    float u = t - at;
                    if (u < 0f) u += Length;
                    if (u < 0.08f) s = Mathf.Max(s, u / 0.08f);
                    else if (u < 0.5f) s = Mathf.Max(s, 1f - (u - 0.08f) / 0.42f);
                }
                return s;
            }

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(HooliganCryClipPath);
            if (clip == null)
            {
                clip = new AnimationClip { name = "HooliganCry" };
                AssetDatabase.CreateAsset(clip, HooliganCryClipPath);
            }
            clip.ClearCurves();
            clip.frameRate = 30f;

            void Curve(string muscle, float value, float sobAmount)
            {
                var keys = new List<Keyframe>();
                for (float t = 0f; t <= Length + 1e-4f; t += Step)
                    keys.Add(new Keyframe(t, Mathf.Clamp(value + sobAmount * Sob(t), -1f, 1f)));
                var curve = new AnimationCurve(keys.ToArray());
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), muscle), curve);
            }

            foreach (var (muscle, value) in HooliganCryBody)
                Curve(muscle, value, muscle.StartsWith("Neck") || muscle.StartsWith("Head") ? 0.06f : muscle.StartsWith("Chest") ? -0.05f : 0f);
            foreach (string side in new[] { "Left", "Right" })
            {
                // The shoulders are as high as they go: a sob drops them a touch and they settle back up.
                foreach (var (muscle, value) in HooliganCryArm)
                    Curve($"{side} {muscle}", value, muscle == "Shoulder Down-Up" ? -0.15f : 0f);
            }
            // No finger curves: the fingers stay at the neutral, half-curled muscles (loose fists).

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            EditorUtility.SetDirty(clip);
            return clip;
        }

        /// <summary>
        /// Hooligan.controller (Hooligan). Parameters Speed (float, m/s), Alerted, Swinging, Crying (bools only,
        /// for NetworkAnimator). Base layer: Locomotion on Speed (Idle, Walk, Run at <paramref name="walkSpeed"/> and
        /// <paramref name="runSpeed"/>, each retimed so the feet keep up with the ground at <paramref name="humanScale"/>).
        /// Layer "Stick" (upper body): Empty; Brandish (MeleeIdle) while Alerted; Swing (MeleeHorizontal) while
        /// Swinging; Cry (<see cref="BuildHooliganCryClip"/>) from anywhere once Crying (he never stops).
        /// </summary>
        public static AnimatorController BuildHooliganController(float humanScale, float walkSpeed, float runSpeed)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Art/Characters/Hooligan"))
                AssetDatabase.CreateFolder("Assets/Art/Characters", "Hooligan");
            AnimationClip idle = LoadClip("Idle"), walk = LoadClip("Walk"), run = LoadClip("Run"),
                brandish = LoadClip(MeleeIdleClip), swingClip = LoadClip(MeleeClip);
            foreach (var (n, c) in new[] { ("Idle", idle), ("Walk", walk), ("Run", run), (MeleeIdleClip, brandish), (MeleeClip, swingClip) })
                if (c == null) Debug.LogWarning($"[CharacterSetup] {AnimDir}/{n}.fbx is missing; the hooligans will lack it.");
            AnimationClip cry = BuildHooliganCryClip();

            var ctrl = ResetController(HooliganControllerPath);
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Alerted", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Swinging", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("Crying", AnimatorControllerParameterType.Bool);

            float hs = Mathf.Max(0.1f, humanScale);
            float Scale(float speed, float clipSpeed) => Mathf.Clamp(speed / (clipSpeed * hs), 0.3f, 3f);
            var tree = new BlendTree { name = "Locomotion", blendType = BlendTreeType.Simple1D, blendParameter = "Speed", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, ctrl);
            if (idle) tree.AddChild(idle, 0f);
            if (walk) tree.AddChild(walk, walkSpeed);
            if (run) tree.AddChild(run, runSpeed);
            var children = tree.children;
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i].motion == walk) children[i].timeScale = Scale(walkSpeed, WalkClipSpeed);
                else if (children[i].motion == run) children[i].timeScale = Scale(runSpeed, RunClipSpeed);
            }
            tree.children = children;

            AnimatorStateTransition T(AnimatorState from, AnimatorState to, float duration)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = false; t.hasFixedDuration = true; t.duration = duration;
                return t;
            }

            var sm = ctrl.layers[0].stateMachine;
            var locomotion = sm.AddState("Locomotion", new Vector3(300, 0));
            locomotion.motion = tree;
            sm.defaultState = locomotion;

            ctrl.AddLayer("Stick");
            var layers = ctrl.layers;
            var layer = layers[layers.Length - 1];
            layer.defaultWeight = 1f;
            layer.blendingMode = AnimatorLayerBlendingMode.Override;
            layer.avatarMask = UpperBodyMask();
            ctrl.layers = layers;

            var ssm = layer.stateMachine;
            var empty = ssm.AddState("Empty", new Vector3(300, 0));
            ssm.defaultState = empty;
            var brandishState = ssm.AddState("Brandish", new Vector3(560, 0));
            brandishState.motion = brandish;
            var swing = ssm.AddState("Swing", new Vector3(560, 120));
            swing.motion = swingClip;
            swing.speed = SwingSpeed;
            var cryState = ssm.AddState("Cry", new Vector3(300, 240));
            cryState.motion = cry;

            // Beaten: hands over the face whatever they were doing, for good (he vanishes crying).
            var weep = ssm.AddAnyStateTransition(cryState);
            weep.hasExitTime = false; weep.hasFixedDuration = true; weep.duration = 0.25f;
            weep.canTransitionToSelf = false;
            weep.AddCondition(AnimatorConditionMode.If, 0, "Crying");

            var t1 = T(empty, swing, 0.08f);
            t1.AddCondition(AnimatorConditionMode.If, 0, "Swinging");
            T(brandishState, swing, 0.08f).AddCondition(AnimatorConditionMode.If, 0, "Swinging");
            var t2 = T(empty, brandishState, 0.2f);
            t2.AddCondition(AnimatorConditionMode.If, 0, "Alerted");
            T(brandishState, empty, 0.3f).AddCondition(AnimatorConditionMode.IfNot, 0, "Alerted");
            var s2b = T(swing, brandishState, 0.25f);
            s2b.AddCondition(AnimatorConditionMode.IfNot, 0, "Swinging");
            s2b.AddCondition(AnimatorConditionMode.If, 0, "Alerted");
            var s2e = T(swing, empty, 0.25f);
            s2e.AddCondition(AnimatorConditionMode.IfNot, 0, "Swinging");
            s2e.AddCondition(AnimatorConditionMode.IfNot, 0, "Alerted");

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        /// <summary>
        /// Patrons sitting in the bars (BarPatron). Base layer: one sitting clip per value of the int
        /// Activity, in PatronMood.Activity's order, with the IK pass on for PatronHead; WatchTv is plain
        /// sitting with the head turned, Drink is plain sitting under the same upper-body Drink layer as the
        /// player's. Mixamo, on X Bot: Sitting Still In A Chair, Sitting Looking Side To Side, Sitting Talking,
        /// Cheering While Sitting, Sitting Ethusiastic Clap, Sitting Highly Aggravated, Yelling While Sitting Forward.
        /// </summary>
        // One clip and state name per value of PatronMood.Activity (Sit, LookAround, Talk, Drink, WatchTv, Cheer, Clap, Angry, Yell).
        static readonly string[] PatronClips = { "SitIdle", "SitLook", "SitTalk", "SitIdle", "SitIdle", "SitCheer", "SitClap", "SitAngry", "SitYell" };
        static readonly string[] PatronStates = { "Sit", "LookAround", "Talk", "Drink", "WatchTv", "Cheer", "Clap", "Angry", "Yell" };

        [MenuItem("GoldenMile/Build Patron Animator")]
        public static AnimatorController BuildPatronController()
        {
            var ctrl = ResetController(PatronControllerPath);
            ctrl.AddParameter("Activity", AnimatorControllerParameterType.Int);
            ctrl.AddParameter("Drinking", AnimatorControllerParameterType.Bool);

            var layers = ctrl.layers;
            layers[0].iKPass = true;
            ctrl.layers = layers;

            var sm = ctrl.layers[0].stateMachine;
            string[] clips = PatronClips, names = PatronStates;
            for (int i = 0; i < clips.Length; i++)
            {
                var clip = LoadClip(clips[i]);
                if (clip == null) Debug.LogWarning($"[CharacterSetup] {AnimDir}/{clips[i]}.fbx is missing; patrons have no {names[i]} clip.");
                var state = sm.AddState(names[i], new Vector3(300, i * 60));
                state.motion = clip;
                if (i == 0) sm.defaultState = state;
                var t = sm.AddAnyStateTransition(state);
                t.hasExitTime = false;
                t.hasFixedDuration = true;
                t.duration = 0.4f;
                t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.Equals, i, "Activity");
            }
            BuildDrinkLayer(ctrl);
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        /// <summary>The bartender just stands behind the bar: a single looping Idle state.</summary>
        [MenuItem("GoldenMile/Build Bartender Animator")]
        public static AnimatorController BuildBartenderController()
        {
            var ctrl = ResetController(BartenderControllerPath);
            var idle = ctrl.layers[0].stateMachine.AddState("Idle", new Vector3(300, 0));
            idle.motion = LoadClip("Idle");
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }
    }
}
