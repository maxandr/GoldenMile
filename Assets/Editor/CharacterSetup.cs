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
    ///
    /// GoldenMile > Build Character Animator rebuilds Mariner.controller (TownSceneBuilder calls it too).
    /// </summary>
    class CharacterSetup : AssetPostprocessor
    {
        public const string CharacterDir = "Assets/Art/Characters/Mariner";
        public const string ModelPath = CharacterDir + "/Mariner.fbx";
        public const string ControllerPath = CharacterDir + "/Mariner.controller";
        const string MaterialPath = CharacterDir + "/M_Mariner.mat";
        const string AlbedoPath = CharacterDir + "/Mariner_Albedo.png";
        const string AnimDir = "Assets/Art/Characters/Animations";
        static readonly string[] LoopingClips = { "Idle", "Walk", "Run", "Fall" };
        const float JumpFirstFrame = 12f; // bottom of the crouch; the feet leave the ground at ~16

        // Speeds (m/s) at which the blend tree shows each clip; ThirdPersonPlayer feeds real speed.
        public const float WalkSpeed = 2f, RunSpeed = 5.5f;

        // Bump when the import settings below change, so Unity reimports the models.
        public override uint GetVersion() => 1;

        static bool IsAnimation(string path) => path.StartsWith(AnimDir + "/") && path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (assetPath != ModelPath && !IsAnimation(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            if (assetPath == ModelPath)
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
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
            }
            importer.clipAnimations = clips;
        }

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Any(p => p == AlbedoPath))
                EditorApplication.delayCall += SetupMaterial;
        }

        /// <summary>URP Lit material with the Meshy albedo, remapped onto the model.</summary>
        [MenuItem("GoldenMile/Setup Character Material")]
        public static void SetupMaterial()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoPath);
            if (tex == null || !File.Exists(ModelPath)) return;

            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", 0.15f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();

            var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_Mariner");
            if (importer.GetExternalObjectMap().TryGetValue(id, out var current) && current == mat) return;
            importer.AddRemap(id, mat);
            importer.SaveAndReimport();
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

            AssetDatabase.DeleteAsset(ControllerPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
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

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }
    }
}
