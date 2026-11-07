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
    ///
    /// Assets/Art/Characters/Bartender/Bartender.fbx: the bar NPC, rigged the same way
    ///   (Art/Blender/Bartender.blend, export_bartender_fbx.py); Bartender.controller only plays Idle.
    /// Assets/Art/Characters/{Townsfolk}/*.fbx: the wandering NPCs (see Townsfolk), rigged the same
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
        public static readonly string[] Townsfolk = { "Elder", "Grandma", "OfficerDonut", "PoliceOfficer", "Skater" };
        public static string TownsfolkModelPath(string name) => $"Assets/Art/Characters/{name}/{name}.fbx";

        // Character models: the FBX, its material name (also the .mat asset next to it) and the albedo.
        static readonly (string model, string material, string albedo)[] Characters = new[]
        {
            (ModelPath, "M_Mariner", CharacterDir + "/Mariner_Albedo.png"),
            (BartenderModelPath, "M_Bartender", BartenderDir + "/Bartender_Albedo.png"),
        }.Concat(Townsfolk.Select(n => (TownsfolkModelPath(n), "M_" + n, $"Assets/Art/Characters/{n}/{n}_Albedo.png"))).ToArray();
        const string AnimDir = "Assets/Art/Characters/Animations";
        static readonly string[] LoopingClips = { "Idle", "Walk", "Run", "Fall" };
        const float JumpFirstFrame = 12f; // bottom of the crouch; the feet leave the ground at ~16

        // Frames of the get-up clips where the character actually moves (30 fps; measured from the
        // bone curves: GetUpBack lies still until ~55 and stands still after ~195, GetUpFront
        // starts at ~25 and has settled by ~200).
        static readonly Dictionary<string, (float first, float last)> GetUpRange = new()
        {
            ["GetUpBack"] = (55f, 195f),
            ["GetUpFront"] = (25f, 200f),
        };

        // Speeds (m/s) at which the blend tree shows each clip; ThirdPersonPlayer feeds real speed.
        public const float WalkSpeed = 2f, RunSpeed = 5.5f;

        // Bump when the import settings below change, so Unity reimports the models.
        public override uint GetVersion() => 4;

        static bool IsCharacter(string path) => Characters.Any(c => c.model == path);
        static bool IsAnimation(string path) => path.StartsWith(AnimDir + "/") && path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (!IsCharacter(assetPath) && !IsAnimation(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            if (IsCharacter(assetPath))
            {
                importer.importAnimation = false;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
                importer.importCameras = importer.importLights = false;
            }
            else
            {
                importer.importAnimation = true;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
            }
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
                if (GetUpRange.TryGetValue(name, out var range))
                {
                    // Mixamo "Getting Up": only the movement, not the seconds of lying still
                    // before it and standing still after it. Turning and travel stay root motion,
                    // which PlayerKnockdown applies to the root while getting up, so the body
                    // ends standing on the root and the blend to Locomotion does not slide it.
                    clip.firstFrame = range.first;
                    clip.lastFrame = range.last;
                    clip.lockRootRotation = false;
                    clip.lockRootPositionXZ = false;
                }
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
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

        static AnimationClip LoadClip(string name)
        {
            return AssetDatabase.LoadAllAssetsAtPath($"{AnimDir}/{name}.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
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
            ctrl.parameters = ctrl.parameters.Select(p => { if (p.name == "Grounded") p.defaultBool = true; return p; }).ToArray();

            var sm = ctrl.layers[0].stateMachine;
            var tree = new BlendTree { name = "Locomotion", blendType = BlendTreeType.Simple1D, blendParameter = "Speed", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, ctrl);
            if (idle) tree.AddChild(idle, 0f);
            if (walk) tree.AddChild(walk, WalkSpeed);
            if (run) tree.AddChild(run, RunSpeed);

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

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            BuildBartenderController();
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
