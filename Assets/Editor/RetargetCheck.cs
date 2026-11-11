using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// GoldenMile > Check Character Retargeting: catches lopsided retargeting (one foot turned up,
    /// one knee bent) before it shows up in the game.
    ///
    /// 1. Every Mixamo clip must copy the X Bot T-pose avatar (CharacterSetup.ClipAvatarModelPath).
    ///    A clip with its own avatar takes its first frame as the neutral pose, and that frame's
    ///    asymmetry is added to every frame on retargeting.
    /// 2. Walk and Run are sampled on every character through its humanoid avatar; over a full
    ///    cycle the left and right legs must match (knee, ankle and foot yaw averaged per side).
    ///    A difference means a bad avatar T-pose (clip or character) or a bad rig.
    /// Results go to the Console; a warning per problem, a log line when everything passes.
    /// </summary>
    static class RetargetCheck
    {
        const string AnimDir = "Assets/Art/Characters/Animations";
        static readonly string[] CycleClips = { "Walk", "Run" };
        const int Samples = 32;
        const float MaxDifference = 8f; // degrees

        [MenuItem("GoldenMile/Check Character Retargeting")]
        public static void Run()
        {
            var problems = new List<string>();
            var report = new StringBuilder();

            // 1. Clip avatars.
            if (AssetDatabase.LoadAllAssetsAtPath(CharacterSetup.ClipAvatarModelPath).OfType<Avatar>().FirstOrDefault() == null)
                problems.Add($"{CharacterSetup.ClipAvatarModelPath} is missing (Mixamo X Bot, FBX for Unity, T-pose).");
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { AnimDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is not ModelImporter importer) continue;
                string source = importer.sourceAvatar != null ? AssetDatabase.GetAssetPath(importer.sourceAvatar) : null;
                if (importer.avatarSetup != ModelImporterAvatarSetup.CopyFromOther || source != CharacterSetup.ClipAvatarModelPath)
                    problems.Add($"{path}: avatar is {importer.avatarSetup} ({source ?? "own"}), not copied from the X Bot T-pose.");
            }

            // 2. Left/right symmetry of the retargeted cycles.
            var models = new[] { CharacterSetup.ModelPath, CharacterSetup.BartenderModelPath }
                .Concat(CharacterSetup.NpcModels.Select(CharacterSetup.TownsfolkModelPath));
            foreach (string modelPath in models)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
                if (model == null) continue;
                var go = Object.Instantiate(model);
                go.hideFlags = HideFlags.HideAndDontSave;
                try
                {
                    var animator = go.GetComponent<Animator>();
                    if (animator == null || !animator.isHuman || animator.avatar == null || !animator.avatar.isValid)
                    {
                        problems.Add($"{modelPath}: no valid humanoid avatar.");
                        continue;
                    }
                    foreach (string clipName in CycleClips)
                    {
                        var clip = AssetDatabase.LoadAllAssetsAtPath($"{AnimDir}/{clipName}.fbx")
                            .OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"));
                        if (clip == null) continue;
                        var (left, right) = Measure(go, animator, clip);
                        string name = $"{System.IO.Path.GetFileNameWithoutExtension(modelPath)} {clipName}";
                        report.AppendLine($"{name}: knee L {left.x:F0} R {right.x:F0}, ankle L {left.y:F0} R {right.y:F0}, " +
                                          $"foot yaw L {left.z:F0} R {right.z:F0}");
                        if (Mathf.Abs(left.x - right.x) > MaxDifference) problems.Add($"{name}: knees differ by {Mathf.Abs(left.x - right.x):F0} deg.");
                        if (Mathf.Abs(left.y - right.y) > MaxDifference) problems.Add($"{name}: ankles differ by {Mathf.Abs(left.y - right.y):F0} deg.");
                        if (Mathf.Abs(left.z - right.z) > MaxDifference) problems.Add($"{name}: feet turn differently by {Mathf.Abs(left.z - right.z):F0} deg.");
                    }
                }
                finally
                {
                    Object.DestroyImmediate(go);
                }
            }

            foreach (string p in problems) Debug.LogWarning("Retargeting: " + p);
            Debug.Log((problems.Count == 0 ? "Retargeting check passed.\n" : $"Retargeting check: {problems.Count} problem(s).\n") + report);
        }

        /// <summary>
        /// Average over the clip of (knee bend, ankle angle, outward foot yaw) per leg, in degrees.
        /// The yaw is mirrored for the right leg, so a symmetric walk gives equal numbers.
        /// </summary>
        static (Vector3 left, Vector3 right) Measure(GameObject go, Animator animator, AnimationClip clip)
        {
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            Vector3 left = Vector3.zero, right = Vector3.zero;
            for (int i = 0; i < Samples; i++)
            {
                clip.SampleAnimation(go, clip.length * i / Samples);
                // The body's forward, from the hips (the model may face either way in its file).
                Vector3 hipsRight = B(HumanBodyBones.RightUpperLeg).position - B(HumanBodyBones.LeftUpperLeg).position;
                Vector3 forward = Vector3.Cross(hipsRight, Vector3.up).normalized;
                left += Leg(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot), B(HumanBodyBones.LeftToes), forward, -1f);
                right += Leg(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot), B(HumanBodyBones.RightToes), forward, 1f);
            }
            return (left / Samples, right / Samples);
        }

        static Vector3 Leg(Transform upper, Transform lower, Transform foot, Transform toes, Vector3 forward, float outward)
        {
            Vector3 thigh = lower.position - upper.position, shin = foot.position - lower.position;
            Vector3 footDir = toes != null ? toes.position - foot.position : shin;
            float knee = Vector3.Angle(thigh, shin);
            float ankle = Vector3.Angle(shin, footDir);
            Vector3 flat = Vector3.ProjectOnPlane(footDir, Vector3.up);
            float yaw = flat.sqrMagnitude > 1e-6f ? Vector3.SignedAngle(forward, flat, Vector3.up) * outward : 0f;
            return new Vector3(knee, ankle, yaw);
        }
    }
}
